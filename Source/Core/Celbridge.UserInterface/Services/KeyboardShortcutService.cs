using Celbridge.Commands;
using Celbridge.Dialog;
using Celbridge.WebHost;
using Celbridge.Workspace;
using Windows.System;

namespace Celbridge.UserInterface.Services;

/// <summary>
/// Handles the keyboard shortcuts no focused surface owns, from both WinUI controls and WebView2-hosted
/// content.
/// </summary>
public class KeyboardShortcutService : IKeyboardShortcutService
{
    /// <summary>
    /// The = key of the main keyboard row. VirtualKey has no name for the key, so the value is Win32's
    /// VK_OEM_PLUS code.
    /// </summary>
    public const VirtualKey OemPlus = (VirtualKey)187;

    /// <summary>
    /// The - key of the main keyboard row. VirtualKey has no name for the key, so the value is Win32's
    /// VK_OEM_MINUS code.
    /// </summary>
    public const VirtualKey OemMinus = (VirtualKey)189;

    private readonly IMessengerService _messengerService;
    private readonly ICommandService _commandService;
    private readonly IWorkspaceWrapper _workspaceWrapper;
    private readonly IDialogService _dialogService;

    public KeyboardShortcutService(
        IMessengerService messengerService,
        ICommandService commandService,
        IWorkspaceWrapper workspaceWrapper,
        IDialogService dialogService)
    {
        _messengerService = messengerService;
        _commandService = commandService;
        _workspaceWrapper = workspaceWrapper;
        _dialogService = dialogService;
    }

    public bool HandleShortcut(VirtualKey key, bool control, bool shift, bool alt)
    {
        // Every shortcut here is a chord, so an unmodified key cannot match one. Characters typed into a
        // hosted editor reach this method as managed key events.
        if (!control
            && !shift
            && !alt)
        {
            return false;
        }

        // All platforms close all documents shortcut: Ctrl+Shift+W
        if (control && shift && key == VirtualKey.W)
        {
            var message = new CloseAllDocumentsRequestedMessage();
            _messengerService.Send(message);
            return true;
        }

        // All platforms close active document shortcut: Ctrl+W
        if (control && key == VirtualKey.W)
        {
            var message = new CloseActiveDocumentRequestedMessage();
            _messengerService.Send(message);
            return true;
        }

        // Document zoom: Ctrl with +, - or 0. The + key is = with Shift on most keyboards, so Shift is ignored.
        // Documents only exist in a workspace. The command queue waits while a dialog is open, so a zoom
        // requested then would only take effect after the dialog closes.
        if (control
            && !alt
            && _workspaceWrapper.IsWorkspaceLoaded
            && !_dialogService.IsDialogOpen)
        {
            DocumentZoomChange? zoomChange = key switch
            {
                OemPlus or VirtualKey.Add => DocumentZoomChange.ZoomIn,
                OemMinus or VirtualKey.Subtract => DocumentZoomChange.ZoomOut,
                VirtualKey.Number0 or VirtualKey.NumberPad0 => DocumentZoomChange.Reset,
                _ => null
            };

            if (zoomChange is not null)
            {
                _commandService.Execute<ISetDocumentZoomCommand>(command =>
                {
                    command.Change = zoomChange.Value;
                });
                return true;
            }
        }

        return false;
    }

    public bool HandleShortcut(string key, bool control, bool shift, bool alt)
    {
        var virtualKey = key switch
        {
            "w" or "W" => VirtualKey.W,
            "=" or "+" => OemPlus,
            "-" => OemMinus,
            "0" => VirtualKey.Number0,
            _ => VirtualKey.None
        };

        if (virtualKey == VirtualKey.None)
        {
            return false;
        }

        return HandleShortcut(virtualKey, control, shift, alt);
    }
}
