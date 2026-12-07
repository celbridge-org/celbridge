using Celbridge.Messaging;
using Celbridge.Messaging.Services;
using Celbridge.Settings;
using Celbridge.Settings.Services;
using Celbridge.Tests.Helpers;
using Celbridge.Tests.Settings;
using Celbridge.WebHost;
using Celbridge.WebHost.Commands;
using Celbridge.WebHost.Services;
using Celbridge.Workspace;

namespace Celbridge.Tests.WebHost;

/// <summary>
/// Unit tests for the document zoom level: the steps, the service that stores the level, and the command that moves
/// the level. A real settings service over a fake store keeps the level. A real MessengerService carries each change to
/// a view with no control.
/// </summary>
[TestFixture]
public class DocumentZoomTests
{
    private ISettingsService _settingsService = null!;
    private IMessengerService _messengerService = null!;
    private DocumentZoomService _documentZoomService = null!;
    private List<double> _changes = null!;

    [SetUp]
    public void Setup()
    {
        var workspaceWrapper = Substitute.For<IWorkspaceWrapper>();
        workspaceWrapper.IsWorkspaceLoaded.Returns(false);

        _settingsService = new SettingsService(
            new NullLogger<SettingsService>(),
            new FakeSettingsStore(),
            new FakeCredentialStore(),
            workspaceWrapper);

        _messengerService = new MessengerService();
        _changes = new List<double>();
        _messengerService.Register<DocumentZoomChangedMessage>(this, (r, m) => _changes.Add(m.Factor));

        _documentZoomService = new DocumentZoomService(_settingsService, _messengerService);
    }

    [TearDown]
    public void TearDown()
    {
        _messengerService.UnregisterAll(this);
    }

    private async Task<ControlFreeWebView> CreateWebViewAsync(WebViewOptions options)
    {
        var webView = new ControlFreeWebView(
            Substitute.For<IWebViewPlatform>(),
            new NullLogger<ControlFreeWebView>(),
            messengerService: _messengerService);
        await webView.ConfigureAsync(options, Substitute.For<IFeatureFlags>());
        return webView;
    }

    [Test]
    public void Steps_RunFrom75To300()
    {
        DocumentZoomSteps.Smallest.Should().Be(75);
        DocumentZoomSteps.Largest.Should().Be(300);
    }

    [TestCase(100, 110)]
    [TestCase(75, 90)]
    [TestCase(250, 300)]
    [TestCase(300, 300)]
    public void Above_MovesOneStepUpAndStopsAtTheLargest(int percent, int expected)
    {
        DocumentZoomSteps.Above(percent).Should().Be(expected);
    }

    [TestCase(100, 90)]
    [TestCase(90, 75)]
    [TestCase(75, 75)]
    public void Below_MovesOneStepDownAndStopsAtTheSmallest(int percent, int expected)
    {
        DocumentZoomSteps.Below(percent).Should().Be(expected);
    }

    [TestCase(10, 75)]
    [TestCase(104, 100)]
    [TestCase(140, 150)]
    [TestCase(1000, 300)]
    public void Nearest_SnapsAnyPercentageToAStep(int percent, int expected)
    {
        DocumentZoomSteps.Nearest(percent).Should().Be(expected);
    }

    [Test]
    public void ANewInstallation_IsAt100Percent()
    {
        _documentZoomService.Percent.Should().Be(100);
        _documentZoomService.Factor.Should().Be(1.0);
        _documentZoomService.CanZoomIn.Should().BeTrue();
        _documentZoomService.CanZoomOut.Should().BeTrue();
    }

    [Test]
    public void ZoomIn_StoresTheNextStepAndSendsTheChange()
    {
        _documentZoomService.Apply(DocumentZoomChange.ZoomIn);

        _settingsService.Get(SettingCatalog.Application.DocumentZoom).Should().Be(110);
        _documentZoomService.Factor.Should().Be(1.1);
        _changes.Should().Equal(1.1);
    }

    [Test]
    public void ZoomOut_StopsAtTheSmallestStep()
    {
        _documentZoomService.Apply(DocumentZoomChange.ZoomOut);
        _documentZoomService.Apply(DocumentZoomChange.ZoomOut);
        _changes.Clear();

        _documentZoomService.Apply(DocumentZoomChange.ZoomOut);

        _documentZoomService.Percent.Should().Be(75);
        _documentZoomService.CanZoomOut.Should().BeFalse();
        _changes.Should().BeEmpty();
    }

    [Test]
    public void Reset_ReturnsTo100Percent()
    {
        _documentZoomService.Apply(DocumentZoomChange.ZoomIn);
        _documentZoomService.Apply(DocumentZoomChange.ZoomIn);

        _documentZoomService.Apply(DocumentZoomChange.Reset);

        _documentZoomService.Percent.Should().Be(100);
        _changes.Should().Equal(1.1, 1.25, 1.0);
    }

    [Test]
    public void Reset_At100Percent_SendsNothing()
    {
        _documentZoomService.Apply(DocumentZoomChange.Reset);

        _changes.Should().BeEmpty();
    }

    [Test]
    public async Task AChange_ZoomsAViewThatUsesDocumentZoom()
    {
        var webView = await CreateWebViewAsync(new WebViewOptions { UsesDocumentZoom = true });
        var raised = 0;
        webView.ZoomFactorChanged += (sender, e) => raised++;

        _documentZoomService.Apply(DocumentZoomChange.ZoomIn);

        webView.ZoomFactor.Should().Be(1.1);
        webView.AppliedZoomFactors.Should().Equal(1.1);
        raised.Should().Be(1);
    }

    [Test]
    public async Task AChange_SkipsAViewWithoutTheOption()
    {
        var other = await CreateWebViewAsync(WebViewOptions.Default);

        _documentZoomService.Apply(DocumentZoomChange.ZoomIn);

        other.ZoomFactor.Should().Be(1.0);
        other.AppliedZoomFactors.Should().BeEmpty();
    }

    [Test]
    public async Task AChange_SkipsAViewThatHasClosed()
    {
        var webView = await CreateWebViewAsync(new WebViewOptions { UsesDocumentZoom = true });
        webView.Dispose();

        _documentZoomService.Apply(DocumentZoomChange.ZoomIn);

        webView.AppliedZoomFactors.Should().BeEmpty();
    }

    [Test]
    public void AStoredLevelBetweenSteps_ReadsAsTheNearestStep()
    {
        _settingsService.Set(SettingCatalog.Application.DocumentZoom, 140);

        _documentZoomService.Percent.Should().Be(150);
    }

    [Test]
    public async Task TheCommand_AppliesItsChange()
    {
        var command = new SetDocumentZoomCommand(_documentZoomService)
        {
            Change = DocumentZoomChange.ZoomIn
        };

        var result = await command.ExecuteAsync();

        result.IsSuccess.Should().BeTrue();
        _documentZoomService.Percent.Should().Be(110);
    }
}
