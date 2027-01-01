using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace VrcTranslator;

public partial class MainWindow : Window, ISessionObserver
{
    private const int MaxLines = 200;

    private readonly AppConfig _config;
    private readonly ObservableCollection<Line> _lines = [];
    private readonly DispatcherTimer _vrchatCheck = new() { Interval = TimeSpan.FromSeconds(3) };
    private Running? _mine;
    private Session? _session;
    private bool _filling;
    private readonly Wording _wording;
    private bool _inviting;
    private Task? _stopping;
    private bool _startAgain;
    private bool _noticeStays;
    /// <summary>What can be seen above the player's head at the moment. The game takes it down after half a minute.</summary>
    private Translated? _sent;
    private readonly DispatcherTimer _sentAge = new() { Interval = TimeSpan.FromSeconds(30) };
    private bool _editing;
    private string? _startProblem;
    private string _microphone = "";
    private bool? _muted;
    private bool _gameGone, _onlyTyped, _noMicrophone;
    private bool _vrchatReceiving;
    private (string Host, int Port) _vrchatTarget;
    private volatile int _shownMouth;
    private volatile bool _visible = true;
    private bool _closing, _mayClose;

    /// <summary>Something that works in the background until it is stopped.</summary>
    private sealed record Running(CancellationTokenSource Stop, Task Work)
    {
        public static Running Start(Func<CancellationToken, Task> work)
        {
            var stop = new CancellationTokenSource();
            return new Running(stop, Task.Run(() => work(stop.Token)));
        }

