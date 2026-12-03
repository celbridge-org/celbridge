using Celbridge.Commands;
using Celbridge.Dialog;
using Celbridge.Utilities;
using Celbridge.Validators;
using Celbridge.Workspace;
using Microsoft.Extensions.Localization;

namespace Celbridge.Explorer.Commands;

public class CreateResourceDialogCommand : CommandBase, ICreateResourceDialogCommand
{
    private const string NewFolderTitleKey = "ResourceTree_NewFolder";
    private const string FolderNameKey = "NewFolderDialog_FolderName";
    private const string DefaultFolderNameKey = "ResourceTree_DefaultFolderName";
    private const string DefaultFileNameKey = "ResourceTree_DefaultFileName";
    private const string CreateButtonKey = "DialogButton_Create";

    public override CommandFlags CommandFlags => CommandFlags.None;

    public ResourceType ResourceType { get; set; }
    public ResourceKey DestFolderResource { get; set; }

    private readonly IResourceNameValidatorFactory _nameValidatorFactory;
    private readonly IStringLocalizer _stringLocalizer;
    private readonly ICommandService _commandService;
    private readonly IDialogService _dialogService;
    private readonly IWorkspaceWrapper _workspaceWrapper;

    public CreateResourceDialogCommand(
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
        // When invoked without a destination (e.g. from the application menu), default to the Explorer's
        // selected folder, falling back to the project root. The toolbar and context-menu callers always
        // supply DestFolderResource explicitly, so this only fills the gap for the menu entry points.
        if (DestFolderResource.IsEmpty
            && _workspaceWrapper.IsWorkspaceLoaded)
        {
            DestFolderResource = await ResolveDefaultDestinationFolderAsync();
        }

        if (ResourceType == ResourceType.File)
        {
            return await ShowNewFileDialogAsync();
        }
        else
        {
            return await ShowNewFolderDialogAsync();
        }
    }

    private async Task<ResourceKey> ResolveDefaultDestinationFolderAsync()
    {
        var explorerService = _workspaceWrapper.WorkspaceService.ExplorerService;
        var resourceFileSystem = _workspaceWrapper.WorkspaceService.ResourceService.FileSystem;

        var selectedResource = explorerService.SelectedResource;
        if (selectedResource.IsEmpty)
        {
            return ResourceKey.Empty;
        }

        var infoResult = await resourceFileSystem.GetInfoAsync(selectedResource);
        if (infoResult.IsFailure)
        {
            return ResourceKey.Empty;
        }

        var itemKind = infoResult.Value.Kind;
        if (itemKind == StorageItemKind.Folder)
        {
            return selectedResource;
        }

        if (itemKind == StorageItemKind.File)
        {
            return selectedResource.GetParent();
        }

        return ResourceKey.Empty;
    }

    private async Task<Result> ShowNewFileDialogAsync()
    {
        if (!_workspaceWrapper.IsWorkspaceLoaded)
        {
            return Result.Fail($"Failed to show new file dialog because workspace is not loaded");
        }

        // Each default name takes the extension of the last file the user created with the New File dialog.
        var extension = _workspaceWrapper.WorkspaceService.BindableWorkspaceSettings.PreviousNewFileExtension;
        var prepareResult = await PrepareNameAsync(ResourceNameKind.File, number =>
        {
            var defaultName = _stringLocalizer.GetString(DefaultFileNameKey, number).ToString();
            return Path.ChangeExtension(defaultName, extension);
        });
        if (prepareResult.IsFailure)
        {
            return Result.Fail(prepareResult);
        }
        var (validator, defaultFileName) = prepareResult.Value;

        var selectionRange = ResourceNameHelper.GetNameSelectionRange(defaultFileName);

        var showResult = await _dialogService.ShowNewFileDialogAsync(
            defaultFileName,
            selectionRange,
            validator);

        if (showResult.IsSuccess)
        {
            var config = showResult.Value;
            var newResource = DestFolderResource.Combine(config.FileName);

            // Execute a command to create the resource
            _commandService.Execute<ICreateResourceCommand>(command =>
            {
                command.ResourceType = ResourceType.File;
                command.DestResource = newResource;
                command.OpenAfterCreating = true;
            });
        }

        return Result.Ok();
    }

    private async Task<Result> ShowNewFolderDialogAsync()
    {
        if (!_workspaceWrapper.IsWorkspaceLoaded)
        {
            return Result.Fail($"Failed to show new folder dialog because workspace is not loaded");
        }

        var prepareResult = await PrepareNameAsync(ResourceNameKind.Folder, number =>
            _stringLocalizer.GetString(DefaultFolderNameKey, number).ToString());
        if (prepareResult.IsFailure)
        {
            return Result.Fail(prepareResult);
        }
        var (validator, defaultText) = prepareResult.Value;

        var titleString = _stringLocalizer.GetString(NewFolderTitleKey);
        var nameString = _stringLocalizer.GetString(FolderNameKey);

        // Select the entire folder name
        var selectionRange = ..;

        var showResult = await _dialogService.ShowInputTextDialogAsync(
            titleString,
            nameString,
            defaultText,
            selectionRange,
            validator,
            CreateButtonKey);

        if (showResult.IsSuccess)
        {
            var inputText = showResult.Value;

            var newResource = DestFolderResource.Combine(inputText);

            // Execute a command to create the resource
            _commandService.Execute<ICreateResourceCommand>(command =>
            {
                command.ResourceType = ResourceType.Folder;
                command.DestResource = newResource;
                command.OpenAfterCreating = false;
            });
        }

        return Result.Ok();
    }

    // The name dialog's validator, and the free name the dialog suggests.
    private sealed record NameSetup(IValidator Validator, string DefaultName);

    // Lists the destination folder once. The listing serves the validator and the search for a free default name, so
    // the two agree on which names are taken. Fails when the folder can't be listed, or when every default name is
    // taken.
    private async Task<Result<NameSetup>> PrepareNameAsync(ResourceNameKind kind, Func<int, string> buildDefaultName)
    {
        var resourceFileSystem = _workspaceWrapper.WorkspaceService.ResourceService.FileSystem;
        var listResult = await resourceFileSystem.EnumerateFolderAsync(DestFolderResource);
        if (listResult.IsFailure)
        {
            return Result<NameSetup>.Fail($"Failed to list the destination folder: '{DestFolderResource}'")
                .WithErrors(listResult);
        }
        var listing = listResult.Value;

        var validator = _nameValidatorFactory.CreateFromListing(DestFolderResource, listing, kind);

        var nameResult = ResourceNameHelper.FindFreeName(listing, buildDefaultName);
        if (nameResult.IsFailure)
        {
            return Result<NameSetup>.Fail($"Failed to find a default name in '{DestFolderResource}'")
                .WithErrors(nameResult);
        }

        return Result<NameSetup>.Ok(new NameSetup(validator, nameResult.Value));
    }

    public static void NewFileDialog(ResourceKey parentFolderResource)
    {
        var commandService = ServiceLocator.AcquireService<ICommandService>();

        commandService.Execute<ICreateResourceDialogCommand>(command =>
        {
            command.ResourceType = ResourceType.File;
            command.DestFolderResource = parentFolderResource;
        });
    }

    public static void NewFolderDialog(ResourceKey parentFolderResource)
    {
        var commandService = ServiceLocator.AcquireService<ICommandService>();

        commandService.Execute<ICreateResourceDialogCommand>(command =>
        {
            command.ResourceType = ResourceType.Folder;
            command.DestFolderResource = parentFolderResource;
        });
    }
}
