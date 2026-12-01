namespace Celbridge.Packages;

/// <summary>
/// Discovery origin of a package. Determines whether file reads cross the
/// IResourceFileSystem gateway (Project) or stay on direct File.* IO (Bundled).
/// </summary>
public enum PackageOrigin
{
    /// <summary>
    /// First-party package shipped inside a Celbridge module DLL.
    /// </summary>
    Bundled,

    /// <summary>
    /// User package discovered under the project's packages/ folder.
    /// </summary>
    Project
}

/// <summary>
/// Sets whether Developer Tools reach a package's WebViews.
/// </summary>
public enum DeveloperToolsPolicy
{
    /// <summary>
    /// Developer Tools follow the user's Developer Tools setting.
    /// </summary>
    Allow,

    /// <summary>
    /// Keeps the browser developer tools, the tools script and the webview_* tools away from the package's
    /// WebViews, whatever the user's setting says.
    /// </summary>
    Block
}

/// <summary>
/// One entry of the package manifest's [[secrets]] list. The entry declares a secret for the user to enter.
/// </summary>
public sealed partial record SecretDeclaration
{
    /// <summary>
    /// The secret's name, a KeyIdentifier, for example "agent_api_key". A page reads the secret as a property of
    /// client.secrets.
    /// </summary>
    public string Key { get; init; } = string.Empty;

    /// <summary>
    /// The localization key of the secret's display name.
    /// </summary>
    public string DisplayName { get; init; } = string.Empty;

    /// <summary>
    /// The localization key of the text that tells the user what to enter and where to get it.
    /// </summary>
    public string Description { get; init; } = string.Empty;
}

/// <summary>
/// Package identity and hosting information.
/// Shared across all contributions from the same package.
/// </summary>
public partial record PackageInfo
{
    /// <summary>
    /// Unique name identifying the package (e.g., "my-widget"). Names that begin
    /// with the "celbridge." prefix are reserved for first-party packages shipped
    /// inside Celbridge module DLLs.
    /// </summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>
    /// Optional display name of the package (from the manifest's 'title' key).
    /// </summary>
    public string Title { get; init; } = string.Empty;

    /// <summary>
    /// Named secret values supplied by the module that bundles this package. Always empty for a project package.
    /// </summary>
    public IReadOnlyDictionary<string, string> Secrets { get; init; } = new Dictionary<string, string>();

    /// <summary>
    /// The package's declared secrets, from the manifest's [[secrets]] list.
    /// </summary>
    public IReadOnlyList<SecretDeclaration> SecretDeclarations { get; init; } = Array.Empty<SecretDeclaration>();

    /// <summary>
    /// Sets whether Developer Tools reach the package's WebViews.
    /// </summary>
    public DeveloperToolsPolicy DeveloperToolsPolicy { get; init; }

    /// <summary>
    /// Whether the package was discovered as a bundled (in-module) or project
    /// (project-tree) package.
    /// </summary>
    public PackageOrigin Origin { get; init; }

    /// <summary>
    /// The folder containing the package.
    /// </summary>
    public string PackageFolder { get; init; } = string.Empty;

    /// <summary>
    /// The package's own version, from the manifest's package-version, or SemanticVersion.Default when the
    /// manifest sets none.
    /// </summary>
    public SemanticVersion PackageVersion { get; init; } = SemanticVersion.Default;
}
