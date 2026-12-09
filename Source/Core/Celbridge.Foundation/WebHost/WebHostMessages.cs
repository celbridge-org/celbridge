namespace Celbridge.WebHost;

/// <summary>
/// Sent when the document zoom level changes. Factor is the new level, where 1 is 100%.
/// </summary>
public record DocumentZoomChangedMessage(double Factor);
