using Celbridge.Packages;
using Celbridge.UserInterface.Views.Controls;

namespace Celbridge.ProjectSettings.ViewModels;

/// <summary>
/// The slot of one declared secret in the project secret store.
/// </summary>
public sealed class ProjectSecretSlot : ISecretSlot
{
    private readonly IProjectSecretStore _secretStore;
    private readonly SecretId _secretId;

    public ProjectSecretSlot(IProjectSecretStore secretStore, SecretId secretId)
    {
        _secretStore = secretStore;
        _secretId = secretId;
    }

    public bool HasValue()
    {
        return _secretStore.HasValue(_secretId);
    }

    public Task<Result> SetValueAsync(string value)
    {
        return _secretStore.SetValueAsync(_secretId, value);
    }

    public Task<Result> RemoveValueAsync()
    {
        return _secretStore.RemoveValueAsync(_secretId);
    }
}
