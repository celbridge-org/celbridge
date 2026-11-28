using Celbridge.FileSystem.Services;
using Celbridge.Projects;
using Celbridge.Projects.Services;
using Celbridge.Tests.Migration.TestHelpers;

namespace Celbridge.Tests.Migration;

/// <summary>
/// Tests ConsolesFeatureMigrationStep by running the migration service with the application's registered steps and
/// an application version that triggers the step.
/// </summary>
[TestFixture]
public class ConsolesFeatureMigrationStepTests
{
    private const string RecordedVersion = "1.9.0";
    private const string ApplicationVersion = "1.10.0";

    private string _projectFolderPath = null!;
    private string _projectFilePath = null!;
    private ProjectMigrationService _migrationService = null!;

    [SetUp]
    public void Setup()
    {
        _projectFolderPath = Path.Combine(
            Path.GetTempPath(),
            "Celbridge",
            nameof(ConsolesFeatureMigrationStepTests),
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_projectFolderPath);

        _projectFilePath = Path.Combine(_projectFolderPath, "Acme.celbridge");

        var registry = new MigrationStepRegistry(MigrationTestHelper.CreateMockLogger<MigrationStepRegistry>());
        _migrationService = new ProjectMigrationService(
            MigrationTestHelper.CreateMockLogger<ProjectMigrationService>(),
            MigrationTestHelper.CreateMockEnvironmentService(ApplicationVersion),
            registry,
            new LocalFileSystem(MigrationTestHelper.CreateMockLogger<LocalFileSystem>()));
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_projectFolderPath))
        {
            Directory.Delete(_projectFolderPath, recursive: true);
        }
    }

    [Test]
    public async Task Upgrade_AFileWithoutTheFlag_GainsTheFlag()
    {
        File.WriteAllText(_projectFilePath, $$"""
            [celbridge]
            celbridge-version = "{{RecordedVersion}}"
            features = { python = true }
            """);

        var upgradeResult = await _migrationService.PerformMigrationUpgradeAsync(_projectFilePath);

        upgradeResult.Status.Should().Be(MigrationStatus.Complete, upgradeResult.OperationResult.MessageChain);
        ReadProjectFile().Should().Be($$"""
            [celbridge]
            celbridge-version = "{{ApplicationVersion}}"
            features = { python = true, consoles = true }
            """);
    }

    [Test]
    public async Task Upgrade_AFileWithoutAFeaturesTable_GainsOne()
    {
        File.WriteAllText(_projectFilePath, $$"""
            [celbridge]
            celbridge-version = "{{RecordedVersion}}"

            [celbridge.explorer]
            exclude = [".gitignore"]
            """);

        var upgradeResult = await _migrationService.PerformMigrationUpgradeAsync(_projectFilePath);

        upgradeResult.Status.Should().Be(MigrationStatus.Complete, upgradeResult.OperationResult.MessageChain);
        ReadProjectFile().Should().Be($$"""
            [celbridge]
            celbridge-version = "{{ApplicationVersion}}"
            features = { consoles = true }

            [celbridge.explorer]
            exclude = [".gitignore"]
            """);
    }

    [TestCase("true")]
    [TestCase("false")]
    public async Task Upgrade_AFileThatNamesTheFlag_ChangesOnlyTheVersion(string value)
    {
        File.WriteAllText(_projectFilePath, $$"""
            [celbridge]
            celbridge-version = "{{RecordedVersion}}"
            features = { consoles = {{value}} }
            """);

        var upgradeResult = await _migrationService.PerformMigrationUpgradeAsync(_projectFilePath);

        upgradeResult.Status.Should().Be(MigrationStatus.Complete, upgradeResult.OperationResult.MessageChain);
        ReadProjectFile().Should().Be($$"""
            [celbridge]
            celbridge-version = "{{ApplicationVersion}}"
            features = { consoles = {{value}} }
            """);
    }

    [Test]
    public async Task Upgrade_AFileFromBeforeThePythonFeature_GainsPythonAndConsoles()
    {
        File.WriteAllText(_projectFilePath, """
            [celbridge]
            celbridge-version = "1.7.0"
            """);

        var upgradeResult = await _migrationService.PerformMigrationUpgradeAsync(_projectFilePath);

        upgradeResult.Status.Should().Be(MigrationStatus.Complete, upgradeResult.OperationResult.MessageChain);
        ReadProjectFile().Should().Be($$"""
            [celbridge]
            celbridge-version = "{{ApplicationVersion}}"
            features = { python = true, consoles = true }
            """);
    }

    // The migration writes the platform's line endings.
    private string ReadProjectFile()
    {
        return File.ReadAllText(_projectFilePath).ReplaceLineEndings("\n");
    }
}
