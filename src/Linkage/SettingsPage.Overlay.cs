using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace VrcTranslator;

/// <summary>The part of the settings about subtitles drawn over the desktop VRChat window.</summary>
public partial class SettingsPage
{
    private bool _syncingOverlay;

    /// <summary>Raised whenever any desktop overlay setting changes, so a running session updates at once.</summary>
    public event Action? OverlayChanged;

    /// <summary>Raised when the player wants to see two sample lines for five seconds.</summary>
    public event Action? PreviewOverlayRequested;

    /// <summary>Raised when the player wants to drag and resize the subtitle box by hand.</summary>
    public event Action? ArrangeOverlayRequested;

    /// <summary>Raised when the player turns on listening to others from inside the overlay section.</summary>
    public event Action? OthersEnabled;

    /// <summary>Raised at once, because whoever switches the page for OBS on tries it out next.</summary>
    public event Action? StreamChanged;

    private void ShowOverlayChoices()
    {
        var font = Application.Current?.TryFindResource("Face") as FontFamily ?? new FontFamily("Microsoft YaHei UI");

        OverlayStyleList.Children.Clear();
        foreach (var look in OverlayLook.All)
        {
            var card = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            card.Children.Add(look.BuildCardPreview(font));
            card.Children.Add(new TextBlock
            {
                Text = OverlayLook.NameOf(look.Style),
                FontSize = 13,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 5, 0, 0),
                TextWrapping = TextWrapping.NoWrap,
            });
            var button = new RadioButton { Content = card, Tag = look.Style };
            button.Checked += (_, _) =>
            {
                if (_filling || _syncingOverlay) return;
                _config.Overlay.Style = look.Style;
                OverlayChanged?.Invoke();
            };
            OverlayStyleList.Children.Add(button);
        }

        OverlayPlaceList.Children.Clear();
        foreach (var (place, label) in new[]
        {
            (OverlayPlace.Bottom, T("下面")),
            (OverlayPlace.Top, T("上面")),
            (OverlayPlace.BottomLeft, T("左下角")),
            (OverlayPlace.BottomRight, T("右下角")),
        })
        {
            var button = new RadioButton { Content = label, Tag = place };
            button.Checked += (_, _) =>
            {
                if (_filling || _syncingOverlay) return;
                (_config.Overlay.Left, _config.Overlay.Top, _config.Overlay.Width) = OverlayLayout.Preset(place);
                OverlayChanged?.Invoke();
            };
            OverlayPlaceList.Children.Add(button);
        }

        OverlaySizeList.Children.Clear();
        foreach (var (size, label) in new[]
        {
            (OverlaySize.Small, T("小")),
            (OverlaySize.Medium, T("中")),
            (OverlaySize.Large, T("大")),
        })
        {
            var button = new RadioButton { Content = label, Tag = size };
            button.Checked += (_, _) =>
            {
                if (_filling || _syncingOverlay) return;
                _config.Overlay.Size = OverlayLayout.SizeScale(size);
                OverlayChanged?.Invoke();
            };
            OverlaySizeList.Children.Add(button);
        }

        SyncOverlayControls();
    }

    private void OpenOverlay()
    {
        ShowOverlayChoices();
        OverlaySwitch.IsChecked = _config.Overlay.Enabled;
        OverlayOriginalSwitch.IsChecked = _config.Overlay.Original;
        OverlayOwnSwitch.IsChecked = _config.Overlay.Own;
        UpdateOverlayVisibility();
    }

    /// <summary>Refreshes the quick place and size markers after the player moves or resizes by hand.</summary>
    public void SyncOverlayPlacement() => SyncOverlayControls();

    private void SyncOverlayControls()
    {
        _syncingOverlay = true;
        foreach (RadioButton button in OverlayStyleList.Children)
            button.IsChecked = button.Tag is OverlayStyle style && style == _config.Overlay.Style;

        var matchedPlace = OverlayLayout.MatchPlace(_config.Overlay.Left, _config.Overlay.Top, _config.Overlay.Width);
        foreach (RadioButton button in OverlayPlaceList.Children)
            button.IsChecked = button.Tag is OverlayPlace place && matchedPlace == place;

        var matchedSize = OverlayLayout.MatchSize(_config.Overlay.Size);
        foreach (RadioButton button in OverlaySizeList.Children)
            button.IsChecked = button.Tag is OverlaySize size && matchedSize == size;
        _syncingOverlay = false;
    }

    private void StoreOverlay()
    {
        _config.Overlay.Enabled = OverlaySwitch.IsChecked == true;
        _config.Overlay.Original = OverlayOriginalSwitch.IsChecked == true;
        _config.Overlay.Own = OverlayOwnSwitch.IsChecked == true;
    }

    private void UpdateOverlayVisibility()
    {
        var enabled = OverlaySwitch.IsChecked == true;
        OverlayPanel.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
        OverlayOthersNotice.Visibility = enabled && !_config.ListenToOthers ? Visibility.Visible : Visibility.Collapsed;
        OthersOffNotice.Visibility = _config.ListenToOthers ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ToggleOverlay(object sender, RoutedEventArgs e)
    {
        if (_filling) return;
        _config.Overlay.Enabled = OverlaySwitch.IsChecked == true;
        UpdateOverlayVisibility();
        OverlayChanged?.Invoke();
    }

    private void ToggleOverlayOption(object sender, RoutedEventArgs e)
    {
        if (_filling) return;
        _config.Overlay.Original = OverlayOriginalSwitch.IsChecked == true;
        _config.Overlay.Own = OverlayOwnSwitch.IsChecked == true;
        OverlayChanged?.Invoke();
    }

    private void ArrangeOverlay(object sender, RoutedEventArgs e) => ArrangeOverlayRequested?.Invoke();

    private void PreviewOverlay(object sender, RoutedEventArgs e) => PreviewOverlayRequested?.Invoke();

    private void EnableOthersFromOverlay(object sender, RoutedEventArgs e)
    {
        _config.ListenToOthers = true;
        UpdateOverlayVisibility();
        OthersEnabled?.Invoke();
    }
}
