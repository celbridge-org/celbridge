using Celbridge.Dependencies;
using Celbridge.Logging;
using Celbridge.Messaging;
using Celbridge.Packages;
using Celbridge.Resources;
using Celbridge.Settings;
using Celbridge.Utilities;

namespace Celbridge.Projects.Services;

internal class ProjectService : IProjectService
{
    private const int RecentProjectsMax = 10;

    private readonly ILogger<ProjectService> _logger;
    private readonly ISettingsService _settingsService;
    private readonly IMessengerService _messengerService;
    private readonly ProjectFactory _projectFactory;
    private readonly IProjectTemplateService _projectTemplateService;
    private readonly IProjectDataFolderService _projectDataFolderService;
    private readonly ILocalFileSystem _fileSystem;

#if DEBUG
    // Once set, the field stays set for the session. Every project then counts as trusted, and no trust is recorded.
    private bool _assumesTrusted;
#endif

    public IProject? CurrentProject { get; private set; }

    public ProjectService(
        ILogger<ProjectService> logger,
        ISettingsService settingsService,
        IMessengerService messengerService,
        ProjectFactory projectFactory,
        IProjectTemplateService projectTemplateService,
        IProjectDataFolderService projectDataFolderService,
        ILocalFileSystem fileSystem)
    {
        _logger = logger;
        _settingsService = settingsService;
        _messengerService = messengerService;
        _projectFactory = projectFactory;
        _projectTemplateService = projectTemplateService;
        _projectDataFolderService = projectDataFolderService;
        _fileSystem = fileSystem;

        _messengerService.Register<ResourceKeyChangedMessage>(this, OnResourceKeyChanged);
    }

    // Keeps the loaded project's identity in step when the user renames the project file. This message
    // rather than the move operation, because it is also raised when a rename is undone.
    private void OnResourceKeyChanged(object recipient, ResourceKeyChangedMessage message)
    {
        var project = CurrentProject;
        if (project is null)
        {
            return;
        }

        if (!project.IsProjectFile(message.SourceResource))
        {
            return;
        }

        // A move into a subfolder would change the project folder, which the loaded workspace has
        // already resolved every path against. Only a rename in place is reconciled here.
        var newKey = message.DestResource.Path;
        if (message.DestResource.Root != ResourceKey.DefaultRoot
            || newKey.Contains('/'))
        {
            _logger.LogWarning($"The project file was moved to '{message.DestResource}'. The loaded project still refers to '{project.ProjectFilePath}'.");
            return;
        }

        var newProjectFilePath = Path.Combine(project.ProjectFolderPath, newKey);

        // The data folder belongs to the project folder, so a rename in place keeps it.
        CurrentProject = new Project(
            newProjectFilePath,
            project.ProjectName,
            project.ProjectFolderPath,
            project.ProjectDataFolderPath,
            project.Config,
            project.MigrationResult,
            project.ConfigIsHealthy,
            project.ConfigLoadFailure,
            project.IsTrusted)
        {
            DependencyInstallFailure = project.DependencyInstallFailure
        };

        ReplaceRecentProject(project.ProjectFilePath, newProjectFilePath);
    }

    public Result ValidateNewProjectConfig(NewProjectConfig config)
    {
        if (config is null)
        {
            return Result.Fail("New project config is null.");
        }

        if (string.IsNullOrWhiteSpace(config.ProjectFilePath))
        {
            return Result.Fail("Project file path is empty.");
        }

        var nameResult = ProjectFileHelper.GetProjectName(config.ProjectFilePath);
        if (nameResult.IsFailure)
        {
            return Result.Fail(nameResult);
        }
        var projectName = nameResult.Value;

        if (!ResourceKey.IsValidSegment(projectName))
        {
            return Result.Fail($"Project name is not valid: '{projectName}'");
        }

        var projectFileName = Path.GetFileName(config.ProjectFilePath);
        if (projectFileName != ProjectConstants.ProjectFileName)
        {
            return Result.Fail($"Project file name is not valid: '{projectFileName}'");
        }

        return Result.Ok();
    }

