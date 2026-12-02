namespace Celbridge.Packages;

/// <summary>
/// One package's localization strings, read from one of the package's localization files.
/// </summary>
internal sealed class PackageStrings : IPackageStrings
{
    /// <summary>
    /// The strings of a package with no localization file. Each value resolves to itself.
    /// </summary>
    public static PackageStrings Empty { get; } = new(new Dictionary<string, string>());

    private readonly IReadOnlyDictionary<string, string> _strings;

    public PackageStrings(IReadOnlyDictionary<string, string> strings)
    {
        _strings = strings;
    }

    public string Resolve(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return value;
        }

        if (_strings.TryGetValue(value, out var localized))
        {
            return localized;
        }

        return value;
    }
}
