using System.Globalization;
using System.Text.RegularExpressions;

namespace VrcTranslator;

/// <summary>The player's own decoration around the text in the chatbox.</summary>
public static partial class ChatboxFrame
{
    public const string Translation = "{译文}";
    public const string Original = "{原文}";
    public const string Emoji = "{表情}";
    public const string Time = "{时间}";
    public const string Song = "{歌名}";
    public const string HeartRate = "{心率}";

    public const string Default = "{译文} {表情}\n{原文}";

    /// <summary>VRChat shows no more lines than this.</summary>
    public const int MaxLines = 9;

    public static readonly IReadOnlyList<(string Name, string Template)> Presets =
    [
        ("简单", Default),
        ("爱心", "♡ {译文} ♡ {表情}\n{原文}"),
        ("星星", "☆ {译文} ☆ {表情}\n{原文}"),
        ("音符", "♪ {译文} ♪ {表情}\n{原文}"),
        ("花边", "✿ ─── ✿ ─── ✿\n{译文} {表情}\n{原文}\n✿ ─── ✿ ─── ✿"),
        ("括号", "【 {译文} 】{表情}\n{原文}"),
    ];

    public static readonly IReadOnlyList<(string Name, string Template)> IdlePresets =
    [
        ("不显示", ""),
        ("正在听的歌", "♪ {歌名}"),
        ("时间", "{时间}"),
        ("歌和时间", "♪ {歌名}\n{时间}"),
        ("心率", "♡ {心率}"),
        ("我不说话", "我在用翻译器打字和说话\nI'm using a translator, talk to me!"),
    ];

    /// <summary>Adds a line for the original text when a template has none yet, so turning clean mode off shows it.</summary>
    public static string WithOriginal(string template)
    {
        var stored = Placeholders.ToStored(template).ReplaceLineEndings("\n");
        if (stored.Contains(Original)) return stored;
        return string.IsNullOrWhiteSpace(stored) ? Default : $"{stored.TrimEnd('\n')}\n{Original}";
    }

    /// <summary>Whether an idle template includes the current song (in any interface language).</summary>
    public static bool ShowsSong(string idle) => Placeholders.ToStored(idle).Contains(Song);

    /// <summary>Adds a song line to an idle template, or takes out every line with the song placeholder.</summary>
    public static string WithSong(string idle, bool show)
    {
        var stored = Placeholders.ToStored(idle).ReplaceLineEndings("\n");
        if (show)
        {
            if (stored.Contains(Song)) return stored.Trim();
            var trimmed = stored.Trim();
            return trimmed.Length == 0 ? $"♪ {Song}" : $"♪ {Song}\n{trimmed}";
        }
        if (!stored.Contains(Song)) return stored.Trim();
        return string.Join('\n', stored.Split('\n').Where(line => !line.Contains(Song))).Trim();
    }

    /// <summary>Puts the song above a frame that has no place of its own for it, in the words the player chose for quiet moments.</summary>
    public static string WithSongAbove(string frame, string idle)
    {
        if (frame.Contains(Song) || !frame.Contains(Translation)) return frame;
        return idle.ReplaceLineEndings("\n").Split('\n').FirstOrDefault(line => line.Contains(Song)) is { } line ? $"{line}\n{frame}" : frame;
    }

    /// <summary>
    /// The song from its whole name down to nothing, for when what is said needs the room. It never takes more than
    /// one line, because Chinese or Japanese text runs out of lines long before it runs out of characters.
    /// </summary>
    private static IEnumerable<string> ShorterSongs(string template, string song)
    {
        if (song.Length > 0 && template.Split('\n').FirstOrDefault(line => line.Contains(Song)) is { } line)
        {
            if (IsOneLine(song)) yield return song;
            var title = song.LastIndexOf(" – ", StringComparison.Ordinal) is > 0 and var end ? song[..end] : song;
            if (!IsOneLine(title)) yield return Cut(title);
            else if (title != song) yield return title;

            bool IsOneLine(string text) => CountLines(line.Replace(Song, text)) == 1;

            string Cut(string text)
            {
                var parts = StringInfo.ParseCombiningCharacters(text);
                for (var i = parts.Length - 1; i > 0; i--)
                    if (text[..parts[i]].TrimEnd() + "…" is var cut && IsOneLine(cut)) return cut;
                return "";
            }
        }
        yield return "";
    }

