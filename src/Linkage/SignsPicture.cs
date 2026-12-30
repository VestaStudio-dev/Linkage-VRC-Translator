using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace VrcTranslator;

/// <summary>Draws translated signs as a picture for <see cref="VrOverlay"/>.</summary>
internal static class SignsPicture
{
    /// <summary>With more of them the letters would become too small to read. The window shows them all.</summary>
    private const int MaxSigns = 8, MaxLetters = 320;

    /// <summary>A long text leaves no room for the original.</summary>
    private const int MaxLettersWithOriginal = 260;

    /// <returns>The same kind of picture as <see cref="SubtitlePicture"/> draws.</returns>
    public static byte[] Draw(IEnumerable<Sign> signs)
    {
        var ink = (Brush)Application.Current.FindResource("Ink");
        var list = new StackPanel { MaxWidth = SubtitlePicture.Width * 0.85 };
        var letters = 0;
        var shown = signs.Take(MaxSigns).TakeWhile((sign, i) => (letters += sign.Translation?.Length ?? 0) <= MaxLetters || i == 0).ToList();
        var withOriginal = shown.Sum(sign => sign.Text.Length + (sign.Translation?.Length ?? 0)) <= MaxLettersWithOriginal;
        foreach (var sign in shown)
        {
            var gap = new Thickness(0, list.Children.Count == 0 ? 0 : 12, 0, 0);
            list.Children.Add(new TextBlock { Text = sign.Translation, FontSize = 34, FontWeight = FontWeights.Bold, Foreground = ink, TextWrapping = TextWrapping.Wrap, Margin = gap });
            if (withOriginal && sign.Text.Length > 0)
                list.Children.Add(new TextBlock { Text = sign.Text, FontSize = 21, Foreground = ink, TextWrapping = TextWrapping.Wrap, Opacity = 0.8 });
        }
        return SubtitlePicture.Draw(new Border
        {
            Child = new Viewbox { Child = list, StretchDirection = StretchDirection.DownOnly }, Background = Brushes.White, BorderBrush = ink, BorderThickness = new Thickness(4),
            CornerRadius = new CornerRadius(26), Padding = new Thickness(26, 14, 26, 16), Margin = new Thickness(6),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom,
        });
    }
}
