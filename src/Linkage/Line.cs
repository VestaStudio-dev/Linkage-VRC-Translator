using System.ComponentModel;
using System.Windows;
using System.Windows.Media;

namespace VrcTranslator;

/// <summary>One thing somebody said, as shown in the list.</summary>
public sealed class Line : INotifyPropertyChanged
{
    private bool _showsNames;

    /// <summary>Something the player said.</summary>
    public Line(Translated mine) =>
        (IsMine, Main, Sub, Side) = (true, mine.Text, mine.Source.Text, HorizontalAlignment.Right);

    /// <summary>Something another player said.</summary>
    public Line(Overheard other, bool showsNames = false)
    {
        (Main, Sub) = other.Translation == null ? (other.Text, "") : (other.Translation, other.Text);
        (Speaker, _showsNames) = (other.Speaker, showsNames);
        Side = HorizontalAlignment.Left;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public bool IsMine { get; }
    public string Main { get; }
    public string Sub { get; }
    /// <summary>Null for the player's own.</summary>
    public Speaker? Speaker { get; }
    private Voice? Voice => Speaker?.Voice;
    /// <summary>Null as long as only the number is shown.</summary>
    public string? Name => _showsNames ? Voice?.Name : null;
    public string? Badge => Name ?? Voice?.Number.ToString();
    /// <summary>Whether the player can choose who it was.</summary>
    public bool CanBeNamed => _showsNames && Voice != null;
    public Brush Fill => IsMine ? Brushes.White : Voice is { } voice ? Mood.OfSpeaker(voice.Number) : Mood.Unknown;
    public HorizontalAlignment Side { get; }
    public string CopyHint => T("点一下复制");
    public string NameHint => T("点一下，选这是谁的声音");
    public Visibility SubVisibility => Sub.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    public Visibility BadgeVisibility => Badge != null ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Shows what has become known about the speaker since then.</summary>
    public void Refresh(bool showsNames)
    {
        _showsNames = showsNames;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
    }
}
