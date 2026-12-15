using Celbridge.Automation;
using Celbridge.Commands;
using Celbridge.Dependencies;
using Celbridge.Dialog;
using Celbridge.Documents;
using Celbridge.Logging;
using Celbridge.Messaging;
using Celbridge.Settings;
using Celbridge.UserInterface;
using Celbridge.Workspace;
using Microsoft.Extensions.Localization;

namespace Celbridge.Projects.Services;

/// <summary>
/// Runs the load of a project, from the checks that can refuse the project to showing the workspace.
/// </summary>
internal class ProjectLoader : IProjectLoader
{
    private readonly ILogger<ProjectLoader> _logger;
    private readonly IProjectMigrationService _migrationService;
    private readonly IProjectService _projectService;
    private readonly IProjectLockService _projectLockService;
    private readonly ProjectUnloader _projectUnloader;
    private readonly IDialogService _dialogService;
    private readonly IApplicationShell _applicationShell;
    private readonly ISettingsService _settingsService;
    private readonly IWorkspaceWrapper _workspaceWrapper;
    private readonly IMessengerService _messengerService;
    private readonly ICommandService _commandService;
    private readonly IAutomationService _automationService;
    private readonly IStringLocalizer _stringLocalizer;
    private readonly IProjectLoadReporter _loadReporter;
    private readonly IDependencyService _dependencyService;
    private readonly ILocalFileSystem _fileSystem;

    public ProjectLoader(
        ILogger<ProjectLoader> logger,
        IProjectMigrationService migrationService,
        IProjectService projectService,
        IProjectLockService projectLockService,
        ProjectUnloader projectUnloader,
        IDialogService dialogService,
        IApplicationShell applicationShell,
        ISettingsService settingsService,
        IWorkspaceWrapper workspaceWrapper,
        IMessengerService messengerService,
        ICommandService commandService,
        IAutomationService automationService,
        IStringLocalizer stringLocalizer,
        IProjectLoadReporter loadReporter,
        IDependencyService dependencyService,
        ILocalFileSystem fileSystem)
    {
        _logger = logger;
        _migrationService = migrationService;
        _projectService = projectService;
        _projectLockService = projectLockService;
        _projectUnloader = projectUnloader;
        _dialogService = dialogService;
        _applicationShell = applicationShell;
        _settingsService = settingsService;
        _workspaceWrapper = workspaceWrapper;
        _messengerService = messengerService;
        _commandService = commandService;
        _automationService = automationService;
        _stringLocalizer = stringLocalizer;
        _loadReporter = loadReporter;
        _dependencyService = dependencyService;
        _fileSystem = fileSystem;
    }

    public async Task<Result> LoadProjectAsync(string projectFilePath, ProjectLoadOrigin origin)
    {
        Result loadResult;
        try
        {
            loadResult = await OpenProjectAsync(projectFilePath, origin);
        }
        catch (Exception exception)
        {
            loadResult = Result.Fail($"Failed to load project: '{projectFilePath}'")
                .WithException(exception);
        }

        if (loadResult.IsFailure)
        {
            _automationService.LogEvent(new ProjectLoadFailedEvent(projectFilePath));
        }

        return loadResult;
    }

