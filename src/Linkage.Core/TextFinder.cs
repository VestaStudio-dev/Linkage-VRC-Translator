using System.Runtime.InteropServices;

namespace VrcTranslator;

/// <summary>A picture without colors, one byte for each pixel, from the top left. Only ever kept in memory.</summary>
public sealed record Picture(byte[] Pixels, int Width, int Height)
{
    /// <summary>A larger or smaller copy with smooth edges.</summary>
    public Picture Resize(double factor)
    {
        var (width, height) = ((int)(Width * factor), (int)(Height * factor));
        var result = new byte[width * height];
        // For each new column and row the old one before it, and how far it is towards the next, from 0 to 256.
        var columns = Enumerable.Range(0, width).Select(x => Before(x, Width)).ToArray();
        for (var y = 0; y < height; y++)
        {
            var (row, down) = Before(y, Height);
            var upper = Pixels.AsSpan(row * Width, Width);
            var lower = Pixels.AsSpan(Math.Min(row + 1, Height - 1) * Width, Width);
            var line = result.AsSpan(y * width, width);
            for (var x = 0; x < line.Length; x++)
            {
                var (left, across) = columns[x];
                var right = Math.Min(left + 1, Width - 1);
                line[x] = (byte)(((upper[left] * (256 - across) + upper[right] * across) * (256 - down)
                                  + (lower[left] * (256 - across) + lower[right] * across) * down) >> 16);
            }
        }
        return new Picture(result, width, height);

        (int Index, int Part) Before(int position, int size)
        {
            var old = Math.Clamp((position + 0.5) / factor - 0.5, 0, size - 1);
            return ((int)old, (int)((old - (int)old) * 256));
        }
    }
}

/// <summary>Where something is in a picture, in pixels from the top left.</summary>
[StructLayout(LayoutKind.Sequential)]
public readonly record struct Box(float X, float Y, float Width, float Height)
{
    public float Right => X + Width;
    public float Bottom => Y + Height;

    public Box Join(Box other)
    {
        var (x, y) = (Math.Min(X, other.X), Math.Min(Y, other.Y));
        return new Box(x, y, Math.Max(Right, other.Right) - x, Math.Max(Bottom, other.Bottom) - y);
    }
}

/// <summary>One line of text in a picture, as pieces: words, or single characters in Chinese and Japanese.</summary>
public sealed record FoundLine(IReadOnlyList<(string Text, Box Place)> Words);

/// <summary>Everything found in one go.</summary>
/// <param name="Angle">
/// How far the text is turned, in degrees clockwise. The places are already those it would have if it was turned
/// back around the middle of the picture, so lines are always level.
/// </param>
public sealed record FoundText(IReadOnlyList<FoundLine> Lines, double Angle = 0)
{
    /// <summary>The same text as it would have been found in the original of a resized picture, at another angle.</summary>
    /// <param name="original">The picture before it was resized by <paramref name="factor"/>.</param>
    public FoundText Fit(Picture original, double factor, double angle)
    {
        var (sin, cos) = Math.SinCos((Angle - angle) * Math.PI / 180);
        return new FoundText(Lines.Select(line => new FoundLine(line.Words.Select(word => (word.Text, Fit(word.Place))).ToList())).ToList(), angle);

        Box Fit(Box place)
        {
            var (width, height) = (place.Width / factor, place.Height / factor);
            var x = (place.X + place.Width / 2) / factor - original.Width / 2.0;
            var y = (place.Y + place.Height / 2) / factor - original.Height / 2.0;
            return new Box((float)(x * cos - y * sin + original.Width / 2.0 - width / 2), (float)(x * sin + y * cos + original.Height / 2.0 - height / 2),
                (float)width, (float)height);
        }
    }
}

