using Celbridge.Commands;
using Celbridge.Dialog;
using Celbridge.Projects;
using Celbridge.UserInterface.Services;

namespace Celbridge.UserInterface.ViewModels;

public partial class HomeViewModel : ObservableObject
{
    private readonly Logging.ILogger<HomeViewModel> _logger;
    private readonly ICommandService _commandService;
    private readonly IFilePickerService _filePickerService;
    private readonly IDialogService _dialogService;
    private readonly IProjectService _projectService;
    private readonly ILocalFileSystem _fileSystem;
    private readonly MainMenuUtils _mainMenuUtils;

    private bool _isDialogOpen;

    public HomeViewModel(
        Logging.ILogger<HomeViewModel> logger,
        ICommandService commandService,
        IProjectService projectService,
        IFilePickerService filePickerService,
        IDialogService dialogService,
        ILocalFileSystem fileSystem,
        MainMenuUtils mainMenuUtils)
    {
        _logger = logger;
        _commandService = commandService;
        _projectService = projectService;
        _filePickerService = filePickerService;
        _dialogService = dialogService;
        _fileSystem = fileSystem;
        _mainMenuUtils = mainMenuUtils;

        PopulateRecentProjects();
    }

    private void PopulateRecentProjects()
    {
        // Home is built while the project it replaces is still closing, so excluding the open project here
        // would drop the one the user just closed.
        var recentProjects = _projectService.GetRecentProjects(excludeCurrentProject: false);

        RecentProjects.AddRange(recentProjects);
    }

    public List<RecentProject> RecentProjects = new();

    // AllowConcurrentExecutions keeps the button enabled while its dialog is open. A disabled button loses keyboard
    // focus, and focus would then be on another button when the dialog closes.
    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task NewProjectAsync()
    {
        await ShowDialogAsync(_mainMenuUtils.ShowNewProjectDialogAsync);
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task OpenFolderAsync()
    {
        await ShowDialogAsync(_mainMenuUtils.ShowOpenFolderDialogAsync);
    }

    // Does nothing if a dialog is already open, so a double-click opens one dialog.
    private async Task ShowDialogAsync(Func<Task> showDialog)
    {
        if (_isDialogOpen)
        {
            return;
        }

        _isDialogOpen = true;
        try
        {
            await showDialog();
        }
        finally
        {
            _isDialogOpen = false;
        }
    }

    [RelayCommand]
    private void ShowCelbridge()
    {
        OpenCommunityUrl(CelbridgeUrls.Celbridge);
    }

    [RelayCommand]
    private void ShowLearn()
    {
        OpenCommunityUrl(CelbridgeUrls.Learn);
    }

    [RelayCommand]
    private void ShowForum()
    {
        OpenCommunityUrl(CelbridgeUrls.Forum);
    }

    // No workspace is loaded on the Home page, so there is nowhere to dock a browser document.
    private void OpenCommunityUrl(string url)
    {
        _commandService.Execute<IOpenSystemBrowserCommand>(command =>
        {
            command.URL = url;
        });
    }

    public async Task OpenProjectAsync(string projectFilePath)
    {
        var infoResult = await _fileSystem.GetInfoAsync(projectFilePath);
        if (infoResult.IsFailure
            || infoResult.Value.Kind != StorageItemKind.File)
        {
            _logger.LogError($"Project file does not exist: {projectFilePath}");
            return;
        }

        _commandService.Execute<ILoadProjectCommand>((command) =>
        {
            command.ProjectFilePath = projectFilePath;
        });
    }
}
