using Celbridge.Commands;
using Celbridge.DataTransfer;
using Celbridge.Dialog;
using Celbridge.Logging;
using Celbridge.Resources.Helpers;
using Microsoft.Extensions.Localization;

namespace Celbridge.WorkspaceUI.Commands;

public class CopyResourceToClipboardCommand : CommandBase, ICopyResourceToClipboardCommand
{
    public List<ResourceKey> SourceResources { get; set; } = new();
    public DataTransferMode TransferMode { get; set; }

    private readonly ILogger<CopyResourceToClipboardCommand> _logger;
    private readonly IStringLocalizer _stringLocalizer;
    private readonly IDialogService _dialogService;
    private readonly IWorkspaceWrapper _workspaceWrapper;
    private readonly IFileClipboard _fileClipboard;

    public CopyResourceToClipboardCommand(
        ILogger<CopyResourceToClipboardCommand> logger,
        IStringLocalizer stringLocalizer,
        IDialogService dialogService,
        IWorkspaceWrapper workspaceWrapper,
        IFileClipboard fileClipboard)
    {
        _logger = logger;
        _stringLocalizer = stringLocalizer;
        _dialogService = dialogService;
        _workspaceWrapper = workspaceWrapper;
        _fileClipboard = fileClipboard;
    }

    public override async Task<Result> ExecuteAsync()
    {
        if (SourceResources.Count == 0)
        {
            return Result.Ok();
        }

        // Check that the resources can be moved before cutting them. If the user pastes into another application, that
        // application moves the files, and Celbridge has no chance to stop it.
        if (TransferMode == DataTransferMode.Move)
        {
            var operations = _workspaceWrapper.WorkspaceService.ResourceService.Operations;
            var refusalReason = await PolicyDenialFormatter.FindRefusalReasonAsync(
                SourceResources,
                operations,
                _stringLocalizer);
            if (refusalReason is not null)
            {
                var cannotCutTitle = _stringLocalizer.GetString("ResourceTree_CannotCut");
                await _dialogService.ShowAlertDialogAsync(cannotCutTitle, refusalReason);

                return Result.Ok();
            }
        }

        var resourceFileSystem = _workspaceWrapper.WorkspaceService.ResourceService.FileSystem;
        var rootHandlerRegistry = _workspaceWrapper.WorkspaceService.ResourceService.RootHandlers;
        var files = new List<ClipboardFile>();

        foreach (var sourceResource in SourceResources)
        {
            var getResult = await resourceFileSystem.GetResourceItemAsync(sourceResource);
            if (getResult.IsFailure)
            {
                _logger.LogWarning($"Skipping resource '{sourceResource}' during clipboard copy: {getResult.DiagnosticReport}");
                continue;
            }
            var resourceItem = getResult.Value;

            var resolveResult = rootHandlerRegistry.ResolveResourcePath(sourceResource);
            if (resolveResult.IsFailure)
            {
                _logger.LogWarning($"Skipping resource '{sourceResource}' during clipboard copy: {resolveResult.DiagnosticReport}");
                continue;
            }

            files.Add(new ClipboardFile(resolveResult.Value, resourceItem.IsFolder));
        }

        if (files.Count == 0)
        {
            // Nothing to copy, treat it as a noop.
            return Result.Ok();
        }

        return await _fileClipboard.SetFilesAsync(files, TransferMode);
    }
}
