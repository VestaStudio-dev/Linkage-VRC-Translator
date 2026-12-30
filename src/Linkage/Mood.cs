using System.Windows.Media;

namespace VrcTranslator;

/// <summary>Colors that go with the tone of voice, and with the people who are talking.</summary>
internal static class Mood
{
    public static Color FieldOf(string tone) => Parse(tone switch
    {
        "cute" => "#FFA9D0",
        "flirty" => "#CDA8FF",
        "happy" => "#FFD63F",
        "angry" => "#FF8266",
        "sad" => "#93B8FF",
        _ => "#8CE3CB",
    });

    /// <summary>What floats around in the background: a sheet of small shapes that go with the tone.</summary>
    public static Brush PatternOf(string tone)
    {
        var (big, small) = tone switch
        {
            "cute" => (Heart, Dot),
            "flirty" => (Sparkle, Heart),
            "happy" => (Star, Sparkle),
            "angry" => (Bolt, Dot),
            "sad" => (Drop, Dot),
            _ => (Bubble, Dot),
        };
        var shapes = new DrawingGroup();
        Put(big, 42, 44, 1.2, -14);
        Put(small, 128, 36, 0.6, 8);
        Put(big, 130, 132, 0.9, 12);
        Put(small, 40, 128, 0.7, -8);
        return Frozen(new DrawingBrush(shapes)
        {
            TileMode = TileMode.Tile, ViewportUnits = BrushMappingMode.Absolute, Viewport = new(0, 0, 176, 176),
            ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new(0, 0, 176, 176),
        });

        void Put(string shape, double x, double y, double size, double turned)
        {
            var place = new TransformGroup { Children = { new ScaleTransform(size, size), new RotateTransform(turned), new TranslateTransform(x, y) } };
            shapes.Children.Add(new DrawingGroup { Transform = place, Children = { new GeometryDrawing(Mist, null, Geometry.Parse(shape)) } });
        }
    }

    // Each around its own middle, about 24 wide.
    private const string
        Bubble = "M-10,-8 L10,-8 Q13,-8 13,-5 L13,3 Q13,6 10,6 L-2,6 L-8,12 L-8,6 L-10,6 Q-13,6 -13,3 L-13,-5 Q-13,-8 -10,-8 Z",
        Heart = "M0,11 C-20,-2 -12,-15 0,-6 C12,-15 20,-2 0,11 Z",
        Sparkle = "M0,-13 Q2,-2 13,0 Q2,2 0,13 Q-2,2 -13,0 Q-2,-2 0,-13 Z",
        Star = "M0,-12 L3.6,-4 L12,-3.6 L5.6,2 L7.4,10.6 L0,6 L-7.4,10.6 L-5.6,2 L-12,-3.6 L-3.6,-4 Z",
        Bolt = "M3,-14 L-9,2 L-1,2 L-3,14 L9,-3 L1,-3 Z",
        Drop = "M0,-13 Q9,0 9,4 A9,8 0 1 1 -9,4 Q-9,0 0,-13 Z",
        Dot = "M-5,0 A5,5 0 1 1 5,0 A5,5 0 1 1 -5,0 Z";
    private static readonly Brush Mist = Frozen(Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF));

    private static readonly Brush[] Speakers = new[]
    {
        "#FFD63F", "#93B8FF", "#FFA9D0", "#A5E07A", "#CDA8FF", "#FFB47D", "#7FDCEB", "#E2C9A6",
    }.Select(color => Frozen(Parse(color))).ToArray();

    /// <summary>A color for each person; the number shown with it tells people beyond the eighth apart.</summary>
    public static Brush OfSpeaker(int number) => Speakers[(number - 1) % Speakers.Length];

    /// <summary>For somebody whose voice is not known.</summary>
    public static Brush Unknown { get; } = Frozen(Parse("#E9E2F4"));

    /// <summary>Such as #FFD63F.</summary>
    public static string HexOf(Brush brush) => brush is SolidColorBrush { Color: var c } ? $"#{c.R:X2}{c.G:X2}{c.B:X2}" : "#FFFFFF";

    private static Color Parse(string color) => (Color)ColorConverter.ConvertFromString(color);

    private static Brush Frozen(Color color) => Frozen(new SolidColorBrush(color));

    private static Brush Frozen(Brush brush)
    {
        brush.Freeze();
        return brush;
    }
}
