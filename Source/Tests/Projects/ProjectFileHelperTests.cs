using Celbridge.Projects;
using Celbridge.Tests.FileSystem;

namespace Celbridge.Tests.Projects;

/// <summary>
/// Tests finding a project file's folder and the project's name. Also tests finding the .celbridge files in a folder,
/// and the project file on a command line.
/// </summary>
[TestFixture]
public class ProjectFileHelperTests
{
    private string _folderPath = null!;
    private string _workingFolderPath = null!;

    [SetUp]
    public void Setup()
    {
        _folderPath = Path.Combine(
            Path.GetTempPath(),
            "Celbridge",
            nameof(ProjectFileHelperTests),
            Guid.NewGuid().ToString("N"));

        Directory.CreateDirectory(_folderPath);

        _workingFolderPath = Path.Combine(_folderPath, "Working");
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_folderPath))
        {
            Directory.Delete(_folderPath, recursive: true);
        }
    }

    [Test]
    public async Task FindCelbridgeFiles_FindsFilesInAnyCaseDirectlyInTheFolder()
    {
        var lowerCasePath = WriteFile("acme.celbridge");
        var upperCasePath = WriteFile("Other.CELBRIDGE");
        WriteFile("readme.md");
        WriteFile(Path.Combine("nested", "Nested.celbridge"));

        var findResult = await ProjectFileHelper.FindCelbridgeFilesAsync(_folderPath, TestFileSystem.CreateLocal());

        findResult.IsSuccess.Should().BeTrue(findResult.MessageChain);
        findResult.Value.Should().BeEquivalentTo(lowerCasePath, upperCasePath);
    }

    [Test]
    public async Task FindCelbridgeFiles_MissingFolder_FindsNone()
    {
        var missingFolderPath = Path.Combine(_folderPath, "Missing");

        var findResult = await ProjectFileHelper.FindCelbridgeFilesAsync(missingFolderPath, TestFileSystem.CreateLocal());

        findResult.IsSuccess.Should().BeTrue(findResult.MessageChain);
        findResult.Value.Should().BeEmpty();
    }

    [Test]
    public void GetProjectFolderPath_IsTheFullFolderPathWithNoTrailingSeparator()
    {
        var projectFilePath = Path.Combine(_folderPath, "Acme.celbridge");

        ProjectFileHelper.GetProjectFolderPath(projectFilePath).Should().Be(_folderPath);
    }

    [Test]
    public void GetProjectFolderPath_ProjectAtTheRootOfADrive_IsTheRoot()
    {
        var rootPath = Path.GetPathRoot(_folderPath)!;
        var projectFilePath = Path.Combine(rootPath, "Acme.celbridge");

        ProjectFileHelper.GetProjectFolderPath(projectFilePath).Should().Be(rootPath);
    }

    [Test]
    public void GetProjectName_IsTheNameOfTheProjectFolder()
    {
        var projectFilePath = Path.Combine(_folderPath, "Acme", "project.celbridge");

        var nameResult = ProjectFileHelper.GetProjectName(projectFilePath);

        nameResult.IsSuccess.Should().BeTrue(nameResult.MessageChain);
        nameResult.Value.Should().Be("Acme");
    }

    [Test]
    public void GetProjectName_ProjectAtTheRootOfADrive_Fails()
    {
        var rootPath = Path.GetPathRoot(_folderPath)!;
        var projectFilePath = Path.Combine(rootPath, "project.celbridge");

        ProjectFileHelper.GetProjectName(projectFilePath).IsFailure.Should().BeTrue();
    }

    [Test]
    public void GetProjectName_ProjectAtTheRootOfANetworkShare_Fails()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Ignore("Only Windows opens a network share by its UNC path.");
        }

        ProjectFileHelper.GetProjectName(@"\\server\share\project.celbridge").IsFailure.Should().BeTrue();
        ProjectFileHelper.GetProjectName(@"\\server\share\Acme\project.celbridge").Value.Should().Be("Acme");
    }

    [Test]
    public void FindProjectFile_OpensTheFirstProjectFileAndIgnoresOtherArguments()
    {
        var firstProjectFile = Path.Combine(Path.GetTempPath(), "First", "First.celbridge");
        var secondProjectFile = Path.Combine(Path.GetTempPath(), "Second", "Second.celbridge");
        var arguments = new List<string>
        {
            "--verbose",
            "notes.txt",
            firstProjectFile,
            secondProjectFile
        };

        var projectFile = ProjectFileHelper.FindProjectFile(arguments, _workingFolderPath);

        projectFile.Should().Be(firstProjectFile);
    }

    [Test]
    public void FindProjectFile_RelativePath_IsTakenRelativeToTheWorkingFolder()
    {
        var relativePath = Path.Combine("Acme", "Acme.celbridge");
        var arguments = new List<string>
        {
            relativePath
        };

        var projectFile = ProjectFileHelper.FindProjectFile(arguments, _workingFolderPath);

        projectFile.Should().Be(Path.Combine(_workingFolderPath, "Acme", "Acme.celbridge"));
    }

    [Test]
    public void FindProjectFile_MatchesTheExtensionInAnyCase()
    {
        var upperCasePath = Path.Combine(_workingFolderPath, "Acme.CELBRIDGE");
        var arguments = new List<string>
        {
            upperCasePath
        };

        var projectFile = ProjectFileHelper.FindProjectFile(arguments, _workingFolderPath);

        projectFile.Should().Be(upperCasePath);
    }

    [Test]
    public void FindProjectFile_NoProjectFile_ReturnsNull()
    {
        var arguments = new List<string>
        {
            "--verbose",
            "notes.txt"
        };

        var projectFile = ProjectFileHelper.FindProjectFile(arguments, _workingFolderPath);

        projectFile.Should().BeNull();
    }

    private string WriteFile(string relativePath)
    {
        var filePath = Path.Combine(_folderPath, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
        File.WriteAllText(filePath, string.Empty);

        return filePath;
    }
}
