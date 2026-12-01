namespace Celbridge.Packages;

/// <summary>
/// Sent when the package service has finished discovering and initializing all packages.
/// </summary>
public record PackagesInitializedMessage();

/// <summary>
/// Sent when a value in the project secret store changes for the named package.
/// </summary>
public record ProjectSecretsChangedMessage(string PackageName);
