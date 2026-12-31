using System.Windows;

namespace VrcTranslator;

/// <summary>The part of the window that translates signs in the game.</summary>
public partial class MainWindow
{
    private const int SignHotkeyId = 2;

    private Hotkey? _signHotkey;
    private CancellationTokenSource? _reading, _fetchingSigns;

    /// <summary>Replaced when the window is tried out, so that it does not look at a real game.</summary>
    private Func<AppConfig, SignReader> _createSignReader = config => new SignReader(config);

    private void ApplySignHotkey()
    {
        // The pictures of a headset are not on this PC.
        if (_config.Chatbox.OnHeadset)
        {
            _reading?.Cancel();
            _fetchingSigns?.Cancel();
            Signs.Close();
        }
        var keys = _config.Chatbox.OnHeadset ? "" : _config.Signs.Hotkey;
        _signHotkey = Hotkey.Register(this, keys, () => _ = ReadSignsAsync(), SignHotkeyId);
        if (_signHotkey == null && keys.Length > 0)
            ShowNotice(keys == _config.Extras.Hotkey ? T($"“翻译眼前的字”和“开始和停止”用了同一个快捷键 {keys}，请在设置里换一个。")
                : T($"快捷键 {keys} 用不了，可能已经被别的程序占用。在设置里换一个。"), stays: true);
    }

    private void NameSigns()
    {
        SignsWord.Text = Signs.Visibility == Visibility.Visible && !Signs.IsAsking ? T("再看一眼") : T("翻译眼前的字");
        // It sits on the edge of the bubble, which is covered now.
        OriginalSwitch.Visibility = Signs.Visibility == Visibility.Visible ? Visibility.Hidden : Visibility.Visible;
    }

    private async void ReadSigns(object sender, RoutedEventArgs e) => await ReadSignsAsync();

    private async Task ReadSignsAsync()
    {
        if (MainPage.Visibility != Visibility.Visible || _fetchingSigns != null) return;
        if (!new ModelFiles(_config.Speech.ModelDir).Has(ModelFiles.Signs))
        {
            AskForSignModel();
            return;
        }
        // Somebody who asks again is looking at something else by now.
        _reading?.Cancel();
        using var reading = _reading = new CancellationTokenSource();
        Signs.Closed = reading.Cancel;
        var reader = _createSignReader(_config);
        // At once, or it could arrive after the result and replace it.
        reader.Progress += (status, signs) => Dispatcher.Invoke(() =>
        {
            if (!reading.IsCancellationRequested) Signs.Show(status, signs);
        });
        NameSigns();
        ShowSignsInOverlays([new Sign("", T("正在看…"))]);
        try
        {
            var signs = await reader.ReadAsync(reading.Token);
            reading.Token.ThrowIfCancellationRequested();
            Signs.Show("", signs, reader.Advice);
            ShowSignsInOverlays(signs);
        }
        catch (Exception) when (reading.IsCancellationRequested)
        {
            // Closed, or asked again.
        }
        catch (Exception error)
        {
            Signs.ShowProblem(error.Message, reader.Advice);
            // It was damaged, and has been deleted.
            if (!new ModelFiles(_config.Speech.ModelDir).Has(ModelFiles.Signs)) AskForSignModel(error.Message);
            ShowSignsInOverlays([new Sign(reader.Advice ?? "", error.Message)]);
        }
        if (_reading == reading) (_reading, Signs.Closed) = (null, null);
    }

    /// <summary>Not everybody wants this, so nothing is downloaded before the player has said yes.</summary>
    private void AskForSignModel(string? problem = null)
    {
        _reading?.Cancel();
        var megabytes = new ModelFiles(_config.Speech.ModelDir).MissingMegabytes(ModelFiles.Signs);
        Signs.Closed = null;
        Signs.Ask(problem ?? T($"要先下载认字的模型吗？{megabytes} MB，只要一次。"), problem == null ? T("下载") : T("继续下载"),
            () => _ = FetchSignModelAsync());
        NameSigns();
        // With the shortcut, the window may be behind the game.
        ShowSignsInOverlays([new Sign("", T($"要先下载认字的模型（{megabytes} MB）。回到翻译器的窗口里点“下载”。"))]);
    }

    private async Task FetchSignModelAsync()
    {
        if (_fetchingSigns != null) return;
        using var fetching = _fetchingSigns = new CancellationTokenSource();
        Signs.Closed = () =>
        {
            if (_fetchingSigns == fetching) fetching.Cancel();
        };
        Signs.ShowDownload(0);
        string? problem = null;
        try
        {
            await new ModelFiles(_config.Speech.ModelDir).DownloadAsync(ModelFiles.Signs, new Progress<double>(done =>
            {
                if (_fetchingSigns == fetching && !fetching.IsCancellationRequested) Signs.ShowDownload(done);
            }), fetching.Token);
        }
        catch (Exception) when (fetching.IsCancellationRequested)
        {
            // Closed. Whatever has arrived is kept and continued next time.
        }
        catch (Exception error)
        {
            problem = error.Message;
        }
        var closed = fetching.IsCancellationRequested;
        _fetchingSigns = null;
        if (closed) return;
        Signs.Closed = null;
        if (problem != null) AskForSignModel(problem);
        // This is what the player had asked for.
        else await ReadSignsAsync();
    }

    private void ShowSignsInOverlays(IReadOnlyList<Sign> signs)
    {
        ShowSignsInVr(signs);
        ShowSignsInGameOverlay(signs);
    }

    private void ShowSignsInVr(IReadOnlyList<Sign> signs)
    {
        if (_vrOverlay == null) return;
        var letters = signs.Sum(sign => sign.Translation?.Length ?? 0);
        // Long enough to read it, but not in the way for ever.
        _vrOverlay.Show(SignsPicture.Draw(signs), SubtitlePicture.Width, SubtitlePicture.Height, TimeSpan.FromSeconds(Math.Clamp(4 + letters / 5, 8, 30)));
    }
}
