using Celbridge.Packages;
using Celbridge.Settings;
using Celbridge.WebHost;
using Celbridge.WebHost.Services;
using Celbridge.Workspace;

namespace Celbridge.Tests.WebHost;

[TestFixture]
public class WebViewServiceSupportTests
{
    private IWorkspaceWrapper _workspaceWrapper = null!;
    private IWorkspaceService _workspaceService = null!;
    private IDocumentsService _documentsService = null!;
    private IPackageService _packageService = null!;
    private ISafeModeService _safeModeService = null!;
    private ISettingsService _settingsService = null!;
    private WebViewService _webViewService = null!;

    [SetUp]
    public void SetUp()
    {
        _documentsService = Substitute.For<IDocumentsService>();
        _packageService = Substitute.For<IPackageService>();
        _safeModeService = Substitute.For<ISafeModeService>();
        _settingsService = Substitute.For<ISettingsService>();

        _workspaceService = Substitute.For<IWorkspaceService>();
        _workspaceService.DocumentsService.Returns(_documentsService);
        _workspaceService.PackageService.Returns(_packageService);
        _workspaceService.SafeModeService.Returns(_safeModeService);

        _workspaceWrapper = Substitute.For<IWorkspaceWrapper>();
        _workspaceWrapper.WorkspaceService.Returns(_workspaceService);
        _workspaceWrapper.HasWorkspaceService.Returns(true);
        _workspaceWrapper.IsWorkspaceLoaded.Returns(true);

        _documentsService.GetOpenDocuments().Returns(Array.Empty<OpenDocumentInfo>());
        _packageService.GetContributingPackage(Arg.Any<EditorId>()).Returns((Package?)null);

        _webViewService = new WebViewService(
            _settingsService,
            _workspaceWrapper,
            Substitute.For<IWebViewPlatform>());
    }

    [Test]
    public void DeveloperToolsAvailability_DefaultValue_IsNotEnabled()
    {
        // An unset value must leave Developer Tools disabled.
        default(DeveloperToolsAvailability).Should().NotBe(DeveloperToolsAvailability.Enabled);
    }

    [TestCase(false, DeveloperToolsAvailability.DisabledInSettings)]
    [TestCase(true, DeveloperToolsAvailability.Enabled)]
    public void GetDeveloperToolsAvailability_FollowsTheSetting(bool isSettingEnabled, DeveloperToolsAvailability expected)
    {
        _settingsService.Get(SettingCatalog.Application.DeveloperTools).Returns(isSettingEnabled);

        _webViewService.GetDeveloperToolsAvailability().Should().Be(expected);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void GetDeveloperToolsAvailability_InSafeMode_IsDisabledBySafeMode(bool isSettingEnabled)
    {
        _settingsService.Get(SettingCatalog.Application.DeveloperTools).Returns(isSettingEnabled);
        _safeModeService.IsActive.Returns(true);

        _webViewService.GetDeveloperToolsAvailability().Should().Be(DeveloperToolsAvailability.DisabledBySafeMode);
    }

    [Test]
    public void GetDeveloperToolsAvailability_WithNoWorkspace_FollowsTheSetting()
    {
        _settingsService.Get(SettingCatalog.Application.DeveloperTools).Returns(true);
        _workspaceWrapper.HasWorkspaceService.Returns(false);

        _webViewService.GetDeveloperToolsAvailability().Should().Be(DeveloperToolsAvailability.Enabled);
    }

    [Test]
    public void GetWebViewToolSupport_DocumentNotOpen_AdvisesToOpenWithDocumentOpen()
    {
        var support = _webViewService.GetWebViewToolSupport(new ResourceKey("docs/missing.html"));

        support.IsSupported.Should().BeFalse();
        support.Reason.Should().Contain("docs/missing.html");
        support.Reason.Should().Contain("not open in the editor");
        support.Reason.Should().Contain("document_open");
    }

    [Test]
    public void GetWebViewToolSupport_PackageBlocksDeveloperTools_NamesThePackageAndPolicy()
    {
        var resource = new ResourceKey("budget.spreadsheet");
        var editorId = "celbridge.spreadsheet.spreadsheet-document";
        SetOpenDocuments(new OpenDocumentInfo(resource, new DocumentAddress(0, 0, 0), new EditorId(editorId)));

        var blockedPackage = new Package
        {
            Info = new PackageInfo
            {
                Name = "celbridge.spreadsheet",
                DeveloperToolsPolicy = DeveloperToolsPolicy.Block
            }
        };
        _packageService.GetContributingPackage(new EditorId(editorId)).Returns(blockedPackage);

        var support = _webViewService.GetWebViewToolSupport(resource);

        support.IsSupported.Should().BeFalse();
        support.Reason.Should().Contain("celbridge.spreadsheet");
        support.Reason.Should().Contain("blocks Developer Tools");
        support.Reason.Should().Contain("policy");
    }

    [Test]
    public void GetWebViewToolSupport_NoWorkspaceLoaded_ReportsNoProjectLoaded()
    {
        // Without a workspace there can be no open documents, so the resource
        // cannot be supported.
        _workspaceWrapper.IsWorkspaceLoaded.Returns(false);

        var support = _webViewService.GetWebViewToolSupport(new ResourceKey("any.html"));

        support.IsSupported.Should().BeFalse();
        support.Reason.Should().Contain("No project is loaded");
    }

    [Test]
    public void GetWebViewToolSupport_OpenInOtherwiseSupportedEditor_ReportsSupported()
    {
        var resource = new ResourceKey("notes/note.note");
        var editorId = "celbridge.notes.note-document";
        SetOpenDocuments(new OpenDocumentInfo(resource, new DocumentAddress(0, 0, 0), new EditorId(editorId)));

        var allowedPackage = new Package
        {
            Info = new PackageInfo
            {
                Name = "celbridge.notes",
                DeveloperToolsPolicy = DeveloperToolsPolicy.Allow
            }
        };
        _packageService.GetContributingPackage(new EditorId(editorId)).Returns(allowedPackage);

        var support = _webViewService.GetWebViewToolSupport(resource);

        support.IsSupported.Should().BeTrue();
        support.Reason.Should().BeNull();
    }

    private void SetOpenDocuments(params OpenDocumentInfo[] documents)
    {
        _documentsService.GetOpenDocuments().Returns(documents);
    }
}
