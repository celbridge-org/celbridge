namespace Celbridge.Packages;

/// <summary>
/// One package's localization strings. IPackageLocalizationService.LoadStrings loads them.
/// </summary>
public interface IPackageStrings
{
    /// <summary>
    /// Resolves a manifest string to display text. A string that is a localization key with an entry gives the
    /// localized text. Any other string comes back unchanged, so a plain display value shows as written.
    /// </summary>
    string Resolve(string value);
}
