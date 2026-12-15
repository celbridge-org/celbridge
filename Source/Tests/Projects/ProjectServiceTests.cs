using Celbridge.Dependencies;
using Celbridge.FileSystem;
using Celbridge.Projects;
using Celbridge.Projects.Services;
using Celbridge.Settings;
using Celbridge.Tests.Helpers;
using Celbridge.Messaging;
using Celbridge.Messaging.Services;
using Celbridge.Resources;

namespace Celbridge.Tests.Projects;

/// <summary>
/// Covers the recent projects list: the order it comes back in, the entries it drops, and how the list
/// excludes the open project by its path. Also covers creating a project, the trust of a project, and a failed
/// install of a dependency recorded on the project.
/// </summary>
[TestFixture]
public class ProjectServiceTests
{
    private static readonly string NewestProject = MakeProjectFilePath("Newest");
    private static readonly string DeletedProject = MakeProjectFilePath("Deleted");
    private static readonly string OldestProject = MakeProjectFilePath("Oldest");

    private ISettingsService _settingsService = null!;
    private ILocalFileSystem _fileSystem = null!;
    private IMessengerService _messengerService = null!;
    private IProjectTemplateService _projectTemplateService = null!;
    private FakeProjectDataFolderService _projectDataFolderService = null!;
    private ProjectService _projectService = null!;

    [SetUp]
    public void Setup()
    {
        _settingsService = Substitute.For<ISettingsService>();
        _fileSystem = Substitute.For<ILocalFileSystem>();

        // Nothing exists until a test says so.
        _fileSystem.GetInfoAsync(Arg.Any<string>())
            .Returns(callInfo => Result<StorageItemInfo>.Fail($"No item at '{callInfo.Arg<string>()}'"));

        StubProjectExists(NewestProject);
        StubProjectExists(OldestProject);
        StubProjectMissing(DeletedProject);

        _projectDataFolderService = new FakeProjectDataFolderService();

        var projectFactory = new ProjectFactory(
            new NullLogger<ProjectFactory>(),
            _projectDataFolderService,
            _fileSystem);

        _messengerService = new MessengerService();
        _projectTemplateService = Substitute.For<IProjectTemplateService>();

        _projectService = new ProjectService(
            new NullLogger<ProjectService>(),
            _settingsService,
            _messengerService,
            projectFactory,
            _projectTemplateService,
            _projectDataFolderService,
            _fileSystem);
    }

    [Test]
    public async Task CreateProject_ClearsTheDataFolderOfItsPathFirst()
    {
        // A project deleted from this path leaves its data folder behind. The new project must not inherit it.
        var projectFilePath = MakeProjectFilePath("Created");
        StubProjectMissing(projectFilePath);

        var template = CreateEmptyTemplate();
        var clearedBeforeTheTemplate = false;
        var projectFolderPath = Path.GetDirectoryName(projectFilePath)!;
        _projectTemplateService.CreateFromTemplateAsync(projectFolderPath, template)
            .Returns(_ =>
            {
                clearedBeforeTheTemplate = _projectDataFolderService.ClearedPaths.Contains(projectFilePath);
                return Result.Ok();
            });

        var result = await _projectService.CreateProjectAsync(new NewProjectConfig(projectFilePath, template));

        result.IsSuccess.Should().BeTrue();
        clearedBeforeTheTemplate.Should().BeTrue();
    }

    [Test]
    public async Task CreateProject_MarksTheNewProjectTrusted()
    {
        // A project created on this machine never asks whether the user trusts it.
        var projectFilePath = MakeProjectFilePath("Created");
        StubProjectMissing(projectFilePath);

        var template = CreateEmptyTemplate();
        var projectFolderPath = Path.GetDirectoryName(projectFilePath)!;
        _projectTemplateService.CreateFromTemplateAsync(projectFolderPath, template)
            .Returns(Result.Ok());

        var result = await _projectService.CreateProjectAsync(new NewProjectConfig(projectFilePath, template));

        result.IsSuccess.Should().BeTrue();
        (await _projectService.IsTrustedAsync(projectFilePath)).Should().BeTrue();
    }

