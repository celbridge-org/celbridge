namespace Celbridge.WebHost;

/// <summary>
/// Sent when the factor that scales each page changes. ZoomFactor is the new factor.
/// </summary>
public record DocumentZoomChangedMessage(double ZoomFactor);
