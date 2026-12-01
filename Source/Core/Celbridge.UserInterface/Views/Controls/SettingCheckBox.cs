using Celbridge.UserInterface.Helpers;
using Microsoft.UI.Xaml.Automation;

namespace Celbridge.UserInterface.Views.Controls;

/// <summary>
/// A checkbox that enables or disables a setting. The setting's title is the checkbox's label, and the
/// setting's description sits under the title.
/// </summary>
public sealed partial class SettingCheckBox : CheckBox
{
    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(
        nameof(Title),
        typeof(string),
        typeof(SettingCheckBox),
        new PropertyMetadata(string.Empty, OnTextChanged));

    public static readonly DependencyProperty DescriptionProperty = DependencyProperty.Register(
        nameof(Description),
        typeof(string),
        typeof(SettingCheckBox),
        new PropertyMetadata(string.Empty, OnTextChanged));

    private readonly StackPanel _labelPanel;
    private readonly TextBlock _titleText;
    private readonly TextBlock _descriptionText;

    /// <summary>
    /// The setting's title, shown as the checkbox's label and read as the checkbox's accessible name.
    /// </summary>
    public string Title
    {
        get => (string?)GetValue(TitleProperty) ?? string.Empty;
        set => SetValue(TitleProperty, value);
    }

    /// <summary>
    /// The setting's description, shown under the title and read as the checkbox's help text. An empty
    /// description is hidden.
    /// </summary>
    public string Description
    {
        get => (string?)GetValue(DescriptionProperty) ?? string.Empty;
        set => SetValue(DescriptionProperty, value);
    }

    public SettingCheckBox()
    {
        _titleText = new TextBlock
        {
            Style = (Style)Application.Current.Resources[XamlResourceKeys.FieldLabelTextStyle],
            TextWrapping = TextWrapping.Wrap
        };

        _descriptionText = new TextBlock
        {
            Style = (Style)Application.Current.Resources[XamlResourceKeys.SupportingTextStyle],
            TextWrapping = TextWrapping.Wrap,
            Visibility = Visibility.Collapsed
        };

        _labelPanel = new StackPanel
        {
            Spacing = 2
        };
        _labelPanel.Children.Add(_titleText);
        _labelPanel.Children.Add(_descriptionText);

        Content = _labelPanel;

        Loaded += OnLoaded;
        IsEnabledChanged += OnIsEnabledChanged;
    }

    private static void OnTextChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is SettingCheckBox checkBox)
        {
            checkBox.UpdateText();
        }
    }

    private void UpdateText()
    {
        var title = Title;
        var description = Description;

        _titleText.Text = title;
        _descriptionText.Text = description;
        _descriptionText.Visibility = description.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

        AutomationProperties.SetName(this, title);
        AutomationProperties.SetHelpText(this, description);
    }

    // The label's opacity is set on load as well as on each change. A checkbox that starts disabled, such as
    // one inside a disabled parent, then shows a dimmed label.
    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        UpdateLabelOpacity();
    }

    private void OnIsEnabledChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        UpdateLabelOpacity();
    }

    // The text styles set their own colors, so the label dims here to match the disabled checkbox.
    private void UpdateLabelOpacity()
    {
        _labelPanel.Opacity = IsEnabled ? 1.0 : Opacities.Dimmed;
    }
}
