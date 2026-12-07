using Windows.UI;

namespace Celbridge.WebHost;

/// <summary>
/// The settings a web view is acquired with.
/// </summary>
public sealed record WebViewOptions
{
    /// <summary>
    /// The options a web view gets when its caller needs nothing else.
    /// </summary>
    public static readonly WebViewOptions Default = new();

    /// <summary>
    /// The color the view shows where the page draws nothing.
    /// </summary>
    public Color BackgroundColor { get; init; } = Colors.Transparent;

    /// <summary>
    /// Whether the developer tools can inspect the page. On Windows they open from the page itself. On macOS the page
    /// is listed in Safari's Develop menu.
    /// </summary>
    public bool AreDevToolsEnabled { get; init; }

    /// <summary>
    /// Whether the user can zoom the page.
    /// </summary>
    public bool IsZoomEnabled { get; init; } = true;

    /// <summary>
    /// Returns true if the view uses the document zoom level. A view with the option off stays at 100%.
    /// </summary>
    public bool UsesDocumentZoom { get; init; }

    /// <summary>
    /// A token added to the page's User-Agent, such as "Celbridge/1.0.0". Null keeps the platform's User-Agent.
    /// </summary>
    public string? UserAgentToken { get; init; }
}
