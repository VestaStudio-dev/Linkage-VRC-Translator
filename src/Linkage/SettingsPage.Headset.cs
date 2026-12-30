using System.Windows;
using System.Windows.Controls;

namespace VrcTranslator;

/// <summary>The part of the settings for VRChat in a standalone headset, see <see cref="Headset"/>.</summary>
public partial class SettingsPage
{
    private const string Pc = "pc", InHeadset = "headset";

    private bool PlaysInHeadset => (PlaceBox.SelectedItem as Choice)?.Value == InHeadset;

    private void OpenPlace()
    {
        var places = new List<Choice> { new(Pc, T("这台电脑（含连着的头显）")), new(InHeadset, T("一体机（Quest、PICO）")) };
        PlaceBox.ItemsSource = places;
        PlaceBox.SelectedItem = places[_config.Chatbox.OnHeadset ? 1 : 0];
        HeadsetInput.Text = _config.Chatbox.OnHeadset ? _config.Chatbox.Host : _config.Chatbox.LastHeadset;
        ShowHeadsetResult("");
        ShowPlace(this, null);
        // The address of a headset can change from one day to the next.
        if (_config.Chatbox.OnHeadset) PlaceFold.IsOpen = true;
    }

    private void ShowPlace(object sender, SelectionChangedEventArgs? e)
    {
        HeadsetPanel.Visibility = PlaysInHeadset ? Visibility.Visible : Visibility.Collapsed;
        MuteSwitch.Visibility = OthersBlock.Visibility = OverlayBlock.Visibility = SignsBlock.Visibility = VrFold.Visibility = VoiceBlock.Visibility = PlaysInHeadset ? Visibility.Collapsed : Visibility.Visible;
        SendResult.Text = T("有些符号 VRChat 可能显示不出来，发过去看一眼最保险。");
        if (!_filling) ShowServiceHint();
    }

    private void StorePlace()
    {
        var address = Headset.Clean(HeadsetInput.Text);
        _config.Chatbox.LastHeadset = address;
        if (PlaysInHeadset) _config.Chatbox.Host = address;
        else if (_config.Chatbox.OnHeadset) _config.Chatbox.Host = ChatboxConfig.ThisPc;
    }

    private void CheckHeadset(object sender, RoutedEventArgs e) =>
        ShowHeadsetResult(HeadsetInput.Text.Length == 0 ? "" : Headset.FindProblem(HeadsetInput.Text) ?? "");

    private async void TryHeadset(object sender, RoutedEventArgs e)
    {
        HeadsetButton.IsEnabled = false;
        ShowHeadsetResult(await SendSampleAsync());
        HeadsetButton.IsEnabled = true;
    }

    private void ShowHeadsetResult(string text)
    {
        HeadsetResult.Text = text;
        HeadsetResult.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <returns>What became of it, for the player.</returns>
    private async Task<string> SendSampleAsync()
    {
        var onHeadset = PlaysInHeadset;
        var host = onHeadset ? Headset.Clean(HeadsetInput.Text) : ChatboxConfig.ThisPc;
        if (onHeadset && Headset.FindProblem(host) is { } problem) return problem;
        var chatbox = new ChatboxConfig { Host = host, Port = _config.Chatbox.Port, Frame = ChatboxFrame.Translation };
        if (!onHeadset && !Chatbox.IsReceiving(chatbox.Port)) return T("没连上 VRChat：先打开游戏，在圆盘菜单的 Options 里打开 OSC。");

        var target = chatbox.Target;
        using (var preview = new Chatbox(chatbox))
        {
            preview.Show(SampleText(), "");
            preview.Complete();
            await preview.RunAsync(CancellationToken.None);
        }
        return (onHeadset ? await Headset.AskAsync(target) : HeadsetAnswer.Fine) switch
        {
            HeadsetAnswer.Refused => T("找到头显了，但 VRChat 没在接收。先在头显里打开游戏，再在圆盘菜单的 Options 里打开 OSC。"),
            HeadsetAnswer.Silent => T("发了，但头显没有回应。看看头顶有没有字；没有的话，检查地址对不对、头显开着没有、是不是和电脑连着同一个网络。"),
            _ => T("发过去了，看看你头顶。缺了的符号就是 VRChat 显示不了的，换一个就好。"),
        };
    }
}
