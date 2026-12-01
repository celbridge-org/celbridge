using Celbridge.UserInterface.ViewModels.Controls;

namespace Celbridge.UserInterface.Views;

/// <summary>
/// The Web section of the settings dialog, covering how hosted web content behaves.
/// </summary>
public sealed partial class WebViewSettingsView : UserControl
{
    private readonly IStringLocalizer _stringLocalizer;

    private string DeveloperToolsString => _stringLocalizer.GetString("Settings_WebView_DeveloperTools");
    private string DeveloperToolsDescriptionString => _stringLocalizer.GetString("Settings_WebView_DeveloperToolsDescription");
    private string ClearBrowsingDataString => _stringLocalizer.GetString("Settings_WebView_ClearBrowsingData");
    private string ClearBrowsingDataDescriptionString => _stringLocalizer.GetString("Settings_WebView_ClearBrowsingDataDescription");
    private string ClearConfirmMessageString => _stringLocalizer.GetString("Settings_WebView_ClearConfirmMessage");
    private string ClearConfirmButtonString => _stringLocalizer.GetString("Settings_WebView_ClearConfirmButton");
    private string CancelString => _stringLocalizer.GetString("DialogButton_Cancel");

    public WebViewSettingsViewModel ViewModel { get; }

    public WebViewSettingsView()
    {
        _stringLocalizer = ServiceLocator.AcquireService<IStringLocalizer>();
        ViewModel = ServiceLocator.AcquireService<WebViewSettingsViewModel>();

        this.InitializeComponent();
    }
}
