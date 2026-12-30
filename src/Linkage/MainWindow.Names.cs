using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace VrcTranslator;

/// <summary>The part of the main window that shows who is speaking.</summary>
public partial class MainWindow
{
    private Speaker? _naming;
    /// <summary>Whoever has done it once knows how.</summary>
    private bool _hasNamed;

    private void ToggleNames(object sender, RoutedEventArgs e)
    {
        _config.ShowNames = NamesSwitch.IsChecked == true;
        Save();
        ShowNames();
    }

    private void ShowNames()
    {
        NamesSwitch.IsChecked = _config.ShowNames;
        foreach (var line in _lines) line.Refresh(_config.ShowNames);
        ShowTalkHint();
    }

    /// <summary>Whether somebody has only a number so far, and the player may not know what to do about it.</summary>
    private bool ExplainsNames => !_hasNamed && _config.ShowNames && _lines.Any(line => line.Speaker?.Voice is { Name: null });

    private async void AskWho(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: Line { Speaker: { Voice: { } voice } speaker } line } || _listener?.Log is not { } log) return;
        IReadOnlyList<string> players;
        try
        {
            // The first time, all that was written since the game was started.
            players = await Task.Run(() => log.Read() ? log.Players : []);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            players = [];
        }
        _naming = speaker;
        WhoSaid.Text = line.Main;
        WhoList.Children.Clear();
        // Those who still have no voice are looked for more often.
        var known = _lines.Select(other => other.Speaker?.Voice?.Name).ToHashSet();
        foreach (var player in players.OrderBy(known.Contains).ThenBy(player => player, StringComparer.CurrentCultureIgnoreCase))
        {
            var choice = new Button
            {
                Content = new TextBlock { Text = player, TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap, MaxWidth = 220 },
                Padding = new Thickness(14, 7, 14, 7), MinHeight = 38, Margin = new Thickness(0, 0, 8, 8),
            };
            if (player == voice.Name) choice.SetResourceReference(BackgroundProperty, "Glow");
            choice.Click += (_, _) => GiveName(player);
            WhoList.Children.Add(choice);
        }
        WhoAlone.Visibility = players.Count == 0 && log.KnowsRoom ? Visibility.Visible : Visibility.Collapsed;
        WhoNobody.Visibility = players.Count == 0 && !log.KnowsRoom ? Visibility.Visible : Visibility.Collapsed;
        WhoUnknown.Visibility = voice.Name != null ? Visibility.Visible : Visibility.Collapsed;
        WhoPopup.Visibility = WhoShade.Visibility = Visibility.Visible;
        WhoScroll.ScrollToTop();
    }

    private void ForgetWho(object sender, RoutedEventArgs e) => GiveName(null);

    private void GiveName(string? player)
    {
        _naming?.Choose(player);
        _hasNamed = true;
        CloseWho(this, null);
        ShowNames();
    }

    private void CloseWho(object sender, RoutedEventArgs? e) => WhoPopup.Visibility = WhoShade.Visibility = Visibility.Collapsed;
}
