using Microsoft.Extensions.Localization;

namespace Celbridge.Resources.Helpers;

/// <summary>
/// Explains to the user why a resource can't be changed. The type of the error decides which localized text to show.
/// Some errors don't include the resource's name, so the caller passes in the name.
/// </summary>
public static class PolicyDenialFormatter
{
    /// <summary>
    /// Checks whether all of the resources can be changed, and returns null if they can. Otherwise returns the reason
    /// to show the user. If several resources can't be changed, the reason only says how many.
    /// </summary>
    public static async Task<string?> FindRefusalReasonAsync(
        IReadOnlyList<ResourceKey> resources,
        IResourceOperationService operationService,
        IStringLocalizer stringLocalizer)
    {
        var refusedResources = new List<(string Name, Result Failure)>();
        foreach (var resource in resources)
        {
            var canModifyResult = await operationService.CanModifyResourceAsync(resource);
            if (canModifyResult.IsFailure)
            {
                refusedResources.Add((resource.ResourceName, canModifyResult));
            }
        }

        if (refusedResources.Count == 0)
        {
            return null;
        }

        if (refusedResources.Count > 1)
        {
            return stringLocalizer.GetString("Policy_Blocked_Multiple", refusedResources.Count);
        }

        var (name, failure) = refusedResources[0];
        return FormatReason(failure, name, stringLocalizer);
    }

    public static string FormatReason(Result failure, string resourceName, IStringLocalizer stringLocalizer)
    {
        if (failure.FirstException is PolicyDenialError denial)
        {
            var deniedName = denial.Resource.ResourceName;
            if (string.IsNullOrEmpty(deniedName))
            {
                deniedName = resourceName;
            }

            return stringLocalizer.GetString("Policy_Reserved_Single", deniedName);
        }

        if (failure.FirstException is ProjectFileChangeRefusedError)
        {
            return stringLocalizer.GetString("ProjectFile_CannotChange");
        }

        // A failure with no typed error comes from a read-only root.
        return stringLocalizer.GetString("Policy_ReadOnly_Single", resourceName);
    }
}
