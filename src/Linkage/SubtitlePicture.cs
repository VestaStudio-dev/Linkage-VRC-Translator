using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace VrcTranslator;

/// <summary>Draws the last few things that were said as a picture for <see cref="VrOverlay"/>.</summary>
internal static class SubtitlePicture
{
    public const int Width = 1024, Height = 440;
    private const int Lines = 3;

    /// <returns>Red, green, blue and opacity of each pixel, one byte each, from the top left.</returns>
    public static byte[] Draw(IEnumerable<Line> all)
    {
        // The newest line always sits at the bottom, so the eyes know where to look.
        var list = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(6) };
        foreach (var line in all.TakeLast(Lines)) list.Children.Add(Bubble(line));
        return Draw(list);
    }

    /// <inheritdoc cref="Draw(IEnumerable{Line})"/>
    public static byte[] Draw(UIElement list)
    {
        var root = new Grid { Width = Width, Height = Height, ClipToBounds = true, Children = { list } };
        TextElement.SetFontFamily(root, (FontFamily)Application.Current.FindResource("Face"));
        root.Measure(new Size(Width, Height));
        root.Arrange(new Rect(0, 0, Width, Height));
        root.UpdateLayout();

        var picture = new RenderTargetBitmap(Width, Height, 96, 96, PixelFormats.Pbgra32);
        picture.Render(root);
        var pixels = new byte[Width * Height * 4];
        picture.CopyPixels(pixels, Width * 4, 0);

        // WPF stores blue first and colors already darkened by their opacity; SteamVR expects neither.
        for (var i = 0; i < pixels.Length; i += 4)
        {
            var opacity = pixels[i + 3];
            if (opacity is 0) continue;
            var (blue, green, red) = (pixels[i], pixels[i + 1], pixels[i + 2]);
            (pixels[i], pixels[i + 1], pixels[i + 2]) = (Undo(red), Undo(green), Undo(blue));
            byte Undo(byte value) => (byte)Math.Min(255, value * 255 / opacity);
        }
        return pixels;
    }

    private static Border Bubble(Line line)
    {
        var ink = (Brush)Application.Current.FindResource("Ink");
        var text = new StackPanel();
        text.Children.Add(new TextBlock { Text = (line.Badge != null ? $"{line.Badge}  " : "") + line.Main, FontSize = 40, FontWeight = FontWeights.Bold, Foreground = ink, TextWrapping = TextWrapping.Wrap });
        if (line.Sub.Length > 0)
            text.Children.Add(new TextBlock { Text = line.Sub, FontSize = 24, Foreground = ink, TextWrapping = TextWrapping.Wrap, Opacity = 0.8 });
        return new Border
        {
            Child = text, Background = line.Fill, BorderBrush = ink, BorderThickness = new Thickness(4), CornerRadius = new CornerRadius(26),
            Padding = new Thickness(26, 12, 26, 14), Margin = new Thickness(0, 10, 0, 0), HorizontalAlignment = line.Side, MaxWidth = Width * 0.9,
        };
    }
}
