using Celbridge.Commands;
using Celbridge.Dialog;
using Celbridge.Logging;
using Celbridge.Workspace;
using Microsoft.Extensions.Localization;

namespace Celbridge.Explorer.Commands;

public class DeleteResourceDialogCommand : CommandBase, IDeleteResourceDialogCommand
{
    public override CommandFlags CommandFlags => CommandFlags.None;

    public List<ResourceKey> Resources { get; set; } = new();

    private readonly ILogger<DeleteResourceDialogCommand> _logger;
    private readonly IStringLocalizer _stringLocalizer;
    private readonly ICommandService _commandService;
    private readonly IDialogService _dialogService;
    private readonly IWorkspaceWrapper _workspaceWrapper;

    public DeleteResourceDialogCommand(
        ILogger<DeleteResourceDialogCommand> logger,
        IMessengerService messengerService,
        IStringLocalizer stringLocalizer,
        ICommandService commandService,
        IDialogService dialogService,
        IWorkspaceWrapper workspaceWrapper)
    {
        _logger = logger;
        _stringLocalizer = stringLocalizer;
        _commandService = commandService;
        _dialogService = dialogService;
        _workspaceWrapper = workspaceWrapper;
    }

    public override async Task<Result> ExecuteAsync()
    {
        return await ShowDeleteResourceDialogAsync();
    }

    private async Task<Result> ShowDeleteResourceDialogAsync()
    {
        if (!_workspaceWrapper.IsWorkspaceLoaded)
        {
            return Result.Fail($"Failed to show delete resource dialog because workspace is not loaded");
        }

        if (Resources.Count == 0)
        {
            return Result.Ok();
        }

        var resourceFileSystem = _workspaceWrapper.WorkspaceService.ResourceService.FileSystem;
        var operations = _workspaceWrapper.WorkspaceService.ResourceService.Operations;
        var deleteString = _stringLocalizer.GetString("ResourceTree_Delete");

        // If any of the resources can't be deleted, tell the user why and stop.
        var refusalReason = await PolicyDenialFormatter.FindRefusalReasonAsync(Resources, operations, _stringLocalizer);
        if (refusalReason is not null)
        {
            var cannotDeleteTitle = _stringLocalizer.GetString("ResourceTree_CannotDelete");
            await _dialogService.ShowAlertDialogAsync(cannotDeleteTitle, refusalReason);

            return Result.Ok();
        }

        string confirmDeleteString;

        if (Resources.Count == 1)
        {
            // Single item - show specific name
            var getResult = await resourceFileSystem.GetResourceItemAsync(Resources[0]);
            if (getResult.IsFailure)
            {
                return Result.Fail(getResult);
            }
            var resourceItem = getResult.Value;
            var resourceName = resourceItem.Resource.ResourceName;

            var confirmDeleteStringKey = resourceItem.IsFolder
                ? "ResourceTree_ConfirmDeleteFolder"
                : "ResourceTree_ConfirmDeleteFile";

            confirmDeleteString = _stringLocalizer.GetString(confirmDeleteStringKey, resourceName);
        }
        else
        {
            // Multiple items - show count
            confirmDeleteString = _stringLocalizer.GetString("ResourceTree_ConfirmDeleteMultiple", Resources.Count);
        }

        var confirmationOptions = new ConfirmationDialogOptions
        {
            PrimaryButtonText = deleteString
        };
        var showResult = await _dialogService.ShowConfirmationDialogAsync(deleteString, confirmDeleteString, confirmationOptions);
        if (showResult.IsSuccess)
        {
            var confirmed = showResult.Value;
            if (confirmed)
            {
                _logger.LogDebug($"Delete confirmed for {Resources.Count} resource(s), enqueueing DeleteResourceCommand.");

                // Execute a command to delete the resources (fire-and-forget to avoid deadlock)
                _commandService.Execute<IDeleteResourceCommand>(command =>
                {
                    command.Resources = Resources;
                });
            }
            else
            {
                _logger.LogDebug("Delete cancelled by user");
            }
        }
        else
        {
            _logger.LogWarning($"ShowConfirmationDialogAsync failed: {showResult.DiagnosticReport}");
        }

        return Result.Ok();
    }
}
