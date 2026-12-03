using Celbridge.Commands;
using Celbridge.Dialog;
using Celbridge.Explorer.Commands;
using Celbridge.Resources;
using Celbridge.Validators;
using Celbridge.Workspace;
using Microsoft.Extensions.Localization;

namespace Celbridge.Tests.Explorer;

/// <summary>
/// Unit tests for CreateResourceDialogCommand. The command lists the destination folder once. The listing serves the
/// name dialog's validator and the search for a free default name.
/// </summary>
[TestFixture]
public class CreateResourceDialogCommandTests
{
    private static readonly ResourceKey DestFolder = new("docs");

    private IResourceFileSystem _resourceFileSystem = null!;
    private IResourceNameValidatorFactory _nameValidatorFactory = null!;
    private IDialogService _dialogService = null!;
    private CreateResourceDialogCommand _command = null!;

    [SetUp]
    public void Setup()
    {
        _resourceFileSystem = Substitute.For<IResourceFileSystem>();

        var resourceService = Substitute.For<IResourceService>();
        resourceService.FileSystem.Returns(_resourceFileSystem);

        var workspaceSettings = Substitute.For<IBindableWorkspaceSettings>();
        workspaceSettings.PreviousNewFileExtension.Returns(".md");

        var workspaceService = Substitute.For<IWorkspaceService>();
        workspaceService.ResourceService.Returns(resourceService);
        workspaceService.BindableWorkspaceSettings.Returns(workspaceSettings);

        var workspaceWrapper = Substitute.For<IWorkspaceWrapper>();
        workspaceWrapper.IsWorkspaceLoaded.Returns(true);
        workspaceWrapper.WorkspaceService.Returns(workspaceService);

        var stringLocalizer = Substitute.For<IStringLocalizer>();
        stringLocalizer[Arg.Any<string>()].Returns(callInfo =>
        {
            var key = (string)callInfo[0];
            return new LocalizedString(key, key);
        });
        stringLocalizer[Arg.Any<string>(), Arg.Any<object[]>()].Returns(callInfo =>
        {
            var key = (string)callInfo[0];
            var format = key switch
            {
                "ResourceTree_DefaultFolderName" => "NewFolder{0}",
                "ResourceTree_DefaultFileName" => "NewFile{0}.txt",
                _ => key
            };
            return new LocalizedString(key, string.Format(format, (object[])callInfo[1]));
        });

        _nameValidatorFactory = Substitute.For<IResourceNameValidatorFactory>();

        // The user cancels each dialog, so the command creates nothing.
        _dialogService = Substitute.For<IDialogService>();
        _dialogService.ShowInputTextDialogAsync(
                Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Range>(), Arg.Any<IValidator>(),
                Arg.Any<string?>())
            .Returns(Result<string>.Fail("Cancelled"));
        _dialogService.ShowNewFileDialogAsync(Arg.Any<string>(), Arg.Any<Range>(), Arg.Any<IValidator>())
            .Returns(Result<NewFileConfig>.Fail("Cancelled"));

        _command = new CreateResourceDialogCommand(
            _nameValidatorFactory,
            stringLocalizer,
            Substitute.For<ICommandService>(),
            _dialogService,
            workspaceWrapper)
        {
            DestFolderResource = DestFolder
        };
    }

    [Test]
    public async Task NewFolder_SuggestsTheFirstDefaultName_ThatNoListedItemHasInAnyLetterCase()
    {
        var listing = UseListing(("docs/NewFolder1", true), ("docs/newfolder2", false));
        _command.ResourceType = ResourceType.Folder;

        var result = await _command.ExecuteAsync();

        result.IsSuccess.Should().BeTrue();
        await _dialogService.Received(1).ShowInputTextDialogAsync(
            Arg.Any<string>(), Arg.Any<string>(), "NewFolder3", Arg.Any<Range>(), Arg.Any<IValidator>(),
            Arg.Any<string?>());

        // One listing serves both the validator and the default name.
        await _resourceFileSystem.Received(1).EnumerateFolderAsync(DestFolder);
        _nameValidatorFactory.Received(1).CreateFromListing(DestFolder, listing, ResourceNameKind.Folder);
    }

    [Test]
    public async Task NewFile_SuggestsAFreeDefaultName_WithTheLastExtensionTheUserChose()
    {
        UseListing(("docs/NewFile1.md", false));
        _command.ResourceType = ResourceType.File;

        var result = await _command.ExecuteAsync();

        result.IsSuccess.Should().BeTrue();
        await _dialogService.Received(1).ShowNewFileDialogAsync("NewFile2.md", Arg.Any<Range>(), Arg.Any<IValidator>());
        _nameValidatorFactory.Received(1).CreateFromListing(
            DestFolder, Arg.Any<IReadOnlyList<FolderChild>>(), ResourceNameKind.File);
    }

    [Test]
    public async Task NewFolder_FailsWithoutADialog_WhenTheFolderCannotBeListed()
    {
        _resourceFileSystem.EnumerateFolderAsync(Arg.Any<ResourceKey>())
            .Returns(Task.FromResult(Result<IReadOnlyList<FolderChild>>.Fail("Folder not found")));
        _command.ResourceType = ResourceType.Folder;

        var result = await _command.ExecuteAsync();

        result.IsFailure.Should().BeTrue();
        await _dialogService.DidNotReceiveWithAnyArgs().ShowInputTextDialogAsync(
            default!, default!, default!, default, default!, default);
    }

    // Lists the given items in every folder, and returns the listing.
    private IReadOnlyList<FolderChild> UseListing(params (string Path, bool IsFolder)[] items)
    {
        IReadOnlyList<FolderChild> listing = items
            .Select(item => new FolderChild(
                ResourceKey.Create(item.Path), item.IsFolder, 0, DateTime.UtcNow, FileSystemAttributes.None))
            .ToList();

        _resourceFileSystem.EnumerateFolderAsync(Arg.Any<ResourceKey>())
            .Returns(Task.FromResult(Result<IReadOnlyList<FolderChild>>.Ok(listing)));

        return listing;
    }
}
