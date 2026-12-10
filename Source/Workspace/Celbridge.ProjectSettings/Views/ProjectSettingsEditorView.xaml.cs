using Celbridge.Documents;
using Celbridge.Logging;
using Celbridge.ProjectSettings.ViewModels;
using Celbridge.Resources;
using Celbridge.UserInterface;
using Celbridge.UserInterface.Helpers;
using Celbridge.UserInterface.Views.Controls;
using Celbridge.WebHost;
using Celbridge.Workspace;
using Microsoft.Extensions.Localization;

namespace Celbridge.ProjectSettings.Views;

/// <summary>
/// The Project Settings editor: a document view over the project's .celbridge file presenting its settings
/// as a rail of sections. Sections edit a working copy of the config, which the save tick writes back to
/// the file like any other document.
/// </summary>
public sealed partial class ProjectSettingsEditorView : UserControl, IDocumentView
{
    private readonly IStringLocalizer _stringLocalizer;
    private readonly ILogger<ProjectSettingsEditorView> _logger;
    private readonly IIconService _iconService;

    private double _saveTimer = SaveConstants.SaveDelay;

    public ProjectSettingsEditorViewModel ViewModel { get; }

    public string ReloadProjectText => _stringLocalizer.GetString("ProjectSettings_ReloadProject");
    public string TrustProjectText => _stringLocalizer.GetString("ProjectSettings_TrustProject");
    public string ReloadCaptionText => _stringLocalizer.GetString("ProjectSettings_ReloadCaption");
    public string ConfigErrorTitleText => _stringLocalizer.GetString("ProjectSettings_ConfigErrorTitle");
    public string ConfigErrorCaptionText => _stringLocalizer.GetString("ProjectSettings_ConfigErrorCaption");
    public string SafeModeCaptionText => _stringLocalizer.GetString("ProjectSettings_SafeModeCaption");
    public string OpenInCodeEditorText => _stringLocalizer.GetString("ProjectSettings_OpenInCodeEditor");
    public string ViewLoadReportText => _stringLocalizer.GetString("ProjectSettings_ViewLoadReport");
    public string ViewLoadReportTooltip => _stringLocalizer.GetString("ProjectSettings_ViewLoadReportTooltip");

    public ProjectSettingsEditorView()
    {
        _stringLocalizer = ServiceLocator.AcquireService<IStringLocalizer>();
        _logger = ServiceLocator.AcquireService<ILogger<ProjectSettingsEditorView>>();
        _iconService = ServiceLocator.AcquireService<IIconService>();

        ViewModel = ServiceLocator.AcquireService<ProjectSettingsEditorViewModel>();
        ViewModel.InitializeSections(BuildSections());

        InitializeComponent();

        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
        ApplyReloadButtonEmphasis();
    }

    // The sections in rail order. The keys are persisted, so changing one drops the section a returning
    // user had open.
    private List<SettingsSection> BuildSections()
    {
        var safeModeView = new SafeModeSectionView
        {
            ViewModel = ViewModel
        };

        var informationView = new InformationSectionView
        {
            ViewModel = ViewModel.InformationSection
        };

        var resourcesView = new ResourcesSectionView
        {
            ViewModel = ViewModel.ResourcesSection
        };

        var packagesView = new PackagesSectionView
        {
            ViewModel = ViewModel.PackagesSection
        };

        var secretsView = new SecretsSectionView
        {
            ViewModel = ViewModel.SecretsSection
        };

        var documentShortcutsView = new DocumentShortcutsSectionView
        {
            ViewModel = ViewModel.DocumentShortcutsSection
        };

        var fileEditorsView = new FileEditorsSectionView
        {
            ViewModel = ViewModel.FileEditorsSection
        };

        var featureFlagsView = new FeatureFlagsSectionView
        {
            ViewModel = ViewModel.FeatureFlagsSection
        };

        var sections = new List<SettingsSection>
        {
            new(
                ProjectSettingsEditorViewModel.SafeModeSectionKey,
                "bs-shield-exclamation",
                _stringLocalizer.GetString("ProjectSettings_SafeModeHeader"),
                _stringLocalizer.GetString("ProjectSettings_SafeModeDescription"),
                safeModeView),
            new(
                "Information",
                "bs-info-circle",
                _stringLocalizer.GetString("ProjectSettings_InformationHeader"),
                _stringLocalizer.GetString("ProjectSettings_InformationDescription"),
                informationView),
            new(
                "Resources",
                "bs-files",
                _stringLocalizer.GetString("ProjectSettings_ResourcesHeader"),
                _stringLocalizer.GetString("ProjectSettings_ResourcesDescription"),
                resourcesView),
            new(
                "Packages",
                "bs-box-seam",
                _stringLocalizer.GetString("ProjectSettings_PackagesHeader"),
                _stringLocalizer.GetString("ProjectSettings_PackagesDescription"),
                packagesView,
                ProjectSettingsLabels.PackagesSectionIssue),
            new(
                "Secrets",
                "bs-key",
                _stringLocalizer.GetString("ProjectSettings_SecretsHeader"),
                _stringLocalizer.GetString("ProjectSettings_SecretsDescription"),
                secretsView),
            new(
                "Shortcuts",
                _iconService.GetIconName(IconSymbol.Pin),
                _stringLocalizer.GetString("ProjectSettings_ShortcutsHeader"),
                _stringLocalizer.GetString("ProjectSettings_ShortcutsDescription"),
                documentShortcutsView),
            new(
                "FileEditors",
                "bs-file-earmark",
                _stringLocalizer.GetString("ProjectSettings_FileEditorsHeader"),
                _stringLocalizer.GetString("ProjectSettings_FileEditorsDescription"),
                fileEditorsView),
            new(
                "FeatureFlags",
                "bs-toggles",
                _stringLocalizer.GetString("ProjectSettings_FeatureFlagsHeader"),
                _stringLocalizer.GetString("ProjectSettings_FeatureFlagsDescription"),
                featureFlagsView),
        };

        return sections;
    }

