using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace VrcTranslator;

/// <summary>Visual styling of the desktop game subtitles; one record covers all five looks.</summary>
internal sealed record OverlayLook(
    OverlayStyle Style,
    Brush? BandBackground,
    Brush? LineBackground,
    Brush? LineBorder,
    double LineBorderThickness,
    double CornerRadius,
    Brush TextForeground,
    Brush SubForeground,
    Brush? TextOutline,
    bool SpeakerFill)
{
    private static readonly Brush Ink = Frozen("#25143A");
    private static readonly Brush SoftInk = Frozen("#5F5173");
    private static readonly Brush Paper = Frozen("#FFFFFF");
    private static readonly Brush DarkGlass = Frozen("#CC181B24");
    private static readonly Brush DarkBand = Frozen("#CC12141C");
    private static readonly Brush SubtleEdge = Frozen("#4DFFFFFF");
    private static readonly Brush SoftLight = Frozen("#D8DFEE");
    private static readonly Brush FilmOutline = Frozen("#F0101018");
    private static readonly Brush OwnGlass = Frozen("#D9242938");
    private static readonly Brush PreviewLight = Frozen("#8CE3CB");
    private static readonly Brush PreviewDark = Frozen("#4A3B5E");

    public static readonly IReadOnlyList<OverlayLook> All =
    [
        new(OverlayStyle.Bubble, null, DarkGlass, SubtleEdge, 1, 16, Paper, SoftLight, null, SpeakerFill: false),
        new(OverlayStyle.Comic, null, Paper, Ink, 3, 18, Ink, SoftInk, null, SpeakerFill: false),
        new(OverlayStyle.Subtitle, null, null, null, 0, 0, Paper, Paper, FilmOutline, SpeakerFill: false),
        new(OverlayStyle.Bar, DarkBand, null, null, 0, 14, Paper, SoftLight, null, SpeakerFill: false),
        new(OverlayStyle.Candy, null, Paper, Ink, 2, 18, Ink, SoftInk, null, SpeakerFill: true),
    ];

    public static OverlayLook Of(OverlayStyle style) =>
        All.FirstOrDefault(look => look.Style == style) ?? All[0];

    public static string NameOf(OverlayStyle style) => style switch
    {
        OverlayStyle.Comic => T("漫画"),
        OverlayStyle.Subtitle => T("字幕"),
        OverlayStyle.Bar => T("黑条"),
        OverlayStyle.Candy => T("糖果"),
        _ => T("气泡"),
    };

    private static Grid Beside(UIElement badge, UIElement text)
    {
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(badge, 0);
        Grid.SetColumn(text, 1);
        row.Children.Add(badge);
        row.Children.Add(text);
        return row;
    }

    /// <summary>Builds one rendered subtitle line in this style.</summary>
    public UIElement RenderLine(OverlayLine line, double fontSize, bool showOriginal, HorizontalAlignment alignment, TextAlignment textAlignment, FontFamily font)
    {
        var speakerBrush = line.Kind == OverlayLineKind.Other
            ? line.Speaker is { } number ? Mood.OfSpeaker(number) : Mood.Unknown
            : null;
        var hasSub = showOriginal && line.Sub.Length > 0;
        var subSize = Math.Max(10, fontSize * 0.62);

        var textStack = new StackPanel();
        textStack.Children.Add(MakeText(line.Main, fontSize, FontWeights.Bold, TextForeground, textAlignment, font, line.InProgress ? 0.85 : 1.0));
        if (hasSub)
        {
            var sub = MakeText(line.Sub, subSize, FontWeights.Normal, SubForeground, textAlignment, font, 0.9);
            sub.Margin = new Thickness(0, Math.Max(1, fontSize * 0.12), 0, 0);
            textStack.Children.Add(sub);
        }

        UIElement content = textStack;
        if (line.Speaker is { } speakerNumber && speakerBrush != null)
        {
            var badgeSize = Math.Max(18, Math.Round(fontSize * (line.Name == null ? 0.92 : 0.86)));
            var badgeFill = SpeakerFill || Style == OverlayStyle.Comic ? Ink : speakerBrush;
            var badgeText = SpeakerFill || Style == OverlayStyle.Comic ? speakerBrush : Ink;
            var badgeBorder = Style == OverlayStyle.Subtitle ? Ink : null;
            var badge = new Border
            {
                Background = badgeFill,
                BorderBrush = badgeBorder,
                BorderThickness = badgeBorder != null ? new Thickness(1.5) : default,
                CornerRadius = new CornerRadius(badgeSize / 2),
                MinWidth = badgeSize,
                Height = badgeSize,
                Padding = new Thickness(Math.Max(4, badgeSize * 0.2), 0, Math.Max(4, badgeSize * 0.2), 0),
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, Math.Max(1, fontSize * 0.1), Math.Max(6, fontSize * 0.35), 0),
                Child = new TextBlock
                {
                    Text = line.Name ?? speakerNumber.ToString(CultureInfo.InvariantCulture),
                    Foreground = badgeText,
                    FontFamily = font,
                    FontSize = Math.Max(10, badgeSize * (line.Name == null ? 0.6 : 0.68)),
                    FontWeight = FontWeights.Bold,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    TextWrapping = TextWrapping.NoWrap,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                },
            };

            // A name would take the room beside it from the text.
            if (line.Name != null)
            {
                badge.HorizontalAlignment = alignment;
                badge.Margin = new Thickness(0, 0, 0, Math.Max(2, fontSize * 0.14));
                textStack.Children.Insert(0, badge);
            }
            else content = Beside(badge, textStack);
        }

        var margin = new Thickness(0, Math.Max(2, fontSize * 0.16), 0, Math.Max(2, fontSize * 0.16));
        if (LineBackground == null && !SpeakerFill)
        {
            var holder = new Border
            {
                Child = content,
                HorizontalAlignment = alignment,
                Margin = margin,
                Padding = BandBackground != null ? new Thickness(0, Math.Max(1, fontSize * 0.08), 0, Math.Max(1, fontSize * 0.08)) : default,
            };
            return holder;
        }

        var background = SpeakerFill && speakerBrush != null ? speakerBrush
            : line.Kind == OverlayLineKind.Own && Style == OverlayStyle.Bubble ? OwnGlass
            : LineBackground;
        var padX = Math.Max(10, fontSize * 0.55);
        var padY = Math.Max(5, fontSize * 0.28);
        return new Border
        {
            Child = content,
            Background = background,
            BorderBrush = LineBorder,
            BorderThickness = new Thickness(LineBorderThickness),
            CornerRadius = new CornerRadius(Math.Min(CornerRadius, Math.Max(8, fontSize * 0.6))),
            Padding = new Thickness(padX, padY, padX, padY),
            Margin = margin,
            HorizontalAlignment = alignment,
        };
    }

    /// <summary>Builds a block of translated in-game signs in this style.</summary>
    public UIElement RenderSigns(OverlaySigns block, double fontSize, HorizontalAlignment alignment, TextAlignment textAlignment, FontFamily font)
    {
        var stack = new StackPanel();
        var subSize = Math.Max(10, fontSize * 0.62);
        foreach (var sign in block.Signs)
        {
            var mainText = string.IsNullOrWhiteSpace(sign.Translation) ? sign.Text : sign.Translation!;
            var main = MakeText(mainText, fontSize, FontWeights.Bold, TextForeground, textAlignment, font, 1.0);
            if (stack.Children.Count > 0) main.Margin = new Thickness(0, Math.Max(4, fontSize * 0.3), 0, 0);
            stack.Children.Add(main);
            if (block.WithOriginal && !string.IsNullOrWhiteSpace(sign.Text) && sign.Text != mainText)
            {
                var sub = MakeText(sign.Text, subSize, FontWeights.Normal, SubForeground, textAlignment, font, 0.9);
                sub.Margin = new Thickness(0, Math.Max(1, fontSize * 0.1), 0, 0);
                stack.Children.Add(sub);
            }
        }

        var margin = new Thickness(0, Math.Max(2, fontSize * 0.16), 0, Math.Max(2, fontSize * 0.16));
        if (LineBackground == null && !SpeakerFill)
            return new Border { Child = stack, HorizontalAlignment = alignment, Margin = margin };

        var padX = Math.Max(10, fontSize * 0.55);
        var padY = Math.Max(6, fontSize * 0.32);
        return new Border
        {
            Child = stack,
            Background = LineBackground ?? Paper,
            BorderBrush = LineBorder,
            BorderThickness = new Thickness(LineBorderThickness),
            CornerRadius = new CornerRadius(Math.Min(CornerRadius, Math.Max(8, fontSize * 0.6))),
            Padding = new Thickness(padX, padY, padX, padY),
            Margin = margin,
            HorizontalAlignment = alignment,
        };
    }

    /// <summary>Draws a miniature sample card showing how this style looks on both bright and dark pictures.</summary>
    public UIElement BuildCardPreview(FontFamily font)
    {
        var backdrop = new Grid { Width = 88, Height = 40, ClipToBounds = true };
        backdrop.ColumnDefinitions.Add(new ColumnDefinition());
        backdrop.ColumnDefinitions.Add(new ColumnDefinition());
        var left = new Border { Background = PreviewLight, CornerRadius = new CornerRadius(8, 0, 0, 8) };
        var right = new Border { Background = PreviewDark, CornerRadius = new CornerRadius(0, 8, 8, 0) };
        Grid.SetColumn(right, 1);
        backdrop.Children.Add(left);
        backdrop.Children.Add(right);

        var sample = RenderLine(new OverlayLine("card", T("你好呀"), Speaker: 1), fontSize: 12, showOriginal: false,
            HorizontalAlignment.Center, TextAlignment.Center, font);
        UIElement inner = sample;
        if (BandBackground != null)
        {
            inner = new Border
            {
                Background = BandBackground,
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(6, 2, 6, 2),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(4, 0, 4, 0),
                Child = sample,
            };
        }
        else if (sample is FrameworkElement fe)
        {
            fe.VerticalAlignment = VerticalAlignment.Center;
        }
        Grid.SetColumnSpan(inner, 2);
        backdrop.Children.Add(inner);

        return new Border
        {
            CornerRadius = new CornerRadius(10),
            BorderBrush = Ink,
            BorderThickness = new Thickness(1.5),
            ClipToBounds = true,
            Child = backdrop,
        };
    }

    private FrameworkElement MakeText(string text, double fontSize, FontWeight weight, Brush foreground, TextAlignment alignment, FontFamily font, double opacity)
    {
        if (TextOutline != null)
        {
            return new OutlinedText
            {
                Text = text,
                FontSize = fontSize,
                FontWeight = weight,
                FontFamily = font,
                Foreground = foreground,
                Outline = TextOutline,
                OutlineThickness = Math.Max(2.5, fontSize * 0.16),
                TextAlignment = alignment,
                Opacity = opacity,
            };
        }

        return new TextBlock
        {
            Text = text,
            FontSize = fontSize,
            FontWeight = weight,
            FontFamily = font,
            Foreground = foreground,
            TextAlignment = alignment,
            TextWrapping = TextWrapping.Wrap,
            Opacity = opacity,
        };
    }

    private static Brush Frozen(string color)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
        brush.Freeze();
        return brush;
    }
}

