using System.Windows;

namespace VrcTranslator;

/// <summary>Finds a place for the picture of a page that explains something step by step.</summary>
internal static class Scene
{
    private const double Steps = 420, Side = 290, Gap = 44;

    /// <param name="side">The picture beside the steps, for a wide window.</param>
    /// <param name="above">The same above the steps.</param>
    /// <param name="steps">Everything else on the page.</param>
    /// <param name="roomAbove">Whether the steps leave room for a picture above them.</param>
    public static void Arrange(FrameworkElement page, FrameworkElement side, FrameworkElement above, FrameworkElement steps, bool roomAbove)
    {
        var wide = page.ActualWidth >= Steps + Side + Gap + 60 && page.ActualHeight >= 360;
        side.Visibility = wide ? Visibility.Visible : Visibility.Collapsed;
        above.Visibility = roomAbove && !wide ? Visibility.Visible : Visibility.Collapsed;
        // Both together stay in the middle.
        side.Width = Side;
        side.Margin = new Thickness(Math.Max(0, (page.ActualWidth - Steps - Side - Gap) / 2), 0, 0, 0);
        steps.Margin = new Thickness(wide ? Side + Gap : 0, 0, 0, 0);
    }
}
