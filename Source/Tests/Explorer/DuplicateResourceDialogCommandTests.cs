using Celbridge.Commands;
using Celbridge.Dialog;
using Celbridge.Explorer.Commands;
using Celbridge.Resources;
using Celbridge.Validators;
using Celbridge.Workspace;
using Microsoft.Extensions.Localization;

namespace Celbridge.Tests.Explorer;

/// <summary>
/// Unit tests for DuplicateResourceDialogCommand. The command lists the source's folder once. The listing serves the
/// name dialog's validator and the search for a free name for the copy.
/// </summary>
[TestFixture]
public class DuplicateResourceDialogCommandTests
{
    private static readonly ResourceKey SourceFolder = new("docs");
    private static readonly ResourceKey Source = new("docs/report.md");

    private IResourceFileSystem _resourceFileSystem = null!;
    private IResourceNameValidatorFactory _nameValidatorFactory = null!;
    private IDialogService _dialogService = null!;
    private DuplicateResourceDialogCommand _command = null!;

    [SetUp]
    public void Setup()
    {
        _resourceFileSystem = Substitute.For<IResourceFileSystem>();
        _resourceFileSystem.GetResourceItemAsync(Source)
            .Returns(Task.FromResult(Result<ResourceItem>.Ok(new ResourceItem(Source, IsFolder: false))));

        var resourceService = Substitute.For<IResourceService>();
        resourceService.FileSystem.Returns(_resourceFileSystem);

        var workspaceService = Substitute.For<IWorkspaceService>();
        workspaceService.ResourceService.Returns(resourceService);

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
            return new LocalizedString(key, key);
        });

        _nameValidatorFactory = Substitute.For<IResourceNameValidatorFactory>();

        // The user cancels the dialog, so the command copies nothing.
        _dialogService = Substitute.For<IDialogService>();
        _dialogService.ShowInputTextDialogAsync(
                Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Range>(), Arg.Any<IValidator>(),
                Arg.Any<string?>())
            .Returns(Result<string>.Fail("Cancelled"));

        _command = new DuplicateResourceDialogCommand(
            _nameValidatorFactory,
            stringLocalizer,
            Substitute.For<ICommandService>(),
            _dialogService,
            workspaceWrapper)
        {
            Resource = Source
        };
    }

    [Test]
    public async Task Duplicate_SuggestsAFreeCopyName_FromTheListingTheValidatorChecksAgainst()
    {
        var listing = UseListing("docs/report.md", "docs/report - copy.md");

        var result = await _command.ExecuteAsync();

        result.IsSuccess.Should().BeTrue();
        await _dialogService.Received(1).ShowInputTextDialogAsync(
            Arg.Any<string>(), Arg.Any<string>(), "report - Copy (2).md", Arg.Any<Range>(), Arg.Any<IValidator>(),
            Arg.Any<string?>());

        // One listing serves both the validator and the suggested name.
        await _resourceFileSystem.Received(1).EnumerateFolderAsync(SourceFolder);
        _nameValidatorFactory.Received(1).CreateFromListing(SourceFolder, listing, ResourceNameKind.File);
    }

    [Test]
    public async Task Duplicate_FailsWithoutADialog_WhenTheFolderCannotBeListed()
    {
        _resourceFileSystem.EnumerateFolderAsync(Arg.Any<ResourceKey>())
            .Returns(Task.FromResult(Result<IReadOnlyList<FolderChild>>.Fail("Folder not found")));

        var result = await _command.ExecuteAsync();

        result.IsFailure.Should().BeTrue();
        await _dialogService.DidNotReceiveWithAnyArgs().ShowInputTextDialogAsync(
            default!, default!, default!, default, default!, default);
    }

    // Lists the given files in every folder, and returns the listing.
    private IReadOnlyList<FolderChild> UseListing(params string[] paths)
    {
        IReadOnlyList<FolderChild> listing = paths
            .Select(path => new FolderChild(
                ResourceKey.Create(path), false, 0, DateTime.UtcNow, FileSystemAttributes.None))
            .ToList();

        _resourceFileSystem.EnumerateFolderAsync(Arg.Any<ResourceKey>())
            .Returns(Task.FromResult(Result<IReadOnlyList<FolderChild>>.Ok(listing)));

        return listing;
    }
}
