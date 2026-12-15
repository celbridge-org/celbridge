using Celbridge.Utilities;

namespace Celbridge.Projects;

/// <summary>
/// Writes Celbridge's .gitignore into the folder of a new project.
/// </summary>
public static class GitIgnoreWriter
{
    private const string GitIgnoreFileName = ".gitignore";
    private const string GitIgnoreResourceName = "Celbridge.Projects.Assets.GitIgnore.txt";

    /// <summary>
    /// Adds Celbridge's .gitignore to a project folder, unless the folder already has a .gitignore.
    /// </summary>
    public static async Task<Result> WriteAsync(string projectFolderPath, ILocalFileSystem fileSystem)
    {
        Guard.IsNotNullOrWhiteSpace(projectFolderPath);

        var gitIgnorePath = Path.Combine(projectFolderPath, GitIgnoreFileName);
        var infoResult = await fileSystem.GetInfoAsync(gitIgnorePath);
        if (infoResult.IsFailure)
        {
            return Result.Fail($"Failed to check for an existing .gitignore: {gitIgnorePath}")
                .WithErrors(infoResult);
        }

        if (infoResult.Value.Kind != StorageItemKind.NotFound)
        {
            return Result.Ok();
        }

        var readResult = EmbeddedResourceReader.ReadText(typeof(GitIgnoreWriter).Assembly, GitIgnoreResourceName);
        if (readResult.IsFailure)
        {
            return Result.Fail("Failed to read the bundled .gitignore.")
                .WithErrors(readResult);
        }
        var gitIgnoreContents = readResult.Value;

        return await fileSystem.WriteAllTextAsync(gitIgnorePath, gitIgnoreContents);
    }
}
