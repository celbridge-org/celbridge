using Celbridge.Commands;
using Celbridge.Settings;
using Celbridge.WebHost;

namespace Celbridge.UserInterface.ViewModels.Controls;

public partial class WebViewSettingsViewModel : ObservableObject
{
    private readonly Logging.ILogger<WebViewSettingsViewModel> _logger;
    private readonly ICommandService _commandService;
    private readonly ISettingsService _settingsService;
    private readonly IStringLocalizer _stringLocalizer;

    /// <summary>
    /// The Developer Tools setting. A change applies to the webview_* tools at once, and to each page that opens
    /// after the change.
    /// </summary>
    [ObservableProperty]
    private bool _developerToolsEnabled;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsClearEnabled))]
    private bool _isClearing;

    [ObservableProperty]
    private bool _isConfirmingClear;

    [ObservableProperty]
    private bool _isStatusVisible;

    [ObservableProperty]
    private string _statusMessage = string.Empty;

    [ObservableProperty]
    private StatusSeverity _statusSeverity;

    /// <summary>
    /// True when this platform can clear browsing data at all. Fixed for the session, so there is nothing
    /// to refresh when the section is shown.
    /// </summary>
    public bool IsClearAvailable { get; }

    /// <summary>
    /// True when the clear action can be started: the platform supports clearing and no clear is running.
    /// </summary>
    public bool IsClearEnabled => IsClearAvailable && !IsClearing;

    public WebViewSettingsViewModel(
        Logging.ILogger<WebViewSettingsViewModel> logger,
        ICommandService commandService,
        ISettingsService settingsService,
        IWebViewService webViewService,
        IStringLocalizer stringLocalizer)
    {
        _logger = logger;
        _commandService = commandService;
        _settingsService = settingsService;
        _stringLocalizer = stringLocalizer;

        DeveloperToolsEnabled = _settingsService.Get(SettingCatalog.Application.DeveloperTools);

        IsClearAvailable = webViewService.CanClearBrowsingData;
        if (!IsClearAvailable)
        {
            ShowStatus(StatusSeverity.Informational, _stringLocalizer.GetString("Settings_WebView_ClearUnavailable"));
        }
    }

    partial void OnDeveloperToolsEnabledChanged(bool value)
    {
        // The constructor shows the stored value, and that must not write the setting.
        if (value == _settingsService.Get(SettingCatalog.Application.DeveloperTools))
        {
            return;
        }

        _settingsService.Set(SettingCatalog.Application.DeveloperTools, value);
    }

    // Shows the confirmation in place of the Clear button. The clear cannot be undone, so it is confirmed
    // rather than run on the first click.
    [RelayCommand]
    private void BeginClearBrowsingData()
    {
        if (!IsClearEnabled)
        {
            return;
        }

        IsConfirmingClear = true;
    }

    [RelayCommand]
    private void CancelClearBrowsingData()
    {
        IsConfirmingClear = false;
    }

    // Runs the clear. Bound to the confirmation's Clear button.
    [RelayCommand]
    private async Task ConfirmClearBrowsingDataAsync()
    {
        if (!IsClearEnabled)
        {
            return;
        }

        IsConfirmingClear = false;
        IsClearing = true;
        ShowStatus(StatusSeverity.Informational, _stringLocalizer.GetString("Settings_WebView_Clearing"));

        // The settings dialog holds the command queue while it is open, so an enqueued command would
        // never run and this await would never return.
        var clearResult = await _commandService.ExecuteImmediate<IClearBrowsingDataCommand>();

        IsClearing = false;

        if (clearResult.IsFailure)
        {
            _logger.LogError(clearResult, "Failed to clear the browsing data");
            ShowStatus(StatusSeverity.Error, _stringLocalizer.GetString("Settings_WebView_ClearFailed"));
            return;
        }

        ShowStatus(StatusSeverity.Success, _stringLocalizer.GetString("Settings_WebView_Cleared"));
    }

    private void ShowStatus(StatusSeverity severity, string message)
    {
        StatusSeverity = severity;
        StatusMessage = message;
        IsStatusVisible = true;
    }
}
