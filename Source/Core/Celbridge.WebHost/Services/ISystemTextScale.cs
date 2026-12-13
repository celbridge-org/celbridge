namespace Celbridge.WebHost.Services;

/// <summary>
/// The system's text size.
/// </summary>
public interface ISystemTextScale
{
    /// <summary>
    /// The text size as a factor of the default size.
    /// </summary>
    double Factor { get; }

    /// <summary>
    /// Raised on the UI thread when the factor changes.
    /// </summary>
    event EventHandler? FactorChanged;
}
