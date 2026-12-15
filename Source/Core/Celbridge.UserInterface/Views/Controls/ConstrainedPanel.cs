using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace Celbridge.UserInterface.Views.Controls;

/// <summary>
/// A panel that keeps its one child inside the panel's height and width. A child taller than the panel is scaled down
/// to the panel's height, and keeps its proportions. A child that fits keeps its natural size, so the panel never
/// scales a child up. A child too wide for the panel at that scale is measured again to fit the panel's width. A
/// TextBlock with TextTrimming then ends in an ellipsis. The panel centers the child vertically.
/// </summary>
[ContentProperty(Name = nameof(Child))]
public sealed partial class ConstrainedPanel : Panel
{
    private readonly ScaleTransform _scaleTransform = new();

    private double _scale = 1;

    public ConstrainedPanel()
    {
        VerticalAlignment = VerticalAlignment.Center;
    }

    /// <summary>
    /// The panel's one child. Child is the content property, so the element written inside the panel in XAML becomes
    /// its child.
    /// </summary>
    public UIElement? Child
    {
        get => Children.Count > 0 ? Children[0] : null;
        set
        {
            Children.Clear();
            if (value is not null)
            {
                Children.Add(value);
            }
        }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var child = Child;
        if (child is null)
        {
            return new Size(0, 0);
        }

        child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var naturalSize = child.DesiredSize;

        _scale = 1;
        if (naturalSize.Height > availableSize.Height
            && naturalSize.Height > 0)
        {
            _scale = availableSize.Height / naturalSize.Height;
        }

        if (naturalSize.Width * _scale > availableSize.Width)
        {
            child.Measure(new Size(availableSize.Width / _scale, double.PositiveInfinity));
        }

        var childSize = child.DesiredSize;
        return new Size(childSize.Width * _scale, childSize.Height * _scale);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var child = Child;
        if (child is null)
        {
            return finalSize;
        }

        // The transform scales the child about its top left corner, so the offset needs no scaling.
        var childSize = child.DesiredSize;
        var top = Math.Max(0, (finalSize.Height - childSize.Height * _scale) / 2);

        _scaleTransform.ScaleX = _scale;
        _scaleTransform.ScaleY = _scale;
        child.RenderTransform = _scaleTransform;
        child.Arrange(new Rect(0, top, childSize.Width, childSize.Height));

        return finalSize;
    }
}
