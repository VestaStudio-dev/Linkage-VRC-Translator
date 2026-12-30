using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace VrcTranslator;

/// <summary>
/// Finds text in pictures with PaddleOCR's small models, <see cref="ModelFiles.Signs"/>. The recognizer of Windows only
/// knows the languages that were added to it, and has a hard time with the pixel fonts and colors of games.
/// </summary>
public sealed class TextModel : IDisposable
{
    /// <summary>What the readers write with. It comes with the program.</summary>
    private const string Letters = "sign-letters.txt", KoreanLetters = "sign-letters-ko.txt";

    private const int LineHeight = 48, LongestLine = 3200;

    /// <summary>The finder works on pictures with sides that can be divided by this.</summary>
    private const int Step = 32;

    /// <summary>Below the first a line is not text. Below the second it may be in letters that the model does not know.</summary>
    private const float Readable = 0.55f, Clear = 0.85f;

    private readonly ModelFiles _models;
    private readonly SessionOptions _alone, _together;
    private readonly int _threads;
    private readonly InferenceSession _finder, _reader;
    private readonly string[] _letters;
    private readonly Lazy<(InferenceSession Reader, string[] Letters)> _korean;

    /// <param name="models">Has to have <see cref="ModelFiles.Signs"/>.</param>
    public TextModel(ModelFiles models, int threads = 4)
    {
        (_models, _threads) = (models, threads);
        // One picture is shared by all threads, but of the lines each thread takes its own, which is far quicker.
        (_together, _alone) = (Options(threads), Options(1));
        _finder = Open(0, _together);
        _reader = Open(1, _alone);
        _letters = ReadLetters(Letters);
        _korean = new(() => (Open(2, _alone), ReadLetters(KoreanLetters)));
    }

    private static SessionOptions Options(int threads)
    {
        var options = new SessionOptions
        {
            IntraOpNumThreads = threads, EnableCpuMemArena = false, LogSeverityLevel = OrtLoggingLevel.ORT_LOGGING_LEVEL_ERROR,
        };
        // Waiting threads would otherwise keep the processor busy, which belongs to the game.
        options.AddSessionConfigEntry("session.intra_op.allow_spinning", "0");
        return options;
    }

    private InferenceSession Open(int file, SessionOptions options) => new(_models.Find(ModelFiles.Signs.Files[file]), options);

    private static string[] ReadLetters(string name)
    {
        using var reader = new StreamReader(typeof(TextModel).Assembly.GetManifestResourceStream(name)!);
        return reader.ReadToEnd().TrimEnd('\n').Split('\n');
    }

    /// <param name="side">What the longer side of the picture is brought to before looking for text.</param>
    public FoundText Find(Picture picture, int side, CancellationToken cancel = default)
    {
        var boxes = FindBoxes(picture, side);
        // Texts on one wall are turned by the same angle.
        var angle = boxes.Count == 0 ? 0 : boxes.OrderBy(box => box.Angle).ElementAt(boxes.Count / 2).Angle;
        var lines = new FoundLine?[boxes.Count];
        Parallel.For(0, boxes.Count, new ParallelOptions { MaxDegreeOfParallelism = _threads, CancellationToken = cancel }, i =>
        {
            if (Read(picture, boxes[i]) is { } words) lines[i] = new FoundLine(words.Select(word => (word.Text, Level(word.Place, picture, angle))).ToList());
        });
        return new FoundText(lines.OfType<FoundLine>().ToList(), angle);
    }

    // ---- Where ----

    public List<TurnedBox> FindBoxes(Picture picture, int side)
    {
        var factor = (double)side / Math.Max(picture.Width, picture.Height);
        var (width, height) = (Rounded(picture.Width), Rounded(picture.Height));
        var resized = picture.Resize(factor);
        var input = new DenseTensor<float>([1, 3, height, width]);
        var size = width * height;
        var colors = input.Buffer.Span;
        ReadOnlySpan<float> means = [0.485f, 0.456f, 0.406f], spreads = [0.229f, 0.224f, 0.225f];
        for (var color = 0; color < 3; color++)
            for (var y = 0; y < Math.Min(height, resized.Height); y++)
                for (var x = 0; x < Math.Min(width, resized.Width); x++)
                    colors[color * size + y * width + x] = (resized.Pixels[y * resized.Width + x] / 255f - means[color]) / spreads[color];
        using var result = Run(_finder, input);
        return TextShapes.Find(((DenseTensor<float>)result[0].AsTensor<float>()).Buffer.Span, width, height).Select(box => box.Scale(1 / factor)).ToList();

        int Rounded(int length) => ((int)(length * factor) + Step - 1) / Step * Step;
    }

    // ---- What ----

    private List<(string Text, TurnedBox Place)>? Read(Picture picture, TurnedBox box)
    {
        // Signs in Japan are often written from top to bottom. The model knows them lying on their side.
        var lying = box.Height > box.Width * 1.5 ? new TurnedBox(box.X, box.Y, box.Height, box.Width, box.Angle - 90) : box;
        var input = Cut(picture, lying);
        var line = Decode(_reader, _letters, input);
        if (line.Sureness < Clear)
        {
            var korean = Decode(_korean.Value.Reader, _korean.Value.Letters, input);
            if (korean.Sureness > line.Sureness) line = korean;
        }
        return line.Letters.Count == 0 || line.Sureness < Readable ? null : Words(line.Letters, lying).ToList();
    }

