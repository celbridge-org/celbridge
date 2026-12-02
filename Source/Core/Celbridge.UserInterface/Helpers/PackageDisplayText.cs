namespace Celbridge.UserInterface.Helpers;

/// <summary>
/// Makes display text for a package or contribution that has no display name in its manifest. When the manifest
/// declares a display name, IPackageStrings resolves it.
/// </summary>
public static class PackageDisplayText
{
    /// <summary>
    /// Title-cases a kebab-case or dotted identifier into display words (e.g. "note-editor" becomes
    /// "Note Editor").
    /// </summary>
    public static string Humanize(string identifier)
    {
        var words = identifier
            .Split('-', '.')
            .Where(word => word.Length > 0)
            .Select(word => char.ToUpperInvariant(word[0]) + word[1..]);

        return string.Join(" ", words);
    }
}