    public async Task<Result> CreateProjectAsync(NewProjectConfig config)
    {
        try
        {
            var projectFilePath = config.ProjectFilePath;

            // A folder contains at most one project file, and the data folder belongs to the folder.
            var projectFolderPath = ProjectFileHelper.GetProjectFolderPath(projectFilePath);
            var projectFilesResult = await ProjectFileHelper.FindProjectFilesAsync(projectFolderPath, _fileSystem);
            if (projectFilesResult.IsFailure)
            {
                return Result.Fail($"Failed to create project: '{projectFilePath}'")
                    .WithErrors(projectFilesResult);
            }

            var existingProjectFiles = projectFilesResult.Value;
            if (existingProjectFiles.Count > 0)
            {
                return Result.Fail($"Failed to create project because the folder already contains a project file: '{existingProjectFiles[0]}'");
            }

            // A project deleted from this folder leaves its data folder behind. The new project must not inherit it.
            var clearResult = await _projectDataFolderService.ClearDataFolderAsync(projectFilePath);
            if (clearResult.IsFailure)
            {
                return Result.Fail($"Failed to create project: '{config.ProjectFilePath}'")
                    .WithErrors(clearResult);
            }

            var createResult = await _projectTemplateService.CreateFromTemplateAsync(projectFolderPath, config.Template);
            if (createResult.IsFailure)
            {
                return Result.Fail($"Failed to create project: '{config.ProjectFilePath}'")
                    .WithErrors(createResult);
            }

            // A project created on this machine starts trusted. If the trust can't be recorded, the project still
            // exists, and its first open asks.
            var trustResult = await _projectDataFolderService.MarkTrustedAsync(projectFilePath);
            if (trustResult.IsFailure)
            {
                _logger.LogWarning(trustResult, $"Failed to mark the new project trusted: '{projectFilePath}'");
            }

            return Result.Ok();
        }
        catch (Exception ex)
        {
            return Result.Fail($"An exception occured when creating project: '{config.ProjectFilePath}'")
                .WithException(ex);
        }
    }

    public async Task<bool> IsTrustedAsync(string projectFilePath)
    {
#if DEBUG
        if (_assumesTrusted)
        {
            return true;
        }
#endif

        return await _projectDataFolderService.IsTrustedAsync(projectFilePath);
    }

    public async Task<Result> TrustProjectAsync(string projectFilePath)
    {
        return await _projectDataFolderService.MarkTrustedAsync(projectFilePath);
    }

    public void AssumeTrusted()
    {
#if DEBUG
        _assumesTrusted = true;
        _logger.LogInformation("This instance assumes that every project it opens is trusted");
#else
        throw new NotSupportedException("Only a Debug build can assume that every project is trusted.");
#endif
    }

    public async Task<Result<IProject>> LoadProjectAsync(string projectFilePath, MigrationResult migrationResult, bool isTrusted)
    {
        try
        {
            var loadResult = await _projectFactory.LoadAsync(projectFilePath, migrationResult, isTrusted);
            if (loadResult.IsFailure)
            {
                return Result<IProject>.Fail($"Failed to load project: {projectFilePath}")
                    .WithErrors(loadResult);
            }

            // Project has successfully loaded, so we can now populate the member variables
            CurrentProject = loadResult.Value;

            // Update the recent projects list. Copy before mutating: an unconfigured
            // read returns the descriptor's shared default list instance.
            var storedProjects = _settingsService.Get(SettingCatalog.Project.RecentProjects);
            var recentProjects = new List<string>(storedProjects);
            recentProjects.Remove(projectFilePath);
            recentProjects.Insert(0, projectFilePath);
            while (recentProjects.Count > RecentProjectsMax)
            {
                recentProjects.RemoveAt(recentProjects.Count - 1);
            }
            _settingsService.Set(SettingCatalog.Project.RecentProjects, recentProjects);

            return Result<IProject>.Ok(CurrentProject);
        }
        catch (Exception ex)
        {
            return Result<IProject>.Fail($"An exception occurred when loading the project database.")
                .WithException(ex);
        }
    }

    public void RecordDependencyInstallFailure(DependencyInstallFailure failure)
    {
        var project = CurrentProject as Project;
        Guard.IsNotNull(project);

        CurrentProject = project with
        {
            DependencyInstallFailure = failure
        };
    }

    public async Task<ProjectConfigReconcileResult?> ReconcileConfigAsync(
        IReadOnlyList<EditorContribution> discoveredContributions,
        bool persistNormalizedConfig)
    {
        var currentProject = CurrentProject;
        var config = currentProject?.Config;
        if (config is null)
        {
            return null;
        }

        var result = ProjectConfigReconciler.Reconcile(config, discoveredContributions);

        if (persistNormalizedConfig)
        {
            await PersistNormalizedConfigAsync(currentProject!, result.Config);
        }

        return result;
    }

