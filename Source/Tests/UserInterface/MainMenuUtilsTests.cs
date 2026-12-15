using Celbridge.Commands;
using Celbridge.Dialog;
using Celbridge.Projects;
using Celbridge.Tests.Helpers;
using Celbridge.Tests.Localization;
using Celbridge.UserInterface.Services;

namespace Celbridge.Tests.UserInterface;

/// <summary>
/// Tests Open Folder. A folder with a project file loads as a project. A folder without one becomes a project after the
/// user trusts the folder. A folder that can't contain a project shows an alert.
/// </summary>
[TestFixture]
public class MainMenuUtilsTests
{
    private const string FolderPath = "/projects/Acme";
    private const string ProjectFilePath = "/projects/Acme/project.celbridge";

    private ICommandService _commandService = null!;
    private IDialogService _dialogService = null!;
    private IFilePickerService _filePickerService = null!;
    private IProjectService _projectService = null!;
    private ProjectTemplate _emptyTemplate = null!;
    private MainMenuUtils _mainMenuUtils = null!;

    [SetUp]
    public void Setup()
    {
        _commandService = Substitute.For<ICommandService>();
        _dialogService = Substitute.For<IDialogService>();
        _filePickerService = Substitute.For<IFilePickerService>();
        _projectService = Substitute.For<IProjectService>();

        _emptyTemplate = new ProjectTemplate
        {
            Id = "Empty",
            Name = "Empty Project",
            Description = "An empty project",
            Icon = "bs-file-earmark"
        };
        var projectTemplateService = Substitute.For<IProjectTemplateService>();
        projectTemplateService.GetDefaultTemplate().Returns(_emptyTemplate);

        _filePickerService.PickSingleFolderAsync().Returns(Result<string>.Ok(FolderPath));

        _mainMenuUtils = new MainMenuUtils(
            new NullLogger<MainMenuUtils>(),
            TestStringLocalizer.Create(),
            _dialogService,
            _filePickerService,
            _commandService,
            _projectService,
            projectTemplateService);
    }

    [Test]
    public async Task AFolderWithAProjectFile_LoadsTheProjectWithoutAsking()
    {
        // The file has a name from an older version of Celbridge. Loading the project renames the file.
        const string olderFilePath = "/projects/Acme/Acme.celbridge";
        StubProjectFile(olderFilePath, exists: true);

        await _mainMenuUtils.ShowOpenFolderDialogAsync();

        var command = GetExecutedCommand<ILoadProjectCommand>();
        command.Should().NotBeNull();
        command!.ProjectFilePath.Should().Be(olderFilePath);
        AssertNoDialogWasShown();
    }

    [Test]
    public async Task AFolderWithoutAProjectFile_TrustFolder_CreatesAnEmptyProjectInTheFolder()
    {
        StubProjectFile(ProjectFilePath, exists: false);
        StubTrustAnswer(true);

        await _mainMenuUtils.ShowOpenFolderDialogAsync();

        var command = GetExecutedCommand<ICreateProjectCommand>();
        command.Should().NotBeNull();
        command!.Config.Should().Be(new NewProjectConfig(ProjectFilePath, _emptyTemplate));
        GetExecutedCommand<ILoadProjectCommand>().Should().BeNull();

        // IsDestructive makes Cancel the default button, so pressing Return cancels.
        await _dialogService.Received(1).ShowConfirmationDialogAsync(
            "Do you trust this folder?",
            Arg.Is<string>(message => message.Contains(FolderPath)),
            Arg.Is<ConfirmationDialogOptions?>(options => options!.PrimaryButtonText == "Trust Folder"
                && options.SecondaryButtonText == null
                && options.IsDestructive));
    }

    [Test]
    public async Task AFolderWithoutAProjectFile_Cancel_ChangesNothing()
    {
        StubProjectFile(ProjectFilePath, exists: false);
        StubTrustAnswer(false);

        await _mainMenuUtils.ShowOpenFolderDialogAsync();

        _commandService.ReceivedCalls().Should().BeEmpty();
    }

    [Test]
    public async Task AFolderThatCannotContainAProject_ShowsTheAlertAndChangesNothing()
    {
        _projectService.FindProjectFileAsync(FolderPath)
            .Returns(Result<ProjectFileLocation>.Fail("The folder has no name"));

        await _mainMenuUtils.ShowOpenFolderDialogAsync();

        await _dialogService.Received(1).ShowAlertDialogAsync(
            "Failed to Load Project",
            "Celbridge can't open a project in this location.");
        _commandService.ReceivedCalls().Should().BeEmpty();
    }

    [Test]
    public async Task ACancelledPicker_ChangesNothing()
    {
        _filePickerService.PickSingleFolderAsync().Returns(Result<string>.Fail("Cancelled"));

        await _mainMenuUtils.ShowOpenFolderDialogAsync();

        AssertNoDialogWasShown();
        _commandService.ReceivedCalls().Should().BeEmpty();
    }

    private void StubProjectFile(string projectFilePath, bool exists)
    {
        var location = new ProjectFileLocation(projectFilePath, exists);
        _projectService.FindProjectFileAsync(FolderPath).Returns(Result<ProjectFileLocation>.Ok(location));
    }

    private void StubTrustAnswer(bool trusted)
    {
        _dialogService.ShowConfirmationDialogAsync(
            Arg.Any<string>(), Arg.Any<string>(), Arg.Any<ConfirmationDialogOptions?>())
            .Returns(Result<bool>.Ok(trusted));
    }

    private void AssertNoDialogWasShown()
    {
        _dialogService.ReceivedCalls().Should().BeEmpty();
    }

    // Runs the configure callback of the queued command on a substitute, and returns the substitute. Returns null if no
    // command of the type was queued.
    private T? GetExecutedCommand<T>() where T : class, IExecutableCommand
    {
        var configure = _commandService.ReceivedCalls()
            .Where(call => call.GetMethodInfo().Name == nameof(ICommandService.Execute))
            .Select(call => call.GetArguments()[0])
            .OfType<Action<T>>()
            .SingleOrDefault();
        if (configure is null)
        {
            return null;
        }

        var command = Substitute.For<T>();
        configure(command);

        return command;
    }
}