    // Runs every check that can refuse the new project before closing the current project. If a check refuses the new
    // project, the current project stays open.
    private async Task<Result> OpenProjectAsync(string requestedFilePath, ProjectLoadOrigin origin)
    {
        var nameResult = ProjectFileHelper.GetProjectName(requestedFilePath);
        if (nameResult.IsFailure)
        {
            return await RefuseUnnamedFolderAsync(requestedFilePath, nameResult);
        }
        var projectName = nameResult.Value;

        var renameResult = await EnsureProjectFileNameAsync(requestedFilePath);
        if (renameResult.IsFailure)
        {
            return await RefuseFailedRenameAsync(requestedFilePath, renameResult);
        }
        var projectFilePath = renameResult.Value;

        // A folder contains one project file, so a project in the current project's folder is already open here.
        // The lock belongs to the folder too, so the check also keeps the current project's unload from releasing the
        // lock that the load takes.
        if (IsInCurrentProjectFolder(projectFilePath))
        {
            return Result.Ok();
        }

        var lockTaken = await TakeLockAsync(projectFilePath);
        if (!lockTaken)
        {
            return await RefuseOpenProjectAsync(projectFilePath, projectName, origin);
        }

        var workspaceLoaded = false;
        try
        {
            var loadResult = await LoadLockedProjectAsync(projectFilePath, projectName);
            if (loadResult.IsFailure)
            {
                return Result.Fail(loadResult);
            }

            workspaceLoaded = loadResult.Value;

            return Result.Ok();
        }
        finally
        {
            // A load that ends without a workspace leaves the project closed.
            if (!workspaceLoaded)
            {
                _projectLockService.ReleaseLock(projectFilePath);
            }
        }
    }

    private bool IsInCurrentProjectFolder(string projectFilePath)
    {
        var currentProject = _projectService.CurrentProject;
        if (currentProject is null)
        {
            return false;
        }

        var currentProjectFolderPath = ProjectFileHelper.GetProjectFolderPath(currentProject.ProjectFilePath);
        var projectFolderPath = ProjectFileHelper.GetProjectFolderPath(projectFilePath);

        return string.Equals(currentProjectFolderPath, projectFolderPath, PathComparison.Comparison);
    }

    // Renames the project file to project.celbridge if it has another name, and returns its path. Fails if the folder
    // already contains a project.celbridge.
    private async Task<Result<string>> EnsureProjectFileNameAsync(string projectFilePath)
    {
        var projectFileName = Path.GetFileName(projectFilePath);
        if (projectFileName == ProjectConstants.ProjectFileName)
        {
            return projectFilePath;
        }

        var folderPath = Path.GetDirectoryName(projectFilePath);
        Guard.IsNotNull(folderPath);
        var renamedFilePath = Path.Combine(folderPath, ProjectConstants.ProjectFileName);

        var moveResult = await _fileSystem.MoveFileAsync(projectFilePath, renamedFilePath);
        if (moveResult.IsFailure)
        {
            return Result<string>.Fail($"Failed to rename the project file '{projectFilePath}' to '{ProjectConstants.ProjectFileName}'")
                .WithErrors(moveResult);
        }

        _logger.LogInformation($"Renamed the project file '{projectFilePath}' to '{ProjectConstants.ProjectFileName}'");

        _projectService.ReplaceRecentProject(projectFilePath, renamedFilePath);
        if (IsPreviousProject(projectFilePath))
        {
            _settingsService.Set(SettingCatalog.Project.PreviousProject, renamedFilePath);
        }

        return renamedFilePath;
    }

    // Returns false if another instance holds the lock. A lock that fails for any other reason lets the load go
    // ahead without it, and the load reports any problem with the data folder.
    private async Task<bool> TakeLockAsync(string projectFilePath)
    {
        var lockResult = await _projectLockService.TryTakeLockAsync(projectFilePath);
        if (lockResult.IsFailure)
        {
            _logger.LogWarning(lockResult, $"Opening the project without its lock: '{projectFilePath}'");
            return true;
        }

        return lockResult.Value;
    }

    private async Task<Result> RefuseUnnamedFolderAsync(string projectFilePath, Result nameResult)
    {
        ForgetPreviousProject(projectFilePath);

        var title = _stringLocalizer.GetString("LoadProjectFailedAlert_Title");
        var message = _stringLocalizer.GetString("ProjectFolderInvalid_Message");
        await _dialogService.ShowAlertDialogAsync(title, message);

        return Result.Fail($"Failed to load project: '{projectFilePath}'")
            .WithErrors(nameResult);
    }

