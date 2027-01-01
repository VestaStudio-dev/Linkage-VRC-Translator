using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using NAudio.CoreAudioApi;

namespace VrcTranslator;

public partial class SettingsPage : UserControl
{
    private sealed record AudioSnapshot(
        IReadOnlyList<SoundDevice> Microphones, string? UsualMic, string? CallsMic,
        IReadOnlyList<SoundDevice> Outputs, string? UsualOutput);

    private AppConfig _config = new();
    private string _beforeOther = "", _beforeService = "";
    private bool _filling;
    private Sections? _tab;
    private readonly Wording _wording;
    private AudioSnapshot? _audio;
    private int _audioLoad;

    /// <summary>Raised when the player has chosen another language for the window.</summary>
    public event Action? LanguageChanged;

    /// <summary>Raised with true when a running session has to start again to use the changes.</summary>
    public event Action<bool>? Closed;

    /// <summary>Raised when something has arrived that a running session can use.</summary>
    public event Action? Downloaded;

    /// <summary>Raised when the player wants the guided page for getting an API key.</summary>
    public event Action<Service>? GetKeyRequested;

    /// <summary>Raised when the player wants the table of ways to translate.</summary>
    public event Action? ChangeModeRequested;

    /// <summary>Raised before deleting the local model that is currently in use, so any running session stops first.</summary>
    public event Func<Task>? ActiveModelDeleting;

    /// <summary>Raised when the player wants their own AI to choose the settings.</summary>
    public event Action? AiRequested;

    public SettingsPage()
    {
        InitializeComponent();
        Comfort.Announce(TestResult);
        _wording = new Wording(this);
        SizeChanged += (_, _) => Arrange();
        IsVisibleChanged += (_, _) => { if (!IsVisible) _audioLoad++; };
        ShowTabs();
        ShowPresets();
        WatchMusic();
        foreach (var fold in new[] { PlaceFold, MoreLanguagesFold, GlossaryFold, BlockedFold, IdleFold, VrFold, StreamFold }) fold.Toggled += Summarize;
    }

    private void ShowTabs()
    {
        TabList.Children.Clear();
        foreach (Sections tab in Tabs.Children)
        {
            var button = new RadioButton { Content = tab.Tag, IsChecked = tab == _tab };
            button.Checked += (_, _) => Show(tab);
            TabList.Children.Add(button);
        }
        Show(_tab ?? GeneralTab);
    }

    private void Show(Sections chosen)
    {
        if (chosen != _tab) Scroll.ScrollToTop();
        _tab = chosen;
        foreach (Sections tab in Tabs.Children) tab.Visibility = tab == chosen ? Visibility.Visible : Visibility.Collapsed;
        ((RadioButton)TabList.Children[Tabs.Children.IndexOf(chosen)]).IsChecked = true;
    }

    /// <summary>Opens the page about who translates.</summary>
    public void ShowTranslation() => Show(TranslationTab);

    /// <summary>What a closed card says about itself.</summary>
    private void Summarize()
    {
        PlaceFold.Summary = (PlaceBox.SelectedItem as Choice)?.Text ?? "";
        MoreLanguagesFold.Summary = string.Join(T("、"), new[] { SecondBox, ThirdBox }.Select(box => box.SelectedItem).OfType<Choice>()
            .Where(choice => choice.Value.Length > 0).Select(choice => choice.Text)) is { Length: > 0 } names ? names : T("不用");
        GlossaryFold.Summary = Count(GlossaryInput.Text);
        BlockedFold.Summary = Count(BlockedInput.Text);
        IdleFold.Summary = IdleInput.Text.Trim().Length > 0 ? IdleInput.Text.Trim().ReplaceLineEndings(" ") : T("不显示");
        VrFold.Summary = (VrBox.SelectedItem as Choice)?.Text ?? "";
        StreamFold.Summary = StreamSwitch.IsChecked == true ? T("开着") : T("关着");

        static string Count(string text) => Lines(text).Count is > 0 and var count ? T($"{count} 个") : T("空的");
    }

    /// <summary>Opens the page with the models for listening to others.</summary>
    public void ShowOthers() => Show(OthersTab);

    // ---- Language of the window ----

