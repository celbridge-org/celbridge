using Celbridge.UserInterface.Views.Controls;

namespace Celbridge.UserInterface.ViewModels.Controls;

/// <summary>
/// The state of a SecretField, which stores one secret in an ISecretSlot. The field never reads the secret
/// back, and shows only whether a secret is stored.
/// </summary>
public partial class SecretFieldViewModel : ObservableObject
{
    private const string MaskedSecretDisplay = "********";

    private readonly Logging.ILogger<SecretFieldViewModel> _logger;
    private readonly IStringLocalizer _stringLocalizer;

    private ISecretSlot? _slot;

    [ObservableProperty]
    private bool _isSetVisible;

    [ObservableProperty]
    private bool _isStoredVisible;

    [ObservableProperty]
    private bool _isEditVisible;

    [ObservableProperty]
    private bool _isRemoveConfirmVisible;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSaveEnabled))]
    private string _secretInput = string.Empty;

    [ObservableProperty]
    private bool _isStatusVisible;

    [ObservableProperty]
    private string _statusMessage = string.Empty;

    [ObservableProperty]
    private StatusSeverity _statusSeverity;

    private bool _isSecretStored;

    // True while the entry field or the removal confirmation shows.
    private bool _isEditing;
    private bool _isConfirmingRemove;

    /// <summary>
    /// The text the field shows in place of a stored secret.
    /// </summary>
    public string StoredSecretDisplay => MaskedSecretDisplay;

    /// <summary>
    /// True when the entered secret can be saved. A blank field has nothing to store.
    /// </summary>
    public bool IsSaveEnabled => !string.IsNullOrWhiteSpace(SecretInput);

    public SecretFieldViewModel(
        Logging.ILogger<SecretFieldViewModel> logger,
        IStringLocalizer stringLocalizer)
    {
        _logger = logger;
        _stringLocalizer = stringLocalizer;
    }

    /// <summary>
    /// Points the field at a slot, and reads whether the slot has a stored secret.
    /// </summary>
    public void Initialize(ISecretSlot slot)
    {
        _slot = slot;
        _isEditing = false;
        _isConfirmingRemove = false;
        SecretInput = string.Empty;
        IsStatusVisible = false;

        _isSecretStored = slot.HasValue();
        UpdateViewState();
    }

    // Shows the entry field in place of the Set button or the mask. Bound to both the Set and Change buttons.
    [RelayCommand]
    private void BeginChange()
    {
        if (_slot is null)
        {
            return;
        }

        SecretInput = string.Empty;
        _isConfirmingRemove = false;
        _isEditing = true;
        IsStatusVisible = false;
        UpdateViewState();
    }

    [RelayCommand]
    private void CancelChange()
    {
        SecretInput = string.Empty;
        _isEditing = false;
        IsStatusVisible = false;
        UpdateViewState();
    }

    // While a save runs, the command's CanExecute returns false. The Save button and the Enter key both check
    // CanExecute.
    [RelayCommand]
    private async Task SaveAsync()
    {
        var slot = _slot;
        if (slot is null)
        {
            return;
        }

        var secret = SecretInput.Trim();
        if (string.IsNullOrEmpty(secret))
        {
            return;
        }

        var setResult = await slot.SetValueAsync(secret);
        if (setResult.IsFailure)
        {
            _logger.LogError(setResult, "Failed to store the secret");
        }

        // The field may have moved to another slot while the save ran.
        if (!ReferenceEquals(slot, _slot))
        {
            return;
        }

        if (setResult.IsFailure)
        {
            // The field keeps what was typed, so the user can try again.
            ShowStatus(StatusSeverity.Error, _stringLocalizer.GetString("SecretField_SaveFailed"));
            return;
        }

        SecretInput = string.Empty;
        _isEditing = false;
        _isSecretStored = true;
        IsStatusVisible = false;
        UpdateViewState();
    }

    // Shows the removal confirmation in place of the mask. A removed secret is gone for good, so the user
    // confirms the removal first.
    [RelayCommand]
    private void BeginRemove()
    {
        if (_slot is null)
        {
            return;
        }

        _isEditing = false;
        _isConfirmingRemove = true;
        IsStatusVisible = false;
        UpdateViewState();
    }

    [RelayCommand]
    private void CancelRemove()
    {
        _isConfirmingRemove = false;
        IsStatusVisible = false;
        UpdateViewState();
    }

    [RelayCommand]
    private async Task ConfirmRemoveAsync()
    {
        var slot = _slot;
        if (slot is null)
        {
            return;
        }

        var removeResult = await slot.RemoveValueAsync();
        if (removeResult.IsFailure)
        {
            _logger.LogError(removeResult, "Failed to remove the secret");
        }

        // The field may have moved to another slot while the removal ran.
        if (!ReferenceEquals(slot, _slot))
        {
            return;
        }

        _isConfirmingRemove = false;

        if (removeResult.IsFailure)
        {
            ShowStatus(StatusSeverity.Error, _stringLocalizer.GetString("SecretField_RemoveFailed"));
        }
        else
        {
            _isSecretStored = false;
            IsStatusVisible = false;
        }

        UpdateViewState();
    }

    private void UpdateViewState()
    {
        IsEditVisible = _isEditing;
        IsRemoveConfirmVisible = _isConfirmingRemove;

        // The Set button and the mask are the resting states. One of them shows while the entry field and the
        // removal confirmation are both hidden.
        bool isResting = _slot is not null
            && !_isEditing
            && !_isConfirmingRemove;

        IsSetVisible = isResting
            && !_isSecretStored;
        IsStoredVisible = isResting
            && _isSecretStored;
    }

    private void ShowStatus(StatusSeverity severity, string message)
    {
        StatusSeverity = severity;
        StatusMessage = message;
        IsStatusVisible = true;
    }
}
