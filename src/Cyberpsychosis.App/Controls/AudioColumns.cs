using System.Windows;
using System.Windows.Controls;

namespace Cyberpsychosis.App.Controls;

/// <summary>Keep the player beside the mix when both have room for their controls.</summary>
public sealed class AudioColumns : Panel
{
    private const double Gap = 14;
    private const double MinimumColumn = 420;
    private static bool Stacked(double width) => width < 2 * MinimumColumn + Gap;

    protected override Size MeasureOverride(Size available)
    {
        var stacked = Stacked(available.Width);
        var column = stacked ? available.Width : (available.Width - Gap) / 2;
        double height = 0, width = 0;
        foreach (UIElement child in InternalChildren)
        {
            child.Measure(new Size(column, available.Height));
            height = stacked ? height + child.DesiredSize.Height : Math.Max(height, child.DesiredSize.Height);
            width = Math.Max(width, child.DesiredSize.Width);
        }
        return new Size(stacked ? width : 2 * width + Gap, height + (stacked ? Gap : 0));
    }

    protected override Size ArrangeOverride(Size final)
    {
        var stacked = Stacked(final.Width);
        var width = stacked ? final.Width : (final.Width - Gap) / 2;
        double x = 0, y = 0;
        foreach (UIElement child in InternalChildren)
        {
            child.Arrange(new Rect(x, y, width, child.DesiredSize.Height));
            if (stacked) y += child.DesiredSize.Height + Gap;
            else x += width + Gap;
        }
        return final;
    }
}