    // Writes the normalized config back to the project file, skipping the rewrite when it would clobber
    // content the user still needs. A write failure is logged rather than propagated, so a failed persist
    // never discards the reconcile result the caller relies on.
    private async Task PersistNormalizedConfigAsync(IProject project, ProjectConfig normalizedConfig)
    {
        // Never rewrite a file that did not parse cleanly: a faulted load carries an empty config, and
        // writing it would overwrite the user's broken .celbridge with a fresh default, destroying the
        // content they need to hand-fix and reload.
        if (!project.ConfigIsHealthy)
        {
            return;
        }

        // Skip the normalize rewrite when the file parsed but carried recoverable entry errors (an
        // unknown key, a malformed entry, a section authored by a newer Celbridge). The canonical
        // rewrite would silently drop that content; leaving the file untouched preserves it for the
        // user to repair, and a clean reload will normalize it then.
        if (project.Config.EntryErrors.Count > 0)
        {
            return;
        }

        var projectFilePath = project.ProjectFilePath;
        if (string.IsNullOrEmpty(projectFilePath))
        {
            return;
        }

        var serialized = ProjectConfigSerializer.Serialize(normalizedConfig);

        var readResult = await _fileSystem.ReadAllTextAsync(projectFilePath);
        if (readResult.IsSuccess)
        {
            var existing = LineEndingHelper.ConvertLineEndings(readResult.Value, "\n");
            if (string.Equals(existing, serialized, StringComparison.Ordinal))
            {
                return;
            }
        }

        var writeResult = await _fileSystem.WriteAllTextAsync(projectFilePath, serialized);
        if (writeResult.IsFailure)
        {
            _logger.LogWarning(writeResult, "Failed to write the normalized project config.");
        }
    }

    public void ClearCurrentProject()
    {
        CurrentProject = null;
    }

    public List<RecentProject> GetRecentProjects(bool excludeCurrentProject)
    {
        var currentProjectPath = CurrentProject?.ProjectFilePath;
        var recentProjects = new List<RecentProject>();

        foreach (var projectFilePath in _settingsService.Get(SettingCatalog.Project.RecentProjects))
        {
            // Bridge the async gateway to the sync caller. GetInfoAsync is
            // a single stat with no continuation work.
            var infoResult = SyncRunner.Run(() => _fileSystem.GetInfoAsync(projectFilePath));
            if (infoResult.IsFailure || infoResult.Value.Kind != StorageItemKind.File)
            {
                continue;
            }

            // The open project is matched by path rather than by position. It is always the first stored
            // entry while one is open, but nothing is open on the paths that ask to keep it.
            if (excludeCurrentProject &&
                currentProjectPath != null &&
                string.Equals(projectFilePath, currentProjectPath, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var nameResult = ProjectFileHelper.GetProjectName(projectFilePath);
            if (nameResult.IsFailure)
            {
                continue;
            }
            var projectName = nameResult.Value;

            var projectFolderPath = ProjectFileHelper.GetProjectFolderPath(projectFilePath);
            var recentProject = new RecentProject(projectFilePath, projectFolderPath, projectName);
            recentProjects.Add(recentProject);
        }

        return recentProjects;
    }

    public void ReplaceRecentProject(string oldProjectFilePath, string newProjectFilePath)
    {
        var storedProjects = _settingsService.Get(SettingCatalog.Project.RecentProjects);
        var recentProjects = new List<string>(storedProjects);

        // Remove any entry that already has the new path, so the list contains the project once.
        recentProjects.RemoveAll(path => path == newProjectFilePath);

        var index = recentProjects.IndexOf(oldProjectFilePath);
        if (index < 0)
        {
            return;
        }

        recentProjects[index] = newProjectFilePath;
        _settingsService.Set(SettingCatalog.Project.RecentProjects, recentProjects);
    }

    public void ClearRecentProjects()
    {
        var currentProjectPath = CurrentProject?.ProjectFilePath;
        
        if (currentProjectPath != null)
        {
            // Keep only the currently opened project in the list
            var openProjectOnly = new List<string>
            {
                currentProjectPath
            };
            _settingsService.Set(SettingCatalog.Project.RecentProjects, openProjectOnly);
        }
        else
        {
            // No project is open, clear everything
            var emptyProjectList = new List<string>();
            _settingsService.Set(SettingCatalog.Project.RecentProjects, emptyProjectList);
        }
    }
}