/// <summary>Finds text in pictures with the recognizer that is part of Windows, so nothing has to be downloaded.</summary>
public static unsafe class TextFinder
{
    private static readonly Guid EngineStatics = new("5bffa85a-3384-3540-9940-699120d428a8");
    private static readonly Guid BitmapStatics = new("df0385db-672f-4a9d-806e-c2442f343e86");
    private static readonly Guid BufferStatics = new("320b7e22-3cb0-4cdf-8663-1d28910065eb");
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);

    // Positions of the functions in Windows.Media.winmd, Windows.Graphics.winmd and Windows.Security.winmd.
    private const int MaxSize = 6, AvailableLanguages = 7, CreateFromLanguage = 9;
    private const int LanguageTag = 6;
    private const int Recognize = 6, Lines = 6, TextAngle = 7, Angle = 6, Words = 6, WordPlace = 6, WordText = 7;
    private const int CreateBuffer = 9, CopyFromBuffer = 9, Gray8 = 62;

    private static readonly object LimitLock = new();
    private static int _maxImageSize;

    /// <summary>The longest side Windows' recognizer accepts on this PC (2600 on Windows 10).</summary>
    public static int MaxImageSize()
    {
        var cached = Volatile.Read(ref _maxImageSize);
        if (cached > 0) return cached;
        lock (LimitLock)
        {
            if (_maxImageSize > 0) return _maxImageSize;
            using var engines = RawObject.Class("Windows.Media.Ocr.OcrEngine", EngineStatics);
            return _maxImageSize = (int)engines.GetValue<uint>(MaxSize);
        }
    }

    /// <summary>How much to shrink a picture so that its longer side fits within <paramref name="limit"/>, or 1 if it already does.</summary>
    public static double FitFactor(int width, int height, int limit) =>
        Math.Max(width, height) is var side && limit > 0 && side > limit ? (double)limit / side : 1;

    /// <summary>The languages Windows has a recognizer for on this PC, such as "zh-Hans-CN".</summary>
    public static IReadOnlyList<string> Installed()
    {
        using var engines = RawObject.Class("Windows.Media.Ocr.OcrEngine", EngineStatics);
        using var languages = engines.Get(AvailableLanguages);
        return languages.Items().Select(language => { using (language) return language.GetText(LanguageTag); }).ToList();
    }

    /// <param name="language">One of <see cref="Installed"/>.</param>
    public static FoundText Find(Picture picture, string language, CancellationToken cancel = default)
    {
        var factor = FitFactor(picture.Width, picture.Height, MaxImageSize());
        var input = factor < 1 ? picture.Resize(factor) : picture;
        using var engines = RawObject.Class("Windows.Media.Ocr.OcrEngine", EngineStatics);
        using var languages = engines.Get(AvailableLanguages);
        using var engine = CreateEngine(engines, languages, language);
        using var bitmap = ToBitmap(input);
        using var working = engine.Get(Recognize, bitmap);
        using var result = working.Await(Limit, cancel);
        using var lines = result.Get(Lines);
        // Missing when the text is level or nothing was found.
        using var angle = result.Get(TextAngle);
        var found = new FoundText(lines.Items().Select(line => { using (line) return Read(line); }).ToList(), angle.IsNull ? 0 : angle.GetValue<double>(Angle));
        return factor < 1 ? found.Fit(picture, factor, found.Angle) : found;
    }

    private static RawObject CreateEngine(RawObject engines, RawObject languages, string wanted)
    {
        foreach (var language in languages.Items())
            using (language)
                if (language.GetText(LanguageTag) == wanted) return engines.Get(CreateFromLanguage, language);
        throw new ArgumentException($"Windows has no recognizer for {wanted}.");
    }

    private static FoundLine Read(RawObject line)
    {
        using var words = line.Get(Words);
        return new FoundLine(words.Items().Select(word => { using (word) return (word.GetText(WordText), word.GetValue<Box>(WordPlace)); }).ToList());
    }

    private static RawObject ToBitmap(Picture picture)
    {
        using var buffers = RawObject.Class("Windows.Security.Cryptography.CryptographicBuffer", BufferStatics);
        using var bitmaps = RawObject.Class("Windows.Graphics.Imaging.SoftwareBitmap", BitmapStatics);
        IntPtr buffer, bitmap;
        fixed (byte* pixels = picture.Pixels)
            RawObject.Check(((delegate* unmanaged<IntPtr, int, byte*, void*, int>)buffers[CreateBuffer])(buffers.Pointer, picture.Pixels.Length, pixels, &buffer));
        using var source = new RawObject(buffer);
        RawObject.Check(((delegate* unmanaged<IntPtr, IntPtr, int, int, int, void*, int>)bitmaps[CopyFromBuffer])(bitmaps.Pointer, buffer, Gray8, picture.Width, picture.Height, &bitmap));
        return new RawObject(bitmap);
    }
}