    private async Task<Result> RefuseFailedRenameAsync(string projectFilePath, Result renameResult)
    {
        ForgetPreviousProject(projectFilePath);

        // The alert tells the user to read the load report, so write the report first.
        await _loadReporter.WriteRefusedLoadReportAsync(projectFilePath, renameResult);
        await ShowLoadFailedAlertAsync(projectFilePath);

        return Result.Fail($"Failed to load project: '{projectFilePath}'")
            .WithErrors(renameResult);
    }

    // Nothing is wrong with a project that another instance has open, so the previous-project setting stays.
    private async Task<Result> RefuseOpenProjectAsync(string projectFilePath, string projectName, ProjectLoadOrigin origin)
    {
        if (origin == ProjectLoadOrigin.PreviousProject)
        {
            // The launch shows Home instead, without an alert.
            _automationService.LogEvent(new PreviousProjectSkippedEvent(projectFilePath));
            return Result.Ok();
        }

        var title = _stringLocalizer.GetString("ProjectAlreadyOpenAlert_Title");
        var message = _stringLocalizer.GetString("ProjectAlreadyOpenAlert_Message", projectName);
        await _dialogService.ShowAlertDialogAsync(title, message);

        if (origin == ProjectLoadOrigin.LaunchFile)
        {
            // The instance was started only to open this project. The exit queues its unload behind the running load
            // command.
            _ = _applicationShell.ExitApplicationAsync();
        }

        return Result.Fail($"Failed to load project because another instance has it open: '{projectFilePath}'");
    }

    // Runs with the project's lock held. Returns true once the workspace has loaded, and false when the user declines
    // the upgrade.
    private async Task<Result<bool>> LoadLockedProjectAsync(string projectFilePath, string projectName)
    {
        // Check the project's migration status
        var migrationResult = await _migrationService.CheckMigrationAsync(projectFilePath);

        // A version this build can't open, or a declined upgrade, ends the load before the current project closes.
        // The refused load's report is written separately from the current project's load report.
        if (migrationResult.Status is MigrationStatus.NewerCelbridgeVersion
            or MigrationStatus.UnsupportedCelbridgeVersion)
        {
            // This version of Celbridge cannot open the project
            _logger.LogError($"Cannot load project '{projectName}' - Celbridge version v{migrationResult.OldVersion} is not supported by application version v{migrationResult.NewVersion}");
            ForgetPreviousProject(projectFilePath);

            await _loadReporter.WriteRefusedLoadReportAsync(projectFilePath, migrationResult, userCancelledUpgrade: false);

            await ShowCelbridgeVersionAlertAsync(projectName, migrationResult);

            return Result<bool>.Fail($"Failed to load project: '{projectFilePath}'")
                .WithErrors(migrationResult.OperationResult);
        }

        // The trust dialog comes after every check that can refuse the project. So Celbridge never asks about a
        // project that it then refuses.
        var isTrusted = await ResolveTrustAsync(projectFilePath);

        bool userConfirmedUpgrade = false;
        if (migrationResult.Status == MigrationStatus.UpgradeRequired)
        {
            var confirmed = await ShowUpgradeConfirmationDialogAsync(
                projectName,
                migrationResult.OldVersion,
                migrationResult.NewVersion);

            if (!confirmed)
            {
                _logger.LogInformation($"User cancelled project upgrade for '{projectName}'");
                await _loadReporter.WriteRefusedLoadReportAsync(projectFilePath, migrationResult, userCancelledUpgrade: true);

                // Not a failure. The user chose to keep the current project.
                return false;
            }

            userConfirmedUpgrade = true;
        }

        // Close any loaded project. A teardown that fails still closes the project, so the load goes on.
        var unloadResult = await _projectUnloader.UnloadProjectAsync();
        if (unloadResult.IsFailure)
        {
            _logger.LogWarning(unloadResult, "Failed to close the current project cleanly before loading another");
        }

        // The current project's load report stays in use until the current project closes.
        _loadReporter.BeginLoad(projectFilePath);

        Result loadResult;
        try
        {
            loadResult = await UpgradeAndLoadAsync(projectFilePath, projectName, migrationResult, userConfirmedUpgrade, isTrusted);
        }
        catch (Exception exception)
        {
            loadResult = Result.Fail($"Failed to load project: '{projectFilePath}'")
                .WithException(exception);
            _loadReporter.RecordLoadOutcome(loadSucceeded: false, loadResult);
        }

        // Written while the lock is held. Closing a project that failed to load releases the lock.
        await _loadReporter.FlushAsync();

        if (loadResult.IsFailure)
        {
            _settingsService.Set(SettingCatalog.Project.PreviousProject, string.Empty);

            // The project service may already have the project, and the view may already exist. The unload takes both
            // down, so the shell shows Home.
            var closeResult = await _projectUnloader.UnloadProjectAsync();
            if (closeResult.IsFailure)
            {
                _logger.LogError(closeResult, "Failed to close the project after its load failed");
            }

            await ShowLoadFailedAlertAsync(projectFilePath);

            return Result<bool>.Fail($"Failed to load project: '{projectFilePath}'")
                .WithErrors(loadResult);
        }

        _settingsService.Set(SettingCatalog.Project.PreviousProject, projectFilePath);

        return true;
    }