    /// <summary>Leaves out the line about the song, or only its name where something that was said is in the same line.</summary>
    private static string WithoutSong(string template) => !template.Contains(Song) ? template
        : string.Join('\n', template.Split('\n')
            .Where(line => !line.Contains(Song) || new[] { Translation, Original, Emoji }.Any(line.Contains))
            .Select(line => Strip(line, Song)));

    /// <summary>Text for quiet moments. Lines about a song are left out while none is playing.</summary>
    public static string FillIdle(string template, string song, string heartRate = "") => Shorten(string.Join('\n', FillHeartRate(template, heartRate).ReplaceLineEndings("\n").Split('\n')
        .Where(line => song.Length > 0 || !line.Contains(Song))
        .Select(line => FillTime(line).Replace(Song, song).Trim()).Take(MaxLines)), Chatbox.MaxLength).Trim();

    private static string FillTime(string line) => line.Replace(Time, DateTime.Now.ToString("HH:mm"));

    /// <summary>Without a heart rate, also takes out what stands around it, so that no lonely symbol or unit is left.</summary>
    private static string FillHeartRate(string template, string heartRate)
    {
        if (heartRate.Length > 0 || !template.Contains(HeartRate)) return template.Replace(HeartRate, heartRate);
        return string.Join('\n', template.ReplaceLineEndings("\n").Split('\n')
            .Where(line => !line.Contains(HeartRate) || new[] { Translation, Original, Emoji, Time, Song }.Any(line.Contains))
            .Select(line => Regex.Replace(line, @"[^\s{}]*" + Regex.Escape(HeartRate) + @"[^\s{}]*", "")));
    }

    private const string OpenBrackets = "([（［【「『<〈《〔\"“'‘";
    private const string CloseBrackets = ")]）］】」』>〉》〕\"”'’";
    private const string AsymmetricOpen = "([（［【「『<〈《〔";
    private const string AsymmetricClose = ")]）］】」』>〉》〕";
    private const string Separators = "=|/-—–·•・:：,，、→←～~｜／";

    /// <summary>Leaves out the original text and any brackets or separators that only stood around it.</summary>
    private static string WithoutOriginal(string template)
    {
        if (!template.Contains(Original)) return template;
        return string.Join('\n', template.ReplaceLineEndings("\n").Split('\n')
            .Where(line => !line.Contains(Original) || new[] { Translation, Emoji, Time, Song, HeartRate }.Any(line.Contains))
            .Select(line => Strip(line, Original)));
    }

    private static string Strip(string line, string placeholder)
    {
        while (line.IndexOf(placeholder, StringComparison.Ordinal) is >= 0 and var start)
        {
            var end = start + placeholder.Length;
            // Take symbols attached directly to the placeholder, then any matching brackets around them.
            while (start > 0 && IsAttached(line[start - 1])) start--;
            while (end < line.Length && IsAttached(line[end])) end++;
            while (true)
            {
                var left = SkipSpacesLeft(line, start);
                var right = SkipSpacesRight(line, end);
                if (left <= 0 || right >= line.Length || !IsBracketPair(line[left - 1], line[right])) break;
                (start, end) = (left - 1, right + 1);
            }

            if (FindSeparatorLeft(line, start) is { } beforeSeparator) start = beforeSeparator;
            else if (FindSeparatorRight(line, end) is { } afterSeparator) end = afterSeparator;

            var (before, after) = (line[..start], line[end..]);
            if (before.Length > 0 && after.Length > 0)
            {
                if (IsSpace(before[^1]) && IsSpace(after[0]))
                    (before, after) = (TrimEndSpaces(before), " " + TrimStartSpaces(after));
                else if (IsSpace(before[^1]) && AsymmetricClose.Contains(after[0]))
                    before = TrimEndSpaces(before);
                else if (IsSpace(after[0]) && AsymmetricOpen.Contains(before[^1]))
                    after = TrimStartSpaces(after);
            }
            line = before + after;
        }
        return line;
    }

    private static bool IsSpace(char c) => c is ' ' or '\t' or '　';

    private static bool IsAttached(char c) =>
        !IsSpace(c) && c is not ('{' or '}') && !OpenBrackets.Contains(c) && !CloseBrackets.Contains(c);

    private static bool IsBracketPair(char open, char close)
    {
        var index = OpenBrackets.IndexOf(open);
        return index >= 0 && CloseBrackets[index] == close;
    }

