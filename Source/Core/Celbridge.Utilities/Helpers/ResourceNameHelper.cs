using Celbridge.Resources;

namespace Celbridge.Utilities;

/// <summary>
/// Helpers for working with resource names, so the naming conventions the user sees stay consistent
/// across the paths that generate a name and the dialogs that offer one for editing.
/// </summary>
public static class ResourceNameHelper
{
    // The most candidates the search for a free name tries. A folder that contains them all fails the search, so the
    // search always ends. No real folder contains a thousand.
    private const int MaxNameCollisionAttempts = 1000;

    /// <summary>
    /// Returns the first free name in a folder, given the folder's listing. The candidate builder makes the name to
    /// try for each number, counting from 1. A candidate is free when no listed item has the same name in any letter
    /// case. Fails when MaxNameCollisionAttempts candidates are all taken.
    /// </summary>
    public static Result<string> FindFreeName(
        IReadOnlyList<FolderChild> listing,
        Func<int, string> buildCandidate)
    {
        var usedNames = listing
            .Select(folderChild => folderChild.Resource.ResourceName)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        for (int number = 1; number <= MaxNameCollisionAttempts; number++)
        {
            var candidateName = buildCandidate(number);
            if (!usedNames.Contains(candidateName))
            {
                return Result<string>.Ok(candidateName);
            }
        }

        return Result<string>.Fail($"Could not find a free name after {MaxNameCollisionAttempts} attempts");
    }

    /// <summary>
    /// Lists the source's folder, then passes the listing to GenerateUniqueDuplicateKey and returns its key. Fails
    /// when listing the folder fails, or when every candidate is taken.
    /// </summary>
    public static async Task<Result<ResourceKey>> GenerateUniqueDuplicateKeyAsync(
        ResourceKey source,
        IResourceFileSystem resourceFileSystem)
    {
        var enumerateResult = await resourceFileSystem.EnumerateFolderAsync(source.GetParent());
        if (enumerateResult.IsFailure)
        {
            return Result<ResourceKey>.Fail($"Failed to list the folder of '{source}'")
                .WithErrors(enumerateResult);
        }

        return GenerateUniqueDuplicateKey(source, enumerateResult.Value);
    }

    /// <summary>
    /// Returns a free key for a duplicate of the source, given a listing of the source's folder. FindFreeName tries
    /// "base - Copy.ext" first, then "base - Copy (2).ext", "base - Copy (3).ext" and so on. A dot at the start of the
    /// name belongs to the base name, so ".gitignore" gives ".gitignore - Copy". Fails when every candidate is taken.
    /// </summary>
    public static Result<ResourceKey> GenerateUniqueDuplicateKey(
        ResourceKey source,
        IReadOnlyList<FolderChild> parentListing)
    {
        var parent = source.GetParent();
        var resourceName = source.ResourceName;

        int extensionIndex = resourceName.LastIndexOf('.');
        string baseName;
        string extension;
        if (extensionIndex > 0)
        {
            baseName = resourceName.Substring(0, extensionIndex);
            extension = resourceName.Substring(extensionIndex);
        }
        else
        {
            baseName = resourceName;
            extension = string.Empty;
        }

        string BuildCopyName(int number)
        {
            if (number == 1)
            {
                return $"{baseName} - Copy{extension}";
            }

            return $"{baseName} - Copy ({number}){extension}";
        }

        var nameResult = FindFreeName(parentListing, BuildCopyName);
        if (nameResult.IsFailure)
        {
            return Result<ResourceKey>.Fail($"Failed to find a free name for a duplicate of '{source}'")
                .WithErrors(nameResult);
        }

        return parent.Combine(nameResult.Value);
    }

    /// <summary>
    /// Returns the range a name dialog should pre-select, so typing replaces the basename and leaves the
    /// extension intact. A name with no extension, and a dotfile such as ".gitignore" whose only dot
    /// starts the name, select whole.
    /// </summary>
    public static Range GetNameSelectionRange(string resourceName)
    {
        int extensionIndex = resourceName.LastIndexOf('.');
        if (extensionIndex > 0)
        {
            return 0..extensionIndex;
        }

        return ..;
    }
}
