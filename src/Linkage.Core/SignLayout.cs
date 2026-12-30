using System.Text;
using System.Text.RegularExpressions;

namespace VrcTranslator;

/// <summary>
/// Turns what the recognizers found in a picture of the game into a few pieces of text worth translating:
/// picks the recognizer that fits each spot, joins lines that belong together and leaves out the rest.
/// </summary>
public static partial class SignLayout
{
    /// <summary>Enough for a whole board of rules, and still a quick answer that costs next to nothing.</summary>
    public const int MaxSigns = 40, MaxLetters = 2500;

    private sealed record Piece(string Text, Box Place, float Height, double Score);

    /// <summary>VRChat allows 15 letters; a few more in case some are found twice.</summary>
    private const int LongestName = 18;

    /// <summary>What VRChat itself writes under the names of players.</summary>
    private static readonly HashSet<string> Ranks = new(StringComparer.OrdinalIgnoreCase)
        { "Visitor", "New User", "User", "Known User", "Trusted User", "Friend", "Friends", "Nuisance", "VRChat Team" };

    /// <param name="readings">The lines that each recognizer found, with its language such as "ja" or "zh-Hans-CN".</param>
    /// <param name="own">The player's own language, which needs no translation.</param>
    /// <returns>The most noticeable board first, each in the order in which people read.</returns>
    public static IReadOnlyList<string> Read(IEnumerable<(string Language, IReadOnlyList<FoundLine> Lines)> readings, int width, int height, string own)
    {
        var lines = PickBest(readings).Where(piece => IsWorthReading(piece) && !IsOwnLanguage(piece.Text, own) && !IsCutOff(piece, height));
        var boards = Group(JoinLines(lines)).OrderByDescending(board => board.Max(paragraph => paragraph.Lines.Max(line => Importance(line, width, height))));
        return Limit(boards.SelectMany(board => board.Select(paragraph => paragraph.Text)));
    }

    // ---- Lines ----

    /// <summary>Two signs that happen to be at the same height are found as one line with a wide gap.</summary>
    private static IEnumerable<Piece> Split(FoundLine line, string language)
    {
        if (line.Words.Count == 0) yield break;
        // The median, because marks and dots are far smaller than the letters around them.
        var height = line.Words.Select(word => word.Place.Height).Order().ElementAt(line.Words.Count / 2);
        var text = new StringBuilder();
        var place = default(Box);
        foreach (var word in line.Words)
        {
            var gap = word.Place.X - place.Right;
            if (text.Length > 0 && gap > height * 4)
            {
                yield return ToPiece(text.ToString(), place, height, language);
                text.Clear();
            }
            // Windows splits words in the middle and puts gaps between Chinese characters, so only the distance counts.
            // The program's own model sees the spaces itself.
            var needed = text.Length > 0 && IsCjk(text[^1]) && IsCjk(word.Text.FirstOrDefault()) ? 0.9f : language == SignLanguages.Own ? float.MinValue : 0.2f;
            if (text.Length > 0 && gap > height * needed) text.Append(' ');
            place = text.Length == 0 ? word.Place : place.Join(word.Place);
            text.Append(word.Text);
        }
        yield return ToPiece(text.ToString(), place, height, language);
    }

    private static Piece ToPiece(string text, Box place, float height, string language)
    {
        text = Tidy(text);
        return new Piece(text, place, height, Score(text, language));
    }

    /// <summary>Repairs what recognizers often mix up inside words with Latin letters.</summary>
    public static string Tidy(string text)
    {
        // Marks as wide as a Chinese character belong into Chinese and Japanese text only.
        if (!text.Any(letter => Kind(letter) is Script.Han or Script.Kana))
            text = string.Concat(text.Select(letter => letter is >= '\uff01' and <= '\uff5e' ? (char)(letter - 0xfee0) : letter));
        text = LettersWithZero().Replace(text, word =>
        {
            var small = word.Value.Any(char.IsLower);
            return string.Concat(word.Value.Select((letter, i) => letter is not ('0' or 'O') ? letter : small && i > 0 ? 'o' : 'O'));
        });
        text = LoneHan().Replace(CapitalInside().Replace(text, "l"), " ").Trim();
        text = NoSpace().Replace(text, " ");
        // The numbers of a table say nothing without their columns.
        return Percentages().Replace(text, "");
    }

    /// <summary>Of several readings of the same spot, keeps the one with the most real letters.</summary>
    private static List<Piece> PickBest(IEnumerable<(string Language, IReadOnlyList<FoundLine> Lines)> readings)
    {
        var pieces = readings.SelectMany(reading => reading.Lines.SelectMany(line => Split(line, reading.Language)));
        var best = new List<Piece>();
        // When equal, the one that found the spaces between the words.
        foreach (var piece in pieces.OrderByDescending(piece => piece.Score).ThenBy(piece => piece.Text.Split(' ').Max(word => word.Length) > LongestName))
            if (best.TrueForAll(other => Overlap(piece.Place, other.Place) < 0.3)) best.Add(piece);
        return best;
    }

