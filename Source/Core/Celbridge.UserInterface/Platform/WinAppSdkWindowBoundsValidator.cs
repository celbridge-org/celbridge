using Celbridge.Logging;
using Windows.Graphics;

namespace Celbridge.UserInterface.Platform;

/// <summary>
/// Window bounds validator for the packaged WinAppSDK head, where DisplayArea reports the connected
/// displays. A saved placement is accepted when the title-bar strip intersects any display's work area.
/// </summary>
public sealed class WinAppSdkWindowBoundsValidator : IWindowBoundsValidator
{
    private readonly ILogger<WinAppSdkWindowBoundsValidator> _logger;

    public WinAppSdkWindowBoundsValidator(ILogger<WinAppSdkWindowBoundsValidator> logger)
    {
        _logger = logger;
    }

    public bool IsTitleBarVisible(RectInt32 windowBounds)
    {
        try
        {
            var titleBarRect = WindowPlacementPolicy.GetTitleBarStrip(windowBounds);

            var workAreas = DisplayWorkAreas.ReadAll();
            return workAreas.Any(workArea => WindowPlacementPolicy.IsTitleBarUsable(titleBarRect, workArea));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Exception occurred while checking display areas");
            return false;
        }
    }
}