        public async Task StopAsync()
        {
            Stop.Cancel();
            await Work.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    static MainWindow() => Comfort.ScrollPastLists();

    /// <param name="problem">Something that went wrong before there was a window to show it in.</param>
    public MainWindow(AppConfig config, string? problem = null)
    {
        (_config, _startProblem) = (config, problem);
        InitializeComponent();
        // Leaves the start button on the screen when Windows shows everything larger.
        Height = Math.Min(Height, SystemParameters.WorkArea.Height - 20);
        Comfort.Announce(NoticeText);
        Comfort.OpenAtTop(ToBox);
        _wording = new Wording(this);
        TalkList.ItemsSource = _lines;
        FillChoices();
        ShowServiceChoices();
        ApplyTone();

        Settings.Closed += CloseSettings;
        Settings.LanguageChanged += ShowLanguage;
        Settings.OverlayChanged += ApplyGameOverlay;
        Settings.PreviewOverlayRequested += () => EnsureGameOverlay().ShowPreview(TimeSpan.FromSeconds(5));
        Settings.ArrangeOverlayRequested += () => EnsureGameOverlay().StartArrange();
        Settings.OthersEnabled += HearOthers;
        Settings.StreamChanged += ApplyStreamPage;
        ConnectHelpers();
        ConnectUsage();
        ConnectUpdates();
        TalkPanel.SizeChanged += (_, _) => ShowTalkHint();
        SetupPage.IsVisibleChanged += (_, _) => ShowFirstLanguage();
        ServicePage.IsVisibleChanged += (_, _) => ShowFirstLanguage();
        Signs.IsVisibleChanged += (_, _) => NameSigns();
        SignsGlyph.Text = "\u3042 = A";
        SizeChanged += (_, _) => Arrange();
        // A message, or the tones in a second row, take room from the cat.
        foreach (var part in new FrameworkElement[] { MainPage, Controls }) part.SizeChanged += (_, _) => Arrange();
        StateChanged += (_, _) => _visible = WindowState != WindowState.Minimized;
        Loaded += (_, _) =>
        {
            Arrange();
            CheckVrchat();
            _vrchatCheck.Start();
            ApplyExtras();
            ApplyOthers();
            ShowTalkHint();
            ShowUsage();
            ShowStartProblem();
        };
        _vrchatCheck.Tick += (_, _) =>
        {
            CheckVrchat();
            // A new day begins without anybody having said something.
            if (_visible) ShowUsage();
        };
        _sentAge.Tick += (_, _) => ShowSent(null);
        PreviewKeyDown += UseEscape;
        PrepareByHand();
        TypeInput.LostKeyboardFocus += (_, e) =>
        {
            // Its own menu with "paste" takes the focus as well.
            if (e.NewFocus is not (System.Windows.Controls.ContextMenu or MenuItem)) StopEditing();
        };
        Closed += (_, _) => CloseGameOverlay();
        Closing += async (_, e) =>
        {
            CloseGameOverlay();
            _download?.Cancel();
            _updateFetch?.Cancel();
            // Many people close the program right after entering their key, without going back first.
            if (Settings.Visibility == Visibility.Visible ||
                (ServicePage.Visibility == Visibility.Visible || SetupPage.Visibility == Visibility.Visible && _setupModel != null) && _beforeService == Settings)
            {
                Settings.Store();
                AppFolder.SaveConfig(_config);
            }
            if (Guide.Visibility == Visibility.Visible)
            {
                Guide.Leave();
                if (_beforeGuide == Settings && !Guide.HasStoredKey) Settings.Store();
                if (Guide.HasStoredKey || _beforeGuide == Settings) AppFolder.SaveConfig(_config);
            }
            // The page before it may have held something new. The question for a new player holds nothing yet.
            if (Ai.Visibility == Visibility.Visible)
            {
                if (_beforeAi == ServicePage && _beforeService == Settings || _beforeAi == Guide && _beforeGuide == Settings && !Guide.HasStoredKey)
                    Settings.Store();
                if (_beforeAi == Settings || _beforeAi == ServicePage && _beforeService == Settings
                    || _beforeAi == Guide && (Guide.HasStoredKey || _beforeGuide == Settings))
                    AppFolder.SaveConfig(_config);
            }
            if (_mine == null && _others == null && _overlay == null && _page == null && _othersEnd.IsCompleted && _pageEnd.IsCompleted && _overlayEnd.IsCompleted) return;
            if (_mayClose) return;
            // Clear the typing dots in the game and let go of SteamVR before leaving.
            e.Cancel = true;
            if (_closing) return;
            _closing = true;
            // The window refuses to be hidden or closed from within this event.
            await Dispatcher.Yield();
            // For the player it is closed now. A model that is just being loaded takes its time.
            Hide();
            await Task.WhenAny(Task.WhenAll(StopAsync(), StopExtrasAsync()), Task.Delay(5000));
            _mayClose = true;
            Close();
        };

        if (!ShowSetupIfNeeded() && Undecided) AskForService();
        ShowOriginalSwitch();
        NameStart();
        ShowIdle();
    }

    // ---- Choices ----

    private void FillChoices()
    {
        _filling = true;
        FromBox.ItemsSource = Languages.Spoken.Select(code => new Choice(code, Languages.Name(code))).ToList();
        ToBox.ItemsSource = Languages.Targets.Select(code => new Choice(code, Languages.WrittenName(code))).Prepend(NoTranslation).ToList();
        OthersSwitch.IsChecked = _config.ListenToOthers;
        OriginalSwitch.IsChecked = !_config.Chatbox.Clean;
        NamesSwitch.IsChecked = _config.ShowNames;
        ShowLanguages();
        _filling = true;

        ToneList.Children.Clear();
        foreach (var tone in Tone.All)
        {
            var button = new RadioButton { Background = new SolidColorBrush(Mood.FieldOf(tone.Id)), Content = T(tone.Name), IsChecked = tone.Id == Tone.Find(_config.Tone).Id };
            button.Checked += (_, _) =>
            {
                // The running session picks this up with the next sentence.
                _config.Tone = tone.Id;
                ApplyTone();
                Save();
            };
            ToneList.Children.Add(button);
        }
        _filling = false;
    }

    /// <summary>Stands among the languages to translate into, because it takes the place of one.</summary>
    private static Choice NoTranslation => new("", T("只出字幕"), T("不翻译，说什么就显示什么"));

    private void ShowLanguages()
    {
        _filling = true;
        FromBox.SelectedItem = new Choice(_config.From, Languages.Name(_config.From));
        ToBox.SelectedItem = _config.OnlySubtitles ? NoTranslation : new Choice(_config.To, Languages.WrittenName(_config.To));
        _filling = false;
        AllowSwap();
    }

    /// <summary>Takes away what only makes sense with a translation, or brings it back.</summary>
    private void ShowMode()
    {
        ApplyTone();
        ShowOriginalSwitch();
        NameStart();
        ShowUsage();
        if (_mine == null) ShowIdle();
        Arrange();
    }

    private void NameStart()
    {
        StartButton.Content = _mine != null ? T("停止") : _config.OnlySubtitles ? T("开始出字幕") : T("开始翻译");
        IgnoreMuteButton.Content = _config.OnlySubtitles ? T("静音也出字幕") : T("静音也翻译");
    }

    /// <summary>It sits on the edge of the bubble, which the signs cover.</summary>
    private void ShowOriginalSwitch() =>
        OriginalSwitch.Visibility = Signs.Visibility == Visibility.Visible || _config.OnlySubtitles ? Visibility.Hidden : Visibility.Visible;

    private void ApplyTone()
    {
        var tone = Tone.InUse(_config).Id;
        Application.Current.Resources["Field"] = new SolidColorBrush(Mood.FieldOf(tone));
        Backdrop.Fill = Mood.PatternOf(tone);
        Avatar.Tone = tone;
    }

    private async void ChangeLanguages(object sender, SelectionChangedEventArgs e)
    {
        if (_filling || FromBox.SelectedItem is not Choice from || ToBox.SelectedItem is not Choice to) return;
        if ((_speechPutOff || CanHear(_config.From)) && CanTranslate()) (_languagesBefore, _languagesGuessed) = (new(_config.From, _config.To, _config.OnlySubtitles), false);
        _config.From = from.Value;
        _config.OnlySubtitles = to.Value.Length == 0;
        if (!_config.OnlySubtitles) _config.To = to.Value;
        AllowSwap();
        ShowMode();
        if (ShowSetupIfNeeded())
        {
            // Not saved yet: whoever closes the program here only had a look.
            ApplyOthers();
            await StopAsync();
            return;
        }
        // Subtitles alone never raised the question what translates.
        if (Undecided && !Settings.IsDownloadingModel)
        {
            ShowServicePage(_languagesBefore != null ? MainPage : null, revertOnBack: _languagesBefore != null);
            ApplyOthers();
            await StopAsync();
            return;
        }
        // From here on these are the usual ones, which a later question must not take back.
        _languagesBefore = null;
        Save();
        await RestartAsync();
    }

    private bool CanHear(string language) => new ModelFiles(_config.Speech.ModelDir).Has(ModelFiles.For(language));

    /// <summary>Not every language that can be translated into can be understood when it is spoken.</summary>
    private void AllowSwap()
    {
        var from = Languages.SpokenForm(_config.To);
        SwapButton.IsEnabled = !_config.OnlySubtitles && from != _config.From && Languages.Spoken.Contains(from);
    }

    private void Save()
    {
        if (AppFolder.SaveConfig(_config) is { } problem) ShowNotice(problem, stays: true);
    }

    private void SwapLanguages(object sender, RoutedEventArgs e)
    {
        var (from, to) = (Languages.SpokenForm(_config.To), _config.From);
        _filling = true;
        FromBox.SelectedItem = new Choice(from, Languages.Name(from));
        _filling = false;
        ToBox.SelectedItem = new Choice(to, Languages.WrittenName(to));
    }

    // ---- Starting and stopping ----

    private async void ToggleSession(object sender, RoutedEventArgs e) => await ToggleAsync();

    private async Task ToggleAsync()
    {
        if (_closing || _stopping != null || MainPage.Visibility != Visibility.Visible) return;
        if (_mine == null)
        {
            _speechPutOff = false;
            Start();
        }
        else await StopAsync();
    }

    private void SendTyped(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || _stopping != null || string.IsNullOrWhiteSpace(TypeInput.Text)) return;
        if (_mine == null) Start();
        if (_session == null) return;
        _session.Say(TypeInput.Text);
        TypeInput.Clear();
        StopEditing();
    }