    private void OnViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ProjectSettingsEditorViewModel.HasPendingChanges))
        {
            ApplyReloadButtonEmphasis();
        }
    }

    // A Style cannot be bound in XAML without a converter, so the swap happens here.
    private void ApplyReloadButtonEmphasis()
    {
        var styleKey = ViewModel.HasPendingChanges ? XamlResourceKeys.AccentButtonStyle : XamlResourceKeys.DefaultButtonStyle;
        if (Application.Current.Resources.TryGetValue(styleKey, out var style)
            && style is Style buttonStyle)
        {
            ReloadProjectButton.Style = buttonStyle;
        }
    }

    public ResourceKey FileResource { get; private set; }

    public EditorId EditorId { get; set; }

    public async Task<Result> SetFileResource(ResourceKey fileResource)
    {
        await Task.CompletedTask;

        // The documents service checks that the file exists before it creates the view.
        FileResource = fileResource;
        ViewModel.FileResource = fileResource;

        return Result.Ok();
    }

    public async Task<Result> LoadContent()
    {
        await Task.CompletedTask;

        ViewModel.Refresh();

        return Result.Ok();
    }

    public Task<Result> ReloadContent()
    {
        return LoadContent();
    }

    public bool HasUnsavedChanges => ViewModel.HasUnsavedChanges;

    public Result<bool> UpdateSaveTimer(double deltaTime)
    {
        if (!HasUnsavedChanges)
        {
            return Result<bool>.Fail("The document has no unsaved changes.");
        }

        _saveTimer -= deltaTime;
        if (_saveTimer > 0)
        {
            return false;
        }

        _saveTimer = SaveConstants.SaveDelay;

        return true;
    }

    public async Task<Result<WorkspaceItemSaveOutcome>> SaveAsync(WorkspaceItemSaveReason reason)
    {
        var saveResult = await ViewModel.SaveConfigAsync();
        if (saveResult.IsFailure)
        {
            return Result.Fail("Failed to save the project settings")
                .WithErrors(saveResult);
        }

        return WorkspaceItemSaveOutcome.Saved;
    }

    public async Task WriteReceivedContentAsync()
    {
        await Task.CompletedTask;
    }

    public WritableState WritableState { get; private set; } = WritableState.Writable;

    public void SetWritableState(WritableState state)
    {
        WritableState = state;
    }

    public void SetPresentedSize(double width, double height)
    {
        // This view is laid out by the platform, so it needs no size until it is shown.
    }

    public void SetAccessibleName(string name)
    {
        AutomationProperties.SetName(this, name);
    }

    public async Task<Result> NavigateToLocation(string location)
    {
        await Task.CompletedTask;

        return Result.Ok();
    }

    public async Task<Result> ApplyEdits(IReadOnlyList<RangeEdit> edits)
    {
        await Task.CompletedTask;

        return Result.Fail("Project Settings does not edit text");
    }

    public IEditTarget EditTarget { get; } = new DisabledEditTarget();

    public void FocusDocument()
    {
        // The rail is this document's own navigation, so it is what holds the keyboard. Focusing the view
        // itself does nothing: a UserControl is not a tab stop, so the call fails and leaves focus where it
        // was, which is why the failure is reported rather than discarded.
        if (!SectionSwitcher.FocusRail())
        {
            _logger.LogDebug("The Project Settings rail did not take focus");
        }
    }

    public async Task<bool> CanClose()
    {
        await Task.CompletedTask;

        return true;
    }

    public async Task PrepareToClose()
    {
        await Task.CompletedTask;

        var focusService = ServiceLocator.AcquireService<IFocusService>();
        focusService.ClearEditTarget(EditTarget);

        ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
        ViewModel.Unregister();
    }

    public async Task<string?> TrySaveEditorStateAsync()
    {
        await Task.CompletedTask;

        // The selected section is persisted to workspace settings by the view model, which restores it for
        // a new project as well as a restored tab, so there is no per-tab state to carry.
        return null;
    }

    public async Task CompleteOpenAsync(string? editorState)
    {
        await Task.CompletedTask;
    }

    public bool DiscardsEditorStateOnClose => false;

    // A pip comes from an editor page, and the settings form is native.
    public WorkspaceItemPip? Pip => null;

    public WebViewHealth GetHealth() => WebViewHealth.Healthy;

    // The settings form has no find of its own, so the host offers none.
    public bool CanFind => false;

    public bool TryBeginFind() => false;
}
