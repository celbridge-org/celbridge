using Celbridge.Packages;
using Celbridge.Settings;
using Celbridge.Workspace;

namespace Celbridge.WebHost.Services;

public class WebViewService : IWebViewService
{
    private readonly ISettingsService _settingsService;
    private readonly IWorkspaceWrapper _workspaceWrapper;
    private readonly IWebViewPlatform _webViewPlatform;

    public WebViewService(
        ISettingsService settingsService,
        IWorkspaceWrapper workspaceWrapper,
        IWebViewPlatform webViewPlatform)
    {
        _settingsService = settingsService;
        _workspaceWrapper = workspaceWrapper;
        _webViewPlatform = webViewPlatform;
    }

    public DeveloperToolsAvailability GetDeveloperToolsAvailability()
    {
        // The workspace service exists before the workspace finishes loading, so a page that opens during the load
        // sees Safe Mode too.
        if (_workspaceWrapper.HasWorkspaceService
            && _workspaceWrapper.WorkspaceService.SafeModeService.IsActive)
        {
            return DeveloperToolsAvailability.DisabledBySafeMode;
        }

        var isEnabled = _settingsService.Get(SettingCatalog.Application.DeveloperTools);
        if (!isEnabled)
        {
            return DeveloperToolsAvailability.DisabledInSettings;
        }

        return DeveloperToolsAvailability.Enabled;
    }

    // Clearing goes through the platform's own data store API, which the packaged Windows head and macOS
    // both expose. The Windows and Linux Skia heads have neither, so they report false.
    public bool CanClearBrowsingData => _webViewPlatform.SupportsLiveBrowsingDataClear;

    public WebViewToolSupport GetWebViewToolSupport(ResourceKey resource)
    {
        // No workspace means no documents can be open and therefore no resource
        // can be supported by the webview_* tools.
        if (!_workspaceWrapper.IsWorkspaceLoaded)
        {
            return NotSupported(
                "No project is loaded. Open a project before calling any webview_* tool.");
        }

        var workspaceService = _workspaceWrapper.WorkspaceService;

        var match = workspaceService.DocumentsService
            .GetOpenDocuments()
            .FirstOrDefault(document => document.FileResource == resource);
        if (match is null)
        {
            return NotSupported(
                $"Resource '{resource}' is not open in the editor. Open it with document_open before calling any webview_* tool.");
        }

        var contributingPackage = workspaceService.PackageService.GetContributingPackage(match.EditorId);
        if (contributingPackage is not null
            && contributingPackage.Info.DeveloperToolsPolicy == DeveloperToolsPolicy.Block)
        {
            return NotSupported(
                $"Resource '{resource}' is open with the '{match.EditorId}' editor, but the contributing package '{contributingPackage.Info.Name}' blocks Developer Tools. The webview_* tools are not available for this editor by package policy.");
        }

        return Supported;
    }

    private static readonly WebViewToolSupport Supported = new(IsSupported: true, Reason: null);
    private static WebViewToolSupport NotSupported(string reason) => new(IsSupported: false, Reason: reason);
}
