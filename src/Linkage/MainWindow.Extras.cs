using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace VrcTranslator;

/// <summary>The part of the window for what works beside a session: listening to others, hotkeys, and subtitles elsewhere.</summary>
public partial class MainWindow
{
    private Running? _others;
    private Running? _page;
    private Running? _overlay;
    /// <summary>The ends of earlier ones, which still hold the sound, the address or SteamVR until then.</summary>
    private Task _othersEnd = Task.CompletedTask, _pageEnd = Task.CompletedTask, _overlayEnd = Task.CompletedTask;
    private OthersListener? _listener;
    private string? _othersStatus;
    private bool _overhearing;

    /// <summary>Replaced when the window is tried out, so that it does not listen to a real game.</summary>
    private Func<AppConfig, OthersListener> _createListener = config => new OthersListener(config);

    private StreamPage? _streamPage;
    private VrOverlay? _vrOverlay;
    private GameOverlay? _gameOverlay;
    private VrPlace _vrPlace;
    private Hotkey? _hotkey;
    private long _overlayOtherId, _overlayOwnId, _overlayListenerGen;

    /// <summary>What the player said themselves goes above the head as well, from the next sentence on.</summary>
    private void ToggleOriginal(object sender, RoutedEventArgs e)
    {
        _config.Chatbox.ShowOriginal(OriginalSwitch.IsChecked == true);
        Save();
    }

    // ---- Listening to others ----

    private bool HearsOthers => _config.ListenToOthers && !_config.Chatbox.OnHeadset;

    private void ToggleOthers(object sender, RoutedEventArgs e)
    {
        _config.ListenToOthers = OthersSwitch.IsChecked == true;
        Save();
        ApplyOthers();
        Arrange();
        ShowTalkHint();
    }

    /// <summary>Follows listening that was switched on somewhere else than with its own switch.</summary>
    private void HearOthers()
    {
        OthersSwitch.IsChecked = true;
        Save();
        ApplyOthers();
        Arrange();
        ShowTalkHint();
    }

    /// <summary>
    /// The model for the player's own language, which is asked for at the start, is enough. Whoever has put that off
    /// may have fetched another one in the settings.
    /// </summary>
    private bool CanHearOthers() => CanHear(_config.From) || _speechPutOff && OthersListener.Usable(_config, new ModelFiles(_config.Speech.ModelDir)) != null;

    /// <summary>
    /// Listens as long as the switch is on, also for somebody who does not say anything themselves. It waits
    /// for the game before it loads anything.
    /// </summary>
    /// <param name="again">Whether something has changed that is only read at the start.</param>
    private void ApplyOthers(bool again = false)
    {
        var wanted = HearsOthers && !_closing && CanHearOthers() && CanTranslate() && _config.Translation.FindMissing() == null;
        if (_others != null && (again || !wanted))
        {
            _othersEnd = _others.StopAsync();
            (_others, _listener, _othersStatus, _overhearing) = (null, null, null, false);
            UpdateFace();
        }
        if (!wanted || _others != null) return;
        var (listener, before) = (_listener = _createListener(_config), _othersEnd);
        var generation = ++_overlayListenerGen;
        listener.Updating += heard => Dispatcher.BeginInvoke(() =>
        {
            if (_listener == listener) ShowOverheardInOverlay(heard, generation, inProgress: true);
        });
        listener.Heard += heard => Dispatcher.BeginInvoke(() =>
        {
            if (_listener != listener) return;
            AddLine(new Line(heard, _config.ShowNames));
            ShowOverheardInOverlay(heard, generation, inProgress: false);
        });
        listener.SpeakersChanged += () => Dispatcher.BeginInvoke(() =>
        {
            if (_listener == listener) ShowNames();
        });
        listener.StatusChanged += status => Dispatcher.BeginInvoke(() =>
        {
            if (_listener != listener) return;
            _othersStatus = status;
            _overhearing = status == null;
            ShowTalkHint();
            UpdateFace();
        });
        _others = Running.Start(async cancel =>
        {
            await before;
            await listener.RunAsync(cancel);
        });
    }

    private void OpenModelsForOthers(object sender, RoutedEventArgs e)
    {
        OpenSettings(sender, e);
        Settings.ShowOthers();
    }

    // ---- Hotkeys, subtitles in VR and for streaming ----

    /// <summary>In the settings, or they could not be pressed there to choose them again.</summary>
    private void ReleaseHotkeys()
    {
        _hotkey?.Dispose();
        _signHotkey?.Dispose();
        (_hotkey, _signHotkey) = (null, null);
    }