    private void ChangeInterface(object sender, SelectionChangedEventArgs e)
    {
        if (_filling || LanguageBox.SelectedItem is not Choice language) return;
        // The list itself changes with the language, which it must not do while it is still choosing.
        Dispatcher.BeginInvoke(() => ShowIn(language.Value));
    }

    private void ShowIn(string language)
    {
        Store();
        _config.Interface.Language = language;
        Wording.Use(language);
        ShowLanguage();
        // Opening again fills in everything that the code writes, but what was changed before still counts.
        var before = (_beforeOther, _beforeService);
        Open(_config);
        (_beforeOther, _beforeService) = before;
        LanguageChanged?.Invoke();
    }

    /// <summary>Writes the texts again after another language was chosen. <see cref="Open(AppConfig)"/> does the rest.</summary>
    public void ShowLanguage()
    {
        Usage.ShowLanguage();
        _wording.Show();
        ShowTabs();
        ShowPresets();
        ShowOverlayChoices();
        MusicNow.Text = "";
    }

    private void AskAi(object sender, RoutedEventArgs e)
    {
        Store();
        AiRequested?.Invoke();
    }

    /// <summary>Opens with a service already picked, for somebody who has not set one up yet.</summary>
    public void Open(AppConfig config, Service service)
    {
        Open(config);
        // Nobody has chosen what was shown for a moment.
        ModelBox.Text = Translation.Model;
        ServiceBox.SelectedItem = ServiceBox.Items.Cast<Choice>().First(choice => choice.Value == service.BaseUrl);
        ServiceFold.IsOpen = true;
        Show(TranslationTab);
    }

    public void Open(AppConfig config)
    {
        _config = config;
        _filling = true;

        Translation.ProtectPlainKey();

        var ownLanguage = Texts.Choices.First(choice => choice.Code == Texts.OfWindows).Name;
        LanguageBox.ItemsSource = Texts.Choices.Select(choice => new Choice(choice.Code, choice.Name)).Prepend(new Choice("", T($"跟随 Windows（{ownLanguage}）"))).ToList();
        LanguageBox.SelectedItem = LanguageBox.Items.Cast<Choice>().FirstOrDefault(choice => choice.Value == _config.Interface.Language) ?? LanguageBox.Items[0];

        _audio = null;
        var audioLoad = ++_audioLoad;
        FillMicrophones(_config.Microphone, devices: null);
        MuteSwitch.IsChecked = _config.PauseWhenMuted;
        OpenPlace();

        var services = Service.All.Select(s => new Choice(s.BaseUrl, T(s.Name))).Append(new Choice(Custom, T("其他（OpenAI 兼容接口）"))).ToList();
        ServiceBox.ItemsSource = services;
        ServiceBox.SelectedItem = services.Find(s => s.Value == Translation.BaseUrl) ?? services[^1];
        OriginalSwitch.IsChecked = !_config.Chatbox.Clean;
        SongTalkSwitch.IsChecked = _config.Chatbox.SongWhileTalking;
        NamesSwitch.IsChecked = _config.ShowNames;
        FrameInput.Text = Placeholders.ToShown(_config.Chatbox.Frame);
        IdleInput.Text = Placeholders.ToShown(_config.Chatbox.Idle);
        MatchPresets(PresetList, FrameInput.Text);
        MatchPresets(IdleList, IdleInput.Text);
        SyncMusicSwitch();
        GlossaryInput.Text = WriteGlossary(_config.Glossary);
        MemesSwitch.IsChecked = _config.Memes;
        BlockedInput.Text = string.Join('\n', _config.BlockedWords);

        // Neither does anything without a translation.
        OriginalSwitch.IsEnabled = !_config.OnlySubtitles;
        MoreLanguagesFold.Visibility = _config.OnlySubtitles ? Visibility.Collapsed : Visibility.Visible;
        var languages = Languages.Targets.Where(code => code != _config.To).Select(code => new Choice(code, Languages.WrittenName(code))).ToList();
        foreach (var (box, index, none) in new[] { (SecondBox, 0, T("第二种：不用")), (ThirdBox, 1, T("第三种：不用")) })
        {
            var choices = languages.Prepend(new Choice("", none)).ToList();
            box.ItemsSource = choices;
            box.SelectedItem = choices.Find(choice => choice.Value == _config.AlsoTo.ElementAtOrDefault(index)) ?? choices[0];
        }

        var places = new List<Choice> { new(nameof(VrPlace.Off), T("不显示")), new(nameof(VrPlace.Eyes), T("眼前下方")), new(nameof(VrPlace.Wrist), T("左手腕上")) };
        VrBox.ItemsSource = places;
        VrBox.SelectedItem = places.Find(place => place.Value == _config.Extras.VrSubtitles.ToString());

        VoiceSwitch.IsChecked = _config.Voice.Enabled;
        // The list of voices depends on the language, and devices come and go.
        (VoiceBox.ItemsSource, VoiceDeviceBox.ItemsSource, _voiceDevicesLoaded) = (null, null, false);
        ShowVoice(this, null);
        OpenAvatar();

        TopSwitch.IsChecked = _config.Extras.OnTop;
        HistorySwitch.IsChecked = _config.Extras.KeepHistory;
        VersionText.Text = T($"版本 {OwnVersion}");
        NewestButton.Content = T("看看有没有新版");
        _newest = null;
        UpdateSwitch.IsChecked = _config.Interface.LookForUpdates;
        StreamSwitch.IsChecked = _config.Extras.StreamPage;
        ShowStream(this, null);
        HotkeyInput.Text = _config.Extras.Hotkey;
        OpenOverlay();
        ShowSigns();
        TestResult.Text = "";

        Summarize();
        (_beforeOther, _beforeService) = (OtherSnapshot(), ServiceSnapshot());
        _filling = false;
        ShowService();
        ShowModelsForOthers();
        _ = LoadAudioDevicesAsync(audioLoad);
    }

