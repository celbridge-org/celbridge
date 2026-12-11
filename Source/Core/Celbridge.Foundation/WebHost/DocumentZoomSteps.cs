namespace Celbridge.WebHost;

/// <summary>
/// The steps the document zoom level moves through, as percentages.
/// </summary>
public static class DocumentZoomSteps
{
    /// <summary>
    /// The level of a new installation. The Actual Size menu item returns to this level.
    /// </summary>
    public const int Default = 100;

    // The level only enlarges. The steps cover the range of the Windows Text size, from 100% to 225%.
    private static readonly int[] Steps =
    [
        100,
        110,
        125,
        150,
        175,
        200,
        225
    ];

    /// <summary>
    /// The smallest step.
    /// </summary>
    public static int Smallest => Steps[0];

    /// <summary>
    /// The largest step.
    /// </summary>
    public static int Largest => Steps[^1];

    /// <summary>
    /// The step nearest to a percentage. A stored level may be any number, for example from an edited settings
    /// file.
    /// </summary>
    public static int Nearest(int percent)
    {
        var nearest = Steps[0];
        foreach (var step in Steps)
        {
            if (Math.Abs(step - percent) < Math.Abs(nearest - percent))
            {
                nearest = step;
            }
        }

        return nearest;
    }

    /// <summary>
    /// The next step above a percentage, or the largest step.
    /// </summary>
    public static int Above(int percent)
    {
        var index = Array.IndexOf(Steps, Nearest(percent));

        return Steps[Math.Min(index + 1, Steps.Length - 1)];
    }

    /// <summary>
    /// The next step below a percentage, or the smallest step.
    /// </summary>
    public static int Below(int percent)
    {
        var index = Array.IndexOf(Steps, Nearest(percent));

        return Steps[Math.Max(index - 1, 0)];
    }
}
