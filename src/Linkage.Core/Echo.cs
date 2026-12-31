using System.Diagnostics;

namespace VrcTranslator;

/// <summary>Knows again what is being read aloud, when it comes back through the microphone.</summary>
internal sealed class Echo
{
    /// <summary>Until the end of a sentence is noticed. Not longer, because people say many things twice.</summary>
    private static readonly long Lag = 2 * Stopwatch.Frequency;
    private const int Kept = 5;
    /// <summary>Shorter than this could be anything.</summary>
    private const int Fewest = 4;
    /// <summary>How many pairs of letters have to be the same, as a loudspeaker is not understood perfectly.</summary>
    private const double Alike = 0.7;

    private readonly object _lock = new();
    private readonly List<(string Letters, long Start, long End)> _said = [];

    public void Started(string text)
    {
        lock (_lock)
        {
            _said.Add((Letters(text), Stopwatch.GetTimestamp(), long.MaxValue - Lag));
            if (_said.Count > Kept) _said.RemoveAt(0);
        }
    }

    public void Ended()
    {
        lock (_lock) _said[^1] = _said[^1] with { End = Stopwatch.GetTimestamp() };
    }

    /// <summary>The last one could not be read after all.</summary>
    public void Forget()
    {
        lock (_lock) _said.RemoveAt(_said.Count - 1);
    }

    /// <param name="text">What the microphone has heard.</param>
    /// <param name="endedAt"><see cref="Stopwatch"/> timestamp of when that was over.</param>
    public bool IsEcho(string text, long endedAt)
    {
        var heard = Letters(text);
        if (heard.Length < Fewest) return false;
        lock (_lock) return _said.Any(said => said.Start <= endedAt && endedAt <= said.End + Lag && (said.Letters.Contains(heard) || Likeness(said.Letters, heard) >= Alike));
    }

    /// <summary>From 0 for nothing in common to 1 for the same.</summary>
    private static double Likeness(string one, string other)
    {
        if (one.Length < 2 || other.Length < 2) return 0;
        var pairs = Pairs(one).GroupBy(pair => pair).ToDictionary(same => same.Key, same => same.Count());
        var common = 0;
        foreach (var pair in Pairs(other))
        {
            if (pairs.GetValueOrDefault(pair) == 0) continue;
            pairs[pair]--;
            common++;
        }
        return 2.0 * common / (one.Length + other.Length - 2);
    }

    private static IEnumerable<string> Pairs(string text) => Enumerable.Range(0, text.Length - 1).Select(i => text.Substring(i, 2));

    private static string Letters(string text) => string.Concat(text.Where(char.IsLetterOrDigit)).ToLowerInvariant();
}