/// <summary>Draws crisp outlined text without blur or shadows, for film-style subtitles in software rendering.</summary>
internal sealed class OutlinedText : FrameworkElement
{
    private string _text = "";
    private double _fontSize = 18;
    private FontFamily _fontFamily = new("Microsoft YaHei UI");
    private FontWeight _fontWeight = FontWeights.Bold;
    private Brush _foreground = Brushes.White;
    private Brush _outline = Brushes.Black;
    private double _outlineThickness = 3;
    private TextAlignment _textAlignment = TextAlignment.Left;

    public string Text { get => _text; set { _text = value; InvalidateMeasure(); InvalidateVisual(); } }
    public double FontSize { get => _fontSize; set { _fontSize = value; InvalidateMeasure(); InvalidateVisual(); } }
    public FontFamily FontFamily { get => _fontFamily; set { _fontFamily = value; InvalidateMeasure(); InvalidateVisual(); } }
    public FontWeight FontWeight { get => _fontWeight; set { _fontWeight = value; InvalidateMeasure(); InvalidateVisual(); } }
    public Brush Foreground { get => _foreground; set { _foreground = value; InvalidateVisual(); } }
    public Brush Outline { get => _outline; set { _outline = value; InvalidateVisual(); } }
    public double OutlineThickness { get => _outlineThickness; set { _outlineThickness = value; InvalidateMeasure(); InvalidateVisual(); } }
    public TextAlignment TextAlignment { get => _textAlignment; set { _textAlignment = value; InvalidateMeasure(); InvalidateVisual(); } }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (string.IsNullOrEmpty(_text)) return default;
        var pad = _outlineThickness / 2.0;
        var maxWidth = double.IsInfinity(availableSize.Width) || availableSize.Width <= pad * 2
            ? 0
            : Math.Max(1, availableSize.Width - pad * 2);
        var formatted = Format(maxWidth);
        return new Size(Math.Ceiling(formatted.Width + pad * 2 + 2), Math.Ceiling(formatted.Height + pad * 2));
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (string.IsNullOrEmpty(_text)) return;
        var pad = _outlineThickness / 2.0;
        var maxWidth = Math.Max(1, ActualWidth - pad * 2);
        var formatted = Format(maxWidth);
        var geometry = formatted.BuildGeometry(new Point(pad, pad));
        var pen = new Pen(_outline, _outlineThickness)
        {
            LineJoin = PenLineJoin.Round,
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
        };
        pen.Freeze();
        dc.DrawGeometry(null, pen, geometry);
        dc.DrawGeometry(_foreground, null, geometry);
    }

    private FormattedText Format(double maxWidth)
    {
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var text = new FormattedText(
            _text,
            CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            new Typeface(_fontFamily, FontStyles.Normal, _fontWeight, FontStretches.Normal),
            _fontSize,
            _foreground,
            dpi)
        {
            TextAlignment = _textAlignment,
        };
        if (maxWidth > 0) text.MaxTextWidth = maxWidth;
        return text;
    }
}
