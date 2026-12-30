using System.Windows;
using System.Windows.Controls;

namespace VrcTranslator;

/// <summary>
/// Puts its children under each other in a narrow window. In a wide one, those with Grid.Column="1" get a
/// column of their own on the right.
/// </summary>
public sealed class Sections : Panel
{
    private const double WideFrom = 740, WidestNarrow = 560, WidestWide = 1080, BetweenColumns = 14, BetweenSections = 14;

    protected override Size MeasureOverride(Size available) => Place(available.Width, arrange: false);

    protected override Size ArrangeOverride(Size final)
    {
        Place(final.Width, arrange: true);
        return final;
    }

    private Size Place(double width, bool arrange)
    {
        var wide = width >= WideFrom;
        var used = Math.Min(width, wide ? WidestWide : WidestNarrow);
        var (left, column) = ((width - used) / 2, wide ? (used - BetweenColumns) / 2 : used);
        var heights = new double[2];
        foreach (UIElement child in InternalChildren)
        {
            if (child.Visibility == Visibility.Collapsed) continue;
            var side = wide ? Grid.GetColumn(child) : 0;
            var top = heights[side] == 0 ? 0 : heights[side] + BetweenSections;
            if (arrange) child.Arrange(new Rect(left + side * (column + BetweenColumns), top, column, child.DesiredSize.Height));
            else child.Measure(new Size(column, double.PositiveInfinity));
            heights[side] = top + child.DesiredSize.Height;
        }
        return new Size(width, heights.Max());
    }
}
