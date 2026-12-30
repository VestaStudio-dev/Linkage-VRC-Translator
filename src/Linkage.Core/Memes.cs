using System.Collections.Frozen;
using System.Text;
using System.Text.Json;

namespace VrcTranslator;

/// <summary>One built-in slang phrase, meme or catchphrase with its meaning and natural equivalents.</summary>
public sealed record Meme(
    string Lang,
    IReadOnlyList<string> Say,
    string Means,
    bool Ambiguous = false,
    string? Zh = null,
    string? En = null,
    string? Ja = null,
    string? Ko = null)
{
    /// <summary>Natural equivalent in <paramref name="language"/>, or null when none is listed.</summary>
    public string? Equivalent(string language) => language.ToLowerInvariant() switch
    {
        "zh" => Zh,
        "en" => En,
        "ja" => Ja,
        "ko" => Ko,
        _ => null,
    };
}

/// <summary>A meme matched in a sentence, with where it occurred.</summary>
public sealed record MemeMatch(Meme Entry, string Matched, int Start, int Length, bool Alone);

/// <summary>
/// Built-in list of internet slang, memes and VRChat catchphrases. Indexed lazily once per process so each
/// sentence can be searched in microseconds.
/// </summary>
public static class Memes
{
    /// <summary>Keeps per-sentence hints short and focused.</summary>
    public const int MaxPerSentence = 5;

    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    private static readonly Lazy<MemeIndex> Index = new(Load);

    // Interjections and discourse particles that do not turn a standalone ambiguous phrase into a normal sentence.
    private static readonly HashSet<char> ChineseFillers =
    [
        '嗯', '呃', '额', '啊', '哦', '喔', '噢', '呀', '哇', '哎', '诶', '唉',
        '嘛', '吧', '呢', '啦', '咯', '呗', '哈', '呐', '嘿', '喂', '哟', '呦',
    ];

    private static readonly HashSet<string> EnglishFillers = new(StringComparer.Ordinal)
    {
        "uh", "um", "umm", "uhh", "er", "erm", "ah", "ahh", "oh", "ohh",
        "hmm", "hm", "well", "yo", "hey", "bro", "dude", "man", "like", "haha", "hahaha",
    };

    // Ordered longest first so multi-kana fillers match before single-kana ones.
    private static readonly string[] JapaneseFillers =
    [
        "えーっと", "えっと", "えーと", "あのー", "うーん", "なんか", "えー", "あの", "まあ", "うん",
        "ああ", "あー", "おお", "おー", "わあ", "うわ", "いや", "ねえ", "なあ", "かも", "です", "だよ",
        "だね", "だわ", "やん", "じゃん", "あ", "お", "ね", "よ", "な", "わ", "さ", "ぞ", "ぜ", "か", "だ", "w",
    ];

    private static readonly string[] KoreanFillers =
    [
        "우와", "어휴", "하하", "ㅋㅋ", "ㅎㅎ", "음", "어", "아", "에", "오", "와", "야", "하", "요", "네", "냐", "임", "ㅋ", "ㅎ",
    ];

    /// <summary>Every entry loaded from the embedded list.</summary>
    public static IReadOnlyList<Meme> All => Index.Value.All;

    /// <summary>
    /// Finds memes in <paramref name="text"/> for <paramref name="language"/>: longest first, no overlaps,
    /// at most <see cref="MaxPerSentence"/>. Ambiguous words only match when they are the whole sentence
    /// (plus fillers and punctuation).
    /// </summary>
    public static IReadOnlyList<Meme> In(string text, string language) =>
        Find(text, language).Select(match => match.Entry).ToList();

