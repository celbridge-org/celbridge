using Celbridge.FileSystem.Services;
using Celbridge.Packages;
using Celbridge.Tests.Migration.TestHelpers;
using Celbridge.Workspace;

namespace Celbridge.Tests.Packages;

[TestFixture]
public class PackageLocalizationServiceTests
{
    private string _tempFolder = null!;
    private IPackageLocalizationService _service = null!;
    private PackageInfo _bundledPackage = null!;

    [SetUp]
    public void Setup()
    {
        _tempFolder = Path.Combine(Path.GetTempPath(), "Celbridge", nameof(PackageLocalizationServiceTests));
        Directory.CreateDirectory(_tempFolder);

        var logger = Substitute.For<ILogger<PackageLocalizationService>>();

        // The localization service only consults the workspace wrapper for
        // Project-origin packages; tests use Bundled-origin packages so the
        // wrapper is never dereferenced.
        var workspaceWrapper = Substitute.For<IWorkspaceWrapper>();
        var fileSystem = new LocalFileSystem(MigrationTestHelper.CreateMockLogger<LocalFileSystem>());
        _service = new PackageLocalizationService(logger, workspaceWrapper, fileSystem);

        _bundledPackage = new PackageInfo
        {
            Name = "test.package",
            Title = "Test Package",
            PackageFolder = _tempFolder,
            Origin = PackageOrigin.Bundled
        };
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_tempFolder))
        {
            Directory.Delete(_tempFolder, true);
        }
    }

    [Test]
    public void LoadStrings_ExactLocale_ReturnsStrings()
    {
        var localizationFolder = Path.Combine(_tempFolder, PackageLocalizationService.LocalizationFolder);
        Directory.CreateDirectory(localizationFolder);
        File.WriteAllText(Path.Combine(localizationFolder, "fr.json"), """
            {
                "Greeting": "Bonjour",
                "Farewell": "Au revoir"
            }
            """);

        var result = _service.LoadStrings(_bundledPackage, "fr");

        result.Resolve("Greeting").Should().Be("Bonjour");
        result.Resolve("Farewell").Should().Be("Au revoir");
    }

    [Test]
    public void LoadStrings_MissingLocale_FallsBackToEnglish()
    {
        var localizationFolder = Path.Combine(_tempFolder, PackageLocalizationService.LocalizationFolder);
        Directory.CreateDirectory(localizationFolder);
        File.WriteAllText(Path.Combine(localizationFolder, "en.json"), """
            {
                "Hello": "Hello",
                "Bye": "Goodbye"
            }
            """);

        var result = _service.LoadStrings(_bundledPackage, "ja");

        result.Resolve("Hello").Should().Be("Hello");
        result.Resolve("Bye").Should().Be("Goodbye");
    }

    [Test]
    public void LoadStrings_NoLocaleFiles_ResolvesEachKeyToItself()
    {
        var localizationFolder = Path.Combine(_tempFolder, PackageLocalizationService.LocalizationFolder);
        Directory.CreateDirectory(localizationFolder);

        var result = _service.LoadStrings(_bundledPackage, "de");

        result.Resolve("Greeting").Should().Be("Greeting");
    }

    [Test]
    public void LoadStrings_NoLocalizationFolder_ResolvesEachKeyToItself()
    {
        var result = _service.LoadStrings(_bundledPackage, "en");

        result.Resolve("Greeting").Should().Be("Greeting");
    }

    [Test]
    public void LoadStrings_InvalidJson_ResolvesEachKeyToItself()
    {
        var localizationFolder = Path.Combine(_tempFolder, PackageLocalizationService.LocalizationFolder);
        Directory.CreateDirectory(localizationFolder);
        File.WriteAllText(Path.Combine(localizationFolder, "en.json"), "{ not valid json }");

        var result = _service.LoadStrings(_bundledPackage, "en");

        result.Resolve("Greeting").Should().Be("Greeting");
    }

    [Test]
    public void LoadStrings_EnglishRequested_DoesNotDoubleLoad()
    {
        var localizationFolder = Path.Combine(_tempFolder, PackageLocalizationService.LocalizationFolder);
        Directory.CreateDirectory(localizationFolder);
        File.WriteAllText(Path.Combine(localizationFolder, "en.json"), """
            {
                "Key": "Value"
            }
            """);

        var result = _service.LoadStrings(_bundledPackage, "en");

        result.Resolve("Key").Should().Be("Value");
    }

    [Test]
    public void LoadStrings_CommentsAndTrailingCommas_AreAllowed()
    {
        var localizationFolder = Path.Combine(_tempFolder, PackageLocalizationService.LocalizationFolder);
        Directory.CreateDirectory(localizationFolder);
        File.WriteAllText(Path.Combine(localizationFolder, "en.json"), """
            {
                // Comment
                "Key1": "Value1",
                "Key2": "Value2",
            }
            """);

        var result = _service.LoadStrings(_bundledPackage, "en");

        result.Resolve("Key1").Should().Be("Value1");
        result.Resolve("Key2").Should().Be("Value2");
    }
}