    // ---- What is above the player's head ----

    private void ShowSent(Translated? sent)
    {
        _sent = sent;
        _sentAge.Stop();
        if (sent != null) _sentAge.Start();
        BubbleTools.Visibility = sent != null ? Visibility.Visible : Visibility.Collapsed;
    }

    private void WipeSent(object sender, RoutedEventArgs e) => WipeSent();

    private void WipeSent()
    {
        _session?.Wipe();
        ShowSent(null);
        if (_mine != null) Invite();
    }

    /// <summary>Puts what was heard into the text box. Sending it again replaces what is above the player's head.</summary>
    private void EditSent(object sender, RoutedEventArgs e)
    {
        if (_sent == null) return;
        _editing = true;
        Arrange();
        TypeInput.Text = _sent.Source.Text;
        TypeInput.Focus();
        TypeInput.SelectAll();
    }

    private void StopEditing()
    {
        if (!_editing) return;
        _editing = false;
        Arrange();
    }

    private void UseEscape(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        if (_gameOverlay is { IsArranging: true })
        {
            EndArrangeOverlay();
            e.Handled = true;
            return;
        }
        if (ServicePage.Visibility == Visibility.Visible)
        {
            if (_beforeService == null && !_comparing) return;
            GoBackFromService(sender, e);
            e.Handled = true;
            return;
        }
        // An open list closes by itself.
        if (MainPage.Visibility != Visibility.Visible || FromBox.IsDropDownOpen || ToBox.IsDropDownOpen) return;
        if (ConnectPopup.Visibility == Visibility.Visible) CloseConnecting(sender, e);
        else if (UsagePopup.Visibility == Visibility.Visible) CloseUsage(sender, e);
        else if (WhoPopup.Visibility == Visibility.Visible) CloseWho(sender, e);
        else if (Signs.Visibility == Visibility.Visible) Signs.Close();
        else if (TypeInput.IsVisible && TypeInput.Text.Length > 0) TypeInput.Clear();
        else if (_sent != null) WipeSent();
        else return;
        e.Handled = true;
    }