    /// <param name="includeAmbiguous">When true, ambiguous words also match inside longer sentences (for cloud models with a caveat).</param>
    /// <param name="excludeLanguage">Target language to skip when <paramref name="language"/> is unknown, as in <see cref="OthersListener"/>.</param>
    internal static IReadOnlyList<MemeMatch> Find(
        string text, string language, bool includeAmbiguous = false, string? excludeLanguage = null)
    {
        if (string.IsNullOrWhiteSpace(text)) return [];
        var norm = Normalize(text);
        var index = Index.Value;

        var candidates = new List<MemeMatch>();
        string? preferred = null;
        if (Languages.IsKnown(language))
        {
            var code = Languages.SpokenForm(language.ToLowerInvariant());
            if (!index.Tries.TryGetValue(code, out var trie)) return [];
            Scan(trie, text, norm, includeAmbiguous, candidates);
        }
        else
        {
            var skip = string.IsNullOrEmpty(excludeLanguage) ? null : Languages.SpokenForm(excludeLanguage.ToLowerInvariant());
            preferred = PreferredLanguage(norm);
            foreach (var (code, trie) in index.Tries)
                if (code != skip) Scan(trie, text, norm, includeAmbiguous, candidates);
        }

        if (candidates.Count == 0) return [];
        // Longest first; on ties prefer non-ambiguous (or standalone) matches and the script's language.
        candidates.Sort((a, b) =>
        {
            var byLength = b.Length.CompareTo(a.Length);
            if (byLength != 0) return byLength;
            var byCertainty = (a.Entry.Ambiguous && !a.Alone).CompareTo(b.Entry.Ambiguous && !b.Alone);
            if (byCertainty != 0) return byCertainty;
            if (preferred != null)
            {
                var byLang = (b.Entry.Lang == preferred).CompareTo(a.Entry.Lang == preferred);
                if (byLang != 0) return byLang;
            }
            return a.Start.CompareTo(b.Start);
        });

        var picked = new List<MemeMatch>(Math.Min(candidates.Count, MaxPerSentence));
        foreach (var candidate in candidates)
        {
            if (picked.Count >= MaxPerSentence) break;
            if (picked.Any(other => Overlaps(other, candidate) || ReferenceEquals(other.Entry, candidate.Entry))) continue;
            picked.Add(candidate);
        }
        return picked;
    }

    /// <summary>Drops matches already covered by the player's own glossary.</summary>
    internal static List<MemeMatch> WithoutGlossary(
        IReadOnlyList<MemeMatch> matches, string text, IReadOnlyDictionary<string, string> glossary)
    {
        if (matches.Count == 0 || glossary.Count == 0) return [.. matches];
        var norm = Normalize(text);
        var keys = new HashSet<string>(glossary.Keys.Where(key => key.Length > 0).Select(Normalize), StringComparer.Ordinal);
        var spans = new List<(int Start, int End)>();
        foreach (var key in keys)
            for (var at = norm.IndexOf(key, StringComparison.Ordinal); at >= 0; at = norm.IndexOf(key, at + 1, StringComparison.Ordinal))
                if (FitsBoundaries(norm, at, at + key.Length)) spans.Add((at, at + key.Length));

        return matches.Where(match =>
            !match.Entry.Say.Any(form => keys.Contains(Normalize(form))) &&
            !spans.Any(span => span.Start <= match.Start && span.End >= match.Start + match.Length)).ToList();
    }

    /// <summary>
    /// Appends a short per-sentence hint for cloud models when slang occurs in <paramref name="text"/>.
    /// Kept on the last message rather than the system prompt so prompt caching stays intact.
    /// </summary>
    internal static string Decorate(string text, string from, string to, IReadOnlyDictionary<string, string> glossary)
    {
        var exclude = Languages.IsKnown(from) ? null : to;
        var matches = WithoutGlossary(Find(text, from, includeAmbiguous: true, excludeLanguage: exclude), text, glossary);
        if (matches.Count == 0) return text;

        var targetName = Languages.EnglishName(to);
        var hint = new StringBuilder(text);
        hint.Append("\n\n[Slang hints — translate the meaning in that spirit, not word by word; omit this note from the translation:");
        foreach (var match in matches)
        {
            hint.Append("\n- ").Append(match.Matched).Append(": ").Append(match.Entry.Means);
            if (match.Entry.Equivalent(to) is { Length: > 0 } equivalent)
                hint.Append(" (natural ").Append(targetName).Append(": \"").Append(equivalent).Append("\")");
            if (match.Entry.Ambiguous) hint.Append(" — only if it is meant as slang here");
        }
        hint.Append(']');
        return hint.ToString();
    }