    [Test]
    public async Task AssumeTrusted_TrustsAProjectWithoutReadingOrRecordingTheTrust()
    {
        _projectService.AssumeTrusted();

        (await _projectService.IsTrustedAsync(NewestProject)).Should().BeTrue();
        _projectDataFolderService.TrustReads.Should().Be(0);
        _projectDataFolderService.TrustedPaths.Should().BeEmpty();
    }

    [Test]
    public async Task CreateProject_DataFolderThatCannotBeCleared_CreatesNothing()
    {
        var projectFilePath = MakeProjectFilePath("Created");
        StubProjectMissing(projectFilePath);
        _projectDataFolderService.ClearResult = Result.Fail("The folder is in use");

        var template = CreateEmptyTemplate();
        var result = await _projectService.CreateProjectAsync(new NewProjectConfig(projectFilePath, template));

        result.IsFailure.Should().BeTrue();
        await _projectTemplateService.DidNotReceiveWithAnyArgs().CreateFromTemplateAsync(default!, default!);
    }

    [Test]
    public async Task CreateProject_FolderWithAnotherProjectFile_CreatesNothing()
    {
        // A folder contains at most one project file, whatever its name.
        var projectFilePath = MakeProjectFilePath("Created");
        var projectFolderPath = Path.GetDirectoryName(projectFilePath)!;
        StubFolderContents(projectFolderPath, Path.Combine(projectFolderPath, "Other.CELBRIDGE"));

        var template = CreateEmptyTemplate();
        var result = await _projectService.CreateProjectAsync(new NewProjectConfig(projectFilePath, template));

        result.IsFailure.Should().BeTrue();
        _projectDataFolderService.ClearedPaths.Should().BeEmpty();
        await _projectTemplateService.DidNotReceiveWithAnyArgs().CreateFromTemplateAsync(default!, default!);
    }

    [Test]
    public void ValidateNewProjectConfig_AFolderInAnExistingLocation_IsValid()
    {
        var config = new NewProjectConfig(MakeProjectFilePath("Created"), CreateEmptyTemplate());

        var result = _projectService.ValidateNewProjectConfig(config);

        result.IsSuccess.Should().BeTrue(result.MessageChain);
    }

    [Test]
    public void ValidateNewProjectConfig_AnotherFileName_IsInvalid()
    {
        var projectFilePath = Path.Combine(Path.GetTempPath(), "Created", "Created.celbridge");
        var config = new NewProjectConfig(projectFilePath, CreateEmptyTemplate());

        var result = _projectService.ValidateNewProjectConfig(config);

        result.IsFailure.Should().BeTrue();
    }

    [Test]
    public void ValidateNewProjectConfig_AFolderWithNoName_IsInvalid()
    {
        var rootPath = Path.GetPathRoot(Path.GetTempPath())!;
        var projectFilePath = Path.Combine(rootPath, "project.celbridge");
        var config = new NewProjectConfig(projectFilePath, CreateEmptyTemplate());

        var result = _projectService.ValidateNewProjectConfig(config);

        result.IsFailure.Should().BeTrue();
        result.FirstErrorMessage.Should().Contain("folder has no name");
    }

    [Test]
    public void ALoadedProject_TakesItsNameFromItsFolder()
    {
        var project = LoadProjectNamed(NewestProject);

        project.ProjectName.Should().Be("Newest");
    }

    [Test]
    public void RenamingTheProjectFile_UpdatesTheLoadedProjectIdentity()
    {
        var project = LoadProjectNamed(NewestProject);

        _messengerService.Send(new ResourceKeyChangedMessage(
            new ResourceKey("project.celbridge"),
            new ResourceKey("Renamed.celbridge")));

        var current = _projectService.CurrentProject;
        current.Should().NotBeNull();
        current!.ProjectName.Should().Be("Newest");
        current.ProjectFilePath.Should().Be(Path.Combine(project.ProjectFolderPath, "Renamed.celbridge"));
        current.ProjectFolderPath.Should().Be(project.ProjectFolderPath);
    }

