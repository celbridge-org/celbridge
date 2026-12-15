using Celbridge.Dependencies;
using Celbridge.Localization;
using Celbridge.Logging;
using Celbridge.Packages;
using Celbridge.Reports;
using Celbridge.Utilities;
using Celbridge.Workspace;

namespace Celbridge.Projects.Services;

/// <summary>
/// In-memory accumulator of project-load state, written out as a report document on flush.
/// </summary>
internal sealed class ProjectLoadReporter : IProjectLoadReporter
{
    /// <summary>
    /// Identifies every report this reporter writes.
    /// </summary>
    public const string ReportId = "project-load";

    // A project with pathological numbers of findings would otherwise produce a report too large to
    // read or open.
    private readonly IReportWriter _reportWriter;
    private readonly ILogger<ProjectLoadReporter> _logger;
    private readonly ILocalizerService _localizerService;
    private readonly IProjectDataFolderService _projectDataFolderService;

    private string _projectFilePath = string.Empty;
    private DateTimeOffset? _loadStartedAt;
    private DateTimeOffset? _loadCompletedAt;
    private MigrationResult? _migrationResult;
    private bool _userConfirmedUpgrade;
    private bool _userCancelledUpgrade;
    private bool _loadSucceeded;
    private Result? _loadResult;
    private readonly List<ProjectConfigEntryError> _configEntryErrors = new();
    private Result? _configLoadFailure;
    private readonly List<SafeModeCause> _safeModeCauses = new();
    private DependencyInstallFailure? _dependencyInstallFailure;
    private PackageDiscoveryReport? _packageReport;

    public ProjectLoadReportSummary? WrittenReport { get; private set; }

    public ProjectLoadReporter(
        IReportWriter reportWriter,
        ILogger<ProjectLoadReporter> logger,
        ILocalizerService localizerService,
        IProjectDataFolderService projectDataFolderService)
    {
        _reportWriter = reportWriter;
        _logger = logger;
        _localizerService = localizerService;
        _projectDataFolderService = projectDataFolderService;
    }

    public void BeginLoad(string projectFilePath)
    {
        _projectFilePath = projectFilePath;
        _loadStartedAt = DateTimeOffset.UtcNow;
        _loadCompletedAt = null;
        _migrationResult = null;
        _userConfirmedUpgrade = false;
        _userCancelledUpgrade = false;
        _loadSucceeded = false;
        _loadResult = null;
        _configEntryErrors.Clear();
        _configLoadFailure = null;
        _safeModeCauses.Clear();
        _dependencyInstallFailure = null;
        _packageReport = null;
        WrittenReport = null;
    }

    public void RecordMigrationResult(MigrationResult result, bool userConfirmedUpgrade, bool userCancelledUpgrade)
    {
        _migrationResult = result;
        _userConfirmedUpgrade = userConfirmedUpgrade;
        _userCancelledUpgrade = userCancelledUpgrade;
    }

    public void RecordLoadOutcome(bool loadSucceeded, Result? loadResult)
    {
        _loadSucceeded = loadSucceeded;
        _loadResult = loadResult;
        _loadCompletedAt = DateTimeOffset.UtcNow;
    }

    public void RecordConfigEntryErrors(IReadOnlyList<ProjectConfigEntryError> entryErrors)
    {
        _configEntryErrors.AddRange(entryErrors);
    }

    public void RecordConfigLoadFailure(Result configLoadFailure)
    {
        _configLoadFailure = configLoadFailure;
    }

    public void RecordSafeModeCauses(IReadOnlyList<SafeModeCause> causes)
    {
        _safeModeCauses.Clear();
        _safeModeCauses.AddRange(causes);
    }

    public void RecordDependencyInstallFailure(DependencyInstallFailure failure)
    {
        _dependencyInstallFailure = failure;
    }

    public void RecordPackageReport(PackageDiscoveryReport report)
    {
        _packageReport = report;
    }