    private async Task LoadAudioDevicesAsync(int load)
    {
        var snapshot = await Task.Run(ReadAudioSnapshot);
        if (load != _audioLoad || !IsVisible) return;
        _audio = snapshot;
        FillMicrophones((MicrophoneBox.SelectedItem as Choice)?.Value ?? _config.Microphone, snapshot.Microphones);
        if (VoiceSwitch.IsChecked == true)
            FillVoiceDevices((VoiceDeviceBox.SelectedItem as Choice)?.Value ?? _config.Voice.Device, snapshot.Outputs);
    }

    private static AudioSnapshot ReadAudioSnapshot()
    {
        var capture = ReadFlow(DataFlow.Capture);
        var render = ReadFlow(DataFlow.Render);
        return new AudioSnapshot(capture.Devices, capture.Usual, capture.Calls, render.Devices, render.Usual);
    }

    private static (IReadOnlyList<SoundDevice> Devices, string? Usual, string? Calls) ReadFlow(DataFlow flow)
    {
        try { return AudioDevices.Read(flow); }
        catch (Exception e) when (e is COMException or InvalidOperationException) { return ([], null, null); }
    }

    private void FillMicrophones(string chosen, IReadOnlyList<SoundDevice>? devices)
    {
        var wasFilling = _filling;
        _filling = true;
        var microphones = new List<Choice>
        {
            new("", T("自动（推荐）")),
            new(AudioDevices.WindowsDefault, T("跟随 Windows 的默认设备")),
        };
        if (devices != null)
            microphones.AddRange(devices.Select(device => new Choice(device.Name, device.Name)));
        if (chosen.Length > 0 && microphones.TrueForAll(m => m.Value != chosen))
        {
            var connected = devices == null || devices.Any(device => device.Name.Contains(chosen, StringComparison.OrdinalIgnoreCase));
            microphones.Add(new Choice(chosen, connected ? chosen : T($"{chosen}（没有接上）")));
        }
        MicrophoneBox.ItemsSource = microphones;
        MicrophoneBox.SelectedItem = microphones.Find(m => m.Value == chosen);
        _filling = wasFilling;
        ShowMicrophoneHint(this, null);
    }

