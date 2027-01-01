using System.Windows;
using System.Windows.Controls;

namespace VrcTranslator;

/// <summary>The part of the settings about listening to others and subtitles in VR.</summary>
public partial class SettingsPage
{
    /// <summary>Downloads that make listening to others better, as far as they are missing.</summary>
    private List<ModelPackage> MissingForOthers()
    {
        var models = new ModelFiles(_config.Speech.ModelDir);
        return new[] { ModelFiles.Speakers, OthersListener.Needed(_config) }.Where(package => !models.Has(package)).ToList();
    }

    private void ShowModelsForOthers()
    {
        // The button shows how far it is.
        if (_othersDownload != null) return;
        var missing = MissingForOthers();
        var (size, language) = (missing.Sum(package => package.Megabytes), Languages.Name(Languages.SpokenForm(OthersListener.LanguageOfOthers(_config))));
        SpeakerHint.Text = (missing.Contains(ModelFiles.Speakers), missing.Contains(OthersListener.Needed(_config))) switch
        {
            (false, false) => T("每个人的话会用不同的颜色标出来。几个人同时说话时可能会认错。"),
            (true, false) => T($"再下载 {size} MB 的模型，就能用不同的颜色标出是谁在说话。"),
            (false, true) => T($"再下载 {size} MB 的模型，就能听懂{language}。"),
            (true, true) => T($"再下载 {size} MB 的模型，就能用不同的颜色标出是谁在说话，也能听懂{language}。"),
        };
        SpeakerButton.Content = T("下载");
        SpeakerButton.Visibility = missing.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private CancellationTokenSource? _othersDownload;

    private async void DownloadForOthers(object sender, RoutedEventArgs e)
    {
        if (_othersDownload != null)
        {
            _othersDownload.Cancel();
            return;
        }
        using var download = _othersDownload = new CancellationTokenSource();
        string? problem = null;
        try
        {
            foreach (var package in MissingForOthers())
                await new ModelFiles(_config.Speech.ModelDir).DownloadAsync(package, new Progress<double>(done =>
                {
                    if (_othersDownload == download && !download.IsCancellationRequested) SpeakerButton.Content = T($"正在下载… {done:P0}，再点停下");
                }), download.Token, onWaiting: () => SpeakerButton.Content = T("等另一个下载完成，再点停下"));
        }
        catch (Exception) when (download.IsCancellationRequested)
        {
            // Whatever has arrived is kept and continued next time.
        }
        catch (Exception error)
        {
            problem = error.Message;
        }
        _othersDownload = null;
        ShowModelsForOthers();
        if (problem != null) (SpeakerHint.Text, SpeakerButton.Content) = (problem, T("继续下载"));
        else if (!download.IsCancellationRequested) Downloaded?.Invoke();
    }

    // ---- Subtitles in VR ----

    private string? _vrStatus;

    /// <param name="status">What is wrong, or null when it is working.</param>
    public void ShowVrStatus(string? status)
    {
        _vrStatus = status;
        ExplainVr(this, null);
    }

    private void ExplainVr(object sender, SelectionChangedEventArgs? e)
    {
        var chosen = (VrBox.SelectedItem as Choice)?.Value;
        VrHint.Text = !VrOverlay.IsInstalled ? T("这台电脑上没有找到 SteamVR，字幕要靠它才能显示在头显里。")
            : chosen == nameof(VrPlace.Off) ? T("戴着头显也能看到别人说了什么，不用摘下来看窗口。")
            : chosen == _config.Extras.VrSubtitles.ToString() && _vrStatus != null ? _vrStatus
            : T("有人说话时出现，8 秒后自己消失。只有你看得到。");
    }
}
