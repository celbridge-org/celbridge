using Celbridge.Messaging;
using Celbridge.Settings;

namespace Celbridge.WebHost.Services;

public class DocumentZoomService : IDocumentZoomService
{
    private readonly ISettingsService _settingsService;
    private readonly IMessengerService _messengerService;

    public DocumentZoomService(
        ISettingsService settingsService,
        IMessengerService messengerService)
    {
        _settingsService = settingsService;
        _messengerService = messengerService;
    }

    public int Percent => DocumentZoomSteps.Nearest(_settingsService.Get(SettingCatalog.Application.DocumentZoom));

    public double Factor => Percent / 100.0;

    public bool CanZoomIn => Percent < DocumentZoomSteps.Largest;

    public bool CanZoomOut => Percent > DocumentZoomSteps.Smallest;

    public void Apply(DocumentZoomChange change)
    {
        var current = Percent;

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
        _messengerService.Send(new DocumentZoomChangedMessage(next / 100.0));
    }
}
