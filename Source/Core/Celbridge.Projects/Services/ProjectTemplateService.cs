using System.IO.Compression;
using Celbridge.Logging;
using Celbridge.Platform;
using Microsoft.Extensions.Localization;

namespace Celbridge.Projects.Services;

public class ProjectTemplateService : IProjectTemplateService
{
    private const string ProjectsModuleFolder = "Celbridge.Projects";

    private readonly List<ProjectTemplate> _templates;
    private readonly ILocalFileSystem _fileSystem;
    private readonly IAppEnvironment _appEnvironment;
    private readonly ILogger<ProjectTemplateService> _logger;

    public ProjectTemplateService(
        IStringLocalizer stringLocalizer,
        ILocalFileSystem fileSystem,
        IAppEnvironment appEnvironment,
        ILogger<ProjectTemplateService> logger)
    {
        _fileSystem = fileSystem;
        _appEnvironment = appEnvironment;
        _logger = logger;

        _templates =
        [
            CreateTemplate(stringLocalizer, "Empty", "bs-file-earmark"),
            CreateTemplate(stringLocalizer, "Python", "bs-filetype-py")
        ];
    }

    private static ProjectTemplate CreateTemplate(IStringLocalizer stringLocalizer, string id, string icon)
    {
        return new ProjectTemplate
        {
            Id = id,
            Name = stringLocalizer.GetString($"Template_{id}_Name"),
            Description = stringLocalizer.GetString($"Template_{id}_Description"),
            Icon = icon
        };
    }

    public IReadOnlyList<ProjectTemplate> GetTemplates() =>
        _templates;

    public ProjectTemplate GetDefaultTemplate() =>
        _templates.First(t => t.Id == "Empty");