    private void ShowMicrophoneHint(object sender, SelectionChangedEventArgs? e)
    {
        if (_filling && sender == MicrophoneBox) return;
        var chosen = (MicrophoneBox.SelectedItem as Choice)?.Value ?? "";
        if (chosen.Length == 0 && _audio != null)
        {
            var picked = AudioDevices.PickMicrophone(_audio.Microphones, _audio.UsualMic, _audio.CallsMic);
            MicrophoneHint.Text = picked != null ? T($"现在用的是：{picked.Name}") : T("Windows 里没有可用的麦克风");
            MicrophoneHint.Visibility = Visibility.Visible;
        }
        else
        {
            MicrophoneHint.Text = "";
            MicrophoneHint.Visibility = Visibility.Collapsed;
        }
        if (VoiceSwitch.IsChecked == true) ShowVoiceHint(this, null);
    }

    /// <summary>Updates the translation service controls after another page changed it, keeping unsaved choices elsewhere.</summary>
    public void RefreshService()
    {
        _filling = true;
        var services = ServiceBox.Items.Cast<Choice>().ToList();
        ServiceBox.SelectedItem = services.Find(s => s.Value == Translation.BaseUrl) ?? services[^1];
        _filling = false;
        TestResult.Text = "";
        ShowService();
        _beforeService = ServiceSnapshot();
    }

    /// <summary>What a running session only reads when it starts, aside from the translation service.</summary>
    private string OtherSnapshot() => string.Join('\n', _config.Microphone, _config.PauseWhenMuted, _config.Chatbox.Host,
        MissingForOthers().Count, string.Join(',', _config.AlsoTo), _config.Chatbox.Idle.Length > 0,
        _config.Voice.Enabled, _config.Voice.Device, _config.Voice.Name,
        // What others say is translated with the words as they were when it began.
        _config.ListenToOthers ? GlossaryInput.Text : "",
        _config.Avatar.Enabled, _config.HeartRate.Enabled, _config.HeartRate.Pulsoid.ApiKey, NaturalModelIsThere, Texts.Language);

    private string ServiceSnapshot() => string.Join('\n', Translation.BaseUrl, Translation.Model,
        Translation.ResolveApiKey(), Translation.ReasoningEffort);

    private void Close(object sender, RoutedEventArgs e)
    {
        _audioLoad++;
        Store();
        Closed?.Invoke(OtherSnapshot() != _beforeOther || ServiceSnapshot() != _beforeService);
    }

    /// <summary>Puts what is on the page into the settings.</summary>
    public void Store()
    {
        _config.Microphone = (MicrophoneBox.SelectedItem as Choice)?.Value ?? "";
        _config.Interface.LookForUpdates = UpdateSwitch.IsChecked == true;
        _config.PauseWhenMuted = MuteSwitch.IsChecked == true;
        _config.ShowNames = NamesSwitch.IsChecked == true;
        StorePlace();
        _config.Chatbox.Clean = OriginalSwitch.IsChecked != true;
        _config.Chatbox.Frame = FrameInput.Text.ReplaceLineEndings("\n");
        _config.Chatbox.Idle = IdleInput.Text.ReplaceLineEndings("\n").Trim();
        _config.Chatbox.SongWhileTalking = SongTalkSwitch.IsChecked == true;
        _config.Glossary = ReadGlossary(GlossaryInput.Text);
        _config.Memes = MemesSwitch.IsChecked == true;
        _config.BlockedWords = Lines(BlockedInput.Text);
        _config.AlsoTo = new[] { SecondBox, ThirdBox }.Select(box => (box.SelectedItem as Choice)?.Value ?? "").Where(code => code.Length > 0).Distinct().ToList();
        _config.Extras = new ExtrasConfig
        {
            VrSubtitles = Enum.Parse<VrPlace>(((Choice)VrBox.SelectedItem).Value),
            OnTop = TopSwitch.IsChecked == true,
            KeepHistory = HistorySwitch.IsChecked == true,
            StreamPage = StreamSwitch.IsChecked == true,
            Hotkey = HotkeyInput.Text,
        };
        _config.Signs.Hotkey = SignHotkeyInput.Text;
        StoreOverlay();
        StoreVoice();
        StoreAvatar();
        ChangeAddress(this, null);
        ChangeKey(this, null);
        Translation.Model = ModelBox.Text.Trim();
        Translation.SavedFor(Translation.BaseUrl).Model = Translation.Model;
    }

    // ---- Words ----

    private static string WriteGlossary(Dictionary<string, string> glossary) =>
        string.Join('\n', glossary.Select(entry => entry.Key == entry.Value ? entry.Key : $"{entry.Key} = {entry.Value}"));

