namespace VrcTranslator;

/// <summary>A piece of a picture with text in it, which can be turned.</summary>
/// <param name="Angle">Degrees clockwise.</param>
public readonly record struct TurnedBox(double X, double Y, double Width, double Height, double Angle)
{
    /// <summary>A larger one with the same middle.</summary>
    public TurnedBox Grow(double by) => this with { Width = Width + 2 * by, Height = Height + 2 * by };

    public TurnedBox Scale(double by) => new(X * by, Y * by, Width * by, Height * by, Angle);
}

/// <summary>Turns a map of how likely each pixel belongs to text into the boxes of the lines.</summary>
public static class TextShapes
{
    /// <summary>The model marks only the core of each line, so that lines close together do not melt into one.</summary>
    private const double Growth = 1.4;

    private const float Edge = 0.2f, Sure = 0.5f;
    private const int SmallestArea = 12;

    /// <param name="map">Row after row, from 0 to 1.</param>
    public static List<TurnedBox> Find(ReadOnlySpan<float> map, int width, int height)
    {
        var (seen, waiting, found) = (new bool[map.Length], new Stack<int>(), new List<TurnedBox>());
        for (var start = 0; start < map.Length; start++)
        {
            if (seen[start] || map[start] <= Edge) continue;
            var (sum, count) = (0.0, 0);
            // Only the ends of each row can be corners.
            var rows = new Dictionary<int, (int Left, int Right)>();
            seen[start] = true;
            waiting.Push(start);
            while (waiting.TryPop(out var at))
            {
                var (x, y) = (at % width, at / width);
                sum += map[at];
                count++;
                rows[y] = rows.TryGetValue(y, out var ends) ? (Math.Min(ends.Left, x), Math.Max(ends.Right, x)) : (x, x);
                for (var row = Math.Max(0, y - 1); row <= Math.Min(height - 1, y + 1); row++)
                    for (var column = Math.Max(0, x - 1); column <= Math.Min(width - 1, x + 1); column++)
                    {
                        var next = row * width + column;
                        if (seen[next] || map[next] <= Edge) continue;
                        seen[next] = true;
                        waiting.Push(next);
                    }
            }
            if (count < SmallestArea || sum / count < Sure) continue;
            var box = Around(rows);
            found.Add(box.Grow(box.Width * box.Height * Growth / (2 * (box.Width + box.Height))));
        }
        return found;
    }

    /// <summary>The smallest turned box around a shape, with its longer reading direction as close to level as possible.</summary>
    private static TurnedBox Around(Dictionary<int, (int Left, int Right)> rows)
    {
        var corners = Hull(rows.SelectMany(row => new (double X, double Y)[]
            { (row.Value.Left, row.Key), (row.Value.Left, row.Key + 1), (row.Value.Right + 1, row.Key), (row.Value.Right + 1, row.Key + 1) }));
        var best = default(TurnedBox);
        var smallest = double.MaxValue;
        for (var i = 0; i < corners.Count; i++)
        {
            var (a, b) = (corners[i], corners[(i + 1) % corners.Count]);
            var angle = Math.Atan2(b.Y - a.Y, b.X - a.X);
            // A quarter turn gives the same box.
            angle -= Math.Round(angle / (Math.PI / 2)) * (Math.PI / 2);
            var (sin, cos) = Math.SinCos(angle);
            var (left, top, right, bottom) = (double.MaxValue, double.MaxValue, double.MinValue, double.MinValue);
            foreach (var (x, y) in corners)
            {
                var (along, across) = (x * cos + y * sin, y * cos - x * sin);
                (left, right) = (Math.Min(left, along), Math.Max(right, along));
                (top, bottom) = (Math.Min(top, across), Math.Max(bottom, across));
            }
            var area = (right - left) * (bottom - top);
            if (area >= smallest) continue;
            smallest = area;
            var (middle, level) = ((left + right) / 2, (top + bottom) / 2);
            best = new TurnedBox(middle * cos - level * sin, middle * sin + level * cos, right - left, bottom - top, angle * 180 / Math.PI);
        }
        return best;
    }

    /// <summary>The outermost points, in order.</summary>
    private static List<(double X, double Y)> Hull(IEnumerable<(double X, double Y)> points)
    {
        var sorted = points.Distinct().OrderBy(point => point.X).ThenBy(point => point.Y).ToList();
        return [.. Half(sorted), .. Half(Enumerable.Reverse(sorted))];

        static IEnumerable<(double X, double Y)> Half(IEnumerable<(double X, double Y)> points)
        {
            var line = new List<(double X, double Y)>();
            foreach (var next in points)
            {
                while (line.Count >= 2 && Turn(line[^2], line[^1], next) <= 0) line.RemoveAt(line.Count - 1);
                line.Add(next);
            }
            // The last one is the first of the other half.
            return line.SkipLast(1);
        }

        static double Turn((double X, double Y) a, (double X, double Y) b, (double X, double Y) c) =>
            (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
    }
}
