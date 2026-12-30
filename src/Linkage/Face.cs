using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace VrcTranslator;

public enum FaceState { Asleep, Listening, Muted, Worried, Overhearing, Reading }

/// <summary>
/// The player's stand-in under the chat bubble. It acts out the chosen tone, opens its mouth while they talk
/// and sleeps while nothing is being listened to. It is only redrawn when something changes.
/// </summary>
public sealed class Face : FrameworkElement
{
    public static readonly DependencyProperty ToneProperty = Register(nameof(Tone), "natural");
    public static readonly DependencyProperty StateProperty = Register(nameof(State), FaceState.Asleep);
    public static readonly DependencyProperty MouthProperty = DependencyProperty.Register(nameof(Mouth), typeof(int), typeof(Face),
        new PropertyMetadata(0, (face, _) => ((Face)face).Speak()));

    // All pictures have this size, with the feet at the bottom and the head in the middle.
    private const double Width0 = 476, Height0 = 474;
    private static readonly Dictionary<string, ImageSource> Pictures = [];
    private static readonly Brush Floor = Frozen(new SolidColorBrush(Color.FromArgb(0x70, 0xFF, 0xFF, 0xFF)));

    public string Tone { get => (string)GetValue(ToneProperty); set => SetValue(ToneProperty, value); }
    public FaceState State { get => (FaceState)GetValue(StateProperty); set => SetValue(StateProperty, value); }

    /// <summary>How loud the player is talking, from 0 to 3.</summary>
    public int Mouth { get => (int)GetValue(MouthProperty); set => SetValue(MouthProperty, value); }

    public Face() => RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);

    private static DependencyProperty Register(string name, object start) => DependencyProperty.Register(
        name, start.GetType(), typeof(Face), new FrameworkPropertyMetadata(start, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>The other pictures have a mouth of their own.</summary>
    private void Speak()
    {
        if (State == FaceState.Listening) InvalidateVisual();
    }

    protected override Size MeasureOverride(Size room)
    {
        var scale = Math.Min(room.Width / Width0, room.Height / Height0);
        return double.IsInfinity(scale) ? new Size(Width0 / 3, Height0 / 3) : new Size(Width0 * scale, Height0 * scale);
    }

    protected override void OnRender(DrawingContext on)
    {
        var scale = Math.Min(ActualWidth / Width0, ActualHeight / Height0);
        if (scale <= 0) return;
        var asleep = State == FaceState.Asleep;
        var talks = State == FaceState.Listening && Mouth > 0;
        on.DrawEllipse(Floor, null, new Point(Width0 / 2 * scale, 456 * scale), (asleep ? 250 : 170) * scale, 17 * scale);
        // Louder speech lifts it off its feet a little. Lying down it is low, so there is room for a larger one.
        var lift = talks ? (Mouth - 1) * 7 * scale : 0;
        var (width, height) = asleep ? (Width0 * scale * 1.35, Height0 * scale * 1.35) : (Width0 * scale, Height0 * scale);
        on.DrawImage(Picture(PictureOf(State, VrcTranslator.Tone.Find(Tone).Id, talks)),
            new Rect((Width0 * scale - width) / 2, Height0 * scale - height - lift, width, height));
    }

    private static string PictureOf(FaceState state, string tone, bool talks) => state switch
    {
        FaceState.Asleep => "asleep",
        FaceState.Muted => "muted",
        FaceState.Worried => "worried",
        FaceState.Overhearing => "overhear",
        FaceState.Reading => "read",
        _ => talks ? $"{tone}-talk" : tone,
    };

    private static ImageSource Picture(string name)
    {
        if (Pictures.TryGetValue(name, out var known)) return known;
        return Pictures[name] = Frozen(new BitmapImage(new Uri($"pack://application:,,,/VrcTranslator;component/Art/{name}.png")));
    }

    private static T Frozen<T>(T shape) where T : Freezable
    {
        shape.Freeze();
        return shape;
    }
}
