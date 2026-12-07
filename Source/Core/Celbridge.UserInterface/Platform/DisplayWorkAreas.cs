using Microsoft.UI.Windowing;
using Windows.Graphics;

namespace Celbridge.UserInterface.Platform;

/// <summary>
/// Reads the work area of each connected display through DisplayArea. Only the packaged WinAppSDK head supports
/// DisplayArea.
/// </summary>
internal static class DisplayWorkAreas
{
    /// <summary>
    /// Returns the work area of each connected display, in physical pixels. The list is empty when no display
    /// reports one.
    /// </summary>
    public static IReadOnlyList<RectInt32> ReadAll()
    {
        var workAreas = new List<RectInt32>();

        var displayAreas = DisplayArea.FindAll();
        if (displayAreas is null)
        {
            return workAreas;
        }

        // The loop indexes the list, since a foreach over it can throw the exception described at
        // https://github.com/microsoft/microsoft-ui-xaml/issues/6454#issuecomment-2188377618
        for (int i = 0; i < displayAreas.Count; i++)
        {
            var displayArea = displayAreas[i];
            if (displayArea is not null)
            {
                workAreas.Add(displayArea.WorkArea);
            }
        }

        return workAreas;
    }
}
