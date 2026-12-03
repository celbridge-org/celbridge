using System.ComponentModel;
using Celbridge.UserInterface.ViewModels.Controls;
using Microsoft.Extensions.Localization;

namespace Celbridge.UserInterface.Views.Controls;

/// <summary>
/// A field for entering a secret, for example an API key. The field stores the secret in an ISecretSlot, and
/// never shows the secret again. The password box takes the field's accessible name. Each control's automation ID
/// starts with the field's automation ID.
/// </summary>
public sealed partial class SecretField : UserControl
{
    private readonly IStringLocalizer _stringLocalizer;

    public static readonly DependencyProperty SlotProperty = DependencyProperty.Register(
        nameof(Slot),
        typeof(ISecretSlot),
        typeof(SecretField),
        new PropertyMetadata(null, OnSlotChanged));

    /// <summary>
    /// The slot where the field stores its secret.
    /// </summary>
    public ISecretSlot? Slot
    {
        get => (ISecretSlot?)GetValue(SlotProperty);
        set => SetValue(SlotProperty, value);
    }

    public SecretFieldViewModel ViewModel { get; }

    private string SetString => _stringLocalizer.GetString("SecretField_Set");
    private string ChangeString => _stringLocalizer.GetString("SecretField_Change");
    private string RemoveString => _stringLocalizer.GetString("SecretField_Remove");
    private string SaveString => _stringLocalizer.GetString("SecretField_Save");
    private string RemoveMessageString => _stringLocalizer.GetString("SecretField_RemoveMessage");
    private string CancelString => _stringLocalizer.GetString("DialogButton_Cancel");

    public SecretField()
    {
        _stringLocalizer = ServiceLocator.AcquireService<IStringLocalizer>();
        ViewModel = ServiceLocator.AcquireService<SecretFieldViewModel>();

        InitializeComponent();

        // A settings dialog swaps its sections in and out, so the field loads the stored state each time
        // the field appears.
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private static void OnSlotChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is SecretField field
            && field.IsLoaded)
        {
            field.LoadSlot();
        }
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        // The bindings subscribe to the view model while the control loads. Subscribing after them means the
        // entry field is already visible when the view focuses the password box.
        ViewModel.PropertyChanged -= ViewModel_PropertyChanged;
        ViewModel.PropertyChanged += ViewModel_PropertyChanged;

        ApplyAutomationProperties();
        LoadSlot();
    }

    // The password box has no visible label, so the box takes the field's accessible name. A page can list many
    // secret fields, so each control's automation ID starts with the field's own ID. A test can then reach the
    // controls of one field.
    private void ApplyAutomationProperties()
    {
        AutomationProperties.SetName(SecretPasswordBox, AutomationProperties.GetName(this));

        var fieldId = AutomationProperties.GetAutomationId(this);
        if (string.IsNullOrEmpty(fieldId))
        {
            return;
        }

        AutomationProperties.SetAutomationId(SetButton, $"{fieldId}:set");
        AutomationProperties.SetAutomationId(ChangeButton, $"{fieldId}:change");
        AutomationProperties.SetAutomationId(RemoveButton, $"{fieldId}:remove");
        AutomationProperties.SetAutomationId(SecretPasswordBox, $"{fieldId}:value");
        AutomationProperties.SetAutomationId(SaveButton, $"{fieldId}:save");
        AutomationProperties.SetAutomationId(CancelChangeButton, $"{fieldId}:cancel-change");
        AutomationProperties.SetAutomationId(ConfirmRemoveButton, $"{fieldId}:confirm-remove");
        AutomationProperties.SetAutomationId(CancelRemoveButton, $"{fieldId}:cancel-remove");
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        ViewModel.PropertyChanged -= ViewModel_PropertyChanged;
    }

    private void LoadSlot()
    {
        var slot = Slot;
        if (slot is not null)
        {
            ViewModel.Initialize(slot);
        }
    }

    // The password box is unbound, so the XAML never reads the secret back. The view clears the box and
    // focuses it when the entry field appears.
    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(ViewModel.IsEditVisible)
            || !ViewModel.IsEditVisible)
        {
            return;
        }

        SecretPasswordBox.Password = string.Empty;
        SecretPasswordBox.Focus(FocusState.Programmatic);
    }

    private void SecretPasswordBox_PasswordChanged(object sender, RoutedEventArgs e)
    {
        ViewModel.SecretInput = SecretPasswordBox.Password;
    }

    private void SecretPasswordBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        // Enter saves only when no earlier save is still running.
        if (e.Key == Windows.System.VirtualKey.Enter
            && ViewModel.IsSaveEnabled
            && ViewModel.SaveCommand.CanExecute(null))
        {
            ViewModel.SaveCommand.Execute(null);
            e.Handled = true;
            return;
        }

        if (e.Key == Windows.System.VirtualKey.Escape)
        {
            ViewModel.CancelChangeCommand.Execute(null);
            e.Handled = true;
        }
    }
}
