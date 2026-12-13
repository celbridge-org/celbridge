namespace Celbridge.WebHost;

/// <summary>
/// A move of the document zoom level.
/// </summary>
public enum DocumentZoomChange
{
    ZoomIn,
    ZoomOut,
    Reset
}

/// <summary>
/// The zoom of every document shown in a web view. One level, an application setting, applies to all of them.
/// </summary>
public interface IDocumentZoomService
{
    /// <summary>
    /// The level as a percentage, always one of the steps.
    /// </summary>
    int ZoomLevel { get; }

    /// <summary>
    /// The factor that a web view scales its page by. On macOS this is the level times the system's text size.
    /// </summary>
    double ZoomFactor { get; }

    /// <summary>
    /// Returns true if the level is below the largest step.
    /// </summary>
    bool CanZoomIn { get; }

    /// <summary>
    /// Returns true if the level is above the smallest step.
    /// </summary>
    bool CanZoomOut { get; }

    /// <summary>
    /// Stores a new level and sends DocumentZoomChangedMessage. Does nothing when the level stays the same.
    /// </summary>
    void Apply(DocumentZoomChange change);
}
