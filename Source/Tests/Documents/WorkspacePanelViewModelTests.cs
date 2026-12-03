using Celbridge.Commands;
using Celbridge.Documents;
using Celbridge.Documents.ViewModels;
using Celbridge.Messaging;
using Celbridge.Messaging.Services;
using Celbridge.UserInterface;
using Celbridge.Workspace;

namespace Celbridge.Tests.Documents;

/// <summary>
/// Covers the workspace panel view model's unload path, and the title a rail shortcut gives a tab. The
/// application shell tears the workspace down while the workspace's view is still in the visual tree. So
/// Unloaded reaches the view model after the workspace service has gone.
/// </summary>
[TestFixture]
public class WorkspacePanelViewModelTests
{
    private static readonly ResourceKey WorkshopResource = new("temp:workshop.browser");
    private static readonly ResourceKey NotesResource = new("Notes.md");

    private IMessengerService _messengerService = null!;
    private IWorkspaceWrapper _workspaceWrapper = null!;
    private IUtilityService _utilityService = null!;
    private WorkspacePanelViewModel _viewModel = null!;

    [SetUp]
    public void Setup()
    {
        _messengerService = new MessengerService();

        var bindableSettings = Substitute.For<IBindableWorkspaceSettings>();

        var workspaceService = Substitute.For<IWorkspaceService>();
        workspaceService.DocumentsService.Returns(Substitute.For<IDocumentsService>());
        workspaceService.BindableWorkspaceSettings.Returns(bindableSettings);

        _utilityService = Substitute.For<IUtilityService>();
        _utilityService.GetRailItems().Returns(Array.Empty<UtilityRailItem>());
        workspaceService.UtilityService.Returns(_utilityService);

        _workspaceWrapper = Substitute.For<IWorkspaceWrapper>();
        _workspaceWrapper.WorkspaceService.Returns(workspaceService);
        _workspaceWrapper.HasWorkspaceService.Returns(true);

        _viewModel = new WorkspacePanelViewModel(
            _messengerService,
            Substitute.For<ICommandService>(),
            Substitute.For<ILayoutService>(),
            _workspaceWrapper);
    }

    private static UtilityRailItem CreateShortcutItem(ResourceKey fileResource, string displayName, string description)
    {
        return UtilityRailItem.CreateDocumentShortcut(
            RailItemGroup.ProjectItem,
            EditorId.Create("project", "shortcut-1"),
            "document-shortcut-1-utility-button",
            "pin",
            displayName,
            displayName,
            description,
            fileResource,
            EditorId.Empty,
            WorkspaceArea.Main);
    }

    [Test]
    public void ResolveShortcutTabInfo_FileOutsideTheProject_TakesTheShortcutsNameAndDescription()
    {
        var shortcutItem = CreateShortcutItem(WorkshopResource, "Workshop", "Find content made by others.");
        var railItems = new List<UtilityRailItem>
        {
            shortcutItem
        };
        _utilityService.GetRailItems().Returns(railItems);

        var shortcutInfo = _viewModel.ResolveShortcutTabInfo(WorkshopResource);

        shortcutInfo.Should().NotBeNull();
        shortcutInfo!.Title.Should().Be("Workshop");
        shortcutInfo.Tooltip.Should().Be("Find content made by others.");
    }

    [Test]
    public void ResolveShortcutTabInfo_ShortcutWithoutADescription_UsesTheNameAsTheTooltip()
    {
        var shortcutItem = CreateShortcutItem(WorkshopResource, "Workshop", string.Empty);
        var railItems = new List<UtilityRailItem>
        {
            shortcutItem
        };
        _utilityService.GetRailItems().Returns(railItems);

        var shortcutInfo = _viewModel.ResolveShortcutTabInfo(WorkshopResource);

        shortcutInfo.Should().NotBeNull();
        shortcutInfo!.Tooltip.Should().Be("Workshop");
    }

    [Test]
    public void ResolveShortcutTabInfo_FileInsideTheProject_GivesNothing()
    {
        // The Explorer shows a project file by its own name, so the file's tab keeps that name.
        var shortcutItem = CreateShortcutItem(NotesResource, "Notes.md", "The team's notes.");
        var railItems = new List<UtilityRailItem>
        {
            shortcutItem
        };
        _utilityService.GetRailItems().Returns(railItems);

        var shortcutInfo = _viewModel.ResolveShortcutTabInfo(NotesResource);

        shortcutInfo.Should().BeNull();
    }

    [Test]
    public void ResolveShortcutTabInfo_AfterWorkspaceTeardown_DoesNotThrow()
    {
        // A document can finish opening after the project closes. Asking the wrapper for the workspace service
        // then throws.
        var shortcutItem = CreateShortcutItem(WorkshopResource, "Workshop", string.Empty);
        var railItems = new List<UtilityRailItem>
        {
            shortcutItem
        };
        _utilityService.GetRailItems().Returns(railItems);

        _workspaceWrapper.HasWorkspaceService.Returns(false);
        _workspaceWrapper.WorkspaceService.Returns(
            _ => throw new InvalidOperationException("Failed to acquire workspace because no workspace is loaded"));

        var resolve = () => _viewModel.ResolveShortcutTabInfo(WorkshopResource);

        resolve.Should().NotThrow();
    }

    [Test]
    public void OnViewUnloaded_WithLiveWorkspace_ReachesTheSettingsToUnsubscribe()
    {
        _viewModel.OnViewUnloaded();

        // The guard must not skip the unsubscribe while the workspace is still there to unsubscribe from.
        _ = _workspaceWrapper.Received().WorkspaceService;
    }

    [Test]
    public void OnViewUnloaded_AfterWorkspaceTeardown_DoesNotThrow()
    {
        // The workspace is disposed before its view leaves the visual tree, so asking the wrapper for the
        // workspace service here would throw rather than return it.
        _workspaceWrapper.HasWorkspaceService.Returns(false);
        _workspaceWrapper.WorkspaceService.Returns(
            _ => throw new InvalidOperationException("Failed to acquire workspace because no workspace is loaded"));

        var unload = () => _viewModel.OnViewUnloaded();

        unload.Should().NotThrow();
    }
}
