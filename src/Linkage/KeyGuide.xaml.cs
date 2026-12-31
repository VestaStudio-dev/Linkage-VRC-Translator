using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;

namespace VrcTranslator;

/// <summary>Walks a player through getting and trying out an API key for a cloud service.</summary>
public partial class KeyGuide : UserControl
{
    private const int ClipboardUpdateMessage = 0x031D;
    private const int PatienceMinutes = 30;

    private readonly Wording _wording;
    private readonly DispatcherTimer _typeDelay = new() { Interval = TimeSpan.FromMilliseconds(800) };

    private AppConfig _config = new();
    private Service _service = Service.Cloud;
    private bool _filling;
    private bool _settingPassword;
    private bool _openedWebsite;
    private long _openedAt;
    private (string BaseUrl, string Key)? _lastTested;
    private string? _pendingKey;
    private string? _testedKey;
    private string? _testedModel;
    private bool _testedAutoFree;
    private Action? _action;
    private CancellationTokenSource? _testing;
    private Window? _window;
    private HwndSource? _hwnd;
    private bool _clipboardHooked;
    private uint _seenClipboard;

    /// <summary>Replaced when the window is tried out, so that it does not touch the real clipboard.</summary>

    /// <summary>Counts what has been copied on this PC. Replaced together with the clipboard.</summary>
    private Func<uint> _countCopies = GetClipboardSequenceNumber;

    /// <summary>Replaced when the window is tried out, so that it does not open a real browser.</summary>
    private Action<string> _openPage = address => Process.Start(new ProcessStartInfo(address) { UseShellExecute = true });

    /// <summary>Replaced when the window is tried out, so that it does not talk to a real server.</summary>
    private Func<AppConfig, ChatTranslator> _createTranslator = config => new ChatTranslator(config);

    /// <summary>Whether a tested key has been stored in the config during this visit.</summary>
    public bool HasStoredKey { get; private set; }

    /// <summary>Raised when the player finished testing a key and pressed "开始用".</summary>
    public event Action<Service>? Done;

    /// <summary>Raised when the player wants to ask their own AI, with what went wrong last, and the service whose key is not there yet.</summary>
    public event Action<string?, Service?>? AiRequested;

    /// <summary>Raised when the player leaves without finishing.</summary>
    public event Action? Skipped;

    public KeyGuide()
    {
        InitializeComponent();
        Comfort.Announce(ResultText);
        _wording = new Wording(this);
        SizeChanged += (_, _) => Arrange();
        UpdateKeyHint();
        DataObject.AddPastingHandler(KeyInput, PasteIntoBox);
        _typeDelay.Tick += (_, _) =>
        {
            _typeDelay.Stop();
            if (KeyInput.Password.Length > 0) UseManualInput(KeyInput.Password, explicitTry: false);
        };
        IsVisibleChanged += (_, _) =>
        {
            if (Visibility != Visibility.Visible) Leave();
            // Back from the page with the player's AI.
            else if (_openedWebsite) StartListening();
        };
        Unloaded += (_, _) => Leave();
    }

    /// <summary>Writes everything again after the player has chosen another language for the window.</summary>
    public void ShowLanguage()
    {
        _wording.Show();
        FillServices(_service);
        ModelChoices.Show(_service, ModelChoices.Chosen ?? UsualModel(_service));
        ShowSteps();
    }

    /// <summary>Opens the guide for the given cloud service.</summary>
    public void Open(AppConfig config, Service service)
    {
        Leave();
        _config = config;
        HasStoredKey = false;
        var chosen = service.NeedsKey ? service : Service.Cloud;
        FillServices(chosen);
        ApplyService(chosen);
        Scroll.ScrollToTop();
    }

    /// <summary>Stops listening to the clipboard and cancels any running translation test.</summary>
    public void Leave()
    {
        _typeDelay.Stop();
        StopListening();
        if (_testing == null) return;
        _testing.Cancel();
        (_testing, _lastTested) = (null, null);
        HideResult();
    }

    // ---- Service choice and steps ----

    private void FillServices(Service chosen)
    {
        _filling = true;
        var choices = Service.All.Where(s => s.NeedsKey).Select(s => new Choice(s.BaseUrl, T(s.Name), T(s.Tag))).ToList();
        ServiceBox.ItemsSource = choices;
        ServiceBox.SelectedItem = choices.Find(choice => choice.Value == chosen.BaseUrl) ?? choices[0];
        _filling = false;
    }

