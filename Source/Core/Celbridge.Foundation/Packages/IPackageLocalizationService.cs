namespace Celbridge.Packages;

/// <summary>
/// Manages localization data for packages.
/// </summary>
public interface IPackageLocalizationService
{
    /// <summary>
    /// Loads a package's localization strings from {package.PackageFolder}/localization/{locale}.json. A null
    /// locale means the current UI culture. A package with no file for the locale gets the strings from
    /// "en.json". A package with neither file gets an empty dictionary.
    /// </summary>
    IPackageStrings LoadStrings(PackageInfo package, string? locale = null);
}
