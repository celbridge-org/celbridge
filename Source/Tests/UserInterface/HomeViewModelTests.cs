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
/// </summary>
[TestFixture]
public class HomeViewModelTests
{
    private const string RecentProjectPath = "/projects/Recent/project.celbridge";

    private IProjectService _projectService = null!;

    [SetUp]
    public void Setup()
    {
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

    private HomeViewModel CreateViewModel()
    {
        var dialogService = Substitute.For<IDialogService>();
        var filePickerService = Substitute.For<IFilePickerService>();
        var commandService = Substitute.For<ICommandService>();

        var mainMenuUtils = new MainMenuUtils(
            new NullLogger<MainMenuUtils>(),
            TestStringLocalizer.Create(),
            dialogService,
            filePickerService,
            commandService,
            _projectService,
            Substitute.For<IProjectTemplateService>());

        return new HomeViewModel(
            new NullLogger<HomeViewModel>(),
            commandService,
            _projectService,
            filePickerService,
            dialogService,
            Substitute.For<ILocalFileSystem>(),
            mainMenuUtils);
    }
}