    private void Start()
    {
        HideNotice();
        // While the model is on its way, the message that it is missing says more.
        if (Undecided && !Settings.IsDownloadingModel && MainPage.Visibility == Visibility.Visible)
        {
            AskForService();
            return;
        }
        if (ShowSetupIfNeeded()) return;
        if (!_config.OnlySubtitles && _config.From == _config.To)
        {
            ShowNotice(T("说的语言和翻译成的语言是一样的，请换一个。"));
            return;
        }
        if (_config.FindMissing() is { } missing)
        {
            ShowNotice(missing, offersSwitch: true);
            return;
        }
        if (_config.Chatbox is { Enabled: true, OnHeadset: true } && Headset.FindProblem(_config.Chatbox.Host) is { } headset)
        {
            ShowNotice(headset);
            return;
        }

        var onlyTyped = _onlyTyped = !CanHear(_config.From);
        var session = _session = new Session(_config, this, new SessionInput(OnlyTyped: onlyTyped));
        _mine = Running.Start(async cancel =>
        {
            try
            {
                await session.RunAsync(cancel);
            }
            catch (Exception error) when (!cancel.IsCancellationRequested)
            {
                // Without somebody at the screen to press the button again, say so aloud too.
                Unattended.AlertSound();
                _ = Dispatcher.BeginInvoke(async () =>
                {
                    if (_session != session) return;
                    await StopAsync();
                    // A damaged model has been removed by now and can be downloaded again right here.
                    if (MainPage.Visibility != Visibility.Visible || !ShowSetupIfNeeded()) ShowNotice(error.Message);
                });
            }
        });
        Unattended.StayAwake(true);
        NameStart();
        if (onlyTyped) Invite();
        else SetBubble(T("正在准备…"), "");
        UpdateFace();
        ShowStatus();
    }

    /// <param name="again">Whether to start again afterwards. Somebody who wants it stopped for good has the last word.</param>
    private async Task StopAsync(bool again = false)
    {
        _startAgain = again && (_stopping == null || _startAgain);
        if (_stopping != null)
        {
            // Stopping takes a moment, and doing it twice at once would lose track of the next session.
            await _stopping;
            return;
        }
        StartButton.IsEnabled = false;
        _stopping = _mine?.StopAsync() ?? Task.CompletedTask;
        await _stopping;
        _stopping = null;
        (_mine, _session, _microphone, _muted, _gameGone, _onlyTyped, _noMicrophone) = (null, null, "", null, false, false, false);
        Unattended.StayAwake(false);
        StartButton.IsEnabled = true;
        NameStart();
        HideNotice();
        ShowSent(null);
        ShowIdle();
        if (_startAgain) Start();
    }

    /// <summary>Lets everything that runs begin again with changed settings.</summary>
    private Task RestartAsync()
    {
        ApplyOthers(again: true);
        ShowTalkHint();
        return _mine == null ? Task.CompletedTask : StopAsync(again: true);
    }

    private void IgnoreMute(object sender, RoutedEventArgs e)
    {
        _config.PauseWhenMuted = false;
        Save();
        UpdateFace();
        ShowStatus();
    }

    // ---- What the session reports, on its own threads ----

    public bool WantsHearing => _visible;

    void ISessionObserver.LoadingTranslator() =>
        Dispatcher.BeginInvoke(() => SetBubble(T("正在加载翻译模型…"), T("第一次可能要几十秒")));

    public void Listening(string microphone) => Dispatcher.BeginInvoke(() =>
    {
        (_microphone, _noMicrophone) = (microphone, microphone.Length == 0);
        HideNotice();
        Invite();
        UpdateFace();
        ShowStatus();
    });

    private bool IsPaused => _gameGone || _muted == true && _config.PauseWhenMuted;

    private void Invite()
    {
        if (_gameGone) SetBubble(T("VRChat 断开了"), T("先不听你说话，连上后自动继续"));
        else if (IsPaused) SetBubble(T("你静音了"), T("在 VRChat 里开麦，就会继续"));
        else if (_onlyTyped || _noMicrophone) SetBubble(T("打字试试吧"), _config.OnlySubtitles ? T("在下面打一句话，按回车就发到头顶") : T("在下面打一句话，按回车就翻译"));
        else SetBubble(T("说点什么吧"), !_vrchatReceiving ? T("先打开 VRChat 的 OSC，字才会出现在你头顶")
            : _config.OnlySubtitles ? T("你说的话会出现在你头顶") : T("译文会出现在你头顶"));
        _inviting = true;
    }

    public void Level(float peak)
    {
        var mouth = !_visible || peak < 0.03f ? 0 : peak < 0.12f ? 1 : peak < 0.3f ? 2 : 3;
        // Called twenty times a second; only a different mouth is worth drawing.
        if (mouth == _shownMouth) return;
        _shownMouth = mouth;
        Dispatcher.BeginInvoke(() => Avatar.Mouth = mouth);
    }

    public void Hearing(string text) => Dispatcher.BeginInvoke(() => SetBubble(text, "", unfinished: true));

