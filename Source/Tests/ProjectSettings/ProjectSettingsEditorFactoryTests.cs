using Celbridge.Documents;
using Celbridge.Documents.Services;
using Celbridge.Packages;
using Celbridge.Projects;
using Celbridge.Projects.Services;
using Celbridge.ProjectSettings;
using Microsoft.Extensions.Localization;

namespace Celbridge.Tests.ProjectSettings;

/// <summary>
/// Covers the claim the Project Settings editor makes on .celbridge files. A folder may hold several
/// configurations, and only the loaded one has a reconciliation behind it, so the rest resolve to the
/// Code Editor and are hand-edited as TOML.
/// </summary>
[TestFixture]
public class ProjectSettingsEditorFactoryTests
{
    private static string ProjectFolderPath =>
        OperatingSystem.IsWindows() ? @"C:\Projects\Acme" : "/projects/acme";

    private static string ProjectDataFolderPath =>
        OperatingSystem.IsWindows() ? @"C:\Data\Acme" : "/data/acme";

    private IProjectService _projectService = null!;
    private ProjectSettingsEditorFactory _factory = null!;

    [SetUp]
    public void Setup()
    {
        var stringLocalizer = Substitute.For<IStringLocalizer>();
        stringLocalizer[Arg.Any<string>()].Returns(callInfo =>
        {
            var name = (string)callInfo[0];
            return new LocalizedString(name, name);
        });

        _projectService = Substitute.For<IProjectService>();
        StubCurrentProject("project.celbridge");

        _factory = new ProjectSettingsEditorFactory(stringLocalizer, _projectService);
    }

    [Test]
    public void CanHandleResource_TheLoadedProjectFile_IsClaimed()
    {
        _factory.CanHandleResource(new ResourceKey("project.celbridge")).Should().BeTrue();
    }

    [Test]
    public void CanHandleResource_AnotherFileWithTheProjectExtension_IsNotClaimed()
    {
        _factory.CanHandleResource(new ResourceKey("Other.celbridge")).Should().BeFalse();
    }

    [Test]
    public void CanHandleResource_WithNoProjectLoaded_IsNotClaimed()
    {
        _projectService.CurrentProject.Returns((IProject?)null);

        _factory.CanHandleResource(new ResourceKey("project.celbridge")).Should().BeFalse();
    }

    [Test]
    public void DocumentTabTitle_IsTheEditorsOwnName()
    {
        // One project is loaded, so the file name disambiguates nothing, and the tab answers to the same
        // name as the rail button that opens it.
        _factory.DocumentTabTitle.Should().NotBeEmpty();
        _factory.DocumentTabTitle.Should().Be(_factory.DisplayName);
    }

    [Test]
    public void PickList_ForTheLoadedProjectFile_OffersBothEditors()
    {
        var registry = CreateRegistry();

        var candidates = registry.GetUserPickableFactoriesForResource(new ResourceKey("project.celbridge"));

        candidates.Select(candidate => candidate.EditorId).Should().Equal(
            BuiltInEditors.ProjectSettingsEditorId,
            BuiltInEditors.CodeEditorId);
    }

    [Test]
    public void TheProjectFileType_IsReserved_SoNoSidecarOrAssociationCanReassignIt()
    {
        var registry = CreateRegistry();

        registry.IsReservedResource(new ResourceKey("project.celbridge")).Should().BeTrue();

        // Other .celbridge files open in the code editor, but their extension is still reserved.
        registry.IsReservedResource(new ResourceKey("Other.celbridge")).Should().BeTrue();
    }

    [Test]
    public void PickList_ForAnotherFileWithTheProjectExtension_IsOnlyTheCodeEditor()
    {
        // The Open with menu is hidden when there is only one editor to choose from.
        var registry = CreateRegistry();

        var candidates = registry.GetUserPickableFactoriesForResource(new ResourceKey("Other.celbridge"));

        candidates.Select(candidate => candidate.EditorId).Should().Equal(BuiltInEditors.CodeEditorId);
    }

    private DocumentEditorRegistry CreateRegistry()
    {
        var textBinarySniffer = Substitute.For<ITextBinarySniffer>();
        var registry = new DocumentEditorRegistry(textBinarySniffer);

        registry.RegisterFactory(_factory);
        registry.RegisterFactory(CreateCodeEditorFactory());

        return registry;
    }

    // The code editor claims .celbridge for real: the extension is in the languages file-type catalog,
    // so it competes for the project file rather than only appearing as the view-as-text fallback.
    private static IDocumentEditorFactory CreateCodeEditorFactory()
    {
        var factory = Substitute.For<IDocumentEditorFactory>();
        factory.EditorId.Returns(BuiltInEditors.CodeEditorId);
        factory.DisplayName.Returns("Code Editor");
        factory.SupportedExtensions.Returns(new List<string> { ".txt", ProjectFileHelper.ProjectFileExtension });
        factory.CanHandleResource(Arg.Any<ResourceKey>()).Returns(true);

        return factory;
    }

    // A real Project rather than a substitute, so the factory runs the actual IsProjectFile comparison
    // instead of a stub's default answer.
    private void StubCurrentProject(string projectFileName)
    {
        var project = new Project(
            Path.Combine(ProjectFolderPath, projectFileName),
            Path.GetFileName(ProjectFolderPath),
            ProjectFolderPath,
            ProjectDataFolderPath,
            new ProjectConfig(),
            MigrationResult.Success(),
            ConfigIsHealthy: true,
            ConfigLoadFailure: null,
            IsTrusted: true);

        _projectService.CurrentProject.Returns(project);
    }
}