    [Test]
    public void RecordDependencyInstallFailure_PutsTheFailureOnTheCurrentProject()
    {
        LoadProjectNamed(NewestProject);
        var failure = new DependencyInstallFailure(FeatureFlagCatalog.Python, "uv", Result.Fail("The network is down"));

        _projectService.RecordDependencyInstallFailure(failure);

        _projectService.CurrentProject!.DependencyInstallFailure.Should().Be(failure);
    }

    [Test]
    public void RenamingTheProjectFile_KeepsTheDependencyInstallFailure()
    {
        LoadProjectNamed(NewestProject);
        var failure = new DependencyInstallFailure(FeatureFlagCatalog.Python, "uv", Result.Fail("The network is down"));
        _projectService.RecordDependencyInstallFailure(failure);

        _messengerService.Send(new ResourceKeyChangedMessage(
            new ResourceKey("project.celbridge"),
            new ResourceKey("Renamed.celbridge")));

        var current = _projectService.CurrentProject!;
        current.ProjectFilePath.Should().EndWith("Renamed.celbridge");
        current.DependencyInstallFailure.Should().Be(failure);
    }

    [Test]
    public void RenamingTheProjectFile_KeepsTheDataFolder()
    {
        // The data folder belongs to the project folder, which a rename in place leaves alone.
        var project = LoadProjectNamed(NewestProject);
        project.ProjectDataFolderPath.Should().Be(MakeDataFolderPath(NewestProject));

        _messengerService.Send(new ResourceKeyChangedMessage(
            new ResourceKey("project.celbridge"),
            new ResourceKey("Renamed.celbridge")));

        _projectService.CurrentProject!.ProjectDataFolderPath.Should().Be(project.ProjectDataFolderPath);
    }

    [Test]
    public void RenamingTheProjectFile_RewritesItsRecentProjectsEntryInPlace()
    {
        var project = LoadProjectNamed(NewestProject);

        var stored = new List<string> { OldestProject, project.ProjectFilePath, DeletedProject };
        _settingsService.Get(SettingCatalog.Project.RecentProjects).Returns(stored);

        _messengerService.Send(new ResourceKeyChangedMessage(
            new ResourceKey("project.celbridge"),
            new ResourceKey("Renamed.celbridge")));

        var renamedPath = Path.Combine(project.ProjectFolderPath, "Renamed.celbridge");
        _settingsService.Received().Set(
            SettingCatalog.Project.RecentProjects,
            Arg.Is<List<string>>(list => list.Count == 3 && list[1] == renamedPath));
    }

    [Test]
    public void MovingTheProjectFileIntoAFolder_LeavesTheLoadedProjectAlone()
    {
        // A move changes the project folder, which the loaded workspace has already resolved every path
        // against, so it is reported rather than reconciled.
        var project = LoadProjectNamed(NewestProject);

        _messengerService.Send(new ResourceKeyChangedMessage(
            new ResourceKey("project.celbridge"),
            new ResourceKey("sub/project.celbridge")));

        _projectService.CurrentProject!.ProjectFilePath.Should().Be(project.ProjectFilePath);
    }

    [Test]
    public void GetRecentProjects_ReturnsTheStoredOrder()
    {
        // The load path inserts at the front, so the stored order is most recently opened first.
        StubStoredProjects(NewestProject, OldestProject);

        var recentProjects = _projectService.GetRecentProjects(excludeCurrentProject: false);

        recentProjects.Select(recentProject => recentProject.ProjectFilePath)
            .Should().Equal(NewestProject, OldestProject);
    }

