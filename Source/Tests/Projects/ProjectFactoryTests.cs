using Celbridge.FileSystem.Services;
using Celbridge.Platform;
using Celbridge.Projects;
using Celbridge.Projects.Services;
using Celbridge.Tests.Helpers;
using Celbridge.Tests.Migration.TestHelpers;

namespace Celbridge.Tests.Projects;

/// <summary>
/// Unit tests for ProjectFactory focusing on project loading and initialization.
/// </summary>
[TestFixture]
public class ProjectFactoryTests
{
    private ILogger<ProjectFactory> _mockLogger = null!;
    private ILocalFileSystem _fileSystem = null!;
    private string _appDataFolder = null!;
    private ProjectFactory _factory = null!;

    [SetUp]
    public void Setup()
    {
        _mockLogger = new NullLogger<ProjectFactory>();
        _fileSystem = new LocalFileSystem(MigrationTestHelper.CreateMockLogger<LocalFileSystem>());

        _appDataFolder = Path.Combine(Path.GetTempPath(), $"TestAppData_{Guid.NewGuid():N}");
        var appEnvironment = Substitute.For<IAppEnvironment>();
        appEnvironment.LocalApplicationDataFolderPath.Returns(_appDataFolder);

        var projectDataFolderService = new ProjectDataFolderService(
            new NullLogger<ProjectDataFolderService>(),
            appEnvironment,
            _fileSystem);

        _factory = new ProjectFactory(_mockLogger, projectDataFolderService, _fileSystem);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_appDataFolder))
        {
            Directory.Delete(_appDataFolder, recursive: true);
        }
    }

    #region Input Validation Tests

    [Test]
    public async Task LoadAsync_WithEmptyPath_ReturnsFailure()
    {
        // Arrange
        var migrationResult = CreateSuccessfulMigrationResult();

        // Act
        var result = await _factory.LoadAsync(string.Empty, migrationResult, isTrusted: true);

        // Assert
        result.IsFailure.Should().BeTrue();
        result.DiagnosticReport.Should().Contain("empty");
    }

    [Test]
    public async Task LoadAsync_WithNonExistentFile_ReturnsFailure()
    {
        // Arrange
        var nonExistentPath = Path.Combine(Path.GetTempPath(), "nonexistent_project.celbridge");
        var migrationResult = CreateSuccessfulMigrationResult();

        // Act
        var result = await _factory.LoadAsync(nonExistentPath, migrationResult, isTrusted: true);

        // Assert
        result.IsFailure.Should().BeTrue();
        result.DiagnosticReport.Should().Contain("does not exist");
    }

    #endregion

    #region Successful Load Tests

    [Test]
    public async Task LoadAsync_WithValidFile_ReturnsProject()
    {
        // Arrange
        var projectPath = CreateValidProjectFile();
        var migrationResult = CreateSuccessfulMigrationResult();

        try
        {
            // Act
            var result = await _factory.LoadAsync(projectPath, migrationResult, isTrusted: true);

            // Assert
            result.IsSuccess.Should().BeTrue();
            result.Value.Should().NotBeNull();
            result.Value.ProjectFilePath.Should().Be(projectPath);
            var projectFolderPath = Path.GetDirectoryName(projectPath);
            result.Value.ProjectName.Should().Be(Path.GetFileName(projectFolderPath));
        }
        finally
        {
            CleanupProjectFiles(projectPath);
        }
    }

    [Test]
    public async Task LoadAsync_CreatesTheDataFolderOutsideTheProjectFolder()
    {
        var projectPath = CreateValidProjectFile();
        var migrationResult = CreateSuccessfulMigrationResult();

        try
        {
            var result = await _factory.LoadAsync(projectPath, migrationResult, isTrusted: true);

            result.IsSuccess.Should().BeTrue();

            var dataFolderPath = result.Value.ProjectDataFolderPath;
            Directory.Exists(dataFolderPath).Should().BeTrue();
            dataFolderPath.Should().StartWith(_appDataFolder);
            Directory.EnumerateFileSystemEntries(Path.GetDirectoryName(projectPath)!)
                .Should().ContainSingle("the project folder contains only the project file");
        }
        finally
        {
            CleanupProjectFiles(projectPath);
        }
    }

    [Test]
    public async Task LoadAsync_WithSuccessfulMigration_InitializesConfigService()
    {
        // Arrange
        var projectPath = CreateValidProjectFile();
        var migrationResult = CreateSuccessfulMigrationResult();

        try
        {
            // Act
            var result = await _factory.LoadAsync(projectPath, migrationResult, isTrusted: true);

            // Assert
            result.IsSuccess.Should().BeTrue();
            result.Value.Config.Should().NotBeNull();
        }
        finally
        {
            CleanupProjectFiles(projectPath);
        }
    }

    #endregion

    #region Failed Migration Tests

    [Test]
    public async Task LoadAsync_WithFailedMigration_StillCreatesProjectWithMigrationError()
    {
        // Arrange
        var projectPath = CreateValidProjectFile();
        var migrationResult = new MigrationResult(
            Status: MigrationStatus.Failed,
            OldVersion: "1.2.0",
            NewVersion: "1.3.0",
            OperationResult: Result.Fail("Migration failed"));

        try
        {
            // Act
            var result = await _factory.LoadAsync(projectPath, migrationResult, isTrusted: true);

            // Assert - Project should still be created so UI can show the error
            result.IsSuccess.Should().BeTrue();
            result.Value.MigrationResult.Status.Should().Be(MigrationStatus.Failed);
            result.Value.MigrationResult.OperationResult.IsFailure.Should().BeTrue();
        }
        finally
        {
            CleanupProjectFiles(projectPath);
        }
    }

    #endregion

    #region Helper Methods

    private static MigrationResult CreateSuccessfulMigrationResult()
    {
        return new MigrationResult(
            Status: MigrationStatus.Complete,
            OldVersion: "1.0.0",
            NewVersion: "1.0.0",
            OperationResult: Result.Ok());
    }

    private static string CreateValidProjectFile()
    {
        var tempFolder = Path.Combine(Path.GetTempPath(), $"TestProject_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempFolder);
        
        var projectPath = Path.Combine(tempFolder, "project.celbridge");
        var content = """
            [celbridge]
            celbridge-version = "1.0.0"
            project-version = "0.1.0"
            """;
        File.WriteAllText(projectPath, content);
        return projectPath;
    }

    private static void CleanupProjectFiles(string projectPath)
    {
        var folder = Path.GetDirectoryName(projectPath);
        if (folder != null && Directory.Exists(folder))
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    #endregion
}
