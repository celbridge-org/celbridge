using Celbridge.Dialog;
using Celbridge.Projects;
using Celbridge.Settings;
using Celbridge.Tests.FileSystem;
using Celbridge.UserInterface.ViewModels;

namespace Celbridge.Tests.UserInterface;

/// <summary>
/// Tests that New Project puts a project in a new folder, and refuses the name of an existing folder. Also tests the
/// button for choosing the location. The button stays enabled while the folder picker is open, because a disabled
/// button loses keyboard focus.
/// </summary>
[TestFixture]
public class NewProjectDialogViewModelTests
{
    private const int ValidationTimeoutMilliseconds = 5000;

    private string _folderPath = null!;
    private IFilePickerService _filePickerService = null!;
    private NewProjectDialogViewModel _viewModel = null!;

    [SetUp]
    public void Setup()
    {
        _folderPath = Path.Combine(
            Path.GetTempPath(),
            "Celbridge",
            nameof(NewProjectDialogViewModelTests),
            Guid.NewGuid().ToString("N"));

        Directory.CreateDirectory(_folderPath);

        var projectService = Substitute.For<IProjectService>();
        projectService.ValidateNewProjectConfig(Arg.Any<NewProjectConfig>()).Returns(Result.Ok());

        var template = new ProjectTemplate
        {
            Id = "Empty",
            Name = "Empty Project",
            Description = "An empty project",
            Icon = "bs-file-earmark"
        };
        var templateService = Substitute.For<IProjectTemplateService>();
        templateService.GetDefaultTemplate().Returns(template);

        _filePickerService = Substitute.For<IFilePickerService>();

        _viewModel = new NewProjectDialogViewModel(
            Substitute.For<ISettingsService>(),
            projectService,
            _filePickerService,
            templateService,
            TestFileSystem.CreateLocal());
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_folderPath))
        {
            Directory.Delete(_folderPath, recursive: true);
        }
    }

    [Test]
    public async Task SelectFolder_StaysEnabledWhileThePickerIsOpen_AndIgnoresASecondPress()
    {
        var picker = new TaskCompletionSource<Result<string>>();
        _filePickerService.PickSingleFolderAsync().Returns(picker.Task);

        var firstPress = _viewModel.SelectFolderCommand.ExecuteAsync(null);
        _viewModel.SelectFolderCommand.CanExecute(null).Should().BeTrue();

        await _viewModel.SelectFolderCommand.ExecuteAsync(null);
        await _filePickerService.Received(1).PickSingleFolderAsync();

        picker.SetResult(Result<string>.Ok(_folderPath));
        await firstPress;
        _viewModel.DestFolderPath.Should().Be(_folderPath);

        await _viewModel.SelectFolderCommand.ExecuteAsync(null);
        await _filePickerService.Received(2).PickSingleFolderAsync();
    }

    [Test]
    public async Task ANewName_GivesTheProjectANewFolderInTheLocation()
    {
        _viewModel.DestFolderPath = _folderPath;
        _viewModel.ProjectName = "Acme";

        await WaitForAsync(() => _viewModel.IsCreateButtonEnabled);

        var projectFolderPath = Path.Combine(_folderPath, "Acme");
        _viewModel.ProjectFolderPath.Should().Be(projectFolderPath);

        _viewModel.CreateProjectCommand.Execute(null);

        var config = _viewModel.NewProjectConfig;
        config.Should().NotBeNull();
        config!.ProjectFilePath.Should().Be(Path.Combine(projectFolderPath, "project.celbridge"));
    }

    [Test]
    public async Task ANameWithSpacesAroundIt_GivesAFolderNameWithoutTheSpaces()
    {
        _viewModel.DestFolderPath = _folderPath;
        _viewModel.ProjectName = " Acme ";

        await WaitForAsync(() => _viewModel.IsCreateButtonEnabled);

        _viewModel.ProjectFolderPath.Should().Be(Path.Combine(_folderPath, "Acme"));
    }

    [Test]
    public async Task ThePathPreview_PutsTheSeparatorWithTheFolderName()
    {
        _viewModel.DestFolderPath = _folderPath;
        _viewModel.ProjectName = "Acme";

        await WaitForAsync(() => _viewModel.IsCreateButtonEnabled);

        _viewModel.PreviewLocation.Should().Be(_folderPath);
        _viewModel.PreviewFolderName.Should().Be($"{Path.DirectorySeparatorChar}Acme");
    }

    [Test]
    public async Task AnExistingFoldersName_DisablesCreate()
    {
        Directory.CreateDirectory(Path.Combine(_folderPath, "Acme"));

        _viewModel.DestFolderPath = _folderPath;
        _viewModel.ProjectName = "Acme";

        await WaitForAsync(() => _viewModel.ValidationErrorMessage == "NewProjectDialog_FolderAlreadyExists");

        _viewModel.IsCreateButtonEnabled.Should().BeFalse();
    }

    // Validation runs after a debounce, so the test waits for its outcome.
    private static async Task WaitForAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(ValidationTimeoutMilliseconds);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
            {
                Assert.Fail("The dialog's validation did not reach the expected outcome.");
            }

            await Task.Delay(20);
        }
    }
}
