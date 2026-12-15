using Celbridge.Settings;
using Celbridge.Dependencies;
using Celbridge.Tests.Localization;
using System.Text.Json;
using Celbridge.FileSystem.Services;
using Celbridge.Packages;
using Celbridge.Platform;
using Celbridge.Projects;
using Celbridge.Projects.Services;
using Celbridge.Reports;
using Celbridge.Resources;
using Celbridge.Tests.Helpers;
using Celbridge.Tests.Migration.TestHelpers;
using Celbridge.Utilities;
using Celbridge.Workspace;

namespace Celbridge.Tests.Projects;

/// <summary>
/// Unit tests for ProjectLoadReporter — the stateful singleton that accumulates
/// project-load events from ProjectLoader and the workspace load, and writes one
/// report document on FlushAsync. The tests pin the resource key, the section layout, and the
/// state-reset semantics of BeginLoad.
/// </summary>
[TestFixture]
public class ProjectLoadReporterTests
{
    private string _testFolderPath = null!;
    private string _projectFolderPath = null!;
    private string _projectFilePath = null!;
    private string _dataFolderPath = null!;
    private ProjectLoadReporter _reporter = null!;
    private ILocalFileSystem _fileSystem = null!;
    private ProjectDataFolderService _projectDataFolderService = null!;

