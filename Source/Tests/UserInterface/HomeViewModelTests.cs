using Celbridge.Commands;
using Celbridge.Dialog;
using Celbridge.FileSystem;
using Celbridge.Projects;
using Celbridge.Tests.Helpers;
using Celbridge.Tests.Localization;
using Celbridge.UserInterface.Services;
using Celbridge.UserInterface.ViewModels;

namespace Celbridge.Tests.UserInterface;

/// <summary>
/// Covers which recent projects list Home asks for. Home is built by the application shell part way
/// through a project unload, while the project being closed is still the current one, so asking for the
/// list that drops the current project would hide the project the user just closed.
/// Also covers the New Project and Open Folder buttons. Each button stays enabled while its dialog is open, because a
/// disabled button loses keyboard focus. Pressing either button while a dialog is open does nothing.
/// </summary>
[TestFixture]
public class HomeViewModelTests
{
    private const string RecentProjectPath = "/projects/Recent/project.celbridge";

    private IProjectService _projectService = null!;
    private IDialogService _dialogService = null!;
    private IFilePickerService _filePickerService = null!;

    [SetUp]
    public void Setup()
    {
        _dialogService = Substitute.For<IDialogService>();
        _filePickerService = Substitute.For<IFilePickerService>();

        _projectService = Substitute.For<IProjectService>();
        _projectService.GetRecentProjects(Arg.Any<bool>())
            .Returns(new List<RecentProject> { new(RecentProjectPath, "/projects/Recent", "Recent") });
    }

    [Test]
    public void RecentProjects_AreReadWithoutExcludingTheProjectBeingClosed()
    {
        var viewModel = CreateViewModel();

        _projectService.Received(1).GetRecentProjects(excludeCurrentProject: false);
        _projectService.DidNotReceive().GetRecentProjects(excludeCurrentProject: true);

        viewModel.RecentProjects.Select(recentProject => recentProject.ProjectFilePath)
            .Should().Equal(RecentProjectPath);
    }

    [Test]
    public async Task OpenFolder_StaysEnabledWhileThePickerIsOpen_AndIgnoresASecondPress()
    {
        var picker = new TaskCompletionSource<Result<string>>();
        _filePickerService.PickSingleFolderAsync().Returns(picker.Task);
        var viewModel = CreateViewModel();

        var firstPress = viewModel.OpenFolderCommand.ExecuteAsync(null);
        viewModel.OpenFolderCommand.CanExecute(null).Should().BeTrue();

        await viewModel.OpenFolderCommand.ExecuteAsync(null);
        await viewModel.NewProjectCommand.ExecuteAsync(null);
        await _filePickerService.Received(1).PickSingleFolderAsync();
        await _dialogService.DidNotReceive().ShowNewProjectDialogAsync();

        picker.SetResult(Result<string>.Fail("No folder selected"));
        await firstPress;

        await viewModel.OpenFolderCommand.ExecuteAsync(null);
        await _filePickerService.Received(2).PickSingleFolderAsync();
    }

    [Test]
    public async Task NewProject_StaysEnabledWhileTheDialogIsOpen_AndIgnoresASecondPress()
    {
        var dialog = new TaskCompletionSource<Result<NewProjectConfig>>();
        _dialogService.ShowNewProjectDialogAsync().Returns(dialog.Task);
        var viewModel = CreateViewModel();

        var firstPress = viewModel.NewProjectCommand.ExecuteAsync(null);
        viewModel.NewProjectCommand.CanExecute(null).Should().BeTrue();

        await viewModel.NewProjectCommand.ExecuteAsync(null);
        await viewModel.OpenFolderCommand.ExecuteAsync(null);
        await _dialogService.Received(1).ShowNewProjectDialogAsync();
        await _filePickerService.DidNotReceive().PickSingleFolderAsync();

        dialog.SetResult(Result<NewProjectConfig>.Fail("Canceled"));
        await firstPress;

        await viewModel.NewProjectCommand.ExecuteAsync(null);
        await _dialogService.Received(2).ShowNewProjectDialogAsync();
    }

    private HomeViewModel CreateViewModel()
    {
        var commandService = Substitute.For<ICommandService>();

        var mainMenuUtils = new MainMenuUtils(
            new NullLogger<MainMenuUtils>(),
            TestStringLocalizer.Create(),
            _dialogService,
            _filePickerService,
            commandService,
            _projectService,
            Substitute.For<IProjectTemplateService>());

        return new HomeViewModel(
            new NullLogger<HomeViewModel>(),
            commandService,
            _projectService,
            _filePickerService,
            _dialogService,
            Substitute.For<ILocalFileSystem>(),
            mainMenuUtils);
    }
}
