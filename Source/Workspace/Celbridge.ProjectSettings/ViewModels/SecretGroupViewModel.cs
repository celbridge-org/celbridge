using Celbridge.UserInterface.Views.Controls;

namespace Celbridge.ProjectSettings.ViewModels;

/// <summary>
/// One package's group in the Secrets section: the package's title and the package's declared secrets.
/// </summary>
public sealed class SecretGroupViewModel
{
    public SecretGroupViewModel(string title, IReadOnlyList<SecretItemViewModel> secrets)
    {
        Title = title;
        Secrets = secrets;
    }

    public string Title { get; }

    public IReadOnlyList<SecretItemViewModel> Secrets { get; }
}

/// <summary>
/// One declared secret in the Secrets section: the secret's display name and description, and the slot
/// where the secret's field stores the value.
/// </summary>
public sealed class SecretItemViewModel
{
    public SecretItemViewModel(string automationId, string displayName, string description, ISecretSlot slot)
    {
        AutomationId = automationId;
        DisplayName = displayName;
        Description = description;
        Slot = slot;
    }

    /// <summary>
    /// The automation ID of the secret's field. The ID of each control in the field starts with this ID.
    /// </summary>
    public string AutomationId { get; }

    public string DisplayName { get; }

    public string Description { get; }

    public ISecretSlot Slot { get; }
}