    /// <summary>Normalizes case, full-width ASCII and curly apostrophes while keeping exact character positions.</summary>
    internal static string Normalize(string text) => string.Create(text.Length, text, static (dst, src) =>
    {
        for (var i = 0; i < src.Length; i++) dst[i] = NormalizeChar(src[i]);
    });

    private static char NormalizeChar(char c)
    {
        if (c is >= 'A' and <= 'Z') return (char)(c + ('a' - 'A'));
        if (c is >= '\uFF01' and <= '\uFF5E')
        {
            var ascii = (char)(c - 0xFEE0);
            return ascii is >= 'A' and <= 'Z' ? (char)(ascii + ('a' - 'A')) : ascii;
        }
        return c is '’' or '‘' ? '\'' : c;
    }

    private static void Scan(Trie trie, string text, string norm, bool includeAmbiguous, List<MemeMatch> results)
    {
        for (var start = 0; start < norm.Length; start++)
        {
            // A Latin word cannot begin in the middle of another Latin word.
            if (Continues(norm, start - 1, start)) continue;
            if (!trie.Root.TryGetValue(norm[start], out var node)) continue;

            for (var end = start + 1; ; end++)
            {
                if (node.Entry != null && FitsBoundaries(norm, start, end))
                {
                    var alone = IsAlone(norm, start, end, node.Entry.Lang);
                    if (!node.Entry.Ambiguous || alone || includeAmbiguous)
                        results.Add(new MemeMatch(node.Entry, text[start..end], start, end - start, alone));
                }
                if (end >= norm.Length || !node.TryGetChild(norm[end], out node)) break;
            }
        }
    }

    private static bool Overlaps(MemeMatch a, MemeMatch b) =>
        a.Start < b.Start + b.Length && b.Start < a.Start + a.Length;

    private static bool FitsBoundaries(string norm, int start, int end)
    {
        if (Continues(norm, start - 1, start) || Continues(norm, end, end - 1)) return false;
        // Avoid matching Japanese "www" inside a web address such as "www.example.com".
        if (AllChar(norm, start, end, 'w') && end + 1 < norm.Length && norm[end] == '.' && IsLatin(norm[end + 1])) return false;
        // Avoid matching numbers inside decimals such as "6.5" or "1.6".
        if (AllDigits(norm, start, end))
        {
            if (start >= 2 && norm[start - 1] == '.' && char.IsAsciiDigit(norm[start - 2])) return false;
            if (end + 1 < norm.Length && norm[end] == '.' && char.IsAsciiDigit(norm[end + 1])) return false;
        }
        return true;
    }

    private static bool Continues(string text, int outside, int inside)
    {
        if (outside < 0 || outside >= text.Length || !IsLatin(text[inside])) return false;
        if (IsLatin(text[outside])) return true;
        // Keep contractions intact so a letter on one side of an apostrophe is not matched alone.
        if (text[outside] == '\'')
        {
            var beyond = outside < inside ? outside - 1 : outside + 1;
            return beyond >= 0 && beyond < text.Length && IsLatin(text[beyond]);
        }
        return false;
    }

    private static bool IsLatin(char c) => char.IsLetterOrDigit(c) && c < 'ɐ';

    private static bool AllChar(string text, int start, int end, char expected)
    {
        for (var i = start; i < end; i++) if (text[i] != expected) return false;
        return true;
    }

    private static bool AllDigits(string text, int start, int end)
    {
        for (var i = start; i < end; i++) if (!char.IsAsciiDigit(text[i])) return false;
        return true;
    }

    private static bool IsAlone(string norm, int start, int end, string lang) =>
        IsOnlyFillers(norm.AsSpan(0, start), lang) && IsOnlyFillers(norm.AsSpan(end), lang);

