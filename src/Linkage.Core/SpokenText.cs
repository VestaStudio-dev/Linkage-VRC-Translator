using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace VrcTranslator;

/// <summary>Prepares text for a natural voice.</summary>
public static class SpokenText
{
    private const string Ends = ".!?。！？…؟।\n", Closing = "\"'”’»)）」』】", Pauses = ",;:，、；：،—";

    // In letters of the alphabet, of which about 15 are spoken in a second.
    private const int Short = 15, FirstLimit = 60, Limit = 150;

    /// <summary>
    /// Cuts text into parts that are spoken one after another, so that the first one can be heard while the rest is
    /// still being worked on. Very short sentences stay with their neighbours, because they sound unnatural alone.
    /// </summary>
    public static IReadOnlyList<string> Split(string text, string language)
    {
        text = Clean(text, language);
        var starts = new List<int> { 0 };
        var (weight, ended) = (0, false);
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (ended && !Ends.Contains(c) && !Closing.Contains(c))
            {
                // A full stop inside "3.5" or "vrchat.com" ends nothing.
                if (weight >= Short && (text[i - 1] != '.' || char.IsWhiteSpace(c))) Cut(i);
                ended = false;
            }
            // Characters of East Asian writing stand for whole syllables.
            weight += c >= 0x1100 ? 3 : 1;
            ended |= Ends.Contains(c);

            var limit = starts.Count == 1 ? FirstLimit : Limit;
            var next = i + 1 < text.Length ? text[i + 1] : ' ';
            var pause = Pauses.Contains(c) && (c >= 0x1100 || char.IsWhiteSpace(next));
            if (weight >= limit && pause || weight >= 2 * limit && char.IsWhiteSpace(c) || weight >= 4 * limit) Cut(i + 1);
        }
        if (weight < Short && starts.Count > 1) starts.RemoveAt(starts.Count - 1);

        return starts.Select((start, i) => text[start..(i + 1 < starts.Count ? starts[i + 1] : text.Length)].Trim())
            .Where(part => part.Any(char.IsLetterOrDigit)).ToList();

        void Cut(int at)
        {
            starts.Add(at);
            weight = 0;
        }
    }

    /// <summary>Leaves out what nobody would say, such as emoji, which the voices turn into noise.</summary>
    private static string Clean(string text, string language)
    {
        // "Hi~": Japanese has a letter for a sound that is drawn out, elsewhere it is a short break.
        text = language == "ja" ? Regex.Replace(text, "[~～〜]+", "ー")
            : Regex.Replace(Regex.Replace(text, @"[~～〜]+(?=\s*\w)", ", "), "[~～〜]+", "");
        // The voices read these Latin letters clearly in English only.
        if (language is "ja" or "ko")
            text = text.Replace("VRChat", language == "ja" ? "ブイアールチャット" : "브이알챗", StringComparison.OrdinalIgnoreCase);
        var clean = new StringBuilder(text.Length);
        foreach (var rune in text.ReplaceLineEndings("\n").EnumerateRunes())
        {
            var kind = Rune.GetUnicodeCategory(rune);
            if (rune.Value is '\n' or '+' or '=') clean.Append(rune);
            else if (rune.Value == 0xFE0F || kind == UnicodeCategory.Format) continue;
            else if (kind is UnicodeCategory.OtherSymbol or UnicodeCategory.ModifierSymbol or UnicodeCategory.MathSymbol
                     or UnicodeCategory.Control or UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned) clean.Append(' ');
            else clean.Append(rune);
        }
        return clean.ToString();
    }
}
