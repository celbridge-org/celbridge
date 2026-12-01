using Celbridge.UserInterface.Helpers;

namespace Celbridge.UserInterface.Views.Controls;

/// <summary>
/// A setting's title, description and content, stacked in that order. The content is the setting's
/// control, with any message about the value under the control.
/// </summary>
public sealed partial class SettingField : ContentControl
{
    private const string HeaderPanelPartName = "HeaderPanel";
    private const string DescriptionTextPartName = "DescriptionText";

    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(
        nameof(Title),
        typeof(string),
        typeof(SettingField),
        new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty DescriptionProperty = DependencyProperty.Register(
        nameof(Description),
        typeof(string),
        typeof(SettingField),
        new PropertyMetadata(string.Empty, OnDescriptionChanged));

    private FrameworkElement? _headerPanel;
    private TextBlock? _descriptionText;

    /// <summary>
    /// The setting's title.
    /// </summary>
    public string Title
    {
        get => (string?)GetValue(TitleProperty) ?? string.Empty;
        set => SetValue(TitleProperty, value);
    }

    /// <summary>
    /// The setting's description, shown under the title. An empty description is hidden.
    /// </summary>
    public string Description
    {
        get => (string?)GetValue(DescriptionProperty) ?? string.Empty;
        set => SetValue(DescriptionProperty, value);
    }

    public SettingField()
    {
        IsEnabledChanged += OnIsEnabledChanged;
    }

    protected override void OnApplyTemplate()
    {
        base.OnApplyTemplate();

        _headerPanel = GetTemplateChild(HeaderPanelPartName) as FrameworkElement;
        _descriptionText = GetTemplateChild(DescriptionTextPartName) as TextBlock;

        UpdateDescriptionVisibility();
        UpdateHeaderOpacity();
    }

    private static void OnDescriptionChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is SettingField field)
        {
            field.UpdateDescriptionVisibility();
        }
    }

    private void UpdateDescriptionVisibility()
    {
        if (_descriptionText is null)
        {
            return;
        }

        _descriptionText.Visibility = Description.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnIsEnabledChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        UpdateHeaderOpacity();
    }

    // The text styles set their own colors, so the title and the description dim here to match the
    // disabled content.
    private void UpdateHeaderOpacity()
    {
        if (_headerPanel is null)
        {
            return;
        }

        _headerPanel.Opacity = IsEnabled ? 1.0 : Opacities.Dimmed;
    }
}