    private void ApplyHotkeys()
    {
        ReleaseHotkeys();
        var keys = _config.Extras.Hotkey;
        _hotkey = Hotkey.Register(this, keys, () => _ = ToggleAsync());
        if (_hotkey == null && keys.Length > 0) ShowNotice(T($"快捷键 {keys} 用不了，可能已经被别的程序占用。在设置里换一个。"), stays: true);
        ApplySignHotkey();
    }

    /// <summary>Starts and stops what does not belong to a session, to match the settings.</summary>
    private void ApplyExtras()
    {
        var extras = _config.Extras;
        Topmost = extras.OnTop;
        ApplyHotkeys();
        ApplyStreamPage();
        // SteamVR has nothing to do with a game that runs in the headset itself.
        var vrPlace = _config.Chatbox.OnHeadset ? VrPlace.Off : extras.VrSubtitles;
        if (vrPlace != _vrPlace)
        {
            _vrPlace = vrPlace;
            if (_overlay != null) _overlayEnd = _overlay.StopAsync();
            var overlay = _vrOverlay = _vrPlace == VrPlace.Off ? null : new VrOverlay(_vrPlace);
            if (overlay != null) overlay.StatusChanged += status => Dispatcher.BeginInvoke(() =>
            {
                if (_vrOverlay == overlay) Settings.ShowVrStatus(status);
            });
            _overlay = overlay == null ? null : StartExtra(_overlayEnd, overlay.RunAsync, T("VR 字幕出了问题"));
        }
        ApplyGameOverlay();
    }

    private void ApplyStreamPage()
    {
        // One that has failed gets another chance.
        if (_config.Extras.StreamPage == (_page is { Work.IsCompleted: false })) return;
        if (_page != null) _pageEnd = _page.StopAsync();
        _streamPage = _config.Extras.StreamPage ? new StreamPage() : null;
        _page = _streamPage == null ? null : StartExtra(_pageEnd, _streamPage.RunAsync, T("OBS 字幕页面打不开"));
    }

    // ---- Desktop subtitles over VRChat ----

    private GameOverlay EnsureGameOverlay()
    {
        if (_gameOverlay != null) return _gameOverlay;
        var overlay = _gameOverlay = new GameOverlay(_config, () => new WindowInteropHelper(this).Handle, () => _vrOverlay?.IsConnected == true);
        overlay.PlacementChanged += () => Settings.SyncOverlayPlacement();
        overlay.ArrangeEnded += Save;
        return overlay;
    }

    /// <summary>Whether what others say appears over the game: that also needs somebody who listens to them.</summary>
    private bool OverlayInUse => _config.Overlay.Enabled && (_config.ListenToOthers || _config.Overlay.Own);

    /// <param name="small">Only the words, for a low window.</param>
    private void ShowTiles(bool small)
    {
        var narrow = ActualWidth < 400;
        foreach (var picture in new FrameworkElement[] { OthersIcon, SignsIcon }) picture.Visibility = small ? Visibility.Collapsed : Visibility.Visible;
        foreach (var tile in new Control[] { OthersSwitch, OverlaySwitch, SignsButton }) (tile.Tag, tile.FontSize) = (small ? "small" : null, narrow ? 12.5 : 14);
        OverlaySwitch.IsChecked = OverlayInUse;
        // The picture explains what it is. Once it is on, moving it around is what people look for there.
        OverlayIcon.Visibility = small ? Visibility.Collapsed : OverlayInUse ? Visibility.Hidden : Visibility.Visible;
        OverlayPlaceButton.FontSize = narrow || small ? 12 : 13;
        OverlayPlaceButton.Padding = narrow || small ? new Thickness(7, 3, 7, 3) : new Thickness(10, 4, 10, 4);
        OverlayPlaceButton.Visibility = OverlayInUse && !(small && !HasRoomBesideWord()) ? Visibility.Visible : Visibility.Collapsed;
        OverlayPlaceButton.Margin = small ? new Thickness(0, 0, 6, 0) : new Thickness(narrow ? 5 : 8, narrow ? 24 : 12, 0, 0);
        (OverlayPlaceButton.HorizontalAlignment, OverlayPlaceButton.VerticalAlignment) =
            small ? (HorizontalAlignment.Right, VerticalAlignment.Center) : (HorizontalAlignment.Left, VerticalAlignment.Top);
        OverlayWord.TextAlignment = small && OverlayPlaceButton.Visibility == Visibility.Visible ? TextAlignment.Left : TextAlignment.Center;
        OverlayWord.Margin = small && OverlayPlaceButton.Visibility == Visibility.Visible ? new Thickness(8, 0, 0, 0) : new Thickness();
        // WPF tells the panels around them only at the next layout. MakeRoom would go by the old size, and back and forth forever.
        foreach (var picture in new[] { OthersIcon, OverlayIcon, (UIElement)SignsIcon })
            for (var around = VisualTreeHelper.GetParent(picture); around is UIElement element && element != MainPage; around = VisualTreeHelper.GetParent(around))
                element.InvalidateMeasure();
    }