    /// <summary>
    /// A recognizer never says how sure it is. But given a language it does not know it finds fewer characters,
    /// and rare ones and odd marks among them: "환영합니다" becomes "献凵[卜！" in Chinese.
    /// </summary>
    public static double Score(string text, string language)
    {
        double score = 0;
        foreach (var letter in text)
            score += Kind(letter) switch
            {
                // Hardly ever found where there are none, so they count more.
                Script.Kana or Script.Hangul => 2.5,
                Script.Han => IsCommon(letter) ? 2 : -1,
                // Other alphabets are read as Latin letters that look alike, and the other way round.
                Script.Other when letter is >= '\u0370' and <= '\u06ff' => LikeLatin.Contains(letter) ? 0.5 : 3,
                Script.Other => 1,
                _ => IsOdd(letter) ? -2 : 0,
            };
        if (score <= 0) return score;
        // Every recognizer reads Latin letters, but those made for them do it best. Characters that Chinese and
        // Japanese share are only a tie.
        if (!text.Any(IsCjk)) return language[..2] is "zh" or "ja" or "ko" ? score : score * 1.2;
        return language.StartsWith("zh") ? score * 1.05 : score;
    }

    private static bool IsWorthReading(Piece piece)
    {
        var letters = piece.Text.Count(char.IsLetter);
        var marks = piece.Text.Count(letter => !char.IsWhiteSpace(letter));
        // A single letter is mostly a pattern on a wall, but "3階" is a sign.
        if (letters < 2 && !(marks > 1 && piece.Text.Any(letter => Kind(letter) == Script.Han)) || letters < marks * 0.5 || piece.Score < letters * 0.5) return false;
        // Names of players: ranks, and single words such as "xX_Fox_Xx", "Neko42" or "SnowFox".
        return !Ranks.Contains(piece.Text) && !(piece.Text.Length <= LongestName && NameOfPlayer().IsMatch(piece.Text));
    }

    /// <summary>Half of the letters are outside of the picture, and what is left only looks like others.</summary>
    private static bool IsCutOff(Piece piece, int height) => piece.Place.Y < 2 || piece.Place.Bottom > height - 2;

    private static bool IsOwnLanguage(string text, string own)
    {
        int Count(params Script[] scripts) => text.Count(letter => scripts.Contains(Kind(letter)));
        var letters = text.Count(char.IsLetter);
        return Languages.SpokenForm(own) switch
        {
            "zh" or "yue" => Count(Script.Kana, Script.Hangul) == 0 && Count(Script.Han) * 2 > letters,
            "ja" => Count(Script.Kana) * 5 > letters,
            "ko" => Count(Script.Hangul) * 2 > letters,
            // Languages with the same letters are told apart by the translation, which then equals the original.
            _ => false,
        };
    }

    // ---- Signs ----

    /// <summary>Large letters and those in the middle, where the player is looking, matter most.</summary>
    private static double Importance(Piece line, int width, int height)
    {
        var x = (line.Place.X + line.Place.Width / 2) / width - 0.5;
        var y = (line.Place.Y + line.Place.Height / 2) / height - 0.5;
        return line.Height * (1.5 - Math.Min(1, 2 * Math.Sqrt(x * x + y * y)));
    }

    /// <summary>
    /// Joins the lines that a longer text was broken into, each below the last one of its column. Entries of a list
    /// and paragraphs with some space between them stay apart.
    /// </summary>
    private static List<Paragraph> JoinLines(IEnumerable<Piece> lines)
    {
        var paragraphs = new List<Paragraph>();
        foreach (var line in lines.OrderBy(line => line.Place.Y))
        {
            var isEntry = false;
            if (paragraphs.Find(paragraph => GoesOn(paragraph, line, ref isEntry)) is { } above) above.Add(line);
            else paragraphs.Add(new Paragraph(line) { IsEntry = isEntry });
        }
        return paragraphs;
    }

    /// <param name="isEntry">Whether the line is the next entry of a list, although it does not go on.</param>
    private static bool GoesOn(Paragraph paragraph, Piece line, ref bool isEntry)
    {
        var above = paragraph.Last;
        if (!IsBelow(above, line, distance: 0.8f, similar: 1.35f)) return false;
        if (StartOfEntry().IsMatch(line.Text) || Arrow().IsMatch(line.Text) || Arrow().IsMatch(above.Text)) return false;
        // More space than between the lines before.
        if (paragraph.Gap is { } gap && Gap(above, line) - gap > line.Height * 0.3f) return false;

        // Where the next word would still have fitted, somebody began a new line on purpose.
        var firstWord = line.Text.Split(' ')[0];
        var widthOfLetter = line.Place.Width / line.Text.Length;
        var room = Math.Max(paragraph.Place.Width, line.Place.Width) - above.Place.Width - widthOfLetter * (firstWord.Length + 2);
        var hasRoom = room > 0 && !IsCjk(line.Text[0]);
        if (hasRoom && EndOfSentence().IsMatch(above.Text)) return false;
        isEntry = (hasRoom || paragraph.IsEntry) && char.IsUpper(line.Text[0]) && line.Text.Any(char.IsLower);
        return !isEntry;
    }