    private static bool IsOnlyFillers(ReadOnlySpan<char> span, string lang)
    {
        var i = 0;
        while (i < span.Length)
        {
            var c = span[i];
            if (char.IsWhiteSpace(c) || char.IsPunctuation(c) || char.IsSymbol(c))
            {
                i++;
                continue;
            }
            if (lang == "zh" && ChineseFillers.Contains(c))
            {
                i++;
                continue;
            }
            if (lang == "en" && IsLatin(c))
            {
                var start = i;
                while (i < span.Length && (IsLatin(span[i]) || span[i] == '\'')) i++;
                if (EnglishFillers.GetAlternateLookup<ReadOnlySpan<char>>().Contains(span[start..i])) continue;
                return false;
            }
            if (lang == "ja" && TryMatchPrefix(span[i..], JapaneseFillers, out var jaLength))
            {
                i += jaLength;
                continue;
            }
            if (lang == "ko" && TryMatchPrefix(span[i..], KoreanFillers, out var koLength))
            {
                i += koLength;
                continue;
            }
            return false;
        }
        return true;
    }

    private static bool TryMatchPrefix(ReadOnlySpan<char> span, string[] fillers, out int length)
    {
        foreach (var filler in fillers)
            if (span.StartsWith(filler, StringComparison.Ordinal))
            {
                length = filler.Length;
                return true;
            }
        length = 0;
        return false;
    }

    /// <summary>Script cue used only to break ties when the source language is unknown.</summary>
    private static string PreferredLanguage(string text)
    {
        var hasHan = false;
        foreach (var c in text)
        {
            if (c is >= 'ぁ' and <= 'ヿ') return "ja";
            if (c is >= '가' and <= '힣' or >= 'ㄱ' and <= 'ㅎ' or >= 'ㅏ' and <= 'ㅣ') return "ko";
            if (c is >= '\u3400' and <= '\u9FFF') hasHan = true;
        }
        return hasHan ? "zh" : "en";
    }

    // ---- Lazy index ----

    private static MemeIndex Load()
    {
        using var stream = typeof(Memes).Assembly.GetManifestResourceStream("memes.json")!;
        var entries = JsonSerializer.Deserialize<List<Meme>>(stream, JsonOptions)!;
        var builders = new Dictionary<string, Dictionary<char, NodeBuilder>>(StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            if (!builders.TryGetValue(entry.Lang, out var root)) builders[entry.Lang] = root = [];
            foreach (var form in entry.Say)
            {
                var norm = Normalize(form);
                if (norm.Length == 0) continue;
                if (!root.TryGetValue(norm[0], out var node)) root[norm[0]] = node = new NodeBuilder();
                for (var i = 1; i < norm.Length; i++) node = node.GetOrAdd(norm[i]);
                node.Entry = entry;
            }
        }
        var tries = builders.ToFrozenDictionary(
            pair => pair.Key,
            pair => new Trie(pair.Value.ToFrozenDictionary(child => child.Key, child => child.Value.Freeze())));
        return new MemeIndex(entries, tries);
    }

    private sealed record MemeIndex(IReadOnlyList<Meme> All, FrozenDictionary<string, Trie> Tries);

    private sealed record Trie(FrozenDictionary<char, Node> Root);

    private sealed class NodeBuilder
    {
        public Meme? Entry;
        private Dictionary<char, NodeBuilder>? _children;

        public NodeBuilder GetOrAdd(char c)
        {
            _children ??= [];
            if (!_children.TryGetValue(c, out var child)) _children[c] = child = new NodeBuilder();
            return child;
        }

        public Node Freeze()
        {
            if (_children == null) return new Node(Entry, [], null);
            // Most inner nodes have only a handful of children, where a small sorted array beats a hash table.
            if (_children.Count <= 8)
                return new Node(Entry, _children.Select(pair => (pair.Key, pair.Value.Freeze())).ToArray(), null);
            return new Node(Entry, [], _children.ToFrozenDictionary(pair => pair.Key, pair => pair.Value.Freeze()));
        }
    }

    private sealed class Node(Meme? entry, (char Key, Node Child)[] small, FrozenDictionary<char, Node>? large)
    {
        public Meme? Entry { get; } = entry;

        public bool TryGetChild(char c, out Node child)
        {
            if (large != null) return large.TryGetValue(c, out child!);
            foreach (var (key, value) in small)
                if (key == c)
                {
                    child = value;
                    return true;
                }
            child = null!;
            return false;
        }
    }
}
