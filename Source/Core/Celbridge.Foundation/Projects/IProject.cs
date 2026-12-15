using Celbridge.Dependencies;

namespace Celbridge.Projects;

/// <summary>
/// Manages all project data for a Celbridge project.
/// </summary>
public interface IProject
{
    /// <summary>
    /// Returns the name of the project, which is the name of the project folder.
    /// </summary>
    string ProjectName { get; }

    /// <summary>
    /// Returns the path to the current loaded project file.
    /// </summary>
    string ProjectFilePath { get; }

    /// <summary>
    /// Returns the path to the folder containing the current loaded project file.
    /// </summary>
    string ProjectFolderPath { get; }

    /// <summary>
    /// Returns the path to the folder in the application data folder that contains this project's local data.
    /// The path doesn't change while the project is open, even if the project file is renamed.
    /// </summary>
    string ProjectDataFolderPath { get; }

    /// <summary>
    /// Gets the project configuration.
    /// </summary>
    public ProjectConfig Config { get; }

    /// <summary>
    /// True when the .celbridge file opened cleanly (migration succeeded and the config parsed). False
    /// when the project opened in a degraded state with an empty config, in which case the file is
    /// preserved for repair: the normalize-on-load write is suppressed so the unparsed content is not
    /// overwritten.
    /// </summary>
    bool ConfigIsHealthy { get; }

    /// <summary>
    /// The failure that made the config unhealthy, or null when it loaded cleanly. Carried whole rather
    /// than as a message, so a consumer chooses how much of the chain to show.
    /// </summary>
    Result? ConfigLoadFailure { get; }

    /// <summary>
    /// Gets the complete migration result from when the project was loaded.
    /// Contains the migration status, old/new versions, and operation result.
    /// </summary>
    MigrationResult MigrationResult { get; }

    /// <summary>
    /// True when the user trusts the project on this machine. An untrusted project opens in Safe Mode.
    /// </summary>
    bool IsTrusted { get; }

    /// <summary>
    /// The dependency that failed to install during the project's load. The value is null once every dependency is
    /// in place. A failed install opens the project in Safe Mode.
    /// </summary>
    DependencyInstallFailure? DependencyInstallFailure { get; }

    /// <summary>
    /// The resource key of this project's .celbridge file. The file sits at the project root.
    /// </summary>
    ResourceKey ProjectFileResource { get; }

    /// <summary>
    /// True when the resource is this project's .celbridge file.
    /// </summary>
    bool IsProjectFile(ResourceKey resource);
}
