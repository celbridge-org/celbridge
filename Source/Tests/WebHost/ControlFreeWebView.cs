using Celbridge.Automation;
using Celbridge.Logging;
using Celbridge.Messaging;
using Celbridge.Messaging.Services;
using Celbridge.WebHost;

namespace Celbridge.Tests.WebHost;

/// <summary>
/// A view built on WebViewBase with no control, for testing the shared view itself. The page answers each
/// evaluation through Evaluate, and the download handler can report a download. ApplyingOptions and
/// InstallingScript stand in for the platform's own steps, so a test can make either one fail. Events go to the
/// automation service the test passes, or to a substitute. The view listens for messages on the messenger the
/// test passes, or on a messenger that no test sends to.
/// </summary>
internal sealed class ControlFreeWebView : WebViewBase
{
    public ControlFreeWebView(
        IWebViewPlatform platform,
        ILogger logger,
        IAutomationService? automationService = null,
        IMessengerService? messengerService = null)
        : base(
            null,
            platform,
            logger,
            automationService ?? Substitute.For<IAutomationService>(),
            messengerService ?? new MessengerService())
    {
    }

    public Func<string, Task<string>> Evaluate { get; set; } = _ => Task.FromResult("null");

    public Action<WebViewOptions> ApplyingOptions { get; set; } = _ => { };

    public Func<string, Task<bool>> InstallingScript { get; set; } = _ => Task.FromResult(true);

    public FakeDownloadHandler Downloads { get; } = new();

    public bool IsInWindowForTest { get; set; } = true;

    public int FocusPageCount { get; private set; }

    /// <summary>
    /// Each zoom factor the view was told to apply, in order.
    /// </summary>
    public List<double> AppliedZoomFactors { get; } = new();

    internal override bool IsInWindow => IsInWindowForTest;

    internal override void FocusPage()
    {
        FocusPageCount++;
    }

    public override Task StopAsync() => Task.CompletedTask;

    public override Task StartFindAsync(string term, FindOptions options) => Task.CompletedTask;

    public override void FindNext()
    {
    }

    public override void FindPrevious()
    {
    }

    public override void StopFind()
    {
    }

    protected override void ApplyOptions(WebViewOptions options)
    {
        ApplyingOptions(options);
    }

    protected override bool ApplyZoomFactor(double factor)
    {
        AppliedZoomFactors.Add(factor);
        return true;
    }

    protected override void LoadHtmlStringCore(string html, string baseUrl)
    {
    }

    protected override Task<bool> InstallDocumentStartScriptAsync(string script) => InstallingScript(script);

    protected override bool SetNativeViewportSize(double width, double height) => true;

    protected override Task<string> EvalScriptAsync(string expression) => Evaluate(expression);

    protected override Task ReloadPageAsync(bool clearCache) => Task.CompletedTask;

    protected override Task<ScreenshotData> CaptureScreenshotCoreAsync(ScreenshotRequest request) =>
        throw new NotSupportedException();

    protected override IWebViewDownloadHandler CreateDownloadHandler() => Downloads;

    protected override IDisposable ObserveNavigationCommits(NavigationCommitted onCommitted) =>
        throw new NotSupportedException();

    /// <summary>
    /// A download handler that reports a download when told to.
    /// </summary>
    public sealed class FakeDownloadHandler : IWebViewDownloadHandler
    {
        public event EventHandler? DownloadStarted;

        public void RaiseDownloadStarted()
        {
            DownloadStarted?.Invoke(this, EventArgs.Empty);
        }

        public void Detach()
        {
        }
    }
}
