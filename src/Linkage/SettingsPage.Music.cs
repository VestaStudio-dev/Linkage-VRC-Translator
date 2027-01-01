using System.Windows;
using System.Windows.Threading;

namespace VrcTranslator;

/// <summary>The part of the settings about showing the song that is playing right now.</summary>
public partial class SettingsPage
{
    private readonly DispatcherTimer _musicCheck = new() { Interval = TimeSpan.FromSeconds(3) };
    private bool _checkingMusic;
    /// <summary>For the picture of the chatbox; empty while nothing plays.</summary>
    private string _songNow = "";

    private void WatchMusic()
    {
        _musicCheck.Tick += (_, _) => CheckMusic();
        ChatboxTab.IsVisibleChanged += (_, _) =>
        {
            if (ChatboxTab.IsVisible)
            {
                _musicCheck.Start();
                CheckMusic();
            }
            else
            {
                _musicCheck.Stop();
            }
        };
    }

    private void SyncMusicSwitch()
    {
        var shows = ChatboxFrame.ShowsSong(IdleInput.Text);
        MusicSwitch.IsChecked = shows;
        SongTalkPanel.Visibility = shows ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ToggleSongTalk(object sender, RoutedEventArgs e) => Preview.Text = SampleText();

    private void ToggleMusic(object sender, RoutedEventArgs e) =>
        IdleInput.Text = Placeholders.ToShown(ChatboxFrame.WithSong(IdleInput.Text, MusicSwitch.IsChecked == true));

    private async void CheckMusic()
    {
        if (_checkingMusic || !ChatboxTab.IsVisible || Window.GetWindow(this)?.WindowState == WindowState.Minimized) return;
        _checkingMusic = true;
        try
        {
            var found = await Task.Run(NowPlaying.Look);
            if (!ChatboxTab.IsVisible) return;
            if (_songNow != (found?.Song ?? ""))
            {
                _songNow = found?.Song ?? "";
                Preview.Text = SampleText();
            }
            MusicNow.Text = found == null
                ? T("还没听到在放的歌。支持网易云、QQ 音乐、酷狗、酷我、Spotify 和浏览器。")
                : found.Program.Length > 0
                    ? T($"现在在放：{found.Song}（{found.Program}）")
                    : T($"现在在放：{found.Song}");
        }
        finally
        {
            _checkingMusic = false;
        }
    }
}
