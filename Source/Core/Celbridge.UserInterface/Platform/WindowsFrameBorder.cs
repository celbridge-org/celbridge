using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.UI.Windowing;

namespace Celbridge.UserInterface.Platform;

/// <summary>
/// Reads the invisible resize border around a window's visible frame on Windows. The desktop window manager reports
/// the visible frame, and the border is the difference between the window's bounds and that frame. The window
/// manager reports the visible frame even before the window first shows.
/// </summary>
internal static class WindowsFrameBorder
{
    private const int ExtendedFrameBoundsAttribute = 9;

    /// <summary>
    /// Reads the window's invisible border, in physical pixels. Returns false when the window manager doesn't report
    /// the window's visible frame.
    /// </summary>
    public static bool TryRead(AppWindow appWindow, out FrameBorder border)
    {
        border = FrameBorder.None;

        var window = Win32Interop.GetWindowFromWindowId(appWindow.Id);
        if (window == IntPtr.Zero)
        {
            return false;
        }

        if (!GetWindowRect(window, out var bounds))
        {
            return false;
        }

        int result = DwmGetWindowAttribute(window, ExtendedFrameBoundsAttribute, out var frame, Marshal.SizeOf<RECT>());
        if (result != 0)
        {
            return false;
        }

        var readBorder = new FrameBorder(
            frame.Left - bounds.Left,
            frame.Top - bounds.Top,
            bounds.Right - frame.Right,
            bounds.Bottom - frame.Bottom);

        // The visible frame always lies inside the window's bounds. A negative side therefore means a bad reading.
        if (readBorder.Left < 0
            || readBorder.Top < 0
            || readBorder.Right < 0
            || readBorder.Bottom < 0)
        {
            return false;
        }

        border = readBorder;
        return true;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr window, out RECT rect);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out RECT value, int size);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }
}
