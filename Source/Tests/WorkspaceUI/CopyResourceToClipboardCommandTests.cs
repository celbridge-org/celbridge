using Celbridge.DataTransfer;
using Celbridge.Dialog;
using Celbridge.Resources;
using Celbridge.Tests.Helpers;
using Celbridge.Tests.Localization;
using Celbridge.Workspace;
using Celbridge.WorkspaceUI.Commands;

namespace Celbridge.Tests.WorkspaceUI;

/// <summary>
/// Tests copying and cutting resources to the clipboard. Cutting the project file shows an alert, and the clipboard
/// keeps its content.
/// </summary>
[TestFixture]
public class CopyResourceToClipboardCommandTests
{
    private static readonly ResourceKey ProjectFile = new("project.celbridge");
    private static readonly ResourceKey Notes = new("notes.md");

    private IFileClipboard _fileClipboard = null!;
    private IDialogService _dialogService = null!;
    private IResourceOperationService _operationService = null!;
    private CopyResourceToClipboardCommand _command = null!;

    [SetUp]
    public void Setup()
    {
        _fileClipboard = Substitute.For<IFileClipboard>();
        _fileClipboard.SetFilesAsync(Arg.Any<IReadOnlyList<ClipboardFile>>(), Arg.Any<DataTransferMode>())
            .Returns(Result.Ok());
        _dialogService = Substitute.For<IDialogService>();

        _operationService = Substitute.For<IResourceOperationService>();
        _operationService.CanModifyResourceAsync(Arg.Any<ResourceKey>()).Returns(Result.Ok());
        _operationService.CanModifyResourceAsync(ProjectFile)
            .Returns(Result.Fail().WithException(new ProjectFileChangeRefusedError()));

        var resourceFileSystem = Substitute.For<IResourceFileSystem>();
        resourceFileSystem.GetResourceItemAsync(Arg.Any<ResourceKey>())
            .Returns(callInfo => Result<ResourceItem>.Ok(
                new ResourceItem(callInfo.Arg<ResourceKey>(), IsFolder: false)));

        var rootHandlers = Substitute.For<IRootHandlerRegistry>();
        rootHandlers.ResolveResourcePath(Arg.Any<ResourceKey>())
            .Returns(callInfo => Result<string>.Ok($"/projects/Acme/{callInfo.Arg<ResourceKey>().Path}"));

        var resourceService = Substitute.For<IResourceService>();
        resourceService.FileSystem.Returns(resourceFileSystem);
        resourceService.RootHandlers.Returns(rootHandlers);
        resourceService.Operations.Returns(_operationService);

        var workspaceWrapper = Substitute.For<IWorkspaceWrapper>();
        workspaceWrapper.WorkspaceService.ResourceService.Returns(resourceService);

        _command = new CopyResourceToClipboardCommand(
            new NullLogger<CopyResourceToClipboardCommand>(),
            TestStringLocalizer.Create(),
            _dialogService,
            workspaceWrapper,
            _fileClipboard);
    }

    [Test]
    public async Task CuttingTheProjectFile_ShowsTheReasonAndLeavesTheClipboard()
    {
        _command.SourceResources = [Notes, ProjectFile];
        _command.TransferMode = DataTransferMode.Move;

        var result = await _command.ExecuteAsync();

        result.IsSuccess.Should().BeTrue(result.MessageChain);
        _fileClipboard.ReceivedCalls().Should().BeEmpty();
        await _dialogService.Received(1).ShowAlertDialogAsync(
            "Cannot Cut",
            "The project file can't be moved, renamed or deleted.");
    }

    [Test]
    public async Task CuttingSeveralRefusedResources_ShowsTheirNumber()
    {
        var logFile = new ResourceKey("logs:run.log");
        _operationService.CanModifyResourceAsync(logFile).Returns(Result.Fail("Root 'logs' is read-only."));
        _command.SourceResources = [ProjectFile, logFile];
        _command.TransferMode = DataTransferMode.Move;

        await _command.ExecuteAsync();

        _fileClipboard.ReceivedCalls().Should().BeEmpty();
        await _dialogService.Received(1).ShowAlertDialogAsync("Cannot Cut", "2 items cannot be changed.");
    }

    [Test]
    public async Task CuttingAnOrdinaryFile_PutsTheFileOnTheClipboard()
    {
        _command.SourceResources = [Notes];
        _command.TransferMode = DataTransferMode.Move;

        await _command.ExecuteAsync();

        await AssertOnClipboardAsync("/projects/Acme/notes.md", DataTransferMode.Move);
    }

    [Test]
    public async Task CopyingTheProjectFile_PutsTheFileOnTheClipboard()
    {
        _command.SourceResources = [ProjectFile];
        _command.TransferMode = DataTransferMode.Copy;

        await _command.ExecuteAsync();

        await AssertOnClipboardAsync("/projects/Acme/project.celbridge", DataTransferMode.Copy);
    }

    private async Task AssertOnClipboardAsync(string expectedPath, DataTransferMode expectedMode)
    {
        _dialogService.ReceivedCalls().Should().BeEmpty();
        await _fileClipboard.Received(1).SetFilesAsync(
            Arg.Is<IReadOnlyList<ClipboardFile>>(files => files.Single().Path == expectedPath),
            expectedMode);
    }
}
