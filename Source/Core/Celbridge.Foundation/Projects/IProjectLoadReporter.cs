using Celbridge.Dependencies;
using Celbridge.Reports;
using Celbridge.Workspace;

namespace Celbridge.Projects;

/// <summary>
/// A project load report that was written to disk: where it can be opened from, how serious its worst
/// finding is, and how many findings it holds.
/// </summary>
public record ProjectLoadReportSummary(
    ResourceKey Resource,
    ReportSeverity Severity,
    int IssueCount);

/// <summary>
/// Accumulates project-load state and writes it as a report document on flush.
/// </summary>
public interface IProjectLoadReporter
{
    /// <summary>
    /// The report the current load has written, as of its latest flush. Null until a flush for the current
    /// load succeeds.
    /// </summary>
    ProjectLoadReportSummary? WrittenReport { get; }

    /// <summary>
    /// Resets state for a fresh project load.
    /// </summary>
    void BeginLoad(string projectFilePath);

    /// <summary>
    /// Records the migration outcome and the user's upgrade-dialog decision.
    /// </summary>
    void RecordMigrationResult(MigrationResult result, bool userConfirmedUpgrade, bool userCancelledUpgrade);

    /// <summary>
    /// Records the project load outcome.
    /// </summary>
    void RecordLoadOutcome(bool loadSucceeded, Result? loadResult);

    /// <summary>
    /// Records config entries that were skipped or degraded. Several parts of a load validate their
    /// own entries, so each call adds to what the report will hold rather than replacing it.
    /// </summary>
    void RecordConfigEntryErrors(IReadOnlyList<ProjectConfigEntryError> entryErrors);

    /// <summary>
    /// Records the failure of a project file that did not load. The project then loads with an empty
    /// configuration.
    /// </summary>
    void RecordConfigLoadFailure(Result configLoadFailure);

    /// <summary>
    /// Records the causes of Safe Mode for a load that opens the project in Safe Mode.
    /// </summary>
    void RecordSafeModeCauses(IReadOnlyList<SafeModeCause> causes);

    /// <summary>
    /// Records a dependency that failed to install. The failure opens the project in Safe Mode.
    /// </summary>
    void RecordDependencyInstallFailure(DependencyInstallFailure failure);

    /// <summary>
    /// Records the package discovery outcome, including any load failures.
    /// </summary>
    void RecordPackageReport(PackageDiscoveryReport report);

    /// <summary>
    /// Writes the current state to disk. Returns a summary of the report written, or null on
    /// failure. Never throws.
    /// </summary>
    Task<ProjectLoadReportSummary?> FlushAsync();

    /// <summary>
    /// Writes the report of a load that was refused before it began, because of the project's version or a
    /// declined upgrade. A refused load leaves the current project open, so this call leaves the current load's
    /// state and WrittenReport unchanged. Never throws.
    /// </summary>
    Task WriteRefusedLoadReportAsync(string projectFilePath, MigrationResult migrationResult, bool userCancelledUpgrade);

    /// <summary>
    /// Writes the report of a load that failed before the project's version was checked. Leaves the current load's
    /// state and WrittenReport unchanged, because the current project stays open. Never throws.
    /// </summary>
    Task WriteRefusedLoadReportAsync(string projectFilePath, Result failure);
}
