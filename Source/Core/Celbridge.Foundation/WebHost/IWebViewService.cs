using Celbridge.Commands;

namespace Celbridge.WebHost;

/// <summary>
/// Whether the webview_* tools support a particular resource. When IsSupported
/// is false, Reason carries a human-readable explanation (e.g. document not
/// open, opened with the wrong editor, a .browser document, or the
/// contributing package opts out via DevToolsBlocked). Reason is null when
/// IsSupported is true.
/// </summary>
public sealed record WebViewToolSupport(bool IsSupported, string? Reason);

/// <summary>
/// Tells whether Developer Tools is available. DisabledInSettings means the user has not enabled the Developer Tools
/// setting. DisabledBySafeMode means Safe Mode keeps Developer Tools disabled, whatever the setting says.
/// DisabledInSettings comes first, so a default value means disabled.
/// </summary>
public enum DeveloperToolsAvailability
{
    DisabledInSettings,
    DisabledBySafeMode,
    Enabled
}

/// <summary>
/// Read-only query that resolves the WebView tool support state for a resource.
/// Routed through the command queue so the underlying check (which inspects the
/// documents panel) executes on the UI thread.
/// </summary>
public interface IGetWebViewToolSupportCommand : IExecutableCommand<WebViewToolSupport>
{
    ResourceKey Resource { get; set; }
}

/// <summary>
/// Provides WebView-related services including URL classification.
/// </summary>
public interface IWebViewService
{
    /// <summary>
    /// Returns whether Developer Tools is available: the browser developer tools in a page, and the webview_*
    /// tools. A package can block Developer Tools in its own pages, whatever this returns.
    /// </summary>
    DeveloperToolsAvailability GetDeveloperToolsAvailability();

    /// <summary>
    /// Returns true if the application can clear the browsing data shared by every
    /// WebView on this platform. False hides the action rather than offering a
    /// control that would do nothing.
    /// </summary>
    bool CanClearBrowsingData { get; }

    /// <summary>
    /// Determines whether the webview_* tools support the specified resource
    /// and, when not, returns a human-readable reason. The check inspects the
    /// open documents list and the package registry.
    /// </summary>
    WebViewToolSupport GetWebViewToolSupport(ResourceKey resource);
}
