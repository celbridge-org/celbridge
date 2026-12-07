using Celbridge.Logging;
using Microsoft.UI.Windowing;
using Windows.Graphics;

namespace Celbridge.UserInterface.Platform;

/// <summary>
/// Reads and sets the application window's bounds, and places a window that has no usable saved bounds. On macOS
/// the AppWindow's move and resize have no effect. The native window stays at AppKit's creation size, in the
/// corner of the screen. macOS therefore works on the native window's frame in points. Every other head works on
/// the AppWindow, and keeps the placement the system gives a new window.
/// </summary>
internal sealed class WindowPlacement : IWindowPlacement
{
    private readonly ILogger<WindowPlacement> _logger;

    public WindowPlacement(ILogger<WindowPlacement> logger)
    {
        _logger = logger;
    }

    public bool HasMaximizedState => !OperatingSystem.IsMacOS();

    public RectInt32 GetBounds(AppWindow appWindow)
    {
        if (OperatingSystem.IsMacOS()
            && MacOSWindowInterop.TryGetMainWindowFrame(out var frame))
        {
            return frame;
        }

        return new RectInt32
        {
            X = appWindow.Position.X,
            Y = appWindow.Position.Y,
            Width = appWindow.Size.Width,
            Height = appWindow.Size.Height
        };
    }

    public void Restore(AppWindow appWindow, RectInt32 bounds)
    {
        if (!TryGetWorkAreas(out var workAreas))
        {
            _logger.LogDebug("Could not read the screens' work areas; keeping the system's window placement");
            return;
        }

        // Saved bounds can be larger than the screen, or lie partly off the screen. A window that crosses the
        // screen's edge can hide the caption buttons and the window edges the user resizes by.
        var border = ReadFrameBorder(appWindow);
        var frame = WindowPlacementPolicy.FitInWorkArea(bounds, workAreas, border);
        if (OperatingSystem.IsMacOS())
        {
            MacOSWindowInterop.SetMainWindowFrame(frame);
        }
        else
        {
            appWindow.MoveAndResize(frame);
        }

        LogPlacement("Restored", frame);
    }

    public void ApplyDefault(AppWindow appWindow, SizeInt32 minimumSize)
    {
        if (!OperatingSystem.IsMacOS())
        {
            return;
        }

        if (!MacOSWindowInterop.TryGetMainWindowWorkArea(out var workArea))
        {
            _logger.LogDebug("Could not read the screen's work area; keeping the system's window placement");
            return;
        }

        var frame = WindowPlacementPolicy.ComposeDefaultBounds(workArea, minimumSize);
        MacOSWindowInterop.SetMainWindowFrame(frame);
        LogPlacement("Placed", frame);
    }

    public void RefreshContentSize(AppWindow appWindow)
    {
        if (!OperatingSystem.IsMacOS()
            || !MacOSWindowInterop.TryGetMainWindowFrame(out var frame))
        {
            return;
        }

        // The content follows the window only when the window's size changes, so the frame is set one point
        // shorter and then set back.
        var shorterFrame = frame;
        shorterFrame.Height -= 1;
        MacOSWindowInterop.SetMainWindowFrame(shorterFrame);
        MacOSWindowInterop.SetMainWindowFrame(frame);
    }

    private bool TryGetWorkAreas(out IReadOnlyList<RectInt32> workAreas)
    {
        if (OperatingSystem.IsMacOS())
        {
            return MacOSWindowInterop.TryGetWorkAreas(out workAreas);
        }

        try
        {
            workAreas = DisplayWorkAreas.ReadAll();
            return workAreas.Count > 0;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Exception occurred while reading the display areas");
            workAreas = [];
            return false;
        }
    }

    private FrameBorder ReadFrameBorder(AppWindow appWindow)
    {
        // A macOS window has no invisible border.
        if (OperatingSystem.IsMacOS())
        {
            return FrameBorder.None;
        }

        try
        {
            if (WindowsFrameBorder.TryRead(appWindow, out var border))
            {
                return border;
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Exception occurred while reading the window's frame border");
            return FrameBorder.None;
        }

        _logger.LogDebug("Could not read the window's frame border; fitting the window's bounds instead");
        return FrameBorder.None;
    }

    private void LogPlacement(string verb, RectInt32 frame)
    {
        _logger.LogDebug(
            "{Verb} the window at ({X},{Y},{Width},{Height})",
            verb,
            frame.X,
            frame.Y,
            frame.Width,
            frame.Height);
    }
}
