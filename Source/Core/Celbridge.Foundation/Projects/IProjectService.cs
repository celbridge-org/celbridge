using Celbridge.Dependencies;
using Celbridge.Packages;

namespace Celbridge.Projects;

/// <summary>
/// Says where a folder's project file is. If the folder doesn't have a project file yet, Exists is false and
/// ProjectFilePath is where to create one.
/// </summary>
public record ProjectFileLocation(string ProjectFilePath, bool Exists);

/// <summary>
/// Provides services for managing projects.
/// </summary>
public interface IProjectService
{
    /// <summary>
    /// Returns the current loaded project.
    /// </summary>
    IProject? CurrentProject { get; }

    /// <summary>
    /// Check if a new project config is valid.
    /// </summary>
    Result ValidateNewProjectConfig(NewProjectConfig config);

    /// <summary>
    /// Creates a new project from the config's template. Fails without changing the project folder if it already
    /// contains a project file, or anything with the same name as one of the template's files.
    /// </summary>
    Task<Result> CreateProjectAsync(NewProjectConfig config);

    /// <summary>
    /// Finds the project file in an existing folder. Subfolders are not searched. A project takes the name of its
    /// folder. The root of a drive or a network share has no name, so the call fails there. The call also fails if the
    /// folder contains several .celbridge files and none of them is named project.celbridge.
    /// </summary>
    Task<Result<ProjectFileLocation>> FindProjectFileAsync(string folderPath);

    /// <summary>
    /// Load the project file at the specified path.
    /// The migrationResult should be obtained from ProjectLoader before calling this method. isTrusted says
    /// whether the project opens trusted.
    /// </summary>
    Task<Result<IProject>> LoadProjectAsync(string projectFilePath, MigrationResult migrationResult, bool isTrusted);

    /// <summary>
    /// Records a failed install of a dependency on the current project. The project then opens in Safe Mode.
    /// </summary>
    void RecordDependencyInstallFailure(DependencyInstallFailure failure);

    /// <summary>
    /// Returns true when the user trusts the project at the given path on this machine. The project data folder
    /// records the trust.
    /// </summary>
    Task<bool> IsTrustedAsync(string projectFilePath);

    /// <summary>
    /// Records that the user trusts the project at the given path on this machine. The trust stays.
    /// </summary>
    Task<Result> TrustProjectAsync(string projectFilePath);

    /// <summary>
    /// From this call on, the instance treats every project it opens as trusted. Nothing records the trust. Only a
    /// Debug build supports the call. In a release build, the call throws NotSupportedException.
    /// </summary>
    void AssumeTrusted();

    /// <summary>
    /// Reconciles the current project's config against the discovered editor contributions and returns
    /// the resolved active set plus the normalized config. Null when no project is loaded. When
    /// persistNormalizedConfig is set, the normalized config is also written back to the project file,
    /// unless the load was unhealthy or carried recoverable entry errors.
    /// </summary>
    Task<ProjectConfigReconcileResult?> ReconcileConfigAsync(
        IReadOnlyList<EditorContribution> discoveredContributions,
        bool persistNormalizedConfig);

    /// <summary>
    /// Clears the CurrentProject reference without disposing it.
    /// The caller is responsible for disposing the project.
    /// </summary>
    void ClearCurrentProject();

    /// <summary>
    /// Returns the recent projects that still exist on disk, most recently opened first. Leaves out a project at
    /// the root of a drive or a network share, because that folder has no name. Excluding the current project suits
    /// menus that list the open project separately.
    /// </summary>
    List<RecentProject> GetRecentProjects(bool excludeCurrentProject);

    /// <summary>
    /// Replaces the path of a project file in the recent projects list, and removes any other entry for the new path.
    /// Does nothing when the list has no entry for the old path.
    /// </summary>
    void ReplaceRecentProject(string oldProjectFilePath, string newProjectFilePath);

    /// <summary>
    /// Clears the list of recently opened projects.
    /// </summary>
    void ClearRecentProjects();
}
