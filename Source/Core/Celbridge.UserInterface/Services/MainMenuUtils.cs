using Celbridge.Commands;
using Celbridge.Dialog;
using Celbridge.Logging;
using Celbridge.Projects;
using Celbridge.Utilities;

namespace Celbridge.UserInterface.Services;

/// <summary>
/// Utility methods for opening and closing projects on the main menu
/// </summary>
public class MainMenuUtils
{
    private readonly ILogger<MainMenuUtils> _logger;
    private readonly IStringLocalizer _stringLocalizer;
    private readonly IDialogService _dialogService;
    private readonly IFilePickerService _filePickerService;
    private readonly ICommandService _commandService;
    private readonly IProjectService _projectService;
    private readonly IProjectTemplateService _projectTemplateService;

    public MainMenuUtils(
        ILogger<MainMenuUtils> logger,
        IStringLocalizer stringLocalizer,
        IDialogService dialogService,
        IFilePickerService filePickerService,
        ICommandService commandService,
        IProjectService projectService,
        IProjectTemplateService projectTemplateService)
    {
        _logger = logger;
        _stringLocalizer = stringLocalizer;
        _dialogService = dialogService;
        _filePickerService = filePickerService;
        _commandService = commandService;
        _projectService = projectService;
        _projectTemplateService = projectTemplateService;
    }

    public async Task ShowNewProjectDialogAsync()
    {
        var showResult = await _dialogService.ShowNewProjectDialogAsync();
        if (showResult.IsSuccess)
        {
            var projectConfig = showResult.Value;

            _commandService.Execute<ICreateProjectCommand>((command) =>
            {
                command.Config = projectConfig;
            });
        }
    }

    /// <summary>
    /// Asks the user for a folder, then opens the folder as a project. For a folder with no project file, asks whether
    /// the user trusts the folder, then creates an empty project there.
    /// </summary>
    public async Task ShowOpenFolderDialogAsync()
    {
        var pickResult = await _filePickerService.PickSingleFolderAsync();
        if (pickResult.IsFailure)
        {
            return;
        }
        var folderPath = pickResult.Value;

        var findResult = await _projectService.FindProjectFileAsync(folderPath);
        if (findResult.IsFailure)
        {
            _logger.LogError(findResult, $"Failed to open the folder as a project: '{folderPath}'");
            await ShowInvalidFolderAlertAsync();
            return;
        }
        var projectFile = findResult.Value;

        if (projectFile.Exists)
        {
            _commandService.Execute<ILoadProjectCommand>(command =>
            {
                command.ProjectFilePath = projectFile.ProjectFilePath;
            });
            return;
        }

        var trusted = await ShowFolderTrustDialogAsync(folderPath);
        if (!trusted)
        {
            return;
        }

        var emptyTemplate = _projectTemplateService.GetDefaultTemplate();
        _commandService.Execute<ICreateProjectCommand>(command =>
        {
            command.Config = new NewProjectConfig(projectFile.ProjectFilePath, emptyTemplate);
        });
    }

    private async Task ShowInvalidFolderAlertAsync()
    {
        var title = _stringLocalizer.GetString("LoadProjectFailedAlert_Title");
        var message = _stringLocalizer.GetString("ProjectFolderInvalid_Message");
        await _dialogService.ShowAlertDialogAsync(title, message);
    }

    // IsDestructive makes Cancel the default button, so pressing Return cancels.
    private async Task<bool> ShowFolderTrustDialogAsync(string folderPath)
    {
        var title = _stringLocalizer.GetString("FolderTrustDialog_Title");
        var displayPath = DisplayPathFormatter.AbbreviateHomeFolder(folderPath);
        var message = _stringLocalizer.GetString("FolderTrustDialog_Message", displayPath);

        var options = new ConfirmationDialogOptions
        {
            PrimaryButtonText = _stringLocalizer.GetString("FolderTrustDialog_TrustFolder"),
            IsDestructive = true
        };

        var answerResult = await _dialogService.ShowConfirmationDialogAsync(title, message, options);

        return answerResult.IsSuccess
            && answerResult.Value;
    }
}

