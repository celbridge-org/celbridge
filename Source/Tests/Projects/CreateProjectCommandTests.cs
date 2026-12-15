using Celbridge.Commands;
using Celbridge.Dialog;
using Celbridge.Projects;
using Celbridge.Projects.Commands;
using Celbridge.Tests.Localization;

namespace Celbridge.Tests.Projects;

/// <summary>
/// Tests that creating a project closes the open project, then creates and loads the new one. Also tests the alert for
/// a project that can't be created.
/// </summary>
[TestFixture]
public class CreateProjectCommandTests
{
    private ICommandService _commandService = null!;
    private IProjectService _projectService = null!;
    private IDialogService _dialogService = null!;
    private NewProjectConfig _config = null!;
    private CreateProjectCommand _command = null!;

    [SetUp]
    public void Setup()
    {
        _commandService = Substitute.For<ICommandService>();
        _projectService = Substitute.For<IProjectService>();
        _dialogService = Substitute.For<IDialogService>();

        var template = new ProjectTemplate
        {
            Id = "Empty",
            Name = "Empty Project",
            Description = "An empty project",
            Icon = "bs-file-earmark"
        };
        _config = new NewProjectConfig("/projects/Acme/project.celbridge", template);

        _command = new CreateProjectCommand(
            _commandService,
            _projectService,
            _dialogService,
            TestStringLocalizer.Create())
        {
            Config = _config
        };
    }

    [Test]
    public async Task CreatingAProject_ClosesTheOpenProjectThenCreatesAndLoadsTheNewOne()
    {
        _projectService.CreateProjectAsync(_config).Returns(Result.Ok());

        var result = await _command.ExecuteAsync();

        result.IsSuccess.Should().BeTrue();
        Received.InOrder(() =>
        {
            _commandService.ExecuteImmediate<IUnloadProjectCommand>(
                Arg.Any<Action<IUnloadProjectCommand>?>(), Arg.Any<string>(), Arg.Any<int>());
            _projectService.CreateProjectAsync(_config);
            _commandService.Execute<ILoadProjectCommand>(
                Arg.Any<Action<ILoadProjectCommand>?>(), Arg.Any<string>(), Arg.Any<int>());
        });
    }

    [Test]
    public async Task AProjectThatCannotBeCreated_ShowsTheAlertAndLoadsNothing()
    {
        _projectService.CreateProjectAsync(_config).Returns(Result.Fail("The folder is read-only"));

        var result = await _command.ExecuteAsync();

        result.IsFailure.Should().BeTrue();
        await _dialogService.Received(1).ShowAlertDialogAsync("Project Creation Failed", Arg.Any<string>());
        _commandService.DidNotReceive().Execute<ILoadProjectCommand>(
            Arg.Any<Action<ILoadProjectCommand>?>(), Arg.Any<string>(), Arg.Any<int>());
    }
}
