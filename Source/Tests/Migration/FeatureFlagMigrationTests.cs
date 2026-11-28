using Celbridge.FileSystem.Services;
using Celbridge.Projects;
using Celbridge.Projects.Services;
using Celbridge.Tests.Migration.TestHelpers;
using Tomlyn;
using Tomlyn.Model;

namespace Celbridge.Tests.Migration;

/// <summary>
/// Tests FeatureFlagMigration, which turns a feature on in a project file. Each form of the features table gains
/// the feature. A file that names the feature stays the same. The rest of the file stays the same too.
/// </summary>
[TestFixture]
public class FeatureFlagMigrationTests
{
    private const string FeatureName = "acme";

    private string _projectFolderPath = null!;
    private string _projectFilePath = null!;

    [SetUp]
    public void Setup()
    {
        _projectFolderPath = Path.Combine(
            Path.GetTempPath(),
            "Celbridge",
            nameof(FeatureFlagMigrationTests),
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_projectFolderPath);

        _projectFilePath = Path.Combine(_projectFolderPath, "Acme.celbridge");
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
    public async Task EnableFeature_NoFeaturesTable_AddsOneAfterTheLastCelbridgeKey()
    {
        var projectFileText = await EnableFeatureAsync("""
            [celbridge]
            celbridge-version = "1.0.0"
            description = "Acme"

            # Where the Explorer hides files
            [celbridge.explorer]
            exclude = [".gitignore"]
            """);

        projectFileText.Should().Be("""
            [celbridge]
            celbridge-version = "1.0.0"
            description = "Acme"
            features = { acme = true }

            # Where the Explorer hides files
            [celbridge.explorer]
            exclude = [".gitignore"]
            """);

        var parseResult = ProjectConfigParser.ParseFromText(projectFileText);
        parseResult.IsSuccess.Should().BeTrue();
        parseResult.Value.EntryErrors.Should().BeEmpty();
        parseResult.Value.Features.Should().Contain(FeatureName, true);
    }

    [Test]
    public async Task EnableFeature_InlineFeaturesTable_KeepsItsEntries()
    {
        var projectFileText = await EnableFeatureAsync("""
            [celbridge]
            celbridge-version = "1.0.0"
            features = { "note-editor" = true, "python" = false }
            """);

        projectFileText.Should().Be("""
            [celbridge]
            celbridge-version = "1.0.0"
            features = { "note-editor" = true, "python" = false, acme = true }
            """);
    }

    [Test]
    public async Task EnableFeature_FeaturesTableUnderItsOwnHeader_GainsTheFeature()
    {
        var projectFileText = await EnableFeatureAsync("""
            [celbridge]
            celbridge-version = "1.0.0"

            [celbridge.features]
            note-editor = true
            """);

        projectFileText.Should().Be("""
            [celbridge]
            celbridge-version = "1.0.0"

            [celbridge.features]
            acme = true
            note-editor = true
            """);
    }

    [Test]
    public async Task EnableFeature_FeaturesWrittenAsDottedKeys_GainsTheFeatureAfterTheLastOne()
    {
        var projectFileText = await EnableFeatureAsync("""
            [celbridge]
            celbridge-version = "1.0.0"
            features.note-editor = true
            features . "python" = false
            description = "Acme"

            [celbridge.explorer]
            exclude = [".gitignore"]
            """);

        projectFileText.Should().Be("""
            [celbridge]
            celbridge-version = "1.0.0"
            features.note-editor = true
            features . "python" = false
            features.acme = true
            description = "Acme"

            [celbridge.explorer]
            exclude = [".gitignore"]
            """);

        var parseResult = ProjectConfigParser.ParseFromText(projectFileText);
        parseResult.IsSuccess.Should().BeTrue();
        parseResult.Value.EntryErrors.Should().BeEmpty();
        parseResult.Value.Features.Should().Contain(FeatureName, true);
        parseResult.Value.Features.Should().Contain("note-editor", true);
    }

    [Test]
    public async Task EnableFeature_AFileThatNamesTheFeature_StaysTheSame()
    {
        var originalText = """
            [celbridge]
            celbridge-version = "1.0.0"
            features = { acme = false }
            """;

        var projectFileText = await EnableFeatureAsync(originalText);

        projectFileText.Should().Be(originalText);
    }

    // Runs the edit on a project file with the given text, and returns the file's text afterward.
    private async Task<string> EnableFeatureAsync(string projectFileText)
    {
        File.WriteAllText(_projectFilePath, projectFileText);

        var fileSystem = new LocalFileSystem(MigrationTestHelper.CreateMockLogger<LocalFileSystem>());
        var context = new MigrationContext
        {
            ProjectFilePath = _projectFilePath,
            ProjectFolderPath = _projectFolderPath,
            Configuration = TomlSerializer.Deserialize<TomlTable>(projectFileText)!,
            Logger = MigrationTestHelper.CreateMockLogger<FeatureFlagMigrationTests>(),
            RecordedCelbridgeVersion = new SemanticVersion(1, 0, 0),
            WriteProjectFileAsync = async text =>
            {
                await File.WriteAllTextAsync(_projectFilePath, text);
                return Result.Ok();
            },
            FileSystem = fileSystem
        };

        var enableResult = await FeatureFlagMigration.EnableFeatureAsync(context, FeatureName);
        enableResult.IsSuccess.Should().BeTrue();

        return File.ReadAllText(_projectFilePath).ReplaceLineEndings("\n");
    }
}