    [SetUp]
    public void Setup()
    {
        _testFolderPath = Path.Combine(
            Path.GetTempPath(),
            "Celbridge",
            nameof(ProjectLoadReporterTests),
            Guid.NewGuid().ToString("N"));

        _projectFolderPath = Path.Combine(_testFolderPath, "Project");
        Directory.CreateDirectory(_projectFolderPath);

        _projectFilePath = Path.Combine(_projectFolderPath, "test.celbridge");
        File.WriteAllText(_projectFilePath, string.Empty);

        _fileSystem = new LocalFileSystem(MigrationTestHelper.CreateMockLogger<LocalFileSystem>());
        var reportWriter = new ReportWriter(_fileSystem, MigrationTestHelper.CreateMockLogger<ReportWriter>());

        var appEnvironment = Substitute.For<IAppEnvironment>();
        appEnvironment.LocalApplicationDataFolderPath.Returns(Path.Combine(_testFolderPath, "AppData"));

        _projectDataFolderService = new ProjectDataFolderService(
            new NullLogger<ProjectDataFolderService>(),
            appEnvironment,
            _fileSystem);
        _dataFolderPath = _projectDataFolderService.GetDataFolderPath(_projectFilePath);

        _reporter = new ProjectLoadReporter(
            reportWriter,
            new NullLogger<ProjectLoadReporter>(),
            new TestLocalizerService(),
            _projectDataFolderService);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_testFolderPath))
        {
            try
            {
                Directory.Delete(_testFolderPath, recursive: true);
            }
            catch
            {
                // Best effort
            }
        }
    }

    [Test]
    public async Task FlushAsync_LandsUnderTheLogsReportsRoot()
    {
        // The report is addressable as a document, so the key it returns is the contract
        // the switcher's load report row and the notification are written against.
        _reporter.BeginLoad(_projectFilePath);
        _reporter.RecordLoadOutcome(loadSucceeded: true, loadResult: Result.Ok());

        var reportSummary = await _reporter.FlushAsync();

        reportSummary.Should().NotBeNull();

        // The key carries no timestamp, so it stays valid across loads and across sessions.
        var key = reportSummary!.Resource.ToString();
        key.Should().Be("logs:reports/project-load.report");

        File.Exists(ResolveReportFilePath(reportSummary.Resource)).Should().BeTrue();
    }

    [Test]
    public async Task WrittenReport_NamesTheLatestFlush_UntilTheNextLoadBegins()
    {
        // The switcher's load report row opens this in every state, including after a clean load, which
        // leaves nothing in the notification badge.
        _reporter.WrittenReport.Should().BeNull();

        _reporter.BeginLoad(_projectFilePath);
        _reporter.RecordLoadOutcome(loadSucceeded: true, loadResult: Result.Ok());

        var reportSummary = await _reporter.FlushAsync();

        reportSummary.Should().NotBeNull();
        _reporter.WrittenReport.Should().Be(reportSummary);

        _reporter.BeginLoad(_projectFilePath);

        _reporter.WrittenReport.Should().BeNull();
    }

    [Test]
    public async Task WriteRefusedLoadReportAsync_WritesTheRefusedProjectsReportAndKeepsTheCurrentLoad()
    {
        // A refused load leaves the current project open, and the current project's load report stays in use.
        _reporter.BeginLoad(_projectFilePath);
        _reporter.RecordLoadOutcome(loadSucceeded: true, loadResult: Result.Ok());
        var currentReport = await _reporter.FlushAsync();

        var refusedFolderPath = Path.Combine(_testFolderPath, "Refused");
        Directory.CreateDirectory(refusedFolderPath);
        var refusedProjectFilePath = Path.Combine(refusedFolderPath, "refused.celbridge");
        File.WriteAllText(refusedProjectFilePath, string.Empty);

        await _reporter.WriteRefusedLoadReportAsync(
            refusedProjectFilePath,
            MigrationResult.WithVersions(MigrationStatus.UpgradeRequired, Result.Ok(), "1.2.0", "1.3.0"),
            userCancelledUpgrade: true);

        _reporter.WrittenReport.Should().Be(currentReport);
        (await _reporter.FlushAsync()).Should().Be(currentReport);

        var refusedDataFolderPath = _projectDataFolderService.GetDataFolderPath(refusedProjectFilePath);
        var refusedReportFileName = Path.GetFileName(currentReport!.Resource.ToString());
        var refusedReportPath = Path.Combine(refusedDataFolderPath, "logs", "reports", refusedReportFileName);
        using var refusedReport = JsonDocument.Parse(await File.ReadAllTextAsync(refusedReportPath));
        GetSectionCodes(refusedReport, "Load")
            .Should().Contain(ReportFindingCatalog.Project.UpgradeCancelled.Code);
    }

    [Test]
    public async Task WriteRefusedLoadReportAsync_ALoadThatFailedBeforeTheVersionCheck_ReportsTheFailure()
    {
        var failure = Result.Fail("The project file could not be renamed");

        await _reporter.WriteRefusedLoadReportAsync(_projectFilePath, failure);

        _reporter.WrittenReport.Should().BeNull();

        var reportsFolderPath = Path.Combine(_dataFolderPath, "logs", "reports");
        var reportPath = Directory.GetFiles(reportsFolderPath).Single();
        var reportText = await File.ReadAllTextAsync(reportPath);
        reportText.Should().Contain("The project file could not be renamed");

        using var report = JsonDocument.Parse(reportText);
        GetSectionCodes(report, "Load")
            .Should().Contain(ReportFindingCatalog.Project.LoadFailed.Code);
    }

    [Test]
    public async Task FlushAsync_WithoutBeginLoad_ReturnsNullAndWritesNothing()
    {
        // Without a project context, there is nothing to write and the path
        // cannot be derived. The reporter no-ops rather than creating an empty
        // file under an arbitrary path.
        var result = await _reporter.FlushAsync();

        result.Should().BeNull();
        Directory.Exists(_dataFolderPath).Should().BeFalse();
    }

    [Test]
    public async Task FlushAsync_ProjectFileMissing_WritesNoReportAndNoDataFolder()
    {
        // A missing project file can't be opened, so its report and data folder would never be used.
        File.Delete(_projectFilePath);

        _reporter.BeginLoad(_projectFilePath);
        _reporter.RecordLoadOutcome(loadSucceeded: false, loadResult: Result.Fail("Project file does not exist"));

        var result = await _reporter.FlushAsync();

        result.Should().BeNull();
        Directory.Exists(_dataFolderPath).Should().BeFalse();
    }

    [Test]
    public async Task FlushAsync_CleanLoad_WritesSummaryOnlyAndReportsHealthy()
    {
        // The healthy report is not empty: it carries the summary facts, which is what
        // makes the load report worth opening when nothing is wrong.
        _reporter.BeginLoad(_projectFilePath);
        _reporter.RecordMigrationResult(
            MigrationResult.WithVersions(MigrationStatus.Complete, Result.Ok(), "1.2.0", "1.3.0"),
            userConfirmedUpgrade: false,
            userCancelledUpgrade: false);
        _reporter.RecordLoadOutcome(loadSucceeded: true, loadResult: Result.Ok());

        var report = await FlushAndReadAsync();

        report.RootElement.GetProperty("version").GetInt32().Should().Be(ReportDocument.CurrentVersion);
        report.RootElement.GetProperty("id").GetString().Should().Be(ProjectLoadReporter.ReportId);
        report.RootElement.GetProperty("severity").GetString().Should().Be("info");
        report.RootElement.GetProperty("summary").GetString().Should().Contain("no issues");

        var sectionTitles = GetSectionTitles(report);
        sectionTitles.Should().Equal("Summary");

        var facts = GetSectionFacts(report, "Summary");
        facts["Celbridge version"].Should().Be("1.2.0");
        facts["Application version"].Should().Be("1.3.0");
        facts["Migration status"].Should().Be("Complete");
        facts["Outcome"].Should().Be("Loaded");
    }

    [Test]
    public async Task FlushAsync_FailedLoad_IncludesErrorChainAndReportsError()
    {
        var migrationFailure = Result.Fail("Failed to parse project TOML file: (1,12) : error : Invalid \\r not followed by \\n");
        var loadFailure = Result.Fail("Failed to load project: 'test.celbridge'").WithErrors(migrationFailure);

        _reporter.BeginLoad(_projectFilePath);
        _reporter.RecordMigrationResult(
            MigrationResult.FromStatus(MigrationStatus.InvalidConfig, migrationFailure),
            userConfirmedUpgrade: false,
            userCancelledUpgrade: false);
        _reporter.RecordLoadOutcome(loadSucceeded: false, loadResult: loadFailure);

        var report = await FlushAndReadAsync();

        report.RootElement.GetProperty("severity").GetString().Should().Be("error");
        GetSectionFacts(report, "Summary")["Outcome"].Should().Be("Failed");

        var loadItems = GetSectionItems(report, "Load");
        loadItems.Should().HaveCount(2);

        GetSectionCodes(report, "Load").Should().Equal(
            ReportFindingCatalog.Project.MigrationFailed.Code,
            ReportFindingCatalog.Project.LoadFailed.Code);

        var detail = string.Join("\n", loadItems.Select(item => item.GetProperty("detail").GetString()));
        detail.Should().Contain("Invalid \\r not followed by \\n");
        detail.Should().Contain("Failed to load project");
    }

    [Test]
    public async Task FlushAsync_ProjectFileThatFailedToParse_RecordsTheParseFailure()
    {
        var parseFailure = Result.Fail("Failed to parse project configuration: unexpected key 'pakages'");

        // The migration check passes, and the project file fails as the project loads.
        _reporter.BeginLoad(_projectFilePath);
        _reporter.RecordMigrationResult(MigrationResult.Success(), userConfirmedUpgrade: false, userCancelledUpgrade: false);
        _reporter.RecordConfigLoadFailure(parseFailure);
        _reporter.RecordLoadOutcome(loadSucceeded: true, loadResult: Result.Ok());

        var report = await FlushAndReadAsync();

        report.RootElement.GetProperty("severity").GetString().Should().Be("error");
        GetSectionCodes(report, "Load").Should().Equal(ReportFindingCatalog.Project.ConfigParseFailed.Code);

        var detail = GetSectionItems(report, "Load").Single().GetProperty("detail").GetString();
        detail.Should().Contain("unexpected key 'pakages'");
    }

    [Test]
    public async Task FlushAsync_AFailedInstall_NamesTheDependencyAndGivesTheError()
    {
        var failure = new DependencyInstallFailure(FeatureFlagCatalog.Python, "uv", Result.Fail("The server answered with status 503"));

        _reporter.BeginLoad(_projectFilePath);
        _reporter.RecordMigrationResult(MigrationResult.Success(), userConfirmedUpgrade: false, userCancelledUpgrade: false);
        _reporter.RecordSafeModeCauses([SafeModeCause.DependencyInstallFailed]);
        _reporter.RecordDependencyInstallFailure(failure);
        _reporter.RecordLoadOutcome(loadSucceeded: true, loadResult: Result.Ok());

        var report = await FlushAndReadAsync();

        report.RootElement.GetProperty("severity").GetString().Should().Be("error");
        GetSectionCodes(report, "Load").Should().Equal(ReportFindingCatalog.Project.DependencyInstallFailed.Code);

        var item = GetSectionItems(report, "Load").Single();
        item.GetProperty("message").GetString().Should().Be("Failed to install uv.");
        item.GetProperty("detail").GetString().Should().Contain("status 503");
        GetSectionFacts(report, "Summary")["Safe Mode"].Should().Be("On. A feature could not be installed.");
    }

    [Test]
    public async Task FlushAsync_FailedMigration_RecordsTheFailureOnce()
    {
        var migrationFailure = Result.Fail("Failed to parse project TOML file");

        // When the migration fails, the project carries the migration's failure as its configuration failure.
        _reporter.BeginLoad(_projectFilePath);
        _reporter.RecordMigrationResult(
            MigrationResult.FromStatus(MigrationStatus.InvalidConfig, migrationFailure),
            userConfirmedUpgrade: false,
            userCancelledUpgrade: false);
        _reporter.RecordConfigLoadFailure(migrationFailure);
        _reporter.RecordLoadOutcome(loadSucceeded: true, loadResult: Result.Ok());

        var report = await FlushAndReadAsync();

        GetSectionCodes(report, "Load").Should().Equal(ReportFindingCatalog.Project.MigrationFailed.Code);
    }

    [Test]
    public async Task FlushAsync_InSafeMode_TheSummaryGivesEachCause()
    {
        _reporter.BeginLoad(_projectFilePath);
        _reporter.RecordSafeModeCauses([SafeModeCause.ConfigurationFailed]);
        _reporter.RecordLoadOutcome(loadSucceeded: true, loadResult: Result.Ok());

        var report = await FlushAndReadAsync();

        GetSectionFacts(report, "Summary")["Safe Mode"].Should().Be("On. The project file could not be read.");
    }

    [Test]
    public async Task FlushAsync_InSafeModeForTwoCauses_TheSummaryGivesBoth()
    {
        _reporter.BeginLoad(_projectFilePath);
        _reporter.RecordSafeModeCauses([SafeModeCause.Untrusted, SafeModeCause.ConfigurationFailed]);
        _reporter.RecordLoadOutcome(loadSucceeded: true, loadResult: Result.Ok());

        var report = await FlushAndReadAsync();

        GetSectionFacts(report, "Summary")["Safe Mode"].Should().Be(
            "On. The project is not trusted on this computer. The project file could not be read.");
    }

    // Each cause needs its own text. A cause without one fails here, not during a load.
    [Test]
    public async Task FlushAsync_InSafeMode_EachCauseHasItsOwnText([Values] SafeModeCause cause)
    {
        _reporter.BeginLoad(_projectFilePath);
        _reporter.RecordSafeModeCauses([cause]);
        _reporter.RecordLoadOutcome(loadSucceeded: true, loadResult: Result.Ok());

        var report = await FlushAndReadAsync();

        GetSectionFacts(report, "Summary")["Safe Mode"].Should().NotContain("Report_");
    }

    [Test]
    public async Task FlushAsync_OutsideSafeMode_TheSummaryLeavesOutSafeMode()
    {
        _reporter.BeginLoad(_projectFilePath);
        _reporter.RecordLoadOutcome(loadSucceeded: true, loadResult: Result.Ok());

        var report = await FlushAndReadAsync();

        GetSectionFacts(report, "Summary").Should().NotContainKey("Safe Mode");
    }

    [Test]
    public async Task FlushAsync_UserCancelledUpgrade_NotesCancellation()
    {
        _reporter.BeginLoad(_projectFilePath);
        _reporter.RecordMigrationResult(
            MigrationResult.WithVersions(MigrationStatus.UpgradeRequired, Result.Ok(), "1.2.0", "1.3.0"),
            userConfirmedUpgrade: false,
            userCancelledUpgrade: true);
        _reporter.RecordLoadOutcome(loadSucceeded: false, loadResult: null);

        var report = await FlushAndReadAsync();

        GetSectionCodes(report, "Load")
            .Should().Contain(ReportFindingCatalog.Project.UpgradeCancelled.Code);
    }

    [Test]
    public async Task FlushAsync_AfterRecordConfigEntryErrors_IncludesTheSkippedEntries()
    {
        // The entries the config parser skipped reach a banner today; the report is where the reason
        // behind each one lands.
        _reporter.BeginLoad(_projectFilePath);
        _reporter.RecordLoadOutcome(loadSucceeded: true, loadResult: Result.Ok());

        var entryErrors = new[]
        {
            new ProjectConfigEntryError("contribution", "Unknown package 'acme-notes'")
        };
        _reporter.RecordConfigEntryErrors(entryErrors);

        var report = await FlushAndReadAsync();

        report.RootElement.GetProperty("severity").GetString().Should().Be("warning");

        var items = GetSectionItems(report, "Configuration (test.celbridge)");
        items.Should().ContainSingle();
        items[0].GetProperty("code").GetString().Should().Be(ReportFindingCatalog.Project.ConfigEntrySkipped.Code);
        items[0].GetProperty("message").GetString().Should().Contain("contribution");
        items[0].GetProperty("detail").GetString().Should().Contain("acme-notes");
    }

    [Test]
    public async Task FlushAsync_AfterRecordPackageReport_CountsInSummaryAndFailuresInSection()
    {
        _reporter.BeginLoad(_projectFilePath);
        _reporter.RecordLoadOutcome(loadSucceeded: true, loadResult: Result.Ok());

        var packageReport = new PackageDiscoveryReport
        {
            BundledPackageCount = 5,
            ProjectPackageCount = 1,
            ResolvedEditorCount = 3,
            Failures = new[]
            {
                new PackageLoadFailure
                {
                    Folder = @"C:\projects\demo\packages\excel-art",
                    Origin = PackageOrigin.Project,
                    PackageName = null,
                    Reason = PackageLoadFailureReason.InvalidManifest,
                    Detail = "Package has invalid 'name' value 'Excel Art'"
                },
                new PackageLoadFailure
                {
                    Folder = @"C:\projects\demo\packages\impostor",
                    Origin = PackageOrigin.Project,
                    PackageName = "celbridge.notes",
                    Reason = PackageLoadFailureReason.ReservedNamePrefix
                }
            }
        };
        _reporter.RecordPackageReport(packageReport);

        var report = await FlushAndReadAsync();

        var facts = GetSectionFacts(report, "Summary");
        facts["Packages loaded"].Should().Be("5 bundled, 1 project");
        facts["Editors resolved"].Should().Be("3");

        var items = GetSectionItems(report, "Packages");
        items.Should().HaveCount(2);
        items[0].GetProperty("code").GetString().Should().Be(ReportFindingCatalog.Package.PackageLoadFailed.Code);
        items[0].GetProperty("value").GetString().Should().Be("InvalidManifest");
        items[0].GetProperty("detail").GetString().Should().Contain("Excel Art");
        items[1].GetProperty("message").GetString().Should().Contain("celbridge.notes");

        report.RootElement.GetProperty("severity").GetString().Should().Be("error");
    }

    [Test]
    public async Task FlushAsync_CleanPackageDiscovery_OmitsThePackagesSection()
    {
        _reporter.BeginLoad(_projectFilePath);
        _reporter.RecordLoadOutcome(loadSucceeded: true, loadResult: Result.Ok());

        var packageReport = new PackageDiscoveryReport
        {
            BundledPackageCount = 5,
            ProjectPackageCount = 2,
            Failures = Array.Empty<PackageLoadFailure>()
        };
        _reporter.RecordPackageReport(packageReport);

        var report = await FlushAndReadAsync();

        GetSectionTitles(report).Should().NotContain("Packages");
        GetSectionFacts(report, "Summary")["Packages loaded"].Should().Be("5 bundled, 2 project");
    }

    [Test]
    public async Task FlushAsync_EditorFailures_SeparatesSkippedFromDegraded()
    {
        _reporter.BeginLoad(_projectFilePath);
        _reporter.RecordLoadOutcome(loadSucceeded: true, loadResult: Result.Ok());

        var packageReport = new PackageDiscoveryReport
        {
            BundledPackageCount = 5,
            ProjectPackageCount = 1,
            ResolvedEditorCount = 2,
            ResolvedEditorFailures = new[]
            {
                new ResolvedEditorLoadFailure
                {
                    EditorId = "notepad",
                    Detail = "Unknown package 'acme-notes'"
                }
            },
            ResolvedEditorWarnings = new[]
            {
                new ResolvedEditorLoadFailure
                {
                    EditorId = "charts",
                    Detail = "Config key 'theme' has an unsupported value shape"
                }
            }
        };
        _reporter.RecordPackageReport(packageReport);

        var report = await FlushAndReadAsync();

        var items = GetSectionItems(report, "Packages");
        items.Should().HaveCount(2);

        // The severity a finding carries comes from its descriptor, so the two kinds separate by code.
        items[0].GetProperty("code").GetString().Should().Be(ReportFindingCatalog.Package.EditorSkipped.Code);
        items[0].GetProperty("severity").GetString().Should().Be("error");
        items[0].GetProperty("message").GetString().Should().Contain("notepad");

        items[1].GetProperty("code").GetString().Should().Be(ReportFindingCatalog.Package.EditorDegraded.Code);
        items[1].GetProperty("severity").GetString().Should().Be("warning");
        items[1].GetProperty("message").GetString().Should().Contain("charts");
    }

    [Test]
    public async Task BeginLoad_ClearsPriorPackageState()
    {
        // A new project load invalidates the previous run's state. Each flush writes a
        // fresh report rather than carrying findings forward.
        _reporter.BeginLoad(_projectFilePath);
        _reporter.RecordPackageReport(new PackageDiscoveryReport
        {
            BundledPackageCount = 5,
            ProjectPackageCount = 0,
            Failures = Array.Empty<PackageLoadFailure>()
        });
        _reporter.RecordLoadOutcome(loadSucceeded: true, loadResult: Result.Ok());
        await _reporter.FlushAsync();

        _reporter.BeginLoad(_projectFilePath);
        _reporter.RecordMigrationResult(
            MigrationResult.WithVersions(MigrationStatus.Complete, Result.Ok(), "1.0.0", "1.0.0"),
            userConfirmedUpgrade: false,
            userCancelledUpgrade: false);
        _reporter.RecordLoadOutcome(loadSucceeded: true, loadResult: Result.Ok());

        var report = await FlushAndReadAsync();

        GetSectionTitles(report).Should().Equal("Summary");

        var facts = GetSectionFacts(report, "Summary");
        facts.Should().NotContainKey("Packages loaded");
    }

    [Test]
    public async Task FlushAsync_CreatesReportsFolderWhenMissing()
    {
        Directory.Exists(_dataFolderPath).Should().BeFalse();

        _reporter.BeginLoad(_projectFilePath);
        _reporter.RecordMigrationResult(
            MigrationResult.FromStatus(MigrationStatus.Failed, Result.Fail("boom")),
            userConfirmedUpgrade: false,
            userCancelledUpgrade: false);
        _reporter.RecordLoadOutcome(loadSucceeded: false, loadResult: null);

        var reportSummary = await _reporter.FlushAsync();

        reportSummary.Should().NotBeNull();
        File.Exists(ResolveReportFilePath(reportSummary!.Resource)).Should().BeTrue();

        // The reporter creates a normal data folder, so it also contains a project.json.
        File.Exists(Path.Combine(_dataFolderPath, "project.json")).Should().BeTrue();
    }

    private async Task<JsonDocument> FlushAndReadAsync()
    {
        var reportSummary = await _reporter.FlushAsync();
        reportSummary.Should().NotBeNull();

        var content = await File.ReadAllTextAsync(ResolveReportFilePath(reportSummary!.Resource));

        return JsonDocument.Parse(content);
    }

    private string ResolveReportFilePath(ResourceKey reportResource)
    {
        var reportFileName = Path.GetFileName(reportResource.ToString());

        return Path.Combine(_dataFolderPath, "logs", "reports", reportFileName);
    }

    private static List<string?> GetSectionTitles(JsonDocument report)
    {
        return report.RootElement.GetProperty("sections")
            .EnumerateArray()
            .Select(section => section.GetProperty("title").GetString())
            .ToList();
    }

    private static List<JsonElement> GetSectionItems(JsonDocument report, string sectionTitle)
    {
        var section = report.RootElement.GetProperty("sections")
            .EnumerateArray()
            .Single(candidate => candidate.GetProperty("title").GetString() == sectionTitle);

        return section.GetProperty("items").EnumerateArray().ToList();
    }

    private static List<string?> GetSectionCodes(JsonDocument report, string sectionTitle)
    {
        return GetSectionItems(report, sectionTitle)
            .Select(item => item.GetProperty("code").GetString())
            .ToList();
    }

    private static Dictionary<string, string?> GetSectionFacts(JsonDocument report, string sectionTitle)
    {
        var facts = new Dictionary<string, string?>();
        foreach (var item in GetSectionItems(report, sectionTitle))
        {
            var label = item.GetProperty("message").GetString();
            if (label is null)
            {
                continue;
            }

            var value = item.TryGetProperty("value", out var valueElement)
                ? valueElement.GetString()
                : null;

            facts[label] = value;
        }

        return facts;
    }
}
