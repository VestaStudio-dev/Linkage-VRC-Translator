using System.Windows;
using System.Windows.Controls;

namespace VrcTranslator;

/// <summary>The part of the settings about avatar parameters and the heart rate.</summary>
public partial class SettingsPage
{
    private IEnumerable<(string Name, string Type, string Meaning)> Parameters =>
        HeartSwitch.IsChecked == true ? AvatarParameters.Status.Concat(AvatarParameters.HeartRates) : AvatarParameters.Status;

    private void OpenAvatar()
    {
        AvatarSwitch.IsChecked = _config.Avatar.Enabled;
        HeartSwitch.IsChecked = _config.HeartRate.Enabled;
        HeartTokenInput.Password = _config.HeartRate.Pulsoid.ApiKey;
        HeartResult.Text = "";
        ShowAvatar(this, null);
    }

    private void StoreAvatar()
    {
        _config.Avatar.Enabled = AvatarSwitch.IsChecked == true;
        _config.HeartRate.Enabled = HeartSwitch.IsChecked == true;
        _config.HeartRate.Pulsoid.ApiKey = HeartTokenInput.Password.Trim();
    }

    private void ShowAvatar(object sender, RoutedEventArgs? e)
    {
        ParameterPanel.Visibility = AvatarSwitch.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        HeartPanel.Visibility = HeartSwitch.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        Preview.Text = SampleText();

        ParameterList.Children.Clear();
        foreach (var (name, type, meaning) in Parameters)
        {
            var button = new Button { Content = name, Padding = new Thickness(12, 6, 12, 6), MinWidth = 144, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Top };
            button.Click += (_, _) => CopyFrom(button, name);
            var text = new TextBlock { Text = $"{type}\n{meaning}", FontSize = 13, LineHeight = 18, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(button, Dock.Left);
            ParameterList.Children.Add(new DockPanel { Margin = new Thickness(0, 0, 0, 8), Children = { button, text } });
        }
    }

    private void CopyParameters(object sender, RoutedEventArgs e) =>
        CopyFrom(CopyParametersButton, string.Join(Environment.NewLine, Parameters.Select(parameter => $"{parameter.Name}\t{parameter.Type}\t{parameter.Meaning}")));

    private static async void CopyFrom(Button button, string text)
    {
        var label = button.Content;
        if (!Copying.Set(text)) return;
        // Wide enough already, so the row does not jump.
        (button.MinWidth, button.Content, button.IsHitTestVisible) = (button.ActualWidth, T("复制好了"), false);
        await Task.Delay(1200);
        (button.Content, button.IsHitTestVisible) = (label, true);
    }

    // ---- Heart rate ----

    private void GetHeartToken(object sender, RoutedEventArgs e) => OpenPage(HeartRate.TokenPage);

    private async void TestHeartRate(object sender, RoutedEventArgs e)
    {
        StoreAvatar();
        HeartTestButton.IsEnabled = false;
        HeartResult.Text = T("正在连接…");
        var (result, isAccepted) = await TryHeartRateAsync();
        HeartResult.Text = result + (isAccepted && AppFolder.IsStored(_config) ? CopiedKey.Remove(_config.HeartRate.Pulsoid.ApiKey) : "");
        HeartTestButton.IsEnabled = true;
    }

    private async Task<(string Result, bool IsAccepted)> TryHeartRateAsync()
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var heartRate = new HeartRate(_config.HeartRate);
        var running = heartRate.RunAsync(stop.Token);
        var connected = false;
        while (heartRate.Current == null && !running.IsCompleted)
        {
            await Task.WhenAny(running, Task.Delay(200));
            if (heartRate.IsConnected && !connected) (connected, HeartResult.Text) = (true, T("连上了，正在等心率…"));
        }
        stop.Cancel();
        await ((Task)running).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ContinueOnCapturedContext);
        return (running.Exception?.InnerException is { } error ? T($"没成功：{error.Message}")
            : heartRate.Current is { } beats ? T($"收到了，你现在的心率是 {beats}。")
            : connected ? T("连上了，但是没有收到心率。戴好手表或心率带，在手机上打开 Pulsoid，再试一次。")
            : T("连不上 Pulsoid。看看网络通不通，在中国大陆可能需要代理。"), connected);
    }
}