    private static Dictionary<string, string> ReadGlossary(string text)
    {
        var glossary = new Dictionary<string, string>();
        foreach (var line in Lines(text))
        {
            var parts = line.Split(['=', '＝'], 2, StringSplitOptions.TrimEntries);
            // A name on its own is worth knowing too: it means itself.
            if (parts[0].Length > 0) glossary[parts[0]] = parts.Length > 1 && parts[1].Length > 0 ? parts[1] : parts[0];
        }
        return glossary;
    }

    private static List<string> Lines(string text) =>
        text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

    // ---- Everything else ----

    private void PickHotkey(object sender, KeyEventArgs e)
    {
        // Tab still has to lead out of the box.
        if (e.Key == Key.Tab) return;
        e.Handled = true;
        var box = (TextBox)sender;
        if (e.Key is Key.Back or Key.Delete or Key.Escape && Keyboard.Modifiers == ModifierKeys.None) box.Text = "";
        else if (Hotkey.Describe(e) is { } keys) box.Text = keys;
    }

    private void ClearHotkey(object sender, RoutedEventArgs e) => (sender == ClearSignsButton ? SignHotkeyInput : HotkeyInput).Text = "";

    private void ShowStream(object sender, RoutedEventArgs? e)
    {
        var on = StreamSwitch.IsChecked == true;
        StreamPanel.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        if (_filling || on == _config.Extras.StreamPage) return;
        _config.Extras.StreamPage = on;
        StreamChanged?.Invoke();
    }

    private void CopyStreamAddress(object sender, RoutedEventArgs e) =>
        CopyFrom(CopyStreamButton, StreamPage.Address.TrimEnd('/'));

    private void OpenHistory(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(ChatLog.Folder);
        OpenPage(ChatLog.Folder);
    }

    private void OpenSupport(object sender, RoutedEventArgs e) => OpenPage(Product.SupportPage(Texts.Language));

    private void ReportProblem(object sender, RoutedEventArgs e) => OpenPage(Product.ProblemPage);

    // ---- A newer version ----

    /// <summary>Asks for a newer version. The main page then shows it as well.</summary>
    public Func<Task<Update?>>? LookForUpdate { get; set; }

    /// <summary>Raised after the page has closed, when the player wants the newer version.</summary>
    public event Action? UpdateChosen;

    private Update? _newest;

    private static string OwnVersion => typeof(SettingsPage).Assembly.GetName().Version!.ToString(3);

    private async void LookForNewest(object sender, RoutedEventArgs e)
    {
        if (_newest != null)
        {
            Close(sender, e);
            UpdateChosen?.Invoke();
            return;
        }
        if (LookForUpdate == null) return;
        NewestButton.IsEnabled = false;
        try
        {
            _newest = await LookForUpdate();
            VersionText.Text = _newest != null ? T($"有新版本 {_newest.Name}") : T($"版本 {OwnVersion}，已经是最新的");
            if (_newest != null) NewestButton.Content = Updates.CanInstall(AppContext.BaseDirectory) ? T("更新") : T("去下载");
        }
        catch (UserFacingException error)
        {
            VersionText.Text = error.Message;
        }
        NewestButton.IsEnabled = true;
    }

    /// <summary>Leaves more room for the settings in a low window, and for long names in a narrow one.</summary>
    private void Arrange()
    {
        var narrow = ActualWidth < 400;
        MoreLanguages.Columns = narrow ? 1 : 2;
        Tabs.Margin = narrow ? new Thickness(12, 14, 12, 8) : new Thickness(20, 14, 20, 8);
        foreach (var card in Tabs.Children.Cast<Sections>().SelectMany(tab => tab.Children.OfType<Fold>())) card.Padding = new Thickness(narrow ? 13 : 18, 0, narrow ? 13 : 18, 0);
        var low = ActualHeight < 460;
        DoneButton.Height = low ? 44 : 56;
        DoneButton.Margin = low ? new Thickness(20, 6, 20, 8) : new Thickness(20, 12, 20, 20);
        TabList.Margin = low ? new Thickness(17, 5, 17, 0) : new Thickness(17, 13, 17, 4);
    }
}
