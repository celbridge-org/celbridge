using Celbridge.Settings;
using Celbridge.Tests.Helpers;
using Celbridge.WebHost;
using Celbridge.WebHost.Services;

namespace Celbridge.Tests.WebHost;

/// <summary>
/// Unit tests for the web view factory. The platform here creates views with no control, so each view is ready at
/// once and the prewarm queue fills as the factory is built.
/// </summary>
[TestFixture]
public class WebViewFactoryTests
{
    private List<ControlFreeWebView> _created = null!;
    private IWebViewPlatform _platform = null!;
    private IDocumentZoomService _documentZoomService = null!;

    [SetUp]
    public void Setup()
    {
        _created = new List<ControlFreeWebView>();
        _platform = Substitute.For<IWebViewPlatform>();
        _platform.CreateWebViewAsync().Returns(_ =>
        {
            var view = new ControlFreeWebView(_platform, new NullLogger<ControlFreeWebView>());
            _created.Add(view);
            return Task.FromResult<WebViewBase>(view);
        });

        _documentZoomService = Substitute.For<IDocumentZoomService>();
        _documentZoomService.Factor.Returns(1.0);
    }

    private WebViewFactory CreateFactory()
    {
        return new WebViewFactory(
            new NullLogger<WebViewFactory>(),
            _platform,
            new WebSurfaceMessageDispatcher(new NullLogger<WebSurfaceMessageDispatcher>()),
            Substitute.For<IFeatureFlags>(),
            _documentZoomService);
    }

    [Test]
    public async Task AcquireAsync_DisposesAViewThatFailsToConfigure()
    {
        var factory = CreateFactory();
        foreach (var view in _created)
        {
            view.ApplyingOptions = _ => throw new InvalidOperationException("The browser process has gone");
        }

        var acquire = async () => await factory.AcquireAsync(WebViewOptions.Default);
        await acquire.Should().ThrowAsync<InvalidOperationException>();

        _created[0].IsDisposed.Should().BeTrue();

        factory.Shutdown();
    }

    [Test]
    public async Task AcquireAsync_AViewThatUsesDocumentZoom_OpensAtTheCurrentLevel()
    {
        _documentZoomService.Factor.Returns(1.5);
        var factory = CreateFactory();

        var webView = await factory.AcquireAsync(new WebViewOptions { UsesDocumentZoom = true });
        var other = await factory.AcquireAsync(WebViewOptions.Default);

        webView.ZoomFactor.Should().Be(1.5);
        other.ZoomFactor.Should().Be(1.0);

        factory.Shutdown();
    }
}