    void ISessionObserver.Translated(Translated result) => Dispatcher.BeginInvoke(() =>
    {
        HideNotice(all: true);
        // What is above the player's head has stayed there, and can still be taken down.
        var shown = result.IsHeldBack && _sent != null ? _sent : result;
        SetBubble(shown.Text, shown.Original);
        if (!result.IsHeldBack)
        {
            if (_config.Chatbox.Enabled) ShowSent(result);
            AddLine(new Line(result));
            ShowOwnInOverlay(result);
        }
        Signs.MakeRoom();
        UpdateFace();
    });

    public void VrchatReceiving(bool receiving) => Dispatcher.BeginInvoke(() =>
    {
        _vrchatReceiving = receiving;
        ShowStatus();
    });

    public void Muted(bool? muted) => Dispatcher.BeginInvoke(() =>
    {
        if (_mine == null) return;
        (_muted, _gameGone) = (muted, muted == null);
        // Nobody needs the PC to stay awake for a game that is closed.
        Unattended.StayAwake(!_gameGone);
        if (_gameGone) Invite();
        UpdateFace();
        ShowStatus();
    });

    public void Problem(string message) => Problem(message, isTranslation: false);

    public void TranslationFailed(string message) => Problem(message, isTranslation: true);

    private void Problem(string message, bool isTranslation) => Dispatcher.BeginInvoke(() =>
    {
        // There is a card for this one, with a way to go on.
        if (Usage is { IsOver: true }) ShowUsage();
        // Nobody promised that what is free stays, or is there all day.
        else ShowNotice(message, offersSwitch: isTranslation && Service.Find(_config.Translation.BaseUrl) is { IsOpen: true });
        // Somebody in VR hears the sound for it but cannot see this window.
        ShowSignsInVr([new Sign("", message)]);
    });

    // ---- Showing things ----

    private void ShowIdle()
    {
        if (_config.OnlySubtitles) SetBubble(T("点“开始出字幕”\n然后直接说话"), T("你说的话会出现在你头顶的聊天框里，不翻译"));
        else SetBubble(T("点“开始翻译”\n然后直接说话"), T("译文会出现在你头顶的聊天框里"));
        Avatar.Mouth = _shownMouth = 0;
        UpdateFace();
        ShowStatus();
        ShowTalkHint();
    }

    private void SetBubble(string main, string sub, bool unfinished = false)
    {
        _inviting = false;
        BubbleMain.Text = main;
        BubbleMain.Foreground = (Brush)FindResource(unfinished ? "SoftInk" : "Ink");
        BubbleSub.Text = sub;
        BubbleSub.Visibility = sub.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        FitBubble(this, null);
    }

    /// <summary>Uses the largest letters that fit, so the text can be read from across a virtual room.</summary>
    private void FitBubble(object sender, SizeChangedEventArgs? e)
    {
        var room = new Size(Math.Max(120, Bubble.ActualWidth - 50), Math.Max(40, Bubble.ActualHeight - 34));
        BubbleText.Width = room.Width;
        for (var size = 44; size >= 18; size -= 2)
        {
            BubbleMain.FontSize = size;
            BubbleSub.FontSize = Math.Clamp(size * 0.55, 13, 20);
            BubbleText.InvalidateMeasure();
            BubbleText.Measure(new Size(room.Width, double.PositiveInfinity));
            if (BubbleText.DesiredSize.Height <= room.Height) break;
        }
        // Text that is still too long at the smallest size is shrunk by the view box around it.
    }

    private void AddLine(Line line)
    {
        var atEnd = TalkScroll.VerticalOffset >= TalkScroll.ScrollableHeight - 4;
        _lines.Add(line);
        if (_lines.Count > MaxLines) _lines.RemoveAt(0);
        ShowTalkHint();
        Share(line);
        // Do not pull somebody away who scrolled up to read something again.
        if (atEnd) TalkScroll.ScrollToEnd();
    }

    /// <summary>Passes a line on to VR, streaming programs and the history, as far as they are turned on.</summary>
    private void Share(Line line)
    {
        _vrOverlay?.Show(SubtitlePicture.Draw(_lines), SubtitlePicture.Width, SubtitlePicture.Height);
        _streamPage?.Add(new StreamLine(line.IsMine, line.Badge, line.Main, line.Sub, Mood.HexOf(line.Fill)));
        if (!_config.Extras.KeepHistory) return;
        try
        {
            ChatLog.Add(line.IsMine ? T("我") : line.Name ?? (line.Badge != null ? T($"{line.Badge} 号") : T("别人")), line.Main, line.Sub);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            ShowNotice(T($"聊天记录没能保存：{e.Message}"));
        }
    }

