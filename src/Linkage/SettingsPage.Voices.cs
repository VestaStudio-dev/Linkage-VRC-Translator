using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;

namespace VrcTranslator;

/// <summary>The part of the settings about reading aloud, with voices of Windows and ones that sound like people.</summary>
public partial class SettingsPage
{
    private bool _downloadingVoices, _windowsSpeaksIt, _voiceDevicesLoaded;
    private CancellationTokenSource? _voicesDownload;

    private ModelFiles Models => new(_config.Speech.ModelDir);

    private bool NaturalModelIsThere => NaturalVoices.ModelFor(_config.Shown) is { } model && Models.Has(model.Package);

    private bool IsOffered(NaturalVoice voice) => voice.Speaks(_config.Shown) && Models.Has(voice.Model.Package);

    private void FillVoices()
    {
        List<Choice> windows = [];
        try
        {
            windows = VoiceOutput.Voices(_config.Shown).Select(name => new Choice(name, name)).ToList();
        }
        catch (Exception error) when (error is UserFacingException or COMException)
        {
            // Windows can be without any speech functions. Natural voices do not need them.
        }
        _windowsSpeaksIt = windows.Count > 0;
        // One that is missing or speaks another language is explained below the list instead.
        var chosen = NaturalVoices.Find(_config.Voice.Name) is { } voice && !IsOffered(voice) ? "" : _config.Voice.Name;
        Fill(VoiceBox, NaturalVoices.All.Where(IsOffered).Select(natural => new Choice(natural.Id, natural.Name)).Concat(windows),
            chosen, T($"第一个会说{Languages.Name(_config.Shown)}的声音"));
        ShowNaturalVoices();
    }

    /// <summary>Whether nothing is picked only because the natural voice from before cannot be offered at the moment.</summary>
    private bool KeepsEarlierVoice(Choice picked) =>
        picked.Value.Length == 0 && NaturalVoices.Find(_config.Voice.Name) is { } earlier && !IsOffered(earlier);

    private void ShowNaturalVoices()
    {
        if (_downloadingVoices) return;
        var (language, model) = (Languages.Name(_config.Shown), NaturalVoices.ModelFor(_config.Shown));
        NaturalButton.Visibility = model == null || NaturalModelIsThere ? Visibility.Collapsed : Visibility.Visible;
        NaturalButton.Content = T($"下载自然的声音（{model?.Package.Megabytes} MB）");
        NaturalHint.Text = NaturalModelIsThere ? T("自然的声音在你的电脑上生成，不用联网。")
            : (_windowsSpeaksIt ? "" : T($"Windows 里还没有{language}的声音。"))
              + (model == null ? _windowsSpeaksIt ? T($"{language}目前只能用 Windows 自带的声音。") : T("可以在 Windows 设置的“语音”里添加。")
                  : T($"想要更像真人的声音？有 5 个女声、5 个男声，会说{language}等 {Languages.Targets.Count(model.Languages.Contains)} 种语言。下载一次就行，不用联网。") + T("别用它冒充或骚扰别人，也要告诉听的人，这是电脑念的。"));
    }

    private async void DownloadNaturalVoices(object sender, RoutedEventArgs e)
    {
        if (_voicesDownload != null)
        {
            _voicesDownload.Cancel();
            return;
        }
        if (NaturalVoices.ModelFor(_config.Shown) is not { } model) return;
        _downloadingVoices = true;
        using var download = _voicesDownload = new CancellationTokenSource();
        string? problem = null;
        try
        {
            await Models.DownloadAsync(model.Package,
                new Progress<double>(done =>
                {
                    if (_voicesDownload == download && !download.IsCancellationRequested) NaturalButton.Content = T($"正在下载… {done:P0}，再点停下");
                }), download.Token, onWaiting: () => NaturalButton.Content = T("等另一个下载完成，再点停下"));
        }
        catch (Exception) when (download.IsCancellationRequested)
        {
            problem = "";
        }
        catch (Exception error)
        {
            problem = error.Message;
        }
        (_downloadingVoices, _voicesDownload) = (false, null);
        if (problem == null) UseVoiceOf(model);
        if (VoiceDeviceBox.ItemsSource != null) FillVoices();
        if (problem == null)
        {
            Downloaded?.Invoke();
            return;
        }
        if (problem.Length == 0)
        {
            ShowNaturalVoices();
            return;
        }
        NaturalHint.Text = problem;
        NaturalButton.Content = T("继续下载");
    }

    /// <summary>Somebody who downloads a voice wants to hear it.</summary>
    private void UseVoiceOf(VoiceModel model)
    {
        // The language may have been changed meanwhile.
        if (NaturalVoices.Find(_config.Voice.Name)?.Model == model || !model.Languages.Contains(_config.Shown)) return;
        _config.Voice.Name = NaturalVoices.All.First(voice => voice.Model == model).Id;
    }

