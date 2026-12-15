using Celbridge.Logging;
using Celbridge.Projects;
using Celbridge.Projects.Services;
using Celbridge.Python;
using Celbridge.Tests.FileSystem;
using Celbridge.Utilities;
using Celbridge.Utilities.Platform;
using Microsoft.Extensions.Localization;

namespace Celbridge.Tests.Projects;

[TestFixture]
public class ProjectTemplateServiceTests
{
    private ILocalFileSystem _fileSystem = null!;
    private ProjectTemplateService _projectTemplateService = null!;
    private string _tempRootPath = null!;
    private string _expectedAppVersion = null!;

    [SetUp]
    public void Setup()
    {
        _fileSystem = TestFileSystem.CreateLocal();

        // The localizer is only used to label the templates, not by the creation flow.
        var stringLocalizer = Substitute.For<IStringLocalizer>();
        var logger = Substitute.For<ILogger<ProjectTemplateService>>();

        // A real app environment so the test exercises actual bundled-asset path resolution (the
        // AppContext.BaseDirectory layout the Skia heads use) and supplies the temp folder. Its reported
        // version is what should flow into the generated project file.
        var appEnvironment = new AppEnvironment();
        _expectedAppVersion = appEnvironment.GetEnvironmentInfo().AppVersion;

        _projectTemplateService = new ProjectTemplateService(
            stringLocalizer,
            _fileSystem,
            appEnvironment,
            logger);

        _tempRootPath = Path.Combine(
            Path.GetTempPath(),
            "celbridge-ws6-template-tests",
            Path.GetFileNameWithoutExtension(Path.GetRandomFileName()));
        Directory.CreateDirectory(_tempRootPath);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_tempRootPath))
        {
            Directory.Delete(_tempRootPath, recursive: true);
        }
    }

    [Test]
    public async Task CreateFromTemplate_Empty_CreatesProjectFromBundledZip()
    {
        // Exercises the non-Windows (#else) asset path that macOS runs: the template zip is read from
        // AppContext.BaseDirectory rather than ms-appx, then extracted, version-substituted, and moved
        // into the destination folder.
        var template = _projectTemplateService.GetDefaultTemplate();
        template.Id.Should().Be("Empty");

        var projectFolderPath = Path.Combine(_tempRootPath, "MyProject");

        var result = await _projectTemplateService.CreateFromTemplateAsync(projectFolderPath, template);

        result.IsSuccess.Should().BeTrue();

        // The template contains only the project file. The service adds the .gitignore.
        var projectFilePath = Path.Combine(projectFolderPath, "project.celbridge");
        var gitIgnorePath = Path.Combine(projectFolderPath, ".gitignore");
        Directory.GetFileSystemEntries(projectFolderPath).Should().BeEquivalentTo(projectFilePath, gitIgnorePath);

        // The version placeholder in the template's project file is substituted from the environment.
        var projectContents = await File.ReadAllTextAsync(projectFilePath);
        projectContents.Should().NotContain("<application-version>");

        // The project records the Celbridge version that created it and sets no project version, so it has
        // the default version until the user sets one.
        var parseResult = ProjectConfigParser.ParseFromText(projectContents);
        parseResult.IsSuccess.Should().BeTrue();
        parseResult.Value.Celbridge.CelbridgeVersion.Should().Be(_expectedAppVersion);
        parseResult.Value.Celbridge.ProjectVersion.Should().BeNull();

        // The leading slash hides only this project's file, so the files of nested projects stay visible.
        parseResult.Value.Explorer.Exclude.Should().Contain("/project.celbridge");

        // The template enables no features, so Python and Consoles stay disabled.
        parseResult.Value.Features.Should().NotContainKey("python");
        parseResult.Value.Features.Should().NotContainKey("consoles");
    }

    [Test]
    public async Task CreateFromTemplate_Python_CreatesProjectWithStarterFiles()
    {
        var template = _projectTemplateService.GetTemplates().Single(t => t.Id == "Python");

        var projectFolderPath = Path.Combine(_tempRootPath, "MyPythonProject");

        var result = await _projectTemplateService.CreateFromTemplateAsync(projectFolderPath, template);

        result.IsSuccess.Should().BeTrue();

        var projectFilePath = Path.Combine(projectFolderPath, "project.celbridge");
        File.Exists(projectFilePath).Should().BeTrue();
        File.Exists(Path.Combine(projectFolderPath, "readme.md")).Should().BeTrue();
        File.Exists(Path.Combine(projectFolderPath, "hello_world.py")).Should().BeTrue();
        File.Exists(Path.Combine(projectFolderPath, "python.console")).Should().BeTrue();

        var projectContents = await File.ReadAllTextAsync(projectFilePath);
        projectContents.Should().NotContain("<application-version>");

        // The project file parses cleanly under the current schema and sets no project version. It enables the
        // python and consoles features, since a Python console needs both, and declares the console shortcut.
        var parseResult = ProjectConfigParser.ParseFromText(projectContents);
        parseResult.IsSuccess.Should().BeTrue();
        parseResult.Value.EntryErrors.Should().BeEmpty();
        parseResult.Value.Explorer.Exclude.Should().Contain("/project.celbridge");
        parseResult.Value.Celbridge.ProjectVersion.Should().BeNull();
        parseResult.Value.Features.Should().Contain("python", true);
        parseResult.Value.Features.Should().Contain("consoles", true);
        parseResult.Value.DocumentShortcuts.Should().ContainSingle(s => s.Resource == "python.console");
    }

    [Test]
    public async Task CreateFromTemplate_ExistingFile_WritesNothing()
    {
        // The service checks for existing items before moving any file.
        var template = _projectTemplateService.GetTemplates().Single(t => t.Id == "Python");

        var projectFolderPath = Path.Combine(_tempRootPath, "ExistingFolder");
        Directory.CreateDirectory(projectFolderPath);
        var readmePath = Path.Combine(projectFolderPath, "readme.md");
        await File.WriteAllTextAsync(readmePath, "the user's own readme");

        var result = await _projectTemplateService.CreateFromTemplateAsync(projectFolderPath, template);

        result.IsFailure.Should().BeTrue();

        var readmeContents = await File.ReadAllTextAsync(readmePath);
        readmeContents.Should().Be("the user's own readme");
        Directory.GetFileSystemEntries(projectFolderPath).Should().Equal(readmePath);
    }

    [Test]
    public async Task CreateFromTemplate_FolderNamedLikeATemplateFile_WritesNothing()
    {
        var template = _projectTemplateService.GetTemplates().Single(t => t.Id == "Python");

        var projectFolderPath = Path.Combine(_tempRootPath, "ExistingFolder");
        var readmeFolderPath = Path.Combine(projectFolderPath, "readme.md");
        Directory.CreateDirectory(readmeFolderPath);

        var result = await _projectTemplateService.CreateFromTemplateAsync(projectFolderPath, template);

        result.IsFailure.Should().BeTrue();
        Directory.GetFileSystemEntries(projectFolderPath).Should().Equal(readmeFolderPath);
    }

    [Test]
    public async Task CreateFromTemplate_NoGitIgnore_WritesTheCelbridgeOne()
    {
        var template = _projectTemplateService.GetDefaultTemplate();

        var projectFolderPath = Path.Combine(_tempRootPath, "MyProject");

        var result = await _projectTemplateService.CreateFromTemplateAsync(projectFolderPath, template);

        result.IsSuccess.Should().BeTrue();

        var gitIgnoreContents = await File.ReadAllTextAsync(Path.Combine(projectFolderPath, ".gitignore"));
        gitIgnoreContents.Should().Contain("node_modules/");
    }

    [Test]
    public async Task CreateFromTemplate_ExistingGitIgnore_LeavesItUnchanged()
    {
        var template = _projectTemplateService.GetDefaultTemplate();

        var projectFolderPath = Path.Combine(_tempRootPath, "ExistingRepo");
        Directory.CreateDirectory(projectFolderPath);
        var gitIgnorePath = Path.Combine(projectFolderPath, ".gitignore");
        var existingContents = "# The user's rules\nnode_modules/\n*.log\n";
        await File.WriteAllTextAsync(gitIgnorePath, existingContents);

        var result = await _projectTemplateService.CreateFromTemplateAsync(projectFolderPath, template);

        result.IsSuccess.Should().BeTrue();

        var gitIgnoreContents = await File.ReadAllTextAsync(gitIgnorePath);
        gitIgnoreContents.Should().Be(existingContents);
    }
}
