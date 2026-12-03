using Celbridge.ProjectSettings.ViewModels;

namespace Celbridge.ProjectSettings.Views;

public sealed partial class SecretsSectionView : UserControl
{
    private SecretsSectionViewModel? _viewModel;

    // The editor view supplies the view model. Setting the view model refreshes the bindings, so the section
    // fills in.
    public SecretsSectionViewModel? ViewModel
    {
        get => _viewModel;
        set
        {
            _viewModel = value;
            Bindings?.Update();
        }
    }

    public SecretsSectionView()
    {
        InitializeComponent();
    }
}
