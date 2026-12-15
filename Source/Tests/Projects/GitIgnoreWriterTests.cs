using Celbridge.Projects;
using Celbridge.Tests.FileSystem;

namespace Celbridge.Tests.Projects;

/// <summary>
/// Tests the .gitignore that a new project gets, in a folder that has none and in a folder that already has one.
/// </summary>
[TestFixture]
public class GitIgnoreWriterTests
{
    private ILocalFileSystem _fileSystem = null!;
    private string _folderPath = null!;
    private string _gitIgnorePath = null!;

    [SetUp]
    public void Setup()
    {
        _fileSystem = TestFileSystem.CreateLocal();

        _folderPath = Path.Combine(
            Path.GetTempPath(),
            "Celbridge",
            nameof(GitIgnoreWriterTests),
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_folderPath);

        _gitIgnorePath = Path.Combine(_folderPath, ".gitignore");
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
    public async Task AFolderWithNoGitIgnore_GetsCelbridgesOne()
    {
        var result = await GitIgnoreWriter.WriteAsync(_folderPath, _fileSystem);

        result.IsSuccess.Should().BeTrue(result.MessageChain);
        var gitIgnoreContents = await File.ReadAllTextAsync(_gitIgnorePath);
        gitIgnoreContents.Should().Contain("node_modules/");
    }

    [Test]
    public async Task AnExistingGitIgnore_IsUnchanged()
    {
        var existingContents = "# The user's rules\n*.log";
        await File.WriteAllTextAsync(_gitIgnorePath, existingContents);

        var result = await GitIgnoreWriter.WriteAsync(_folderPath, _fileSystem);

        result.IsSuccess.Should().BeTrue(result.MessageChain);
        var gitIgnoreContents = await File.ReadAllTextAsync(_gitIgnorePath);
        gitIgnoreContents.Should().Be(existingContents);
    }
}