    /// <summary>In a low window the word and the button share one line, which only a short language has room for.</summary>
    private bool HasRoomBesideWord()
    {
        var word = new TextBlock { Text = OverlayWord.Text, FontSize = OverlaySwitch.FontSize, FontWeight = FontWeights.Bold };
        var button = new TextBlock { Text = OverlayPlaceButton.Content as string, FontSize = OverlayPlaceButton.FontSize, FontWeight = FontWeights.Bold };
        foreach (var text in new[] { word, button })
        {
            text.SetResourceReference(TextBlock.FontFamilyProperty, "Face");
            text.TextWrapping = TextWrapping.NoWrap;
            text.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        }
        // Around them: the outlines, the padding of the button and the gaps.
        return (Stage.ActualWidth - 16) / 3 >= word.DesiredSize.Width + button.DesiredSize.Width + 46;
    }

    private void ToggleOverlay(object sender, RoutedEventArgs e)
    {
        _config.Overlay.Enabled = OverlaySwitch.IsChecked == true;
        ApplyGameOverlay();
        if (_config.Overlay.Enabled && !OverlayInUse)
        {
            _config.ListenToOthers = true;
            HearOthers();
        }
        else
        {
            Save();
            Arrange();
        }
        // Shows at once where to look, also before anybody has said something.
        if (_config.Overlay.Enabled) EnsureGameOverlay().ShowPreview(TimeSpan.FromSeconds(6));
    }

    private void PlaceOverlay(object sender, RoutedEventArgs e) => EnsureGameOverlay().StartArrange();

    private void ApplyGameOverlay() => _gameOverlay?.ApplySettings();

    private void EndArrangeOverlay() => _gameOverlay?.EndArrange();

    private void CloseGameOverlay()
    {
        _gameOverlay?.CloseOverlay();
        _gameOverlay = null;
    }

    private void ShowOverheardInOverlay(Overheard heard, long generation, bool inProgress)
    {
        if (!_config.Overlay.Enabled || _config.Chatbox.OnHeadset || _vrOverlay?.IsConnected == true) return;
        if (inProgress && string.IsNullOrWhiteSpace(heard.Translation)) return;
        var main = heard.Translation ?? heard.Text;
        var sub = heard.Translation != null ? heard.Text : "";
        var id = heard.Id > 0 ? heard.Id : ++_overlayOtherId;
        var key = $"{OverlayBoard.OtherKey(id)}:{generation}";
        EnsureGameOverlay().ShowLine(new OverlayLine(key, main, sub, heard.Speaker?.Voice?.Number, OverlayLineKind.Other, inProgress,
            _config.ShowNames ? heard.Speaker?.Voice?.Name : null));
    }

    private void ShowOwnInOverlay(Translated result)
    {
        if (!_config.Overlay.Enabled || !_config.Overlay.Own || _config.Chatbox.OnHeadset || _vrOverlay?.IsConnected == true) return;
        EnsureGameOverlay().ShowLine(new OverlayLine(OverlayBoard.OwnKey(++_overlayOwnId), result.Text, result.Source.Text, Kind: OverlayLineKind.Own));
    }

    private void ShowSignsInGameOverlay(IReadOnlyList<Sign> signs)
    {
        if (!_config.Overlay.Enabled || _config.Chatbox.OnHeadset || _vrOverlay?.IsConnected == true) return;
        EnsureGameOverlay().ShowSigns(signs);
    }

    private Running StartExtra(Task before, Func<CancellationToken, Task> run, string problem) => Running.Start(async cancel =>
    {
        try
        {
            await before;
            await run(cancel);
        }
        catch (Exception e) when (!cancel.IsCancellationRequested)
        {
            Problem(T($"{problem}：{e.Message}"));
        }
    });

    private async Task StopExtrasAsync()
    {
        CloseGameOverlay();
        ReleaseHotkeys();
        _reading?.Cancel();
        ApplyOthers();
        await Task.WhenAll(_page?.StopAsync() ?? Task.CompletedTask, _overlay?.StopAsync() ?? Task.CompletedTask, _othersEnd, _pageEnd, _overlayEnd);
        (_page, _overlay) = (null, null);
    }
}
