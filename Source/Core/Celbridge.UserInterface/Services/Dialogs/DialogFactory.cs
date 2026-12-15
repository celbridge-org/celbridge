using Celbridge.Dialog;
using Celbridge.UserInterface.Views;
using Celbridge.Validators;
using Microsoft.UI.Xaml.Automation;

using FocusManager = Microsoft.UI.Xaml.Input.FocusManager;

namespace Celbridge.UserInterface.Services.Dialogs;

public class DialogFactory : IDialogFactory
{
    // The automation ID of the scroll viewer around every dialog's content. The automation tools read the scroll
    // viewer's bounds to find the visible part of a dialog's content.
    private const string ContentAutomationId = "dialog-content";

    public IAlertDialog CreateAlertDialog(string titleText, string messageText)
    {
        var dialog = new AlertDialog
        {
            TitleText = titleText,
            MessageText = messageText
        };

        return PrepareDialog(dialog);
    }

    public IConfirmationDialog CreateConfirmationDialog(string titleText, string messageText, ConfirmationDialogOptions? options = null)
    {
        var dialog = new ConfirmationDialog
        {
            TitleText = titleText,
            MessageText = messageText
        };

        if (options is not null)
        {
            // Only override the default button text if custom text is provided
            if (options.PrimaryButtonText is not null)
            {
                dialog.PrimaryButtonText = options.PrimaryButtonText;
            }

            if (options.SecondaryButtonText is not null)
            {
                dialog.SecondaryButtonText = options.SecondaryButtonText;
            }

            dialog.IsDestructive = options.IsDestructive;
        }

        return PrepareDialog(dialog);
    }

    public IProgressDialog CreateProgressDialog()
    {
        var dialog = new ProgressDialog();
        return PrepareDialog(dialog);
    }

    public ISettingsDialog CreateSettingsDialog(string sectionKey)
    {
        var dialog = new SettingsDialog(sectionKey);
        return PrepareDialog(dialog);
    }

    public IAboutDialog CreateAboutDialog()
    {
        var dialog = new AboutDialog();
        return PrepareDialog(dialog);
    }

    public INewProjectDialog CreateNewProjectDialog()
    {
        var dialog = new NewProjectDialog();
        return PrepareDialog(dialog);
    }

    public IInputTextDialog CreateInputTextDialog(string titleText, string messageText, string defaultText, Range selectionRange, IValidator validator, string? submitButtonKey = null)
    {
        var dialog = new InputTextDialog
        {
            TitleText = titleText,
            HeaderText = messageText,
        };

        if (submitButtonKey is not null)
        {
            dialog.SubmitButtonKey = submitButtonKey;
        }

        dialog.ViewModel.Validator = validator;
        dialog.SetDefaultText(defaultText, selectionRange);

        return PrepareDialog(dialog);
    }

    public INewFileDialog CreateNewFileDialog(string defaultFileName, Range selectionRange, IValidator validator)
    {
        var dialog = new NewFileDialog();

        dialog.ViewModel.Validator = validator;
        dialog.SetDefaultFileName(defaultFileName, selectionRange);

        return PrepareDialog(dialog);
    }

    public IResourcePickerDialog CreateResourcePickerDialog(ResourcePickerOptions options)
    {
        var dialog = new ResourcePickerDialog();
        dialog.ViewModel.Initialize(options);
        return PrepareDialog(dialog);
    }

    public IDownloadFileDialog CreateDownloadFileDialog(
        string fileName,
        string sourceUrl,
        ResourceKey downloadFolder,
        DownloadFileChoice rememberedChoice)
    {
        var dialog = new DownloadFileDialog();
        dialog.ViewModel.Initialize(fileName, sourceUrl, downloadFolder, rememberedChoice);
        return PrepareDialog(dialog);
    }

    public IIconPickerDialog CreateIconPickerDialog(string searchText = "")
    {
        var dialog = new IconPickerDialog();
        dialog.ViewModel.Initialize(searchText);

        return PrepareDialog(dialog);
    }

    // Gives every dialog this factory creates the Fluent dialog style, scrolling content and the shared focus guard,
    // and returns the dialog. The factory is the one place that constructs dialogs, so a new dialog needs no code for
    // any of these steps.
    private static T PrepareDialog<T>(T dialog) where T : ContentDialog
    {
        // WinUI applies an implicit style only to the exact type it targets, so the Fluent dialog style skips a
        // subclass of ContentDialog. Without this style, Windows draws the dialog from WinUI's built-in style, which
        // has square corners.
        dialog.Style = (Style)Application.Current.Resources[XamlResourceKeys.DefaultContentDialogStyle];

        // The dialog template turns off vertical scrolling for the content, so a dialog taller than the window cuts
        // off its last controls. A large text size can make it that tall. The scroll viewer lets the user scroll to
        // those controls, and scrolls a control into view when the control gets keyboard focus. WinUI refuses an
        // element that already has a parent. So the dialog releases the content before the scroll viewer takes the
        // content.
        var content = dialog.Content;
        dialog.Content = null;
        var contentScrollViewer = new ScrollViewer
        {
            Content = content,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            IsTabStop = false
        };
        AutomationProperties.SetAutomationId(contentScrollViewer, ContentAutomationId);
        dialog.Content = contentScrollViewer;

        dialog.Opened += (sender, args) => EnsureInitialFocus(sender);
        return dialog;
    }

    // A dialog launched from a MenuFlyout races the closing flyout's asynchronous focus restoration on the
    // Skia heads, which can leave keyboard focus outside the dialog so the next key press is handled by the
    // panel beneath it. When a dialog opens without having placed focus on one of its own controls, move
    // focus to its first focusable element so the dialog reliably owns the keyboard. Dialogs that focus a
    // specific control themselves are left untouched.
    private static void EnsureInitialFocus(ContentDialog dialog)
    {
        if (dialog.XamlRoot is null)
        {
            return;
        }

        var focusedElement = FocusManager.GetFocusedElement(dialog.XamlRoot) as DependencyObject;
        bool focusWithinDialog = focusedElement is not null
            && VisualTree.GetAncestors(focusedElement, includeSelf: true).Contains(dialog);
        if (focusWithinDialog)
        {
            return;
        }

        // FindNextElementOptions.SearchRoot only supports the directional navigation directions
        // (Up/Down/Left/Right), not Next/Previous, so scoping a Next move to the dialog throws. Find the
        // dialog's first focusable element directly and focus it instead of tabbing into it.
        if (FocusManager.FindFirstFocusableElement(dialog) is Control firstFocusable)
        {
            firstFocusable.Focus(FocusState.Programmatic);
        }
    }
}