    private void ShowVoice(object sender, RoutedEventArgs? e)
    {
        var on = VoiceSwitch.IsChecked == true;
        VoicePanel.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        if (!on) return;
        try
        {
            if (VoiceBox.ItemsSource == null) FillVoices();
            if (VoiceDeviceBox.ItemsSource == null || !_voiceDevicesLoaded && _audio != null)
                FillVoiceDevices((VoiceDeviceBox.SelectedItem as Choice)?.Value ?? _config.Voice.Device, _audio?.Outputs);
        }
        catch (Exception error) when (error is UserFacingException or COMException)
        {
            VoiceHint.Text = error.Message;
        }
    }

    private void FillVoiceDevices(string chosen, IReadOnlyList<SoundDevice>? outputs)
    {
        var wasFilling = _filling;
        _filling = true;
        var choices = new List<Choice>
        {
            new("", T("自动（推荐）")),
            new(AudioDevices.WindowsDefault, T("跟随 Windows 的默认设备")),
        };
        if (outputs != null)
        {
            _voiceDevicesLoaded = true;
            choices.AddRange(outputs.OrderBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase).Select(d => new Choice(d.Name, d.Name)));
        }
        if (chosen.Length > 0 && choices.TrueForAll(choice => choice.Value != chosen))
            choices.Add(new Choice(chosen, outputs == null ? chosen : T($"{chosen}（没有找到）")));
        VoiceDeviceBox.ItemsSource = choices;
        VoiceDeviceBox.SelectedItem = choices.Find(choice => choice.Value == chosen);
        _filling = wasFilling;
        ShowVoiceHint(this, null);
    }

    private void ShowVoiceHint(object sender, SelectionChangedEventArgs? e)
    {
        if (_filling && sender == VoiceDeviceBox) return;
        if (_audio == null)
        {
            VoiceHint.Text = "";
            return;
        }
        var chosen = (VoiceDeviceBox.SelectedItem as Choice)?.Value ?? "";
        if (chosen.Length == 0)
        {
            var mic = (MicrophoneBox.SelectedItem as Choice)?.Value ?? _config.Microphone;
            var picked = DeviceOutput.PickAutomatic(_audio.Outputs, _audio.UsualOutput, _audio.Microphones, _audio.UsualMic, _audio.CallsMic, mic);
            if (picked == null) VoiceHint.Text = T("Windows 里没有可以播放声音的设备。");
            else if (AudioDevices.IsCable(picked))
                VoiceHint.Text = AudioDevices.OtherEnd(picked, _audio.Microphones) is { } other
                    ? T($"现在用的是：{picked.Name}。在 VRChat 里把麦克风选成 {other.Name}，别人就能听到。")
                    : T($"现在用的是：{picked.Name}");
            else
                VoiceHint.Text = T($"现在用的是：{picked.Name}，只有你自己能听到。想让 VRChat 里的人听到，需要一根虚拟声卡，比如 VB-CABLE（免费），装好后会自动选上。");
            return;
        }
        var selected = _audio.Outputs.FirstOrDefault(output => output.Name == chosen);
        VoiceHint.Text = selected != null && AudioDevices.IsCable(selected) && AudioDevices.OtherEnd(selected, _audio.Microphones) is { } cableMic
            ? T($"在 VRChat 里把麦克风选成 {cableMic.Name}，别人就能听到。")
            : T("不要选音箱，不然麦克风会把它再听一遍。");
    }

    private static void Fill(ComboBox box, IEnumerable<Choice> found, string chosen, string none)
    {
        var choices = found.Prepend(new Choice("", none)).ToList();
        if (choices.TrueForAll(choice => choice.Value != chosen)) choices.Add(new Choice(chosen, T($"{chosen}（没有找到）")));
        box.ItemsSource = choices;
        box.SelectedItem = choices.Find(choice => choice.Value == chosen);
    }

    private async void TestVoice(object sender, RoutedEventArgs e)
    {
        StoreVoice();
        ShowVoiceHint(this, null);
        VoiceTestButton.IsEnabled = false;
        var mic = (MicrophoneBox.SelectedItem as Choice)?.Value ?? _config.Microphone;
        var voice = new VoiceOutput(_config.Voice, _config.Shown, Models, message => Dispatcher.BeginInvoke(() => VoiceHint.Text = message), mic);
        voice.Say(Languages.Sample(_config.Shown));
        // A natural voice has to be loaded first.
        var enough = Task.Delay(TimeSpan.FromSeconds(20));
        while (IsVisible && await Task.WhenAny(voice.FinishAsync(), enough, Task.Delay(300)) is var ended && ended != enough && !voice.FinishAsync().IsCompleted) { }
        // Letting go of a sound device can take a moment.
        await Task.Run(voice.Dispose);
        VoiceTestButton.IsEnabled = true;
        if (!IsVisible) return;
        // A damaged download was deleted meanwhile and is offered again.
        StoreVoice();
        FillVoices();
    }

    private void StoreVoice()
    {
        _config.Voice.Enabled = VoiceSwitch.IsChecked == true;
        // Still empty when it was never turned on, which must not forget an earlier choice.
        if (VoiceDeviceBox.SelectedItem is Choice device) _config.Voice.Device = device.Value;
        if (VoiceBox.SelectedItem is Choice voice && !KeepsEarlierVoice(voice)) _config.Voice.Name = voice.Value;
    }
}
