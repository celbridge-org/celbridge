using Celbridge.Messaging;
using Celbridge.Settings;

namespace Celbridge.WebHost.Services;

public class DocumentZoomService : IDocumentZoomService
{
    private readonly ISettingsService _settingsService;
    private readonly IMessengerService _messengerService;
    private readonly IWebViewPlatform _webViewPlatform;
    private readonly ISystemTextScale _systemTextScale;

    // The part of ZoomFactor that comes from the system's text size. Never below 1.
    private double _textFactor;

    public DocumentZoomService(
        ISettingsService settingsService,
        IMessengerService messengerService,
        IWebViewPlatform webViewPlatform,
        ISystemTextScale systemTextScale)
    {
        _settingsService = settingsService;
        _messengerService = messengerService;
        _webViewPlatform = webViewPlatform;
        _systemTextScale = systemTextScale;

        _textFactor = ReadTextFactor();
        _systemTextScale.FactorChanged += SystemTextScale_FactorChanged;
    }

    public int ZoomLevel => DocumentZoomSteps.Nearest(_settingsService.Get(SettingCatalog.Application.DocumentZoom));

    public double ZoomFactor => ZoomLevel / 100.0 * _textFactor;

    public bool CanZoomIn => ZoomLevel < DocumentZoomSteps.Largest;

    public bool CanZoomOut => ZoomLevel > DocumentZoomSteps.Smallest;

    public void Apply(DocumentZoomChange change)
    {
        var current = ZoomLevel;

        var next = change switch
        {
            DocumentZoomChange.ZoomIn => DocumentZoomSteps.Above(current),
            DocumentZoomChange.ZoomOut => DocumentZoomSteps.Below(current),
            _ => DocumentZoomSteps.Default
        };

        if (next == current)
        {
            return;
        }

        _settingsService.Set(SettingCatalog.Application.DocumentZoom, next);
        SendChange();
    }

    private void SystemTextScale_FactorChanged(object? sender, EventArgs e)
    {
        var textFactor = ReadTextFactor();
        if (textFactor == _textFactor)
        {
            return;
        }

        _textFactor = textFactor;
        SendChange();
    }

    private double ReadTextFactor()
    {
        if (_webViewPlatform.AppliesSystemTextSize)
        {
            return 1;
        }

        // A text size below the default leaves the native text at full size, so the pages stay at full size too.
        return Math.Max(_systemTextScale.Factor, 1);
    }

    private void SendChange()
    {
        _messengerService.Send(new DocumentZoomChangedMessage(ZoomFactor));
    }
}