    // Runs once the current project has closed. Upgrades the new project if the user confirmed the upgrade, then loads
    // the project and shows the workspace.
    private async Task<Result> UpgradeAndLoadAsync(
        string projectFilePath,
        string projectName,
        MigrationResult migrationResult,
        bool userConfirmedUpgrade,
        bool isTrusted)
    {
        var upgradeFailed = false;
        if (userConfirmedUpgrade)
        {
            _logger.LogInformation($"User confirmed upgrade for '{projectName}' from v{migrationResult.OldVersion} to v{migrationResult.NewVersion}");

            migrationResult = await _migrationService.PerformMigrationUpgradeAsync(projectFilePath);

            if (migrationResult.Status != MigrationStatus.Complete)
            {
                _logger.LogWarning($"Project upgrade failed for '{projectName}', so the project opens in Safe Mode");
                upgradeFailed = true;
            }
        }
        else if (migrationResult.Status is MigrationStatus.InvalidConfig
            or MigrationStatus.InvalidVersion
            or MigrationStatus.Failed)
        {
            _logger.LogWarning($"Project '{projectName}' has configuration errors, so the project opens in Safe Mode");
        }

        _loadReporter.RecordMigrationResult(migrationResult, userConfirmedUpgrade, userCancelledUpgrade: false);

        // Load the project and navigate to workspace
        var loadResult = await LoadProjectInternalAsync(projectFilePath, migrationResult, isTrusted);

        _loadReporter.RecordLoadOutcome(loadResult.IsSuccess, loadResult);

        if (loadResult.IsSuccess)
        {
            await ShowSafeModeAlertAsync(projectName, upgradeFailed);
        }

        return loadResult;
    }

    // Shown once the workspace has loaded, so the alert takes the place of the load's progress dialog. The alert
    // offers the load report, which gives the failure.
    private async Task ShowSafeModeAlertAsync(string projectName, bool upgradeFailed)
    {
        var safeModeService = _workspaceWrapper.WorkspaceService.SafeModeService;
        if (!safeModeService.Causes.Contains(SafeModeCause.ConfigurationFailed))
        {
            return;
        }

        var titleKey = upgradeFailed ? "ProjectUpgradeFailedAlert_Title" : "ProjectConfigErrorAlert_Title";
        var messageKey = upgradeFailed ? "ProjectUpgradeFailedAlert_Message" : "ProjectConfigErrorAlert_Message";
        var title = _stringLocalizer.GetString(titleKey);
        var message = _stringLocalizer.GetString(messageKey, projectName);

        var options = new ConfirmationDialogOptions
        {
            PrimaryButtonText = _stringLocalizer.GetString("ProjectSafeModeAlert_ViewReport"),
            SecondaryButtonText = _stringLocalizer.GetString("DialogButton_Close")
        };

        var answerResult = await _dialogService.ShowConfirmationDialogAsync(title, message, options);
        if (answerResult.IsFailure
            || !answerResult.Value)
        {
            return;
        }

        await OpenLoadReportAsync();
    }