    private void CopyLine(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: Line line } bubble) Copying.Copy(bubble, line.Main);
    }

    /// <summary>Fills the empty list with what will come there, or tells why nothing is coming.</summary>
    private void ShowTalkHint()
    {
        var empty = _lines.Count == 0;
        TalkHint.Text = _othersStatus ?? (!empty ? ExplainsNames ? T("点一下编号，就能选是谁在说话。") : "" : !HearsOthers ? T("说过的话会留在这里。")
            : !CanHearOthers() ? T($"要先下载语音模型，才听得懂别人说话。点“{(_config.OnlySubtitles ? T("开始出字幕") : T("开始翻译"))}”就能下载。")
            : _config.FindMissing() ?? T("VRChat 里别人说的话会出现在这里。"));
        TalkHint.FontSize = empty ? 15 : 13;
        TalkHint.TextAlignment = empty ? TextAlignment.Center : TextAlignment.Left;
        TalkHead.VerticalAlignment = empty ? VerticalAlignment.Center : VerticalAlignment.Top;
        Grid.SetRowSpan(TalkHead, empty ? 2 : 1);
        TalkSample.Visibility = empty && TalkPanel.ActualHeight >= 300 ? Visibility.Visible : Visibility.Collapsed;
        // Below it there may be three lines and a button.
        TalkSample.Height = Math.Clamp(TalkPanel.ActualHeight - 180, 0, 230);
        TalkHead.Visibility = TalkHint.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        // Without the model for telling voices apart there are no numbers that a name could replace.
        var hasNumbers = HearsOthers && new ModelFiles(_config.Speech.ModelDir).Has(ModelFiles.Speakers);
        NamesSwitch.Visibility = hasNumbers ? Visibility.Visible : Visibility.Collapsed;
        var colors = empty && HearsOthers && !hasNumbers;
        ColorsButton.Visibility = colors ? Visibility.Visible : Visibility.Collapsed;
        if (colors) ColorsButton.Content = T($"每个人一种颜色（下载 {ModelFiles.Speakers.Megabytes} MB）");
    }

    private void UpdateFace() => Avatar.State =
        Notice.Visibility == Visibility.Visible ? FaceState.Worried
        : _mine == null ? _overhearing ? FaceState.Overhearing : FaceState.Asleep
        : IsPaused ? FaceState.Muted
        : FaceState.Listening;

    /// <param name="stays">For what has nothing to do with the running session, whose good news would hide it.</param>
    /// <param name="offersSwitch">Whether another way to translate may help.</param>
    private void ShowNotice(string message, bool stays = false, bool offersSwitch = false)
    {
        SwitchButton.Visibility = offersSwitch ? Visibility.Visible : Visibility.Collapsed;
        _noticeStays = stays;
        Notice.Visibility = Visibility.Visible;
        NoticeText.Text = message;
        UpdateFace();
        Arrange();
    }

    /// <summary>Waits with bad news from the start until the page with the notice can be seen.</summary>
    private void ShowStartProblem()
    {
        if (_startProblem == null || MainPage.Visibility != Visibility.Visible) return;
        ShowNotice(_startProblem, stays: true);
        _startProblem = null;
    }

    private void CloseNotice(object sender, RoutedEventArgs e)
    {
        HideNotice(all: true);
    }

    private void HideNotice(bool all = false)
    {
        if (!all && _noticeStays || Notice.Visibility != Visibility.Visible) return;
        Notice.Visibility = Visibility.Collapsed;
        UpdateFace();
        Arrange();
    }

    private async void CheckVrchat()
    {
        // A running session hears from the headset itself while it is receiving.
        var chatbox = _config.Chatbox;
        if (!_visible || chatbox.OnHeadset && _mine != null && _vrchatReceiving) return;
        var target = (chatbox.Host, chatbox.Port);
        var receiving = !chatbox.OnHeadset ? await Task.Run(() => Chatbox.IsReceiving(target.Port))
            : Headset.FindProblem(target.Host) == null && !await Headset.RefusesAsync(chatbox.Target);
        if ((chatbox.Host, chatbox.Port) != target || chatbox.OnHeadset && _mine != null && _vrchatReceiving) return;
        _vrchatTarget = target;
        _vrchatReceiving = receiving;
        ShowStatus();
    }

    private void ShowStatus()
    {
        var (onHeadset, host) = (_config.Chatbox.OnHeadset, _config.Chatbox.Host);
        var problem = _gameGone ? T("VRChat 断开了，先暂停") : (onHeadset ? Headset.FindProblem(host) : null) ?? (_vrchatReceiving ? null
            : onHeadset ? T("头显里的 VRChat 没在接收") : T("没连上 VRChat"));
        var paused = problem == null && _mine != null && IsPaused;
        StatusText.Text = problem
            ?? (_mine == null ? onHeadset ? T($"字会发到头显 {host}") : T("VRChat 已连接")
            : paused ? T("你在 VRChat 里静音了，先暂停")
            : _microphone.Length > 0 ? T($"正在听 {_microphone}")
            : _onlyTyped || _noMicrophone ? _config.OnlySubtitles ? T("只显示你打的字") : T("只翻译你打的字") : T("正在准备…"));
        IgnoreMuteButton.Visibility = paused ? Visibility.Visible : Visibility.Collapsed;
        ConnectButton.Visibility = _vrchatReceiving ? Visibility.Collapsed : Visibility.Visible;
        if (_vrchatReceiving) CloseConnecting(this, null);
        // Without it nobody else sees anything, which must not look like small print.
        var important = problem != null || paused;
        StatusPill.Background = important ? (Brush)FindResource("Glow") : null;
        StatusPill.BorderBrush = (Brush)FindResource("Ink");
        StatusPill.BorderThickness = new Thickness(important ? 2 : 0);
        if (_inviting) Invite();
    }

    // ---- Fitting any window size ----

    /// <summary>
    /// Hides controls until the bubble and what the others say have the height they need. That happens when a long
    /// message is shown in a small window, and lasts until it is closed.
    /// </summary>
    /// <returns>The height that is left for them.</returns>
    private double MakeRoom(double needed)
    {
        // Only what lies directly in the panel: a change further inside is not measured until the next layout, and
        // hiding it because of an old size would go back and forth forever.
        var tones = Tone.Supported(_config) ? (UIElement)ToneList : ToneUpgradeButton;
        var spare = new Queue<Action>(
        [
            () => UpdateCard.Visibility = Visibility.Collapsed,
            () => { if (!_editing) TypeInput.Visibility = Visibility.Collapsed; },
            () => ShowTiles(small: true),
            () => tones.Visibility = Visibility.Collapsed,
            () => Tiles.Visibility = Visibility.Collapsed,
        ]);
        while (true)
        {
            Controls.Measure(new Size(Stage.ActualWidth, double.PositiveInfinity));
            var room = MainPage.ActualHeight - Header.DesiredSize.Height - Controls.DesiredSize.Height;
            if (room >= needed || !spare.TryDequeue(out var save)) return room;
            save();
        }
    }

    /// <param name="room">For the bubble, its tail and the face.</param>
    /// <param name="bubble">What the bubble needs at least.</param>
    private static double FaceFor(double room, double bubble) =>
        new[] { 230.0, 170, 136, 110, 84 }.FirstOrDefault(face => room - face - 22 >= Math.Max(bubble, face * 0.75));

    /// <summary>Drops what matters least first as the window gets smaller, down to the bubble and the button.</summary>
    private void Arrange()
    {
        var (width, height) = (ActualWidth, ActualHeight);
        var wide = width >= 860;
        var others = HearsOthers;
        var talkBelow = others && !wide && height >= 560;

        TalkPanel.Visibility = wide || talkBelow ? Visibility.Visible : Visibility.Collapsed;
        TalkColumn.Width = wide ? new GridLength(0.9, GridUnitType.Star) : new GridLength(0);
        Grid.SetRow(TalkPanel, wide ? 0 : 2);
        Grid.SetRowSpan(TalkPanel, wide ? 4 : 1);
        Grid.SetColumn(TalkPanel, wide ? 1 : 0);
        TalkPanel.Margin = wide ? new Thickness(24, 0, 0, 0) : new Thickness(0, 18, 0, 0);

        // A message in a small window would push the bubble away.
        AskButton.Visibility = height >= (width < 400 ? 680 : 600) ? Visibility.Visible : Visibility.Collapsed;
        var (hasTones, showTones) = (Tone.Supported(_config), height >= 440);
        // Without a translation there is nothing to say in another way.
        showTones &= !_config.OnlySubtitles;
        ToneList.Visibility = hasTones && showTones ? Visibility.Visible : Visibility.Collapsed;
        ToneUpgradeButton.Visibility = !hasTones && showTones ? Visibility.Visible : Visibility.Collapsed;
        // The tones need a second row in a narrow window.
        TypeInput.Visibility = _editing || height >= (width < 400 ? 660 : 540) ? Visibility.Visible : Visibility.Collapsed;
        Tiles.Visibility = !_config.Chatbox.OnHeadset && height >= 440 ? Visibility.Visible : Visibility.Collapsed;
        ShowTiles(small: height < (wide ? 520 : 600));
        ArrangeUsage(width);
        // Trouble comes first.
        UpdateCard.Visibility = _showsUpdate && Notice.Visibility != Visibility.Visible && LimitCard.Visibility != Visibility.Visible && height >= 440
            ? Visibility.Visible : Visibility.Collapsed;
        Header.Visibility = height >= 360 ? Visibility.Visible : Visibility.Collapsed;

        // The cat gets what the bubble can spare, and what the others say then leaves more room for both.
        const double talkWithFace = 0.75, talkAlone = 1.3;
        var room = MakeRoom(talkBelow ? 214 : 78);
        var face = talkBelow ? FaceFor(room / (1 + talkWithFace), 110) : FaceFor(room, 96);
        FaceRow.Height = new GridLength(face);
        TalkRow.Height = talkBelow ? new GridLength(face > 0 ? talkWithFace : talkAlone, GridUnitType.Star) : new GridLength(0);
        BubbleTail.Visibility = face > 0 ? Visibility.Visible : Visibility.Collapsed;

        var narrow = width < 400;
        SettingsText.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
        SettingsGear.Visibility = narrow ? Visibility.Visible : Visibility.Collapsed;
        SettingsButton.Padding = narrow ? new Thickness(10, 9, 10, 9) : new Thickness(16, 9, 16, 9);
        SwapButton.Padding = narrow ? new Thickness(5, 9, 5, 9) : new Thickness(7, 9, 7, 9);
        // A long name may take whatever the two buttons and a short name leave.
        var header = narrow ? width - 40 - 78 : (width - 56) / (wide ? 1.9 : 1) - 150;
        foreach (var box in new[] { FromBox, ToBox })
        {
            box.MinWidth = narrow ? 88 : 108;
            box.MaxWidth = Math.Clamp(header - box.MinWidth, box.MinWidth, 190);
            box.Padding = narrow ? new Thickness(10, 0, 32, 0) : new Thickness(14, 0, 36, 0);
        }
        // Two even rows look better than what is left over from one.
        foreach (RadioButton tone in ToneList.Children) tone.Width = narrow ? Math.Floor((width - 42) / 3) - 6 : double.NaN;
        SetupPicture.Height = SetupMeanwhile.Visibility == Visibility.Visible || ByHand.Visibility == Visibility.Visible ? height >= 700 ? 130 : 0 : height >= 700 ? 190 : height >= 540 ? 140 : 90;
        // The cat looks out over the upper edge of its card.
        HeroPicture.Height = height >= 640 ? 150 : height >= 520 ? 100 : 0;
        HeroPicture.Margin = new Thickness(0, -HeroPicture.Height * 0.37, 0, 0);
        Hero.Margin = new Thickness(0, HeroPicture.Height * 0.32, 0, 0);
        SetupBody.Margin = narrow ? new Thickness(12, 12, 12, 16) : new Thickness(24);
        SetupButton.FontSize = narrow ? 17 : 20;
        ArrangeService(width, height);
        MainPage.Margin = narrow ? new Thickness(12) : new Thickness(20, 16, 20, 20);
    }

    // ---- Settings and first use ----

    private void OpenSettings(object sender, RoutedEventArgs e)
    {
        ReleaseHotkeys();
        // This PC is only where the settings begin. Whoever has not picked it should not find that download first.
        Settings.Open(_config);
        if (Undecided && !Settings.IsDownloadingModel) Settings.ShowTranslation();
        MainPage.Visibility = Visibility.Collapsed;
        Settings.Visibility = Visibility.Visible;
    }

    /// <summary>Writes everything again after the player has chosen another language for the window.</summary>
    private void ShowLanguage()
    {
        _wording.Show();
        _gameOverlay?.ShowLanguage();
        Signs.ShowLanguage();
        ConnectSteps.ShowLanguage();
        SetupSteps.ShowLanguage();
        UsageCard.ShowLanguage();
        ShowUsage();
        Guide.ShowLanguage();
        Ai.ShowLanguage();
        FillChoices();
        ShowServiceChoices();
        HideNotice();
        ShowMode();
        if (_mine != null)
        {
            // What somebody said stays as it is.
            if (_inviting) Invite();
            ShowStatus();
            ShowTalkHint();
        }
    }

    private async void CloseSettings(bool needsRestart)
    {
        EndArrangeOverlay();
        Settings.Visibility = Visibility.Collapsed;
        OpenMain();
        ApplyExtras();
        if (MainPage.Visibility != Visibility.Visible)
        {
            ApplyOthers();
            await StopAsync();
        }
        else if (needsRestart) await RestartAsync();
        else ApplyOthers();
    }

    /// <summary>Shows the main page after the settings may have changed, or the download that the language still needs.</summary>
    private void OpenMain()
    {
        // It can also be switched in the settings, or by an AI.
        OriginalSwitch.IsChecked = !_config.Chatbox.Clean;
        HideNotice(all: true);
        ShowLanguages();
        ShowMode();
        Save();
        // Whoever puts the choice off may look around first; the start button asks again.
        if (!ShowSetupIfNeeded()) ShowStartProblem();
        var target = (_config.Chatbox.Host, _config.Chatbox.Port);
        if (target != _vrchatTarget) (_vrchatTarget, _vrchatReceiving) = (target, false);
        // Where VRChat runs decides what there is to see.
        CloseUsage(this, null);
        CloseConnecting(this, null);
        CloseWho(this, null);
        ShowNames();
        ShowUsage();
        Arrange();
        ShowTalkHint();
        ShowStatus();
        CheckVrchat();
    }


}

/// <summary>An entry of a drop-down list: what is stored and what is shown.</summary>
/// <param name="Note">Shown below it while the list is open, where a list has room for that.</param>
public sealed record Choice(string Value, string Text, string Note = "")
{
    public override string ToString() => Text;
}
