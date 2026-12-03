namespace Celbridge.Packages;

/// <summary>
/// Describes a bundled package contributed by a module.
/// Bundled packages use ids under the reserved "celbridge." namespace.
/// </summary>
public sealed record BundledPackageDescriptor
{
    /// <summary>
    /// Absolute path to the folder containing the package's package.toml.
    /// </summary>
    public string Folder { get; init; } = string.Empty;

    /// <summary>
    /// Named secrets (e.g. license keys) supplied from the module's compiled source code.
    /// </summary>
    public IReadOnlyDictionary<string, string> Secrets { get; init; } = new Dictionary<string, string>();

    /// <summary>
    /// Sets whether Developer Tools reach the package's WebViews. The package blocks Developer Tools when
    /// either this policy or the package manifest asks for the block.
    /// </summary>
    public DeveloperToolsPolicy DeveloperToolsPolicy { get; init; }
}
