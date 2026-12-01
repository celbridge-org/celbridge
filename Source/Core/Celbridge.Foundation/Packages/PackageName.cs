namespace Celbridge.Packages;

/// <summary>
/// Validation rules for package names. The package name is the package's unique identifier, for example
/// "my-widget".
/// </summary>
public static class PackageName
{
    /// <summary>
    /// Returns true if the string is a well-formed package name: a NameIdentifier of at most
    /// PackageConstants.MaxNameLength characters.
    /// </summary>
    public static bool IsValid(string name)
    {
        return NameIdentifier.IsValid(name)
            && name.Length <= PackageConstants.MaxNameLength;
    }
}
