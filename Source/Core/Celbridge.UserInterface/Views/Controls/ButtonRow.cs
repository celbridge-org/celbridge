using Windows.Foundation;

namespace Celbridge.UserInterface.Views.Controls;

/// <summary>
/// Lays out buttons from left to right. A button that does not fit goes on the next line.
/// </summary>
public sealed partial class ButtonRow : Panel
{
    private const double Spacing = 8;

    // How far a button can reach past the end of a line and still stay on the line. Rounding in the layout can make
    // the line slightly narrower than the buttons it was measured for.
    private const double Tolerance = 0.5;

    protected override Size MeasureOverride(Size availableSize)
    {
        double width = 0;
        double height = 0;

        foreach (var button in Children)
        {
            button.Measure(availableSize);
        }

        foreach (var (_, bounds) in PlaceButtons(availableSize.Width))
        {
            width = Math.Max(width, bounds.Right);
            height = Math.Max(height, bounds.Bottom);
        }

        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        foreach (var (button, bounds) in PlaceButtons(finalSize.Width))
        {
            button.Arrange(bounds);
        }

        return finalSize;
    }

    private List<(UIElement Button, Rect Bounds)> PlaceButtons(double lineWidth)
    {
        var placedButtons = new List<(UIElement Button, Rect Bounds)>();

        double left = 0;
        double top = 0;
        double lineHeight = 0;

        foreach (var button in Children)
        {
            if (button.Visibility == Visibility.Collapsed)
            {
                continue;
            }

            var buttonSize = button.DesiredSize;

            if (left > 0
                && left + buttonSize.Width > lineWidth + Tolerance)
            {
                left = 0;
                top += lineHeight + Spacing;
                lineHeight = 0;
            }

            var bounds = new Rect(left, top, buttonSize.Width, buttonSize.Height);
            placedButtons.Add((button, bounds));

            left += buttonSize.Width + Spacing;
            lineHeight = Math.Max(lineHeight, buttonSize.Height);
        }

        return placedButtons;
    }
}
