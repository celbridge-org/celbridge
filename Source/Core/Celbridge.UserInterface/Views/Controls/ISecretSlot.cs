namespace Celbridge.UserInterface.Views.Controls;

/// <summary>
/// The place where a SecretField stores one secret. The slot never gives the secret back, so the field can
/// show only whether a value is stored.
/// </summary>
public interface ISecretSlot
{
    /// <summary>
    /// Returns true when the slot has a stored value.
    /// </summary>
    bool HasValue();

    /// <summary>
    /// Stores the value, replacing any stored value.
    /// </summary>
    Task<Result> SetValueAsync(string value);

    /// <summary>
    /// Removes the stored value. Succeeds when no value is stored.
    /// </summary>
    Task<Result> RemoveValueAsync();
}