    /// <summary>Cuts a turned line out of the picture and lays it level, as high as the model wants it.</summary>
    private static DenseTensor<float> Cut(Picture picture, TurnedBox box)
    {
        var width = Math.Clamp((int)Math.Ceiling(LineHeight * box.Width / box.Height), LineHeight / 2, LongestLine);
        var (sin, cos) = Math.SinCos(box.Angle * Math.PI / 180);
        var (across, down) = (box.Width / width, box.Height / LineHeight);
        // Several looks for each pixel when the letters are larger, or thin lines would be lost between two of them.
        var looks = Math.Clamp((int)Math.Ceiling(down), 1, 4);
        var input = new DenseTensor<float>([1, 3, LineHeight, width]);
        var pixels = input.Buffer.Span;
        for (var y = 0; y < LineHeight; y++)
            for (var x = 0; x < width; x++)
            {
                var sum = 0.0;
                for (var i = 0; i < looks * looks; i++)
                {
                    var along = (x + (i % looks + 0.5) / looks) * across - box.Width / 2;
                    var below = (y + (i / looks + 0.5) / looks) * down - box.Height / 2;
                    sum += Look(picture, box.X + along * cos - below * sin - 0.5, box.Y + along * sin + below * cos - 0.5);
                }
                var value = (float)(sum / (looks * looks) / 127.5 - 1);
                for (var color = 0; color < 3; color++) pixels[(color * LineHeight + y) * width + x] = value;
            }
        return input;
    }

    private static double Look(Picture picture, double x, double y)
    {
        x = Math.Clamp(x, 0, picture.Width - 1.001);
        y = Math.Clamp(y, 0, picture.Height - 1.001);
        var (left, top) = ((int)x, (int)y);
        var (right, down) = (x - left, y - top);
        var at = top * picture.Width + left;
        var (next, below) = (picture.Width > 1 ? 1 : 0, picture.Height > 1 ? picture.Width : 0);
        var pixels = picture.Pixels;
        return (pixels[at] * (1 - right) + pixels[at + next] * right) * (1 - down) + (pixels[at + below] * (1 - right) + pixels[at + below + next] * right) * down;
    }

    /// <returns>Each letter with where it is in the line, from 0 to 1.</returns>
    private (List<(string Letter, double Place)> Letters, double Sureness) Decode(InferenceSession reader, string[] letters, DenseTensor<float> input)
    {
        using var result = Run(reader, input);
        var output = (DenseTensor<float>)result[0].AsTensor<float>();
        var (places, kinds) = (output.Dimensions[1], output.Dimensions[2]);
        var (found, sum, before) = (new List<(string, double)>(), 0.0, 0);
        for (var place = 0; place < places; place++)
        {
            var chances = output.Buffer.Span.Slice(place * kinds, kinds);
            var best = Largest(chances);
            // 0 is the gap between two letters, and a letter is found several times in a row.
            if (best != 0 && best != before)
            {
                found.Add((best <= letters.Length ? letters[best - 1] : " ", (place + 0.5) / places));
                sum += chances[best];
            }
            before = best;
        }
        return (found, found.Count == 0 ? 0 : sum / found.Count);
    }

    private static int Largest(ReadOnlySpan<float> values)
    {
        var best = 0;
        for (var i = 1; i < values.Length; i++)
            if (values[i] > values[best]) best = i;
        return best;
    }

    /// <summary>Parts between spaces, each with its own place, so that columns can be told apart.</summary>
    private static IEnumerable<(string Text, TurnedBox Place)> Words(List<(string Letter, double Place)> letters, TurnedBox line)
    {
        // A letter is found in its middle.
        var half = line.Height / line.Width / 4;
        for (var start = 0; start < letters.Count; start++)
        {
            if (letters[start].Letter == " ") continue;
            var end = letters.FindIndex(start, letter => letter.Letter == " ") is var space && space < 0 ? letters.Count : space;
            var (from, to) = (Math.Max(0, letters[start].Place - half), Math.Min(1, letters[end - 1].Place + half));
            var (sin, cos) = Math.SinCos(line.Angle * Math.PI / 180);
            var along = ((from + to) / 2 - 0.5) * line.Width;
            yield return (string.Concat(letters[start..end].Select(letter => letter.Letter)),
                line with { X = line.X + along * cos, Y = line.Y + along * sin, Width = (to - from) * line.Width });
            start = end;
        }
    }

    /// <summary>Where it would be if the picture was turned back around its middle.</summary>
    private static Box Level(TurnedBox box, Picture picture, double angle)
    {
        var (sin, cos) = Math.SinCos(-angle * Math.PI / 180);
        var (x, y) = (box.X - picture.Width / 2.0, box.Y - picture.Height / 2.0);
        // Lying on its side.
        var (width, height) = Math.Abs(box.Angle - angle) > 45 ? (box.Height, box.Width) : (box.Width, box.Height);
        return new Box((float)(x * cos - y * sin + picture.Width / 2.0 - width / 2), (float)(x * sin + y * cos + picture.Height / 2.0 - height / 2), (float)width, (float)height);
    }

    private static IDisposableReadOnlyCollection<DisposableNamedOnnxValue> Run(InferenceSession model, DenseTensor<float> input) =>
        model.Run([NamedOnnxValue.CreateFromTensor(model.InputNames[0], input)]);

    public void Dispose()
    {
        if (_korean.IsValueCreated) _korean.Value.Reader.Dispose();
        _reader.Dispose();
        _finder.Dispose();
        _alone.Dispose();
        _together.Dispose();
    }
}