    /// <summary>Gives the key box the full width of the card in a narrow window.</summary>
    private void Arrange()
    {
        var narrow = ActualWidth > 0 && ActualWidth < 400;
        foreach (var row in new FrameworkElement[] { KeyRow, KeyPromise })
        {
            Grid.SetColumn(row, narrow ? 0 : 1);
            Grid.SetColumnSpan(row, narrow ? 2 : 1);
        }
        ShowPicture();
    }

    /// <summary>The steps, and what came of them, matter more than the picture.</summary>
    private void ShowPicture() => Scene.Arrange(this, SidePicture, TopPicture, Scroll,
        ResultPanel.Visibility != Visibility.Visible && ActualHeight >= (ActualWidth < 400 ? 800 : 700));

    private void ChangeService(object sender, SelectionChangedEventArgs e)
    {
        if (_filling || ServiceBox.SelectedItem is not Choice choice || Service.Find(choice.Value) is not { } service) return;
        ApplyService(service);
    }

    private void ApplyService(Service service)
    {
        _service = service;
        Leave();
        _openedWebsite = false;
        _lastTested = null;
        _pendingKey = null;
        _testedKey = null;
        _testedModel = null;
        _testedAutoFree = false;
        SetPassword("");
        UpdateKeyHint();
        HideResult();
        ShowDone(false);
        ModelChoices.Show(service, UsualModel(service));
        ShowSteps();
    }

    /// <summary>With a key at hand, another model is tried at once.</summary>
    private void PickModel(string model)
    {
        if (_pendingKey is { Length: > 0 } key) StartTest(key);
    }

    private void ShowSteps()
    {
        ServiceNote.Text = _service.WorksInChina || _service.IsClosedToChina
            ? T(_service.Note) : T($"{T(_service.Note)}在中国大陆需要代理。");
        // Those with several models say it below, for each of them.
        if (_service.Choices.Count == 0 && Prices.Of(_service, _service.PaidModel) is { IsGuess: false, IsFree: false } price)
            ServiceNote.Text += price.InWords(UsageMode.Normal);
        Step1Text.Text = T($"用{T(_service.SignIn)}注册或登录");
        Step2Text.Text = T($"点“{T(_service.CreateButton)}”，名字随便起，再点复制");
    }

    private void OpenWebsite(object sender, RoutedEventArgs e) => OpenSite(_service.KeyPage);

    private void OpenSite(string address)
    {
        (_openedWebsite, _openedAt) = (true, Environment.TickCount64);
        // What was copied before belongs to something else, and could be the key of another service.
        _seenClipboard = _countCopies();
        StartListening();
        _openPage(address);
    }

    // ---- Clipboard recognition ----

    private void StartListening()
    {
        if (_window == null && Window.GetWindow(this) is { } window)
        {
            _window = window;
            _window.Activated += OnWindowActivated;
        }
        if (!_clipboardHooked && _window != null && PresentationSource.FromVisual(_window) is HwndSource source)
        {
            _hwnd = source;
            _hwnd.AddHook(ReceiveClipboard);
            _clipboardHooked = AddClipboardFormatListener(_hwnd.Handle);
            if (!_clipboardHooked) _hwnd.RemoveHook(ReceiveClipboard);
        }
    }

    private void StopListening()
    {
        if (_window != null)
        {
            _window.Activated -= OnWindowActivated;
            _window = null;
        }
        if (_hwnd != null)
        {
            if (_clipboardHooked)
            {
                _hwnd.RemoveHook(ReceiveClipboard);
                RemoveClipboardFormatListener(_hwnd.Handle);
            }
            _hwnd = null;
            _clipboardHooked = false;
        }
    }

    private void OnWindowActivated(object? sender, EventArgs e) => CheckClipboard();