    public async Task<Result> CreateFromTemplateAsync(string projectFolderPath, ProjectTemplate template)
    {
        Guard.IsNotNullOrWhiteSpace(projectFolderPath);

        // Use a temporary staging folder to prevent leftover files on failure.
        // The project doesn't exist yet, so temp: isn't available. Fall back to
        // the application's temp folder.
        var tempRootPath = _appEnvironment.TemporaryFolderPath;
        var tempStagingPath = Path.Combine(
            tempRootPath,
            "NewProject",
            Path.GetFileNameWithoutExtension(Path.GetRandomFileName()));

        try
        {
            // Create the staging folder
            var createStagingResult = await _fileSystem.CreateFolderAsync(tempStagingPath!);
            if (createStagingResult.IsFailure)
            {
                return Result.Fail($"Failed to create staging folder: {tempStagingPath}")
                    .WithErrors(createStagingResult);
            }

            // Get Celbridge application version
            var appVersion = _appEnvironment.GetEnvironmentInfo().AppVersion;

            // Extract the bundled template zip to the staging location. The zip is read as a real file
            // from the Celbridge.Projects module folder beside the app.
            var sourceZipPath = _appEnvironment.GetBundledAssetPath(
                ProjectsModuleFolder, $"Assets/Templates/{template.Id}.zip");

            ZipFile.ExtractToDirectory(sourceZipPath, tempStagingPath!, overwriteFiles: true);

            // Update the extracted project file with actual version values
            var extractedProjectFile = Path.Combine(tempStagingPath!, ProjectConstants.ProjectFileName);
            var readResult = await _fileSystem.ReadAllTextAsync(extractedProjectFile);
            if (readResult.IsFailure)
            {
                return Result.Fail($"Failed to read extracted template project file: {extractedProjectFile}")
                    .WithErrors(readResult);
            }

            var projectFileContents = readResult.Value
                .Replace("<application-version>", appVersion);

            var writeResult = await _fileSystem.WriteAllTextAsync(extractedProjectFile, projectFileContents);
            if (writeResult.IsFailure)
            {
                return Result.Fail($"Failed to write extracted template project file: {extractedProjectFile}")
                    .WithErrors(writeResult);
            }

            // All staging operations succeeded - now move to final location
            // Ensure the destination folder exists
            var destFolderInfo = await _fileSystem.GetInfoAsync(projectFolderPath);
            if (!destFolderInfo.IsSuccess || destFolderInfo.Value.Kind != StorageItemKind.Folder)
            {
                var createDestResult = await _fileSystem.CreateFolderAsync(projectFolderPath);
                if (createDestResult.IsFailure)
                {
                    return Result.Fail($"Failed to create project folder: {projectFolderPath}")
                        .WithErrors(createDestResult);
                }
            }

            // Move all files and folders from staging to the final project location
            var stagedEntriesResult = await _fileSystem.EnumerateAsync(tempStagingPath!, "*", recursive: false);
            if (stagedEntriesResult.IsFailure)
            {
                return Result.Fail($"Failed to enumerate staged items: {tempStagingPath}")
                    .WithErrors(stagedEntriesResult);
            }

            // Every collision is settled before the first move, so refusing one cannot leave the
            // folder holding half a project.
            var collisionResult = await CheckDestinationCollisionsAsync(projectFolderPath, stagedEntriesResult.Value);
            if (collisionResult.IsFailure)
            {
                return collisionResult;
            }

            foreach (var entry in stagedEntriesResult.Value)
            {
                if (entry.IsFolder)
                {
                    continue;
                }

                var destFile = Path.Combine(projectFolderPath, Path.GetFileName(entry.FullPath));
                var moveFileResult = await _fileSystem.MoveFileAsync(entry.FullPath, destFile);
                if (moveFileResult.IsFailure)
                {
                    return Result.Fail($"Failed to move staged file to final location: {entry.FullPath}")
                        .WithErrors(moveFileResult);
                }
            }

            foreach (var entry in stagedEntriesResult.Value)
            {
                if (!entry.IsFolder)
                {
                    continue;
                }
                var destFolder = Path.Combine(projectFolderPath, Path.GetFileName(entry.FullPath));
                var moveFolderResult = await _fileSystem.MoveFolderAsync(entry.FullPath, destFolder);
                if (moveFolderResult.IsFailure)
                {
                    return Result.Fail($"Failed to move staged folder to final location: {entry.FullPath}")
                        .WithErrors(moveFolderResult);
                }
            }

            // A project is usable without a .gitignore, so a failure here is logged and the project
            // still counts as created.
            var gitIgnoreResult = await GitIgnoreWriter.WriteAsync(projectFolderPath, _fileSystem);
            if (gitIgnoreResult.IsFailure)
            {
                _logger.LogWarning(gitIgnoreResult, $"Failed to write .gitignore for project: '{projectFolderPath}'");
            }
        }
        catch (Exception ex)
        {
            return Result.Fail($"An exception occurred when creating the project: {projectFolderPath}")
                .WithException(ex);
        }
        finally
        {
            // Clean up the staging folder regardless of success or failure
            var stagingInfo = await _fileSystem.GetInfoAsync(tempStagingPath);
            if (stagingInfo.IsSuccess && stagingInfo.Value.Kind == StorageItemKind.Folder)
            {
                // Best-effort cleanup. Failures here should not mask the primary outcome.
                await _fileSystem.DeleteFolderAsync(tempStagingPath, recursive: true);
            }
        }

        return Result.Ok();
    }

    // Fails if anything in the project folder has the same name as a staged file or folder.
    private async Task<Result> CheckDestinationCollisionsAsync(
        string projectFolderPath,
        IReadOnlyList<FileSystemEntry> stagedEntries)
    {
        foreach (var entry in stagedEntries)
        {
            var destPath = Path.Combine(projectFolderPath, Path.GetFileName(entry.FullPath));

            var destInfo = await _fileSystem.GetInfoAsync(destPath);
            if (destInfo.IsFailure)
            {
                return Result.Fail($"Failed to probe the destination path: {destPath}")
                    .WithErrors(destInfo);
            }

            if (destInfo.Value.Kind != StorageItemKind.NotFound)
            {
                return Result.Fail($"The destination folder already contains: {destPath}");
            }
        }

        return Result.Ok();
    }
}