    // Writes the report first, so the report includes the load's outcome.
    private async Task OpenLoadReportAsync()
    {
        var reportSummary = await _loadReporter.FlushAsync();
        if (reportSummary is null)
        {
            return;
        }

        _commandService.Execute<IOpenDocumentCommand>(command => command.FileResource = reportSummary.Resource);
    }

    // A refused project can't open as it stands, so the next launch skips it. The setting is cleared only when it
    // names this project, since the current project stays open.
    private void ForgetPreviousProject(string projectFilePath)
    {
        if (IsPreviousProject(projectFilePath))
        {
            _settingsService.Set(SettingCatalog.Project.PreviousProject, string.Empty);
        }
    }

    private bool IsPreviousProject(string projectFilePath)
    {
        var previousProject = _settingsService.Get(SettingCatalog.Project.PreviousProject);

        return string.Equals(previousProject, projectFilePath, PathComparison.Comparison);
    }

    // Returns true when the user trusts the project, asking first when the project is untrusted. A project opened in
    // Safe Mode stays untrusted, so the next open asks again.
    private async Task<bool> ResolveTrustAsync(string projectFilePath)
    {
        if (await _projectService.IsTrustedAsync(projectFilePath))
        {
            return true;
        }

        var trusted = await ShowTrustDialogAsync(projectFilePath);
        if (!trusted)
        {
            _logger.LogInformation($"Opening the untrusted project in Safe Mode: '{projectFilePath}'");
            return false;
        }

        // The project opens fully even when the trust can't be recorded. The next open then asks again.
        var trustResult = await _projectService.TrustProjectAsync(projectFilePath);
        if (trustResult.IsFailure)
        {
            _logger.LogWarning(trustResult, $"Failed to record the trust for the project: '{projectFilePath}'");
        }

        return true;
    }

    // Open in Safe Mode is the default button, so Return never trusts a project. Closing the dialog, or a dialog
    // that fails to show, opens the project in Safe Mode too.
    private async Task<bool> ShowTrustDialogAsync(string projectFilePath)
    {
        var title = _stringLocalizer.GetString("ProjectTrustDialog_Title");
        var displayPath = DisplayPathFormatter.AbbreviateHomeFolder(projectFilePath);
        var message = _stringLocalizer.GetString("ProjectTrustDialog_Message", displayPath);

        var options = new ConfirmationDialogOptions
        {
            PrimaryButtonText = _stringLocalizer.GetString("ProjectTrustDialog_TrustProject"),
            SecondaryButtonText = _stringLocalizer.GetString("ProjectTrustDialog_OpenInSafeMode"),
            IsDestructive = true
        };

        var answerResult = await _dialogService.ShowConfirmationDialogAsync(title, message, options);
        if (answerResult.IsFailure)
        {
            return false;
        }

        return answerResult.Value;
    }

    private async Task<bool> ShowUpgradeConfirmationDialogAsync(string projectName, string oldVersion, string newVersion)
    {
        var title = _stringLocalizer.GetString("ProjectUpgradeConfirmation_Title");
        var message = _stringLocalizer.GetString("ProjectUpgradeConfirmation_Message", projectName, oldVersion, newVersion);

        var confirmResult = await _dialogService.ShowConfirmationDialogAsync(title, message);

        if (confirmResult.IsFailure)
        {
            return false;
        }

        return confirmResult.Value;
    }

