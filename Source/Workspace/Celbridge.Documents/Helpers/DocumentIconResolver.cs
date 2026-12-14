using Celbridge.Host;
using Celbridge.UserInterface;
using Celbridge.UserInterface.Helpers;

namespace Celbridge.Documents.Helpers;

/// <summary>
/// Finds the icon on a document's tab. The document's editor page receives the icon in its metadata.
/// </summary>
public static class DocumentIconResolver
{
    /// <summary>
    /// Returns the tab's icon for a file name, with the tab's color for the icon in each theme.
    /// Returns null when the tab shows the default file icon.
    /// </summary>
    public static DocumentIcon? Resolve(IIconService iconService, string fileName)
    {
        var iconDefinition = iconService.GetFileIconForFileName(fileName);
        if (iconDefinition == iconService.DefaultFileIcon)
        {
            return null;
        }

        var lightHex = IconColorLegibility.Normalize(iconDefinition.FontColor, darkBackground: false);
        var darkHex = IconColorLegibility.Normalize(iconDefinition.FontColor, darkBackground: true);

        return new DocumentIcon(iconDefinition.IconName, ToCssColor(lightHex), ToCssColor(darkHex));
    }

    // An icon color is "#RRGGBB" or "#AARRGGBB". CSS reads eight digits as "#RRGGBBAA", so the alpha moves to the end.
    private static string ToCssColor(string colorHex)
    {
        var digits = colorHex.TrimStart('#').ToLowerInvariant();
        if (digits.Length == 8)
        {
            var alpha = digits.Substring(0, 2);
            var rgb = digits.Substring(2);

            return $"#{rgb}{alpha}";
        }

        return $"#{digits}";
    }
}
