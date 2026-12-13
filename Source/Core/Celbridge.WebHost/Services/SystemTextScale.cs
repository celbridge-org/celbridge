using Microsoft.UI.Dispatching;
using Windows.UI.ViewManagement;

namespace Celbridge.WebHost.Services;

/// <summary>
/// Reads the system's text size from UISettings.
/// </summary>
public sealed class SystemTextScale : ISystemTextScale
{
    // Uno tracks each UISettings by a weak reference. The field keeps the listener alive.
    private readonly UISettings _uiSettings = new();

    private readonly DispatcherQueue _dispatcherQueue;

    public SystemTextScale()
    {
        // The class is created on the UI thread at startup, so this is the UI thread's queue.
        _dispatcherQueue = DispatcherQueue.GetForCurrentThread();
        _uiSettings.TextScaleFactorChanged += UISettings_TextScaleFactorChanged;
    }

    public double Factor => _uiSettings.TextScaleFactor;

    public event EventHandler? FactorChanged;

    // UISettings may raise the event off the UI thread.
    private void UISettings_TextScaleFactorChanged(UISettings sender, object args)
    {
        _dispatcherQueue.TryEnqueue(() => FactorChanged?.Invoke(this, EventArgs.Empty));
    }
}
