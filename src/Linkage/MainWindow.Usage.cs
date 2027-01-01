using System.Windows;
using System.Windows.Media;

namespace VrcTranslator;

/// <summary>The part of the main page about what online translating costs.</summary>
public partial class MainWindow
{
    private int _usageWaiting;

    /// <summary>Null when there is nothing to pay for.</summary>
    private UsageView? Usage => _config.OnlySubtitles ? null : UsageView.Of(_config.Translation, UsageMeter.Shared);

    private void ConnectUsage()
    {
        LayoutUpdated += (_, _) => PlaceUsage();
        UsageCard.Changed += () =>
        {
            Save();
            ShowUsage();
        };
        if (UsageMeter.Shared is not { } meter) return;
        // Sentences come in bursts, and the bar only has to be right in the end.
        void Update()
        {
            if (Interlocked.Exchange(ref _usageWaiting, 1) == 0)
                Dispatcher.BeginInvoke(() =>
                {
                    _usageWaiting = 0;
                    ShowUsage();
                }, System.Windows.Threading.DispatcherPriority.Background);
        }
        meter.Changed += Update;
        Closed += (_, _) => meter.Changed -= Update;
    }

    /// <summary>Today's use below the start button, and what to do once the limit is reached.</summary>
    private void ShowUsage()
    {
        var view = Usage;
        var changesHeight = (UsageStrip.Visibility == Visibility.Visible) != (view != null) || (LimitCard.Visibility == Visibility.Visible) != (view is { IsOver: true });
        UsageStrip.Visibility = view == null ? Visibility.Collapsed : Visibility.Visible;
        LimitCard.Visibility = view is { IsOver: true } ? Visibility.Visible : Visibility.Collapsed;
        if (view == null) CloseUsage(this, null);
        else
        {
            UsageText.Text = view.Text;
            UsageBar.Value = view.Part ?? 0;
            UsageBar.Visibility = view.Part == null ? Visibility.Collapsed : Visibility.Visible;
            UsageModeText.Text = UsagePlan.HasModes(_config.Translation) ? T(UsagePlan.Of(_config.Translation).Name) : "";
            UsageShape.Background = view.IsClose ? (Brush)FindResource("Glow") : (Brush)FindResource("Veil");
            MoreButton.Content = UsagePanel.MoreWords(_config.Translation);
            if (UsagePopup.Visibility == Visibility.Visible) UsageCard.ShowToday();
        }
        if (changesHeight) Arrange();
    }

    private void ToggleUsage(object sender, RoutedEventArgs e)
    {
        if (UsagePopup.Visibility == Visibility.Visible)
        {
            CloseUsage(sender, e);
            return;
        }
        UsageCard.Show(_config);
        UsagePopup.Visibility = UsageShade.Visibility = Visibility.Visible;
        PlaceUsage();
        UsageScroll.ScrollToTop();
    }

    /// <summary>Above the start button, over whatever is there. In a low window it needs the room of the button as well.</summary>
    private void PlaceUsage()
    {
        if (UsagePopup.Visibility != Visibility.Visible) return;
        var start = StartButton.TranslatePoint(new Point(), MainPage).Y;
        var bottom = start < 330 ? 0 : MainPage.ActualHeight - start + 10;
        if (Math.Abs(UsagePopup.Margin.Bottom - bottom) > 1) UsagePopup.Margin = new Thickness(0, 0, 0, bottom);
    }

    private void ArrangeUsage(double width)
    {
        var narrow = width < 400;
        UsageBar.Width = narrow ? 56 : 96;
        UsageModeText.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
    }

    private void CloseUsage(object sender, RoutedEventArgs? e) => UsagePopup.Visibility = UsageShade.Visibility = Visibility.Collapsed;

    // ---- How to connect VRChat ----

    private void ShowConnecting(object sender, RoutedEventArgs e) => ConnectPopup.Visibility = ConnectShade.Visibility = Visibility.Visible;

    private void CloseConnecting(object sender, RoutedEventArgs? e) => ConnectPopup.Visibility = ConnectShade.Visibility = Visibility.Collapsed;

    private void AllowMore(object sender, RoutedEventArgs e)
    {
        UsageMeter.Shared?.AllowMore();
        HideNotice();
        ShowUsage();
    }

    private void ChooseCheaper(object sender, RoutedEventArgs e) => ShowServicePage(MainPage, ServicePrompt.None);
}