    [Test]
    public void GetRecentProjects_DropsProjectsThatAreNoLongerOnDisk()
    {
        StubStoredProjects(NewestProject, DeletedProject, OldestProject);

        var recentProjects = _projectService.GetRecentProjects(excludeCurrentProject: false);

        recentProjects.Select(recentProject => recentProject.ProjectFilePath)
            .Should().Equal(NewestProject, OldestProject);
    }

    [Test]
    public void GetRecentProjects_ExcludingTheCurrentProject_KeepsTheMostRecentEntryWhenNoProjectIsOpen()
    {
        StubStoredProjects(NewestProject, OldestProject);

        var recentProjects = _projectService.GetRecentProjects(excludeCurrentProject: true);

        // Home asks for the list right after a close, before the project is cleared elsewhere. Dropping the
        // first entry outright would hide the project the user just closed.
        recentProjects.Select(recentProject => recentProject.ProjectFilePath)
            .Should().Equal(NewestProject, OldestProject);
    }

    [Test]
    public void GetRecentProjects_TakesEachNameFromTheProjectFolder()
    {
        StubStoredProjects(NewestProject);

        var recentProjects = _projectService.GetRecentProjects(excludeCurrentProject: false);

        var projectFolderPath = Path.GetDirectoryName(NewestProject)!;
        recentProjects.Should().Equal(new RecentProject(NewestProject, projectFolderPath, "Newest"));
    }

    [Test]
    public void GetRecentProjects_DropsAProjectInAFolderWithNoName()
    {
        var rootPath = Path.GetPathRoot(Path.GetTempPath())!;
        var rootProject = Path.Combine(rootPath, "project.celbridge");
        StubProjectExists(rootProject);
        StubStoredProjects(rootProject, OldestProject);

        var recentProjects = _projectService.GetRecentProjects(excludeCurrentProject: false);

        recentProjects.Select(recentProject => recentProject.ProjectFilePath)
            .Should().Equal(OldestProject);
    }

    [Test]
    public void ReplaceRecentProject_AProjectThatIsNotListed_ChangesNothing()
    {
        StubStoredProjects(NewestProject);

        _projectService.ReplaceRecentProject(OldestProject, DeletedProject);

        _settingsService.DidNotReceiveWithAnyArgs().Set(SettingCatalog.Project.RecentProjects, default!);
    }

    [Test]
    public void ReplaceRecentProject_WhenTheNewPathIsAlreadyListed_ListsTheProjectOnce()
    {
        var olderNameFilePath = Path.Combine(Path.GetDirectoryName(NewestProject)!, "Newest.celbridge");
        StubStoredProjects(NewestProject, OldestProject, olderNameFilePath);

        _projectService.ReplaceRecentProject(olderNameFilePath, NewestProject);

        var expectedProjects = new[] { OldestProject, NewestProject };
        _settingsService.Received(1).Set(
            SettingCatalog.Project.RecentProjects,
            Arg.Is<List<string>>(projects => projects.SequenceEqual(expectedProjects)));
    }

    // Use the platform's separators, because the service splits each path into a folder and a file.
    private static string MakeProjectFilePath(string projectName)
    {
        return Path.Combine(Path.GetTempPath(), projectName, "project.celbridge");
    }

    private static string MakeDataFolderPath(string projectFilePath)
    {
        var projectFolderPath = Path.GetDirectoryName(projectFilePath);

        return Path.Combine(Path.GetTempPath(), "Data", Path.GetFileName(projectFolderPath)!);
    }

    // A fake IProjectDataFolderService that records each clear and returns ClearResult.
    private sealed class FakeProjectDataFolderService : IProjectDataFolderService
    {
        public List<string> ClearedPaths { get; } = new();

        public Result ClearResult { get; set; } = Result.Ok();

        public string GetDataFolderPath(string projectFilePath) => MakeDataFolderPath(projectFilePath);

        public Task<Result<string>> EnsureDataFolderAsync(string projectFilePath)
        {
            return Task.FromResult(Result<string>.Ok(GetDataFolderPath(projectFilePath)));
        }

