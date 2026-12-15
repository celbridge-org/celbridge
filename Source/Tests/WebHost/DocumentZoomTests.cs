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
/// Unit tests for the document zoom: the steps, the service that stores the level, the command that moves the level,
/// and the system's text size. A real settings service over a fake store keeps the level. A real MessengerService
/// carries each change to a view with no control.
/// </summary>
[TestFixture]
public class DocumentZoomTests
{
    private ISettingsService _settingsService = null!;
    private IMessengerService _messengerService = null!;
    private IWebViewPlatform _webViewPlatform = null!;
    private ISystemTextScale _systemTextScale = null!;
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
        _messengerService.Register<DocumentZoomChangedMessage>(this, (r, m) => _changes.Add(m.ZoomFactor));

        _webViewPlatform = Substitute.For<IWebViewPlatform>();
        _webViewPlatform.AppliesSystemTextSize.Returns(false);

        _systemTextScale = Substitute.For<ISystemTextScale>();
        _systemTextScale.Factor.Returns(1.0);

        _documentZoomService = CreateDocumentZoomService();
    }

    [TearDown]
    public void TearDown()
    {
        _messengerService.UnregisterAll(this);
    }

    private DocumentZoomService CreateDocumentZoomService()
    {
        return new DocumentZoomService(_settingsService, _messengerService, _webViewPlatform, _systemTextScale);
    }

    private void SetTextSize(double factor)
    {
        _systemTextScale.Factor.Returns(factor);
        _systemTextScale.FactorChanged += Raise.Event();
    }

    private async Task<ControlFreeWebView> CreateWebViewAsync()
    {
        var webView = new ControlFreeWebView(
            Substitute.For<IWebViewPlatform>(),
            new NullLogger<ControlFreeWebView>(),
            messengerService: _messengerService);
        await webView.ConfigureAsync(WebViewOptions.Default, Substitute.For<IFeatureFlags>());
        return webView;
    }

    [Test]
    public void Steps_RunFrom100To225()
    {
        DocumentZoomSteps.Smallest.Should().Be(100);
        DocumentZoomSteps.Largest.Should().Be(225);
    }

    [TestCase(100, 110)]
    [TestCase(200, 225)]
    [TestCase(225, 225)]
    public void Above_MovesOneStepUpAndStopsAtTheLargest(int percent, int expected)
    {
        DocumentZoomSteps.Above(percent).Should().Be(expected);
    }

    [TestCase(110, 100)]
    [TestCase(225, 200)]
    [TestCase(100, 100)]
    public void Below_MovesOneStepDownAndStopsAtTheSmallest(int percent, int expected)
    {
        DocumentZoomSteps.Below(percent).Should().Be(expected);
    }

    [TestCase(10, 100)]
    [TestCase(104, 100)]
    [TestCase(140, 150)]
    [TestCase(1000, 225)]
    public void Nearest_SnapsAnyPercentageToAStep(int percent, int expected)
    {
        DocumentZoomSteps.Nearest(percent).Should().Be(expected);
    }

    [Test]
    public void ANewInstallation_IsAt100Percent()
    {
        _documentZoomService.ZoomLevel.Should().Be(100);
        _documentZoomService.ZoomFactor.Should().Be(1.0);
        _documentZoomService.CanZoomIn.Should().BeTrue();
        _documentZoomService.CanZoomOut.Should().BeFalse();
    }

    [Test]
    public void ZoomIn_StoresTheNextStepAndSendsTheChange()
    {
        _documentZoomService.Apply(DocumentZoomChange.ZoomIn);

        _settingsService.Get(SettingCatalog.Application.DocumentZoom).Should().Be(110);
        _documentZoomService.ZoomFactor.Should().Be(1.1);
        _changes.Should().Equal(1.1);
    }

    [Test]
    public void ZoomOut_StopsAtTheSmallestStep()
    {
        _documentZoomService.Apply(DocumentZoomChange.ZoomOut);

        _documentZoomService.ZoomLevel.Should().Be(100);
        _changes.Should().BeEmpty();
    }

    [Test]
    public void ZoomIn_StopsAtTheLargestStep()
    {
        _settingsService.Set(SettingCatalog.Application.DocumentZoom, 225);

        _documentZoomService.Apply(DocumentZoomChange.ZoomIn);

        _documentZoomService.ZoomLevel.Should().Be(225);
        _documentZoomService.CanZoomIn.Should().BeFalse();
        _changes.Should().BeEmpty();
    }

    [Test]
    public void Reset_ReturnsTo100Percent()
    {
        _documentZoomService.Apply(DocumentZoomChange.ZoomIn);
        _documentZoomService.Apply(DocumentZoomChange.ZoomIn);

        _documentZoomService.Apply(DocumentZoomChange.Reset);

        _documentZoomService.ZoomLevel.Should().Be(100);
        _changes.Should().Equal(1.1, 1.25, 1.0);
    }

    [Test]
    public void Reset_At100Percent_SendsNothing()
    {
        _documentZoomService.Apply(DocumentZoomChange.Reset);

        _changes.Should().BeEmpty();
    }

    [Test]
    public async Task AChange_ZoomsEveryView()
    {
        var webView = await CreateWebViewAsync();
        var other = await CreateWebViewAsync();
        var raised = 0;
        webView.ZoomFactorChanged += (sender, e) => raised++;

        _documentZoomService.Apply(DocumentZoomChange.ZoomIn);

        webView.ZoomFactor.Should().Be(1.1);
        webView.AppliedZoomFactors.Should().Equal(1.1);
        other.ZoomFactor.Should().Be(1.1);
        raised.Should().Be(1);
    }

    [Test]
    public async Task AChange_SkipsAViewThatHasClosed()
    {
        var webView = await CreateWebViewAsync();
        webView.Dispose();

        _documentZoomService.Apply(DocumentZoomChange.ZoomIn);

        webView.AppliedZoomFactors.Should().BeEmpty();
    }

    [Test]
    public void ATextSizeChange_SendsTheTextSizeTimesTheLevel()
    {
        _documentZoomService.Apply(DocumentZoomChange.ZoomIn);

        SetTextSize(2.0);

        _documentZoomService.ZoomLevel.Should().Be(110);
        _documentZoomService.ZoomFactor.Should().Be(2.2);
        _changes.Should().Equal(1.1, 2.2);
    }

    [Test]
    public void Reset_ReturnsToTheTextSize()
    {
        SetTextSize(2.0);
        _documentZoomService.Apply(DocumentZoomChange.ZoomIn);

        _documentZoomService.Apply(DocumentZoomChange.Reset);

        _changes.Should().Equal(2.0, 2.2, 2.0);
    }

    [Test]
    public void ATextSizeBelow1_CountsAs1()
    {
        SetTextSize(0.8);

        _documentZoomService.ZoomFactor.Should().Be(1.0);
        _changes.Should().BeEmpty();
    }

    [Test]
    public void ATextSizeSetBeforeStartup_AppliesToTheFirstFactor()
    {
        _systemTextScale.Factor.Returns(1.5);

        var documentZoomService = CreateDocumentZoomService();

        documentZoomService.ZoomFactor.Should().Be(1.5);
    }

    [Test]
    public void AWebViewThatAppliesTheTextSize_LeavesTheFactorAtTheLevel()
    {
        _webViewPlatform.AppliesSystemTextSize.Returns(true);
        _systemTextScale.Factor.Returns(1.5);
        var documentZoomService = CreateDocumentZoomService();

        documentZoomService.Apply(DocumentZoomChange.ZoomIn);
        SetTextSize(2.0);

        documentZoomService.ZoomFactor.Should().Be(1.1);
        _changes.Should().Equal(1.1);
    }

    [Test]
    public void AStoredLevelBetweenSteps_ReadsAsTheNearestStep()
    {
        _settingsService.Set(SettingCatalog.Application.DocumentZoom, 140);

        _documentZoomService.ZoomLevel.Should().Be(150);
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
        _documentZoomService.ZoomLevel.Should().Be(110);
    }
}