    /// <summary>Puts what is on the same board together, each in the order in which people read.</summary>
    private static List<List<Paragraph>> Group(List<Paragraph> paragraphs)
    {
        var (groups, waiting) = (new List<List<Paragraph>>(), paragraphs.ToList());
        while (waiting.Count > 0)
        {
            var group = new List<Paragraph> { waiting[0] };
            waiting.RemoveAt(0);
            for (var i = 0; i < group.Count; i++)
            {
                var near = waiting.FindAll(other => AreNear(group[i], other));
                group.AddRange(near);
                waiting.RemoveAll(near.Contains);
            }
            groups.Add(InReadingOrder(group));
        }
        return groups;
    }

    private static bool AreNear(Paragraph a, Paragraph b)
    {
        var (above, below) = a.Place.Y <= b.Place.Y ? (a, b) : (b, a);
        if (IsBelow(above.Last, below.First, distance: 4, similar: 2.2f)) return true;
        // A label and what it stands for.
        var (left, right) = a.Place.X <= b.Place.X ? (a, b) : (b, a);
        var (small, large) = (Math.Min(a.Height, b.Height), Math.Max(a.Height, b.Height));
        return large <= small * 2.2f && right.Place.X - left.Place.Right <= large * 4
               && Math.Min(a.Place.Bottom, b.Place.Bottom) - Math.Max(a.Place.Y, b.Place.Y) > small * 0.5f;
    }

    /// <summary>From top to bottom, and what starts at the same height from left to right.</summary>
    private static List<Paragraph> InReadingOrder(List<Paragraph> group)
    {
        var (result, waiting) = (new List<Paragraph>(), group.OrderBy(paragraph => paragraph.Place.Y).ToList());
        while (waiting.Count > 0)
        {
            var row = waiting.TakeWhile(paragraph => paragraph.Place.Y - waiting[0].Place.Y < waiting[0].Height * 0.5f).ToList();
            result.AddRange(row.OrderBy(paragraph => paragraph.Place.X));
            waiting.RemoveRange(0, row.Count);
        }
        return result;
    }

    /// <param name="distance">Largest gap between them, compared to the height of the letters.</param>
    /// <param name="similar">How many times larger the letters of one may be.</param>
    private static bool IsBelow(Piece above, Piece line, float distance, float similar)
    {
        var (small, large) = (Math.Min(above.Height, line.Height), Math.Max(above.Height, line.Height));
        var shared = Math.Min(above.Place.Right, line.Place.Right) - Math.Max(above.Place.X, line.Place.X);
        return large <= small * similar && Gap(above, line) <= large * distance && line.Place.Y > above.Place.Y + small * 0.5f
               && shared > Math.Min(above.Place.Width, line.Place.Width) * 0.4;
    }

    private static float Gap(Piece above, Piece line) => line.Place.Y - above.Place.Bottom;

    /// <summary>One or more lines that make one text.</summary>
    private sealed class Paragraph(Piece first)
    {
        private readonly List<Piece> _lines = [first];

        public bool IsEntry { get; init; }
        public string Text { get; private set; } = first.Text;
        public Box Place { get; private set; } = first.Place;

        /// <summary>Between the last two lines.</summary>
        public float? Gap { get; private set; }

        public IReadOnlyList<Piece> Lines => _lines;
        public Piece First => _lines[0];
        public Piece Last => _lines[^1];
        public float Height => First.Height;

        public void Add(Piece line)
        {
            Gap = SignLayout.Gap(Last, line);
            Text += (IsCjk(Text[^1]) && IsCjk(line.Text[0]) ? "" : " ") + line.Text;
            Place = Place.Join(line.Place);
            _lines.Add(line);
        }
    }

    private static List<string> Limit(IEnumerable<string> signs)
    {
        var (result, letters) = (new List<string>(), 0);
        foreach (var sign in signs.DistinctBy(LettersOnly))
        {
            var room = MaxLetters - letters;
            if (result.Count == MaxSigns || room < 20 && sign.Length > room) break;
            result.Add(sign.Length <= room ? sign : sign[..room] + "…");
            letters += sign.Length;
        }
        return result;
    }