    public async Task<ProjectLoadReportSummary?> FlushAsync()
    {
        if (string.IsNullOrEmpty(_projectFilePath))
        {
            return null;
        }

        try
        {
            var report = BuildReport();

            // The data folder depends only on the project folder's path, so a load that fails before the project
            // exists still writes its report to the project's data folder.
            var dataFolderResult = await _projectDataFolderService.EnsureDataFolderAsync(_projectFilePath);
            if (dataFolderResult.IsFailure)
            {
                _logger.LogWarning(dataFolderResult, $"Failed to write project load report for: '{_projectFilePath}'");
                return null;
            }
            var projectDataFolderPath = dataFolderResult.Value;

            var writeResult = await ReportLocation.WriteReportAsync(_reportWriter, report, projectDataFolderPath);
            if (writeResult.IsFailure)
            {
                _logger.LogWarning(writeResult, $"Failed to write project load report for: '{_projectFilePath}'");
                return null;
            }

            var reportResource = writeResult.Value;
            var issueCount = CountIssues(report.Sections);

            // A later flush that fails leaves this in place: every flush during a load writes the same file, so
            // the report it names is still there to open.
            var reportSummary = new ProjectLoadReportSummary(reportResource, report.Severity, issueCount);
            WrittenReport = reportSummary;

            return reportSummary;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, $"Failed to write project load report for: '{_projectFilePath}'");
            return null;
        }
    }

    public async Task WriteRefusedLoadReportAsync(string projectFilePath, MigrationResult migrationResult, bool userCancelledUpgrade)
    {
        var refusedLoadReporter = BeginRefusedLoad(projectFilePath);
        refusedLoadReporter.RecordMigrationResult(migrationResult, userConfirmedUpgrade: false, userCancelledUpgrade);
        refusedLoadReporter.RecordLoadOutcome(loadSucceeded: false, loadResult: null);

        await refusedLoadReporter.FlushAsync();
    }

    public async Task WriteRefusedLoadReportAsync(string projectFilePath, Result failure)
    {
        var refusedLoadReporter = BeginRefusedLoad(projectFilePath);
        refusedLoadReporter.RecordLoadOutcome(loadSucceeded: false, failure);

        await refusedLoadReporter.FlushAsync();
    }

    // Uses a separate reporter for the refused load, to avoid overwriting the state of the current project's load.
    private ProjectLoadReporter BeginRefusedLoad(string projectFilePath)
    {
        var refusedLoadReporter = new ProjectLoadReporter(_reportWriter, _logger, _localizerService, _projectDataFolderService);
        refusedLoadReporter.BeginLoad(projectFilePath);

        return refusedLoadReporter;
    }

    private ReportDocument BuildReport()
    {
        var sections = new List<ReportSection>
        {
            BuildSummarySection()
        };

        var loadIssuesSection = BuildLoadIssuesSection();
        if (loadIssuesSection is not null)
        {
            sections.Add(loadIssuesSection);
        }

        var configurationSection = BuildConfigurationSection();
        if (configurationSection is not null)
        {
            sections.Add(configurationSection);
        }

        var packagesSection = BuildPackagesSection();
        if (packagesSection is not null)
        {
            sections.Add(packagesSection);
        }

        var severity = ResolveWorstSeverity(sections);
        var summary = ComposeSummaryLine(severity, sections);

        // Stamped with the start of the load rather than the moment of writing, so every flush during a
        // load addresses the same file and one load leaves one report behind.
        var generatedAt = _loadStartedAt ?? DateTimeOffset.UtcNow;

        return new ReportDocument(
            ReportId,
            _localizerService.GetString("Report_ProjectLoad_Title"),
            generatedAt,
            severity,
            summary,
            sections);
    }

    private ReportSection BuildSummarySection()
    {
        var items = new List<ReportItem>();

        var nameResult = ProjectFileHelper.GetProjectName(_projectFilePath);
        if (nameResult.IsSuccess)
        {
            items.Add(CreateFact("Report_ProjectLoad_Fact_Project", nameResult.Value));
        }

        if (_packageReport is PackageDiscoveryReport packageReport)
        {
            var packageCounts = _localizerService.GetString(
                "Report_ProjectLoad_Fact_PackagesLoadedValue",
                packageReport.BundledPackageCount,
                packageReport.ProjectPackageCount);

            items.Add(CreateFact("Report_ProjectLoad_Fact_PackagesLoaded", packageCounts));
            items.Add(CreateFact("Report_ProjectLoad_Fact_EditorsResolved", packageReport.ResolvedEditorCount.ToString()));
        }

        if (_migrationResult is MigrationResult migrationResult)
        {
            if (!string.IsNullOrEmpty(migrationResult.OldVersion))
            {
                items.Add(CreateFact("Report_ProjectLoad_Fact_CelbridgeVersion", migrationResult.OldVersion));
            }
            if (!string.IsNullOrEmpty(migrationResult.NewVersion))
            {
                items.Add(CreateFact("Report_ProjectLoad_Fact_ApplicationVersion", migrationResult.NewVersion));
            }

            items.Add(CreateFact("Report_ProjectLoad_Fact_MigrationStatus", migrationResult.Status.ToString()));
        }

        items.Add(CreateFact("Report_ProjectLoad_Fact_Outcome", ResolveOutcomeText()));

        if (_safeModeCauses.Count > 0)
        {
            items.Add(CreateFact("Report_ProjectLoad_Fact_SafeMode", ComposeSafeModeText()));
        }

        if (_loadCompletedAt is DateTimeOffset completedAt
            && _loadStartedAt is DateTimeOffset startedAt)
        {
            var durationMilliseconds = (completedAt - startedAt).TotalMilliseconds;
            var duration = _localizerService.GetString(
                "Report_ProjectLoad_Fact_LoadDurationValue", $"{durationMilliseconds:F0}");

            items.Add(CreateFact("Report_ProjectLoad_Fact_LoadDuration", duration));
        }

        var title = _localizerService.GetString("Report_ProjectLoad_Section_Summary");

        return new ReportSection(title, ReportSectionKind.Facts, ReportSeverity.Info, items);
    }

    private string ResolveOutcomeText()
    {
        if (_loadCompletedAt is null)
        {
            return _localizerService.GetString("Report_ProjectLoad_Outcome_InProgress");
        }

        var outcomeKey = _loadSucceeded
            ? "Report_ProjectLoad_Outcome_Loaded"
            : "Report_ProjectLoad_Outcome_Failed";

        return _localizerService.GetString(outcomeKey);
    }

    // Gives each cause of Safe Mode as a sentence.
    private string ComposeSafeModeText()
    {
        var causeTexts = _safeModeCauses.Select(cause => cause switch
        {
            SafeModeCause.Untrusted => _localizerService.GetString("Report_ProjectLoad_SafeModeCause_Untrusted"),
            SafeModeCause.ConfigurationFailed => _localizerService.GetString("Report_ProjectLoad_SafeModeCause_ConfigurationFailed"),
            SafeModeCause.DependencyInstallFailed => _localizerService.GetString("Report_ProjectLoad_SafeModeCause_DependencyInstallFailed"),
            _ => throw new ArgumentOutOfRangeException(nameof(cause), cause, "Unhandled Safe Mode cause")
        });

        return _localizerService.GetString("Report_ProjectLoad_Fact_SafeModeValue", string.Join(" ", causeTexts));
    }

    private ReportSection? BuildLoadIssuesSection()
    {
        var items = new List<ReportItem>();

        var loadFailed = _loadCompletedAt is not null
            && !_loadSucceeded;
        if (loadFailed
            && _migrationResult is null)
        {
            // The load failed before the migration finished.
            items.Add(ReportFinding.Create(_localizerService, ReportFindingCatalog.Project.MigrationNotReached));
        }

        if (_userCancelledUpgrade)
        {
            items.Add(ReportFinding.Create(_localizerService, ReportFindingCatalog.Project.UpgradeCancelled));
        }

        if (_migrationResult is not null
            && _migrationResult.OperationResult.IsFailure)
        {
            items.Add(CreateResultItem(ReportFindingCatalog.Project.MigrationFailed, _migrationResult.OperationResult));
        }
        else if (_configLoadFailure is not null)
        {
            // The project file passed the migration check and failed to parse. A failed migration also fails the
            // configuration, and the finding above records it.
            items.Add(CreateResultItem(ReportFindingCatalog.Project.ConfigParseFailed, _configLoadFailure));
        }

        if (_dependencyInstallFailure is not null)
        {
            items.Add(CreateDependencyInstallItem(_dependencyInstallFailure));
        }

        if (_loadResult is not null
            && _loadResult.IsFailure)
        {
            items.Add(CreateResultItem(ReportFindingCatalog.Project.LoadFailed, _loadResult));
        }

        if (items.Count == 0)
        {
            return null;
        }

        var title = _localizerService.GetString("Report_ProjectLoad_Section_Load");

        return new ReportSection(title, ReportSectionKind.Findings, ResolveWorstItemSeverity(items), items);
    }

    private ReportSection? BuildConfigurationSection()
    {
        if (_configEntryErrors.Count == 0)
        {
            return null;
        }

        var projectFileName = Path.GetFileName(_projectFilePath);

        var items = new List<ReportItem>();
        foreach (var entryError in _configEntryErrors)
        {
            var item = ReportFinding.Create(_localizerService, ReportFindingCatalog.Project.ConfigEntrySkipped, entryError.EntryName) with
            {
                Detail = NormaliseDetail(entryError.Message)
            };

            items.Add(item);
        }

        var title = _localizerService.GetString("Report_ProjectLoad_Section_Configuration", projectFileName);

        return new ReportSection(title, ReportSectionKind.Findings, ResolveWorstItemSeverity(items), items);
    }

    private ReportSection? BuildPackagesSection()
    {
        if (_packageReport is null)
        {
            return null;
        }

        var report = _packageReport;
        var items = new List<ReportItem>();

        foreach (var failure in report.Failures)
        {
            var location = string.IsNullOrEmpty(failure.PackageName)
                ? failure.Folder
                : $"{failure.PackageName} ({failure.Folder})";

            var item = ReportFinding.Create(_localizerService, ReportFindingCatalog.Package.PackageLoadFailed, location) with
            {
                Value = failure.Reason.ToString(),
                Detail = NormaliseDetail(failure.Detail)
            };

            items.Add(item);
        }

        foreach (var failure in report.ResolvedEditorFailures)
        {
            var item = ReportFinding.Create(_localizerService, ReportFindingCatalog.Package.EditorSkipped, failure.EditorId) with
            {
                Detail = NormaliseDetail(failure.Detail)
            };

            items.Add(item);
        }

        foreach (var warning in report.ResolvedEditorWarnings)
        {
            var item = ReportFinding.Create(_localizerService, ReportFindingCatalog.Package.EditorDegraded, warning.EditorId) with
            {
                Detail = NormaliseDetail(warning.Detail)
            };

            items.Add(item);
        }

        if (items.Count == 0)
        {
            return null;
        }

        var title = _localizerService.GetString("Report_ProjectLoad_Section_Packages");

        return new ReportSection(title, ReportSectionKind.Findings, ResolveWorstItemSeverity(items), items);
    }

    private ReportItem CreateFact(string labelKey, string value)
    {
        return new ReportItem(ReportSeverity.Info, _localizerService.GetString(labelKey))
        {
            Value = value
        };
    }

    private ReportItem CreateResultItem(ReportFindingDescriptor descriptor, Result result)
    {
        return ReportFinding.Create(_localizerService, descriptor) with
        {
            Detail = ComposeResultDetail(result)
        };
    }

    private static string? ComposeResultDetail(Result result)
    {
        var detail = result.MessageChain;
        if (string.IsNullOrEmpty(detail))
        {
            detail = result.DiagnosticReport;
        }

        return NormaliseDetail(detail);
    }

    private ReportItem CreateDependencyInstallItem(DependencyInstallFailure failure)
    {
        var item = ReportFinding.Create(_localizerService, ReportFindingCatalog.Project.DependencyInstallFailed, failure.DependencyName);

        return item with
        {
            Detail = ComposeResultDetail(failure.Error)
        };
    }

    private string ComposeSummaryLine(ReportSeverity severity, IReadOnlyList<ReportSection> sections)
    {
        if (severity == ReportSeverity.Info)
        {
            return _localizerService.GetString("Report_ProjectLoad_Summary_NoIssues");
        }

        var issueCount = CountIssues(sections);
        var summaryKey = issueCount == 1
            ? "Report_ProjectLoad_Summary_Issues_One"
            : "Report_ProjectLoad_Summary_Issues_Many";

        return _localizerService.GetString(summaryKey, issueCount);
    }

    private static int CountIssues(IReadOnlyList<ReportSection> sections)
    {
        return sections
            .SelectMany(section => section.Items)
            .Count(item => item.Severity != ReportSeverity.Info);
    }

    private static ReportSeverity ResolveWorstSeverity(IReadOnlyList<ReportSection> sections)
    {
        var worst = ReportSeverity.Info;
        foreach (var section in sections)
        {
            if (section.Severity > worst)
            {
                worst = section.Severity;
            }
        }

        return worst;
    }

    private static ReportSeverity ResolveWorstItemSeverity(IReadOnlyList<ReportItem> items)
    {
        var worst = ReportSeverity.Info;
        foreach (var item in items)
        {
            if (item.Severity > worst)
            {
                worst = item.Severity;
            }
        }

        return worst;
    }

    private static string? NormaliseDetail(string? detail)
    {
        if (string.IsNullOrEmpty(detail))
        {
            return null;
        }

        return detail.Replace("\r\n", "\n").Replace("\r", "\n").TrimEnd();
    }
}