    private static int SkipSpacesLeft(string text, int index)
    {
        while (index > 0 && IsSpace(text[index - 1])) index--;
        return index;
    }

    private static int SkipSpacesRight(string text, int index)
    {
        while (index < text.Length && IsSpace(text[index])) index++;
        return index;
    }

    private static string TrimEndSpaces(string text) => text[..SkipSpacesLeft(text, text.Length)];
    private static string TrimStartSpaces(string text) => text[SkipSpacesRight(text, 0)..];

    private static int? FindSeparatorLeft(string line, int start)
    {
        var end = SkipSpacesLeft(line, start);
        var begin = end;
        while (begin > 0 && Separators.Contains(line[begin - 1])) begin--;
        if (begin == end) return null;
        if (begin > 0 && !IsSpace(line[begin - 1]) && line[begin - 1] != '}'
            && !OpenBrackets.Contains(line[begin - 1]) && !CloseBrackets.Contains(line[begin - 1]))
            return null;
        return SkipSpacesLeft(line, begin);
    }

    private static int? FindSeparatorRight(string line, int end)
    {
        var begin = SkipSpacesRight(line, end);
        var stop = begin;
        while (stop < line.Length && Separators.Contains(line[stop])) stop++;
        if (stop == begin) return null;
        if (stop < line.Length && !IsSpace(line[stop]) && line[stop] != '{'
            && !CloseBrackets.Contains(line[stop]) && !OpenBrackets.Contains(line[stop]))
            return null;
        return SkipSpacesRight(line, stop);
    }

    private static string Shorten(string text, int limit) => text.Length <= limit ? text : text[..FindCut(text, limit)];

    /// <summary>
    /// Lays the text out in as many chatbox pages as it needs, each decorated and within the limit. Where not everything
    /// fits, the song goes first, then the original. The translation always stays, and the song never costs it a page.
    /// </summary>
    public static IReadOnlyList<string> Layout(string template, string translation, string original, string emoji, int limit, string heartRate = "", bool clean = false, string song = "")
    {
        translation = translation.Trim();
        if (translation.Length == 0) return [];
        original = clean ? "" : original.Trim();
        template = template.ReplaceLineEndings("\n");
        // A frame that lost its placeholder would show the same decoration for every sentence.
        if (!template.Contains(Translation)) template = Default;

        var songs = ShorterSongs(template, song).ToList();
        if (original.Length > 0)
            foreach (var name in songs)
                if (Fill(Prepare(template, name), translation, original, emoji, name) is var full && Fits(full)) return [full];

        // The translation matters more than the original, and the original more than nothing.
        var withoutOriginal = WithoutOriginal(template);
        // Too much decoration: drop it instead of cutting the text into scraps.
        if (FindPages("") is not { } fewest) return Split(translation, limit, page => page).ToList();
        foreach (var name in songs)
            if (name.Length > 0 && FindPages(name) is { } pages && pages.Count <= fewest.Count) return pages.ConvertAll(page => Decorate(page, name));
        // Then the song is only on the pages that have room for it.
        return fewest.ConvertAll(page => songs.Select(name => Decorate(page, name)).First(Fits));

        List<string>? FindPages(string name)
        {
            var room = limit - (Decorate("x", name).Length - 1);
            var start = translation[..Math.Min(translation.Length, limit / 3)];
            if (room < start.Length || CountLines(Decorate(start, name)) > MaxLines) return null;
            var pages = Split(translation, room, page => Decorate(page, name)).ToList();
            return pages.TrueForAll(page => Fits(Decorate(page, name))) ? pages : null;
        }

        string Decorate(string page, string name) => Fill(Prepare(withoutOriginal, name), page, "", emoji, name);
        string Prepare(string frame, string name) => FillHeartRate(name.Length > 0 ? frame : WithoutSong(frame), heartRate);
        bool Fits(string page) => page.Length <= limit && CountLines(page) <= MaxLines;
    }