        public Task<Result> ClearDataFolderAsync(string projectFilePath)
        {
            ClearedPaths.Add(projectFilePath);
            return Task.FromResult(ClearResult);
        }

        public List<string> TrustedPaths { get; } = new();

        public int TrustReads { get; private set; }

        public Task<bool> IsTrustedAsync(string projectFilePath)
        {
            TrustReads++;
            return Task.FromResult(TrustedPaths.Contains(projectFilePath));
        }

        public Task<Result> MarkTrustedAsync(string projectFilePath)
        {
            TrustedPaths.Add(projectFilePath);
            return Task.FromResult(Result.Ok());
        }
    }

    private static ProjectTemplate CreateEmptyTemplate()
    {
        return new ProjectTemplate
        {
            Id = "Empty",
            Name = "Empty Project",
            Description = "An empty project",
            Icon = "bs-file-earmark"
        };
    }

    [Test]
    public void IsProjectFile_MatchesTheProjectFileAndNothingElse()
    {
        // The key's canonical form carries a "project:" root prefix, so a comparison against the bare
        // file name has to use Path rather than ToString.
        var project = LoadProjectNamed(NewestProject);

        project.IsProjectFile(new ResourceKey("project.celbridge")).Should().BeTrue();
        project.IsProjectFile(new ResourceKey("Other.celbridge")).Should().BeFalse();
        project.IsProjectFile(new ResourceKey("sub/project.celbridge")).Should().BeFalse();
        project.IsProjectFile(new ResourceKey("temp:project.celbridge")).Should().BeFalse();
    }

    [Test]
    public void ProjectFileResource_IsTheProjectFileNameAtTheProjectRoot()
    {
        var project = LoadProjectNamed(NewestProject);

        project.ProjectFileResource.Should().Be(new ResourceKey("project.celbridge"));
    }

    // Loads a project through the real service so CurrentProject is populated the way the rename handler
    // finds it. The stubbed file system makes the config parse fail, which these tests do not care about.
    private IProject LoadProjectNamed(string projectFilePath)
    {
        // An unstubbed settings read returns null, which the recent-projects update would throw on.
        StubStoredProjects();

        var migrationResult = MigrationResult.Success();
        var loadResult = _projectService.LoadProjectAsync(projectFilePath, migrationResult, isTrusted: true).GetAwaiter().GetResult();
        loadResult.IsSuccess.Should().BeTrue();

        return loadResult.Value;
    }

    private void StubStoredProjects(params string[] projectFilePaths)
    {
        var storedProjects = new List<string>(projectFilePaths);
        _settingsService.Get(SettingCatalog.Project.RecentProjects).Returns(storedProjects);
    }

    private void StubProjectExists(string projectFilePath)
    {
        var itemInfo = new StorageItemInfo(StorageItemKind.File, 0, DateTime.UnixEpoch, default);
        _fileSystem.GetInfoAsync(projectFilePath).Returns(Result<StorageItemInfo>.Ok(itemInfo));
    }

    private void StubFolderContents(string folderPath, params string[] filePaths)
    {
        var folderInfo = new StorageItemInfo(StorageItemKind.Folder, 0, DateTime.UnixEpoch, default);
        _fileSystem.GetInfoAsync(folderPath).Returns(Result<StorageItemInfo>.Ok(folderInfo));

        IReadOnlyList<FileSystemEntry> entries = filePaths
            .Select(filePath => new FileSystemEntry(filePath, StorageItemKind.File, 0, DateTime.UnixEpoch, default))
            .ToList();
        _fileSystem.EnumerateAsync(folderPath, Arg.Any<string>(), false).Returns(entries.OkResult());
    }

    private void StubProjectMissing(string projectFilePath)
    {
        _fileSystem.GetInfoAsync(projectFilePath)
            .Returns(Result<StorageItemInfo>.Fail($"No item at '{projectFilePath}'"));
    }
}
