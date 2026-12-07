using Windows.Graphics;

namespace Celbridge.UserInterface.Helpers;

/// <summary>
/// The invisible resize border on each side of a window's visible frame. Windows counts the border as part of the
/// window's bounds. On a platform where the window's bounds are the visible frame, the border is zero on every side.
/// </summary>
internal readonly record struct FrameBorder(int Left, int Top, int Right, int Bottom)
{
    public static readonly FrameBorder None = new(0, 0, 0, 0);
}

/// <summary>
/// Rules for placing the application window. The rules decide whether a saved placement is usable and how saved
/// bounds fit a work area. The rules also place a window that has no saved placement.
/// </summary>
internal static class WindowPlacementPolicy
{
    private const int TitleBarHeight = 40;

    // A window with no saved placement takes this share of the work area's width and height.
    private const double DefaultSizeFraction = 0.8;

    // Enough of the title bar must land on a screen for the user to see the window and drag it back. A
    // window nudged just past a screen edge still intersects that screen by a few pixels, which reads as
    // visible to a bare intersection test but leaves nothing on screen to grab.
    private const int MinimumVisibleTitleBarWidth = 120;
    private const int MinimumVisibleTitleBarHeight = 20;

    /// <summary>
    /// The title bar strip along the top of the given window bounds.
    /// </summary>
    public static RectInt32 GetTitleBarStrip(RectInt32 windowBounds)
    {
        return new RectInt32
        {
            X = windowBounds.X,
            Y = windowBounds.Y,
            Width = windowBounds.Width,
            Height = TitleBarHeight
        };
    }

    /// <summary>
    /// Whether enough of the title bar strip falls inside the given screen area for the window to be
    /// seen and dragged.
    /// </summary>
    public static bool IsTitleBarUsable(RectInt32 titleBarStrip, RectInt32 screenArea)
    {
        return titleBarStrip.OverlapsAtLeast(
            screenArea,
            MinimumVisibleTitleBarWidth,
            MinimumVisibleTitleBarHeight);
    }

    /// <summary>
    /// Returns the bounds of a window with no saved placement. The window is centred in the work area, at a set
    /// share of the work area's size. The size stays between the minimum size and the work area's size. The
    /// bounds use the work area's origin, top-left or bottom-left, since centring is the same in both.
    /// </summary>
    public static RectInt32 ComposeDefaultBounds(RectInt32 workArea, SizeInt32 minimumSize)
    {
        int width = FitDefaultLength(workArea.Width, minimumSize.Width);
        int height = FitDefaultLength(workArea.Height, minimumSize.Height);

        return new RectInt32
        {
            X = workArea.X + (workArea.Width - width) / 2,
            Y = workArea.Y + (workArea.Height - height) / 2,
            Width = width,
            Height = height
        };
    }

    /// <summary>
    /// Returns saved bounds moved and shrunk so that the window's visible frame fits inside one work area. That work
    /// area is the one the visible frame overlaps most, or the first one when the overlaps are equal. The visible
    /// frame is the bounds less the invisible border.
    /// </summary>
    public static RectInt32 FitInWorkArea(RectInt32 bounds, IReadOnlyList<RectInt32> workAreas, FrameBorder border)
    {
        var visibleFrame = RemoveBorder(bounds, border);

        var workArea = workAreas
            .OrderByDescending(area => OverlapArea(visibleFrame, area))
            .First();

        int width = Math.Min(visibleFrame.Width, workArea.Width);
        int height = Math.Min(visibleFrame.Height, workArea.Height);

        var fittedFrame = new RectInt32
        {
            X = Math.Clamp(visibleFrame.X, workArea.X, workArea.X + workArea.Width - width),
            Y = Math.Clamp(visibleFrame.Y, workArea.Y, workArea.Y + workArea.Height - height),
            Width = width,
            Height = height
        };

        return AddBorder(fittedFrame, border);
    }

    private static RectInt32 RemoveBorder(RectInt32 bounds, FrameBorder border)
    {
        return new RectInt32
        {
            X = bounds.X + border.Left,
            Y = bounds.Y + border.Top,
            Width = bounds.Width - border.Left - border.Right,
            Height = bounds.Height - border.Top - border.Bottom
        };
    }

    private static RectInt32 AddBorder(RectInt32 frame, FrameBorder border)
    {
        return new RectInt32
        {
            X = frame.X - border.Left,
            Y = frame.Y - border.Top,
            Width = frame.Width + border.Left + border.Right,
            Height = frame.Height + border.Top + border.Bottom
        };
    }

    private static long OverlapArea(RectInt32 first, RectInt32 second)
    {
        long width = Math.Min(first.X + first.Width, second.X + second.Width) - Math.Max(first.X, second.X);
        long height = Math.Min(first.Y + first.Height, second.Y + second.Height) - Math.Max(first.Y, second.Y);
        return Math.Max(width, 0) * Math.Max(height, 0);
    }

    private static int FitDefaultLength(int available, int minimum)
    {
        int preferred = (int)Math.Round(available * DefaultSizeFraction);
        return Math.Min(Math.Max(preferred, minimum), available);
    }
}