    /// <summary>
    /// How many lines VRChat makes of a text. It also starts one where the width ends: after 15 Japanese or 16 Korean
    /// characters or 24 times the letter A, as measured in the game (https://github.com/misyaguziya/VRCT/issues/20).
    /// With the widths these have in a font, a line is about 15.5 times as wide as a Japanese character. All other
    /// characters count a little less than the average of English, so that nothing is cut that fits.
    /// </summary>
    public static int CountLines(string text)
    {
        const int lineWidth = 1560, wide = 100, korean = 92, other = 40;
        var (lines, used, word) = (0, 0, 0);
        foreach (var line in RightToLeft.ForChatbox(text).Split('\n'))
        {
            (lines, used, word) = (lines + 1, 0, 0);
            for (var i = 0; i < line.Length; i += StringInfo.GetNextTextElementLength(line.AsSpan(i)))
            {
                var isWide = IsWide(line[i]);
                if (isWide || line[i] == ' ') Place();
                // A space at the end of a line never moves to the next one.
                if (line[i] == ' ') used += other;
                else word += !isWide ? other : line[i] is >= '\uAC00' and <= '\uD7A3' ? korean : wide;
                if (isWide || line[i] == '-') Place();
            }
            Place();
        }
        return lines;

        void Place()
        {
            if (word == 0) return;
            if (used > 0 && used + word > lineWidth) (lines, used) = (lines + 1, 0);
            // A word that is wider than a line is cut.
            for (used += word; used > lineWidth; used -= lineWidth) lines++;
            word = 0;
        }
    }

    /// <summary>East Asian characters and emoji. A line can end before and after each of them.</summary>
    private static bool IsWide(char c) => char.IsSurrogate(c) || c is (>= '\u2E80' and <= '\uD7FF') or (>= '\uF900' and <= '\uFAFF')
        or (>= '\uFE30' and <= '\uFE4F') or (>= '\uFF01' and <= '\uFF60');

    private static string Fill(string template, string translation, string original, string emoji, string song) =>
        string.Join('\n', template.ReplaceLineEndings("\n").Split('\n')
            .Select(line => KeepFacesWhole(FillTime(line).Replace(Song, song).Replace(Emoji, emoji).Replace(Original, original).Replace(Translation, translation).Trim()))
            .Where(line => line.Length > 0));

    /// <summary>
    /// VRChat starts a new line after any East Asian character, also in the middle of a face such as (・ω・). Its symbols
    /// are replaced by those that look the same and are not East Asian. The length stays the same.
    /// </summary>
    public static string KeepFacesWhole(string text) => Face().Replace(text, face =>
        // Words in brackets are not a face. Greek and Cyrillic letters are mouths.
        face.Value.Any(c => char.IsLetterOrDigit(c) && c is not (>= '\u0370' and <= '\u052F')) ? face.Value : string.Concat(face.Value.Select(c => c switch
        {
            '・' or '･' => '•',
            '｡' => '.',
            '￣' => '¯',
            // This one would become a hyphen, after which a line can end too.
            '－' => c,
            >= '！' and <= '～' => (char)(c - '！' + '!'),
            _ => c,
        })));

    [GeneratedRegex(@"[(（][^()（）\s]{2,12}[)）]")]
    private static partial Regex Face();

    private static IEnumerable<string> Split(string text, int limit, Func<string, string> decorate)
    {
        while (FindRoom() is var room && room < text.Length)
        {
            var cut = FindCut(text, room);
            yield return text[..cut].TrimEnd();
            text = text[cut..].TrimStart();
        }
        if (text.Length > 0) yield return text;

        // Wide characters run out of lines before they run out of characters.
        int FindRoom()
        {
            var room = Math.Min(text.Length, limit);
            while (room > 1 && CountLines(decorate(text[..room])) > MaxLines) room--;
            return room;
        }
    }

    /// <summary>Prefers to break at a line break, then after a sentence, then after a word, and never inside a character.</summary>
    private static int FindCut(string text, int limit)
    {
        if (limit > 0 && text[limit] == '\n') return limit;
        foreach (var marks in new[] { "\n", "。！？；.!?;", " ，、," })
            for (var i = limit - 1; i >= limit / 2; i--)
                // A dot or comma directly followed by more text may be inside a number such as 3.5.
                if (marks.Contains(text[i]) && (text[i] is not ('.' or ',') || char.IsWhiteSpace(text[i + 1])))
                    return i + 1;
        // What looks like one character can be made of several, such as a thumb and its skin color.
        var end = 0;
        while (StringInfo.GetNextTextElementLength(text.AsSpan(end)) is var length && end + length <= limit) end += length;
        return end > 0 ? end : limit;
    }
}