    /// <summary>The same for two readings of one text that differ in letters which look the same.</summary>
    private static string LettersOnly(string text) =>
        string.Concat(text.Where(char.IsLetterOrDigit)).ToLowerInvariant().Replace('0', 'o').Replace('l', 'i').Replace('1', 'i');

    private static double Overlap(Box a, Box b)
    {
        var width = Math.Min(a.Right, b.Right) - Math.Max(a.X, b.X);
        var height = Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Y, b.Y);
        return width <= 0 || height <= 0 ? 0 : width * height / Math.Min(a.Width * a.Height, b.Width * b.Height);
    }

    // ---- Letters ----

    private enum Script { None, Han, Kana, Hangul, Other }

    private const string LikeLatin = "АВЕЗКМНОРСТУХаеиокпрстухіјѕΑΒΕΖΗΙΚΜΝΟΡΤΥΧικνορτυχ";

    private const string CommonMarks = ".,!?:;'\"()-–—/&%+#@·•…。，、！？：；（）「」『』・～~ー★☆♪♥♡→←↑↓’‘“”¡¿_";

    private static bool IsOdd(char letter) =>
        Kind(letter) == Script.None && !char.IsWhiteSpace(letter) && !char.IsAsciiDigit(letter) && !CommonMarks.Contains(letter);

    private static Script Kind(char letter) => letter switch
    {
        >= '\u3041' and <= '\u3096' or >= '\u30a1' and <= '\u30fa' or >= '\uff66' and <= '\uff9d' => Script.Kana,
        >= '\u4e00' and <= '\u9fff' or >= '\u3400' and <= '\u4dbf' or '々' => Script.Han,
        >= '\uac00' and <= '\ud7a3' or >= '\u3131' and <= '\u318e' => Script.Hangul,
        _ => char.IsLetter(letter) ? Script.Other : Script.None,
    };

    private static bool IsCjk(char letter) => Kind(letter) is Script.Han or Script.Kana || letter is >= '\u3000' and <= '\u303f' or 'ー' or >= '\uff01' and <= '\uff20';

    /// <summary>Old encodings list the characters that are used most first, in China, Taiwan and Japan.</summary>
    private static readonly (Encoding Encoding, byte First, byte Last)[] CommonCharacters =
        new[] { (936, (byte)0xb0, (byte)0xd7), (950, (byte)0xa4, (byte)0xc6), (932, (byte)0x88, (byte)0x98) }
            .Select(set => (CodePagesEncodingProvider.Instance.GetEncoding(set.Item1)!, set.Item2, set.Item3)).ToArray();

    private static bool IsCommon(char character)
    {
        Span<byte> code = stackalloc byte[4];
        foreach (var (encoding, first, last) in CommonCharacters)
            // The second byte is checked as well, because the Chinese encoding was later filled up with rare ones.
            if (encoding.GetBytes([character], code) == 2 && code[0] >= first && code[0] <= last && (encoding.CodePage != 936 || code[1] >= 0xa1)) return true;
        return false;
    }

    [GeneratedRegex(@"(?<![\p{L}\p{N}])[\p{L}0]*(\p{L}[0O]|[0O]\p{L})[\p{L}0]*(?![\p{L}\p{N}])")]
    private static partial Regex LettersWithZero();

    [GeneratedRegex(@"(?<=\p{Ll})I(?=\p{Ll})")]
    private static partial Regex CapitalInside();

    /// <summary>One Chinese character in the middle of an English sentence is a short word that was not recognized.</summary>
    [GeneratedRegex(@"(?<=\p{IsBasicLatin}{3}) \p{IsCJKUnifiedIdeographs} (?=[a-z]{2})")]
    private static partial Regex LoneHan();

    [GeneratedRegex(@"^(\d{1,2}|[A-Za-z])\s?[.,)、．，·:]|^[-•·●■★☆♪→※]")]
    private static partial Regex StartOfEntry();

    /// <summary>Small letters after the end of a sentence or a comma, where the space was too narrow to be seen.</summary>
    [GeneratedRegex(@"(?<=\p{Ll}{2}[.,;:!?])(?=\p{Lu}\p{Ll}|\p{Lu} )|(?<=\p{Ll}{2}[,;:!?])(?=\p{Ll}{2})")]
    private static partial Regex NoSpace();

    [GeneratedRegex("→|⇒|➜|->|=>")]
    private static partial Regex Arrow();

    [GeneratedRegex("""[.!?。！？…]["”’')）」』]?$""")]
    private static partial Regex EndOfSentence();

    [GeneratedRegex(@"(\s+\d[\d.,]*%){2,}$")]
    private static partial Regex Percentages();

    [GeneratedRegex(@"^[!-~]*(_|[a-z][A-Z]|[A-Za-z]\d{2,}$)[!-~]*( [!-~]{1,2})?$|^[xX]{2}[ -~]*[xX]{2}$")]
    private static partial Regex NameOfPlayer();
}