    private IntPtr ReceiveClipboard(IntPtr window, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == ClipboardUpdateMessage) CheckClipboard();
        return IntPtr.Zero;
    }

    private void CheckClipboard()
    {
        if (!_openedWebsite || Visibility != Visibility.Visible) return;
        // Somebody who went off to do something else does not expect to be watched any more.
        if (Environment.TickCount64 - _openedAt > PatienceMinutes * 60_000)
        {
            _openedWebsite = false;
            StopListening();
            return;
        }
        var copies = _countCopies();
        if (copies == _seenClipboard || CopiedKey.Read() is not { } text) return;
        _seenClipboard = copies;
        switch (KeyShape.Read(text, _service))
        {
            case { OtherService: { } other, Key: var key }:
                ShowOtherService(other, key);
                break;
            case { Key: var key } when _lastTested != (_service.BaseUrl, key):
                SetPassword(key);
                StartTest(key);
                // The player is still in the browser. This calls them back, or makes the taskbar blink.
                Window.GetWindow(this)?.Activate();
                break;
        }
    }

    // ---- Typing or pasting by hand ----

    private void PasteKey(object sender, RoutedEventArgs e) => UseManualInput(CopiedKey.Read(), explicitTry: true);

    private void PasteIntoBox(object sender, DataObjectPastingEventArgs e)
    {
        if (!e.DataObject.GetDataPresent(DataFormats.UnicodeText) || e.DataObject.GetData(DataFormats.UnicodeText) is not string text) return;
        e.CancelCommand();
        UseManualInput(text, explicitTry: true);
    }

    private void SubmitKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        UseManualInput(KeyInput.Password, explicitTry: true);
    }

    private void KeyTyped(object sender, RoutedEventArgs e)
    {
        UpdateKeyHint();
        if (_settingPassword) return;
        _typeDelay.Stop();
        if (KeyInput.Password.Length == 0) return;
        _typeDelay.Start();
    }

    private void UpdateKeyHint(object sender, KeyboardFocusChangedEventArgs e) => UpdateKeyHint();

    private void UpdateKeyHint() =>
        KeyHint.Visibility = KeyInput.Password.Length == 0 && !KeyInput.IsKeyboardFocused ? Visibility.Visible : Visibility.Collapsed;

    private void UseManualInput(string? raw, bool explicitTry)
    {
        _typeDelay.Stop();
        if (string.IsNullOrWhiteSpace(raw)) return;

        switch (KeyShape.Read(raw, _service))
        {
            case { OtherService: { } other, Key: var otherKey }:
                ShowOtherService(other, otherKey);
                return;
            case { Key: var matched }:
                SetPassword(matched);
                if (explicitTry || _lastTested != (_service.BaseUrl, matched)) StartTest(matched);
                return;
        }

        if (KeyShape.ReadManual(raw) is { } manual)
        {
            SetPassword(manual);
            if (KeyShape.IsOfAnother(manual, _service))
            {
                // Sending it at once would give the key of one service to another. A new kind of key must still get through.
                _testing?.Cancel();
                _testing = null;
                ShowDone(false);
                ShowResult(T($"这不太像 {T(_service.Name)} 的 key，先看看上面的服务选对没有。"), T("就用它试试"), () => StartTest(manual));
                return;
            }
            if (explicitTry || _lastTested != (_service.BaseUrl, manual)) StartTest(manual);
            return;
        }

        if (explicitTry) ShowResult(T("这不像是一个 API key，再去官网复制一次吧。"));
    }

    private void SetPassword(string key)
    {
        if (KeyInput.Password == key) return;
        _settingPassword = true;
        KeyInput.Password = key;
        _settingPassword = false;
    }

    // ---- Testing and storing ----

    private async void StartTest(string key)
    {
        _typeDelay.Stop();
        _testing?.Cancel();
        var service = _service;
        _lastTested = (service.BaseUrl, key);
        _pendingKey = key;
        _testedKey = null;
        _testedModel = null;
        _testedAutoFree = false;

        using var testing = _testing = new CancellationTokenSource();
        var token = testing.Token;
        ShowResult(T("正在试…"));
        ShowDone(false);

        var probe = CopyConfigForTest(service, key);
        try
        {
            var sentence = Languages.Sample(probe.From);
            using var translator = _createTranslator(probe);
            var (model, isAutoFree) = await PickModelAsync(translator, service, token);
            translator.Model = model;
            var time = Stopwatch.StartNew();
            var translation = await translator.TranslateAsync(sentence, null, token);
            token.ThrowIfCancellationRequested();
            var speed = time.Elapsed.TotalSeconds;

            if (_testing != testing) return;
            _testedKey = key;
            // It may have changed to another one on the way.
            _testedModel = translator.Model;
            _testedAutoFree = isAutoFree;
            StoreKey();
            // Nothing more to wait for, so what the player copies from now on is none of our business.
            StopListening();
            _openedWebsite = false;
            // Most websites show a key only once, so it has to be in the file before it leaves the clipboard.
            var result = $"{sentence}\n{translation}\n" + T($"用了 {speed:0.0} 秒。") + (AppFolder.IsStored(_config) ? CopiedKey.Remove(key) : "");
            if (isAutoFree && service.TopUpPage.Length > 0)
                ShowResult(result + "\n\n" + T("现在用的是免费模型，每天大约能翻 50 句。充几美元就能解锁很便宜的模型，几乎用不完。"),
                    T("去充值"), () => OpenAndOfferRetry(service.TopUpPage));
            else
                ShowResult(result);
            ShowDone(true);
            Scroll.ScrollToEnd();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Switched service, entered another key, or left the page.
        }
        catch (UserFacingException error)
        {
            if (_testing != testing) return;
            ShowFailure(error);
        }
        catch (Exception error)
        {
            if (_testing != testing) return;
            ShowResult(error.Message, T("再试一次"), Retry);
        }
        finally
        {
            if (_testing == testing) _testing = null;
        }
    }

    /// <summary>Services rename their models every few months, so first see which ones there are.</summary>
    private async Task<(string Model, bool IsAutoFree)> PickModelAsync(ChatTranslator translator, Service service, CancellationToken cancel)
    {
        var saved = _config.Translation.Saved.GetValueOrDefault(service.BaseUrl);
        var savedModel = saved?.Model ?? "";
        var wasAutoFree = saved?.IsAutoFree == true;
        if (ModelChoices.Chosen is { } picked) return (picked, false);
        try
        {
            var models = await translator.ListModelsAsync(cancel);
            var paid = service.PaidModels.Count > 0 && await translator.HasCreditAsync(cancel);
            return service.ChooseModel(models, savedModel, paid, wasAutoFree);
        }
        catch (UserFacingException e) when (e.Failure == ServiceFailure.None)
        {
            return (savedModel.Length > 0 ? savedModel : service.DefaultModel,
                service.PaidModels.Count > 0 && (savedModel.Length == 0 || wasAutoFree));
        }
    }

    private string UsualModel(Service service) =>
        _config.Translation.Saved.GetValueOrDefault(service.BaseUrl)?.Model is { Length: > 0 } saved ? saved : service.DefaultModel;

    private AppConfig CopyConfigForTest(Service service, string key)
    {
        var model = UsualModel(service);
        var translation = _config.Translation.Copy();
        translation.BaseUrl = service.BaseUrl;
        translation.Model = model;
        translation.ApiKeyEnv = "";
        translation.ApiKey = "";
        translation.ReasoningEffort = null;
        translation.Saved[service.BaseUrl] = new SavedService { ApiKey = key, Model = model };
        return new AppConfig
        {
            From = _config.From,
            To = _config.To == _config.From ? (_config.From == "en" ? "ja" : "en") : _config.To,
            Tone = _config.Tone,
            Glossary = new Dictionary<string, string>(_config.Glossary),
            Translation = translation,
        };
    }

    private void StoreKey()
    {
        if (_testedKey is not { Length: > 0 } key || _testedModel is not { Length: > 0 } model) return;
        _config.Translation.SwitchTo(_service.BaseUrl, model);
        var saved = _config.Translation.SavedFor(_service.BaseUrl);
        saved.ApiKey = key;
        saved.AutoFreeModel = _testedAutoFree ? model : null;
        HasStoredKey = true;
    }

    private void ShowFailure(UserFacingException error)
    {
        switch (error.Failure)
        {
            case ServiceFailure.WrongKey:
                ShowResult(T("服务不认这个 key。可能没复制完整，也可能刚领的还没生效，那就等一分钟再试。还是不行，就在官网新建一个，贴新的。")
                    + (_service.KeyNotice.Length > 0 ? " " + T(_service.KeyNotice) : ""), T("重新复制"), () => OpenAndOfferRetry(_service.KeyPage));
                break;
            case ServiceFailure.NoBalance when _service.TopUpPage.Length > 0:
                ShowResult(T("账户里没有余额了，充一点钱就能用。"), T("去充值"), () => OpenAndOfferRetry(_service.TopUpPage));
                break;
            case ServiceFailure.NoBalance:
                ShowResult(T("免费额度可能用完了，去官网看看，或者换一个服务。"), T("打开官网"), () => OpenAndOfferRetry(_service.KeyPage));
                break;
            case ServiceFailure.NotAllowed:
                ShowResult(T("这个账号暂时不能用。可能要先去官网实名认证，也可能是年龄不够。"), T("打开官网"), () => OpenAndOfferRetry(_service.KeyPage));
                break;
            case ServiceFailure.NotActivated when _service.ActivatePage.Length > 0:
                var name = _service.FindChoice(ModelChoices.Chosen ?? "")?.Name ?? ModelChoices.Chosen ?? UsualModel(_service);
                ShowResult(_service.WorksInChina
                    ? T($"key 没问题，还差一步：“{name}”还没开通。点下面的按钮，先打开页面上的“安心体验模式”，再找到这个模型，点“开通”。这样只用免费额度，不会扣钱。")
                    : T($"key 没问题，还差一步：“{name}”还没开通。点下面的按钮，在页面上找到这个模型，把它打开。"),
                    T("去开通"), () => OpenAndOfferRetry(_service.ActivatePage));
                break;
            case ServiceFailure.FreeUsedUp when _service.ActivatePage.Length > 0:
                ShowResult(T("这个模型的免费额度用完了。在上面换一个模型，每个都有自己的免费额度。也可以去官网关掉“安心体验模式”，按用量付费。"),
                    T("打开官网"), () => OpenAndOfferRetry(_service.ActivatePage));
                break;
            case ServiceFailure.NotHere when _service.IsClosedToChina:
                ShowResult(T("这个服务不给你所在的地区用，在上面换一个服务。"));
                break;
            case ServiceFailure.NotHere:
                ShowResult(T("这个服务在你所在的地区用不了。在上面换一个服务，或者打开代理再试。"), T("再试一次"), Retry);
                break;
            case ServiceFailure.Unreachable:
                ShowResult(_service.WorksInChina || _service.IsClosedToChina
                    ? T("连不上服务，检查一下网络，或者等一会儿再试一次。")
                    : T("连不上服务，在中国大陆可能需要打开代理，检查好网络再试一次。"),
                    T("再试一次"), Retry);
                break;
            default:
                ShowResult(error.Message, T("再试一次"), Retry);
                break;
        }
    }

    private void ShowOtherService(Service other, string key)
    {
        _testing?.Cancel();
        _testing = null;
        ShowDone(false);
        ShowResult(T($"这像是 {T(other.Name)} 的 key"), T($"换成 {T(other.Name)}"), () => SwitchTo(other, key));
    }

    private void OpenAndOfferRetry(string address)
    {
        OpenSite(address);
        // Copying the same key again counts as a new try.
        _lastTested = null;
        // The same key works once the account is funded or verified, so let the player try it again on return.
        ActionButton.Content = T("再试一次");
        _action = Retry;
    }

    private void SwitchTo(Service other, string key)
    {
        var wasListening = _openedWebsite;
        _filling = true;
        ServiceBox.SelectedItem = ServiceBox.Items.Cast<Choice>().FirstOrDefault(choice => choice.Value == other.BaseUrl);
        _filling = false;
        ApplyService(other);
        if (wasListening)
        {
            _openedWebsite = true;
            StartListening();
        }
        SetPassword(key);
        StartTest(key);
    }

    private void Retry()
    {
        if (_pendingKey is { Length: > 0 } key) StartTest(key);
    }

    private void ShowResult(string message, string? actionLabel = null, Action? action = null)
    {
        ResultText.Text = message;
        ResultPanel.Visibility = Visibility.Visible;
        ShowPicture();
        _action = action;
        ActionButton.Content = actionLabel;
        ActionButton.Visibility = actionLabel == null ? Visibility.Collapsed : Visibility.Visible;
        Scroll.ScrollToEnd();
    }

    /// <summary>Once a key works, going on is the only sensible way out.</summary>
    private void ShowDone(bool done)
    {
        StartUsingButton.Visibility = done ? Visibility.Visible : Visibility.Collapsed;
        LaterButton.Visibility = done ? Visibility.Collapsed : Visibility.Visible;
    }

    private void HideResult()
    {
        ResultPanel.Visibility = Visibility.Collapsed;
        ShowPicture();
        ResultText.Text = "";
        ActionButton.Visibility = Visibility.Collapsed;
        _action = null;
    }

    private void RunAction(object sender, RoutedEventArgs e) => _action?.Invoke();

    private void UseKey(object sender, RoutedEventArgs e)
    {
        StoreKey();
        Forget();
        Done?.Invoke(_service);
    }

    private void AskAi(object sender, RoutedEventArgs e)
    {
        var problem = _testing == null && _testedKey == null && ResultText.Text.Length > 0 ? ResultText.Text : null;
        Leave();
        AiRequested?.Invoke(problem, _testedKey == null ? _service : null);
    }

    private void Skip(object sender, RoutedEventArgs e)
    {
        Forget();
        Skipped?.Invoke();
    }

    /// <summary>Leaves for good, without any key staying behind on the page.</summary>
    private void Forget()
    {
        Leave();
        _openedWebsite = false;
        (_pendingKey, _testedKey, _testedModel, _testedAutoFree, _lastTested) = (null, null, null, false, null);
        SetPassword("");
        UpdateKeyHint();
        HideResult();
        ShowDone(false);
    }

    [DllImport("user32.dll")] private static extern bool AddClipboardFormatListener(IntPtr window);
    [DllImport("user32.dll")] private static extern bool RemoveClipboardFormatListener(IntPtr window);
    [DllImport("user32.dll")] private static extern uint GetClipboardSequenceNumber();
}
