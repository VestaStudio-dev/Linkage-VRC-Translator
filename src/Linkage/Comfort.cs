using System.ComponentModel;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace VrcTranslator;

/// <summary>Corrects habits of WPF that surprise people.</summary>
internal static class Comfort
{
    /// <summary>Scrolls the page when the wheel is turned over a closed list, instead of quietly choosing something else.</summary>
    public static void ScrollPastLists() => EventManager.RegisterClassHandler(typeof(ComboBox), UIElement.PreviewMouseWheelEvent,
        new MouseWheelEventHandler((sender, e) =>
        {
            var box = (ComboBox)sender;
            if (box.IsDropDownOpen) return;
            e.Handled = true;
            (VisualTreeHelper.GetParent(box) as UIElement)?.RaiseEvent(
                new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = UIElement.MouseWheelEvent });
        }));

    /// <summary>
    /// A list opens with the chosen entry at the top, which hides the ones above it. Those come into view as well when
    /// there is room for both.
    /// </summary>
    public static void OpenAtTop(ComboBox box) => box.DropDownOpened += (_, _) => box.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
    {
        DependencyObject? above = box.ItemContainerGenerator.ContainerFromIndex(box.SelectedIndex);
        while (above is not (null or ScrollViewer)) above = VisualTreeHelper.GetParent(above);
        // These lists scroll by entries. One of them may have two lines.
        if (above is ScrollViewer view && box.SelectedIndex < view.ViewportHeight - 1) view.ScrollToTop();
    });

    /// <summary>Lets screen readers say a text whenever it changes. Marking it as live is not enough.</summary>
    public static void Announce(TextBlock text) => DependencyPropertyDescriptor.FromProperty(TextBlock.TextProperty, typeof(TextBlock))
        .AddValueChanged(text, (_, _) => UIElementAutomationPeer.FromElement(text)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged));
}