    private async Task ShowCelbridgeVersionAlertAsync(string projectName, MigrationResult migrationResult)
    {
        string title;
        string message;

        if (migrationResult.Status == MigrationStatus.NewerCelbridgeVersion)
        {
            title = _stringLocalizer.GetString("ProjectNewerVersionAlert_Title");
            message = _stringLocalizer.GetString("ProjectNewerVersionAlert_Message", projectName, migrationResult.OldVersion, migrationResult.NewVersion);
        }
        else
        {
            title = _stringLocalizer.GetString("ProjectUnsupportedVersionAlert_Title");
            message = _stringLocalizer.GetString("ProjectUnsupportedVersionAlert_Message", projectName, migrationResult.OldVersion, ProjectConstants.MinimumSupportedCelbridgeVersion);
        }

        await _dialogService.ShowAlertDialogAsync(title, message);
    }

    // Installs the dependencies of the project's features before the workspace shows, so a console or a document
    // never waits on an install. Safe Mode turns every feature off, so a project that opens in Safe Mode installs
    // nothing. A failed install opens the project in Safe Mode.
    private async Task InstallDependenciesAsync(IProject project)
    {
        if (!project.IsTrusted
            || !project.ConfigIsHealthy)
        {
            return;
        }

        var failure = await _dependencyService.InstallDependenciesAsync(project.Config.Features);
        if (failure is null)
        {
            return;
        }

        _logger.LogWarning(failure.Error, $"The project '{project.ProjectName}' opens in Safe Mode, because a dependency of the '{failure.Feature.Name}' feature failed to install");
        _projectService.RecordDependencyInstallFailure(failure);
    }

    private async Task ShowLoadFailedAlertAsync(string projectFilePath)
    {
        var title = _stringLocalizer.GetString("LoadProjectFailedAlert_Title");
        var message = _stringLocalizer.GetString("LoadProjectFailedAlert_Message", projectFilePath);
        await _dialogService.ShowAlertDialogAsync(title, message);
    }

    private async Task<Result> LoadProjectInternalAsync(string projectFilePath, MigrationResult migrationResult, bool isTrusted)
    {
        var loadResult = await _projectService.LoadProjectAsync(projectFilePath, migrationResult, isTrusted);
        if (loadResult.IsFailure)
        {
            return Result.Fail($"Failed to open project file '{projectFilePath}'")
                .WithErrors(loadResult);
        }
        var project = loadResult.Value;

        // The token covers the rest of the load. The progress dialog then stays up from a dependency's install
        // until the workspace takes a second token, once the workspace's page has loaded.
        var loadingTitle = _stringLocalizer.GetString("Workspace_LoadingProject");
        using var progressToken = _dialogService.AcquireProgressDialog(loadingTitle);

        await InstallDependenciesAsync(project);

        var loadPageCancellationToken = new CancellationTokenSource();

        // Use TaskCompletionSource for event-based waiting instead of polling
        var workspaceLoadedTcs = new TaskCompletionSource<bool>();

        void OnWorkspaceLoaded(object recipient, WorkspaceLoadedMessage message)
        {
            workspaceLoadedTcs.TrySetResult(true);
        }

        // Registered before the view is created, so a load that completes while this method is still
        // running cannot be missed.
        _messengerService.Register<WorkspaceLoadedMessage>(this, OnWorkspaceLoaded);

        try
        {
            var showResult = await _applicationShell.ShowWorkspaceAsync(loadPageCancellationToken);
            if (showResult.IsFailure)
            {
                return Result.Fail("Failed to show the workspace")
                    .WithErrors(showResult);
            }

            // If already loaded, complete immediately
            if (_workspaceWrapper.IsWorkspaceLoaded)
            {
                return Result.Ok();
            }

            // Wait for either workspace load completion or cancellation
            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(loadPageCancellationToken.Token);

            var completedTask = await Task.WhenAny(
                workspaceLoadedTcs.Task,
                Task.Delay(Timeout.Infinite, linkedCts.Token));

            if (loadPageCancellationToken.IsCancellationRequested)
            {
                return Result.Fail("Failed to open project because an error occurred");
            }

            return Result.Ok();
        }
        finally
        {
            _messengerService.Unregister<WorkspaceLoadedMessage>(this);
        }
    }
}
