namespace Celbridge.UserInterface.Helpers;

/// <summary>
/// Finds a design token brush in the theme an element shows, for code that sets a brush itself. A lookup in the
/// application's resources answers to the application theme, which follows the operating system. Celbridge sets its
/// own theme on the window's root element, so the two themes can differ. Pass an element on screen, since a collapsed
/// element can report the application theme. The design tokens have no high contrast colors. Under high contrast, the
/// brush still comes from the element's light or dark theme. XAML elements on screen take their brushes from that
/// theme too.
/// </summary>
public static class DesignTokenBrushes
{
    private const string LightThemeKey = "Light";
    private const string DarkThemeKey = "Dark";

    /// <summary>
    /// Returns the brush with the key, from the element's theme. Throws when no theme dictionary has a brush with the
    /// key.
    /// </summary>
    public static Brush Get(FrameworkElement element, string key)
    {
        var themeKey = element.ActualTheme == ElementTheme.Dark ? DarkThemeKey : LightThemeKey;

        if (FindInThemeDictionaries(Application.Current.Resources, themeKey, key) is Brush brush)
        {
            return brush;
        }

        throw new InvalidOperationException($"No theme dictionary has a brush named '{key}'.");
    }

    // Searches in the order of WinUI's own lookup: a dictionary's theme dictionaries first, then its merged
    // dictionaries, the last merged first.
    private static object? FindInThemeDictionaries(ResourceDictionary dictionary, string themeKey, string key)
    {
        if (dictionary.ThemeDictionaries.TryGetValue(themeKey, out var themeDictionary)
            && themeDictionary is ResourceDictionary themeResources
            && themeResources.TryGetValue(key, out var resource))
        {
            return resource;
        }

        for (var index = dictionary.MergedDictionaries.Count - 1; index >= 0; index--)
        {
            var merged = FindInThemeDictionaries(dictionary.MergedDictionaries[index], themeKey, key);
            if (merged is not null)
            {
                return merged;
            }
        }

        return null;
    }
}
