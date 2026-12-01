namespace Celbridge.UserInterface.Helpers;

/// <summary>
/// Finds a design token brush in the theme an element shows, for code that sets a brush itself. A lookup in the
/// application's resources answers to the application theme, which follows the operating system. Celbridge sets its
/// own theme on the window's root element, so the two themes can differ. Pass an element on screen, since a collapsed
/// element can report the application theme.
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
        if (FindResource(element, key) is Brush brush)
        {
            return brush;
        }

        throw new InvalidOperationException($"No theme dictionary has a brush named '{key}'.");
    }

    private static object? FindResource(FrameworkElement element, string key)
    {
        var resources = Application.Current.Resources;

        // Under high contrast, the application's own lookup reaches the system's high contrast colors.
        if (IsHighContrast())
        {
            if (resources.TryGetValue(key, out var resource))
            {
                return resource;
            }

            return null;
        }

        var themeKey = element.ActualTheme == ElementTheme.Dark ? DarkThemeKey : LightThemeKey;

        return FindInThemeDictionaries(resources, themeKey, key);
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

    private static bool IsHighContrast()
    {
#if WINDOWS
        var accessibilitySettings = new Windows.UI.ViewManagement.AccessibilitySettings();

        return accessibilitySettings.HighContrast;
#else
        return false;
#endif
    }
}
