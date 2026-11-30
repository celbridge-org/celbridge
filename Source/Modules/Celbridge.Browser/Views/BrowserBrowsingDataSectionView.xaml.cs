using Celbridge.Commands;
using Celbridge.Dialog;
using Celbridge.UserInterface;
using Microsoft.Extensions.Localization;

namespace Celbridge.Browser.Views;

/// <summary>
/// The Browsing Data section of a browser document's settings. The section's button opens the Web section of
/// Application Settings, where the browsing data is cleared.
/// </summary>
public sealed partial class BrowserBrowsingDataSectionView : UserControl
{
    private readonly IStringLocalizer _stringLocalizer;
    private readonly ICommandService _commandService;

    public string OpenApplicationSettingsDescriptionString => _stringLocalizer.GetString("Browser_Settings_OpenApplicationSettingsDescription");
    public string OpenApplicationSettingsString => _stringLocalizer.GetString("Browser_Settings_OpenApplicationSettings");

    public BrowserBrowsingDataSectionView()
    {
        _stringLocalizer = ServiceLocator.AcquireService<IStringLocalizer>();
        _commandService = ServiceLocator.AcquireService<ICommandService>();

        InitializeComponent();
    }

    private void OpenApplicationSettingsButton_Click(object sender, RoutedEventArgs e)
    {
        _commandService.Execute<IShowSettingsCommand>(command =>
        {
            command.SectionKey = SettingsDialogSections.WebView;
        });
    }
}
