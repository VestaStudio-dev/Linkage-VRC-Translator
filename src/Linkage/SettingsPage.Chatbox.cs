using System.Windows;
using System.Windows.Controls;

namespace VrcTranslator;

/// <summary>The part of the settings about what the chatbox looks like.</summary>
public partial class SettingsPage
{
    private bool _matchingPresets;

    private void ShowPresets()
    {
        FillPresets(PresetList, ChatboxFrame.Presets, template => Placeholders.ToShown(template), FrameInput);
        FillPresets(IdleList, ChatboxFrame.IdlePresets, template => Placeholders.ToShown(T(template)), IdleInput);
    }

    private void FillPresets(WrapPanel list, IReadOnlyList<(string Name, string Template)> presets, Func<string, string> show, TextBox box)
    {
        list.Children.Clear();
        foreach (var (name, template) in presets)
        {
            var shown = show(template);
            var button = new RadioButton { Content = T(name), Tag = shown };
            button.Checked += (_, _) =>
            {
                if (!_matchingPresets) box.Text = shown;
            };
            list.Children.Add(button);
        }
        MatchPresets(list, box.Text);
    }

    private void MatchPresets(WrapPanel list, string text)
    {
        var normalized = text.ReplaceLineEndings("\n");
        _matchingPresets = true;
        foreach (RadioButton button in list.Children)
        {
            var match = button.Tag is string preset && normalized == preset.ReplaceLineEndings("\n");
            if (button.IsChecked != match) button.IsChecked = match;
        }
        _matchingPresets = false;
    }

    private string SampleText()
    {
        var emoji = Tone.InUse(_config).Emoji.FirstOrDefault() ?? Tone.Find("happy").Emoji[0];
        var frame = Placeholders.ToStored(FrameInput.Text);
        if (SongTalkSwitch.IsChecked == true) frame = ChatboxFrame.WithSongAbove(frame, Placeholders.ToStored(IdleInput.Text));
        return ChatboxFrame.Layout(frame, Short(_config.Shown), _config.OnlySubtitles ? "" : Short(_config.From), emoji, Chatbox.MaxLength, HeartSwitch.IsChecked == true ? "85" : "",
            OriginalSwitch.IsChecked != true, _songNow.Length > 0 ? _songNow : T("歌名 – 歌手"))[0];

        // The first half says enough: "Your avatar is so cute!"
        static string Short(string language)
        {
            var text = Languages.Sample(language);
            var end = text.IndexOfAny(['!', '！', '，']);
            return end < 0 ? text : text[..end] + (text[end] == '!' ? '!' : '！');
        }
    }

    private void ToggleOriginal(object sender, RoutedEventArgs e)
    {
        if (OriginalSwitch.IsChecked == true && !Placeholders.ToStored(FrameInput.Text).Contains(ChatboxFrame.Original))
            FrameInput.Text = Placeholders.ToShown(ChatboxFrame.WithOriginal(FrameInput.Text));
        Preview.Text = SampleText();
    }

    private void ShowPreview(object sender, TextChangedEventArgs e)
    {
        Preview.Text = SampleText();
        MatchPresets(PresetList, FrameInput.Text);
    }

    private void IdleChanged(object sender, TextChangedEventArgs e)
    {
        MatchPresets(IdleList, IdleInput.Text);
        SyncMusicSwitch();
        Summarize();
        Preview.Text = SampleText();
    }

    private async void SendPreview(object sender, RoutedEventArgs e)
    {
        SendButton.IsEnabled = false;
        SendResult.Text = await SendSampleAsync();
        SendButton.IsEnabled = true;
    }
}
