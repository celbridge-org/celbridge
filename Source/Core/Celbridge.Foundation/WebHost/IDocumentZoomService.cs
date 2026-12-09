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
/// The one zoom level for every document shown in a web view. The level is an application setting.
/// </summary>
public interface IDocumentZoomService
{
    /// <summary>
    /// The level as a percentage, always one of the steps.
    /// </summary>
    int Percent { get; }

    /// <summary>
    /// The factor a web view scales its page by at the current level. 1 is 100%.
    /// </summary>
    double Factor { get; }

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
