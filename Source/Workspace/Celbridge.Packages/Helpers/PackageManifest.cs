using Tomlyn.Serialization;

namespace Celbridge.Packages.Helpers;

/// <summary>
/// The [package] section of a package manifest, identifying the package.
/// </summary>
internal sealed partial record ManifestPackageSection
{
    // The package's unique identifier. The "celbridge-" prefix is reserved for packages bundled with the
    // app.
    public string? Name { get; init; }

    // Localization key naming the product, shown in Project Settings.
    public string? Title { get; init; }

    // The package's own version, in the three-part form. A manifest that sets none is the default version.
    public string? PackageVersion { get; init; }

    // "allow" or "block". A manifest that sets neither allows Developer Tools.
    public string? DeveloperTools { get; init; }

    [TomlExtensionData]
    public Dictionary<string, object?> UnknownKeys { get; init; } = new();
}

/// <summary>
/// One [[secrets]] entry. The entry declares a secret for the user to enter. Its display-name and
/// description are localization keys.
/// </summary>
internal sealed partial record ManifestSecretEntry
{
    public string? Key { get; init; }
    public string? DisplayName { get; init; }
    public string? Description { get; init; }

    [TomlExtensionData]
    public Dictionary<string, object?> UnknownKeys { get; init; } = new();
}

/// <summary>
/// The [contributes] section of a package manifest, listing what the package adds to a workspace.
/// </summary>
internal sealed record ManifestContributesSection
{
    // Package-relative paths to the editor manifests the package provides, each named with a stem so
    // that "editor.toml" alone is not one.
    public List<string>? Editors { get; init; }

    [TomlExtensionData]
    public Dictionary<string, object?> UnknownKeys { get; init; } = new();
}

/// <summary>
/// The shape of a package manifest (package.toml), deserialized by Tomlyn. The property names are the
/// manifest's known keys, and every other key lands in an UnknownKeys bag rather than being dropped.
/// </summary>
internal sealed record PackageManifest
{
    public ManifestPackageSection? Package { get; init; }
    public ManifestContributesSection? Contributes { get; init; }
    public List<ManifestSecretEntry> Secrets { get; init; } = new();

    [TomlExtensionData]
    public Dictionary<string, object?> UnknownKeys { get; init; } = new();
}
