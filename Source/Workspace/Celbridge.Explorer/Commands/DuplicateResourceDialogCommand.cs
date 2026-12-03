using Celbridge.Commands;
using Celbridge.DataTransfer;
using Celbridge.Dialog;
using Celbridge.Utilities;
using Celbridge.Workspace;
using Microsoft.Extensions.Localization;

namespace Celbridge.Explorer.Commands;

public class DuplicateResourceDialogCommand : CommandBase, IDuplicateResourceDialogCommand
{
    public override CommandFlags CommandFlags => CommandFlags.None;

    public ResourceKey Resource { get; set; }

    private readonly IResourceNameValidatorFactory _nameValidatorFactory;
    private readonly IStringLocalizer _stringLocalizer;
    private readonly ICommandService _commandService;
    private readonly IDialogService _dialogService;
    private readonly IWorkspaceWrapper _workspaceWrapper;

    public DuplicateResourceDialogCommand(
        IResourceNameValidatorFactory nameValidatorFactory,
        IStringLocalizer stringLocalizer,
        ICommandService commandService,
        IDialogService dialogService,
        IWorkspaceWrapper workspaceWrapper)
    {
        _nameValidatorFactory = nameValidatorFactory;
        _stringLocalizer = stringLocalizer;
        _commandService = commandService;
        _dialogService = dialogService;
        _workspaceWrapper = workspaceWrapper;
    }

    public override async Task<Result> ExecuteAsync()
    {
        return await ShowDuplicateResourceDialogAsync();
    }

    private async Task<Result> ShowDuplicateResourceDialogAsync()
    {
        if (!_workspaceWrapper.IsWorkspaceLoaded)
        {
            return Result.Fail($"Failed to show duplicate resource dialog because workspace is not loaded");
        }

        var resourceFileSystem = _workspaceWrapper.WorkspaceService.ResourceService.FileSystem;

        var getResult = await resourceFileSystem.GetResourceItemAsync(Resource);
        if (getResult.IsFailure)
        {
            return Result.Fail(getResult);
        }
        var resourceItem = getResult.Value;
        var resourceName = Resource.ResourceName;
        var parentFolder = Resource.GetParent();

        // One listing serves the validator and the suggested name, so the two agree on which names are taken.
        var listResult = await resourceFileSystem.EnumerateFolderAsync(parentFolder);
        if (listResult.IsFailure)
        {
            return Result.Fail($"Failed to list the folder of '{Resource}'")
                .WithErrors(listResult);
        }
        var parentListing = listResult.Value;

        var nameKind = resourceItem.IsFolder
            ? ResourceNameKind.Folder
            : ResourceNameKind.File;
        var validator = _nameValidatorFactory.CreateFromListing(parentFolder, parentListing, nameKind);

        // The dialog suggests the name a duplicate without the dialog would take, for example "notes - Copy.md".
        // The user can type another name. When every candidate is taken, the dialog suggests the original name, and the
        // validator refuses that name.
        var defaultKeyResult = ResourceNameHelper.GenerateUniqueDuplicateKey(Resource, parentListing);
        var defaultText = defaultKeyResult.IsSuccess
            ? defaultKeyResult.Value.ResourceName
            : resourceName;

        var selectedRange = ResourceNameHelper.GetNameSelectionRange(defaultText);

        var duplicateResourceString = _stringLocalizer.GetString("ResourceTree_DuplicateResource", resourceName);
        var enterNameString = _stringLocalizer.GetString("ResourceTree_DuplicateResourceEnterName");

        var showResult = await _dialogService.ShowInputTextDialogAsync(
            duplicateResourceString,
            enterNameString,
            defaultText,
            selectedRange,
            validator);

        if (showResult.IsSuccess)
        {
            var inputText = showResult.Value;
            var destResource = parentFolder.Combine(inputText);

            // Preserve folder-expansion state across the copy so a duplicated
            // expanded folder lands expanded in the tree.
            bool isExpandedFolder = false;
            if (resourceItem.IsFolder)
            {
                var folderStateService = _workspaceWrapper.WorkspaceService.ExplorerService.FolderStateService;
                isExpandedFolder = folderStateService.IsExpanded(Resource);
            }

            // Issue the copy as a top-level command rather than wrapping it in
            // another command that would await it from inside the executor. The
            // command queue is single-threaded; a command's body awaiting
            // another command via ExecuteAsync deadlocks the queue.
            _commandService.Execute<ICopyResourceCommand>(command =>
            {
                command.SourceResources = new List<ResourceKey> { Resource };
                command.DestResource = destResource;
                command.TransferMode = DataTransferMode.Copy;
                command.ExpandCopiedFolder = isExpandedFolder;
            });
        }

        return Result.Ok();
    }
}
