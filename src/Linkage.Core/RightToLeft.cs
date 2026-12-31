using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace VrcTranslator;

/// <summary>
/// VRChat's chatbox puts one letter after the other from left to right. Arabic, Persian and Urdu then stand there as single
/// letters in the wrong order (https://github.com/misyaguziya/VRCT/issues/129), so they are sent the way they have to look.
/// Should VRChat ever do this by itself, all of this has to go, or it turns the text around once more.
/// </summary>
public static partial class RightToLeft
{
    /// <summary>
    /// When VRChat starts a line by itself, the end of the sentence stands above its beginning, so no line may be too wide.
    /// The letter A fits 24 times (https://github.com/misyaguziya/VRCT/issues/20), and most of these letters are narrower.
    /// </summary>
    private const int LineLength = 24;

    /// <summary>These, and lam with an alef, are never joined to the letter after them.</summary>
    private const string EndsJoin = "آأؤإاةدذرزوىٱڈژڑںۀےۓ";

    private const string Alefs = "آأإا", Brackets = "()[]{}<>«»‹›（）［］【】〔〕「」『』〈〉《》";

    /// <summary>How a letter looks alone, at the end, at the beginning and in the middle of a word.</summary>
    private static readonly Dictionary<string, string> Shapes = ListShapes();

    private enum Side { None, Left, Right, Number }

    /// <summary>The text as VRChat has to get it. Without these scripts nothing changes. It never gets longer.</summary>
    public static string ForChatbox(string text) =>
        Word().IsMatch(text) ? string.Join('\n', text.Split('\n').Select(line => Word().IsMatch(line) ? TurnLine(line) : line)) : text;

    private static string TurnLine(string line)
    {
        // The first letter decides, as everywhere, unless it only belongs to a name such as VRChat.
        var letters = line.Where(char.IsLetter).ToList();
        var rightToLeft = IsArabic(letters[0]) || letters.Count(IsArabic) * 2 > letters.Count;
        return string.Join('\n', Break(line).Select(part => Reorder(Join(part), rightToLeft)));
    }

    private static IEnumerable<string> Break(string line)
    {
        while (line.Length > LineLength)
        {
            var space = line.LastIndexOf(' ', LineLength);
            if (space <= 0) space = line.IndexOf(' ', LineLength);
            if (space < 0) break;
            yield return line[..space];
            line = line[(space + 1)..];
        }
        yield return line;
    }

    /// <summary>Joins the letters. Every shape of a letter is a character of its own.</summary>
    private static string Join(string line)
    {
        var letters = Letter().Matches(line);
        var (joined, done, reaches) = (new StringBuilder(line.Length), 0, false);
        for (var i = 0; i < letters.Count; i++)
        {
            var letter = letters[i];
            var end = letter.Index + letter.Length;
            var shapes = ShapesOf(letter);
            var before = reaches && letter.Index == done && shapes.Length > 1;
            // Only a letter right after this one counts. Persian keeps some apart with an invisible character.
            reaches = shapes.Length == 4;
            var after = reaches && i + 1 < letters.Count && letters[i + 1].Index == end && ShapesOf(letters[i + 1]).Length > 1;
            joined.Append(line, done, letter.Index - done).Append(shapes[(before ? 1 : 0) + (after ? 2 : 0)]);
            joined.Append(string.Concat(letter.Value.Where(IsMark)));
            done = end;
        }
        return Invisible().Replace(joined.Append(line, done, line.Length - done).ToString(), "");
    }

    private static string ShapesOf(Match letter)
    {
        var plain = string.Concat(letter.Value.Where(c => !IsMark(c)));
        return Shapes.GetValueOrDefault(plain, plain);
    }

    /// <summary>
    /// Puts everything in the order in which it is seen from left to right. A short version of the rules of Unicode
    /// (https://www.unicode.org/reports/tr9/), except that numbers with a sign and faces stay as they are written.
    /// </summary>
    private static string Reorder(string line, bool rightToLeft)
    {
        var main = rightToLeft ? Side.Right : Side.Left;
        var (pieces, last) = (new List<(string Text, Side Side)>(), main);
        for (var i = 0; i < line.Length; i += pieces[^1].Text.Length)
        {
            var whole = Whole().Match(line, i);
            var text = whole.Success ? whole.Value : StringInfo.GetNextTextElement(line, i);
            var side = whole.Groups["number"].Success ? last == Side.Left ? Side.Left : Side.Number
                : whole.Success ? Side.None
                : IsArabic(text[0]) ? Side.Right
                : char.IsLetter(text, 0) ? Side.Left : Side.None;
            if (side is Side.Left or Side.Right) last = side;
            pieces.Add((text, side));
        }

        // Spaces and symbols go with what stands on both sides of them, or else with the sentence.
        for (var i = 0; i < pieces.Count; i++)
        {
            var end = i;
            while (end < pieces.Count && pieces[end].Side == Side.None) end++;
            if (end == i) continue;
            var (before, after) = (i == 0 ? main : Direction(pieces[i - 1].Side), end == pieces.Count ? main : Direction(pieces[end].Side));
            for (; i < end; i++) pieces[i] = (pieces[i].Text, before == after ? before : main);
        }

        // What reads from left to right is turned around twice within a sentence that does not.
        for (var level = 2; level > 0; level--)
            for (var i = 0; i < pieces.Count; i++)
            {
                var end = i;
                while (end < pieces.Count && Level(pieces[end].Side) >= level) end++;
                if (end > i) pieces.Reverse(i, end - i);
                i = Math.Max(i, end - 1);
            }
        return string.Concat(pieces.Select(piece => piece.Side == Side.Right ? TurnPiece(piece.Text) : piece.Text));

        Side Direction(Side side) => side == Side.Left ? Side.Left : Side.Right;
        int Level(Side side) => side == Side.Right ? 1 : side == Side.Number || rightToLeft ? 2 : 0;
    }

    /// <summary>A mark has no width and is drawn over what follows, so it goes in front of its letter. Brackets open to the other side.</summary>
    private static string TurnPiece(string text) => IsArabic(text[0]) ? string.Concat(text.Reverse())
        : text.Length == 1 && Brackets.IndexOf(text[0]) is >= 0 and var index ? Brackets[index ^ 1].ToString() : text;

    private static bool IsMark(char c) => char.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark;

    private static bool IsArabic(char c) => c is (>= '\u0600' and <= '\u06FF') or (>= '\u0750' and <= '\u077F') or (>= '\uFB50' and <= '\uFDFF') or (>= '\uFE70' and <= '\uFEFC');

    private static Dictionary<string, string> ListShapes()
    {
        var shapes = new Dictionary<string, string>();
        // Unicode has them one after the other, letter by letter.
        Add('\uFE81', "آأؤإئابةتثجحخدذرزسشصضطظعغفقكلمنهوىي");
        Add('\uFB50', "ٱ");
        Add('\uFB56', "پ");
        Add('\uFB66', "ٹ");
        Add('\uFB7A', "چ");
        Add('\uFB88', "ڈژڑکگ");
        Add('\uFB9E', "ں");
        Add('\uFBA4', "ۀہھےۓ");
        Add('\uFBFC', "ی");
        for (var i = 0; i < Alefs.Length; i++) shapes["ل" + Alefs[i]] = $"{(char)('\uFEF5' + 2 * i)}{(char)('\uFEF6' + 2 * i)}";
        // The first one only makes a word longer. The others have no shapes of their own and look like these.
        (shapes["ـ"], shapes["ۃ"], shapes["ۂ"]) = ("ــــ", shapes["ة"], shapes["ۀ"]);
        return shapes;

        void Add(int shape, string letters)
        {
            foreach (var letter in letters)
            {
                var count = EndsJoin.Contains(letter) ? 2 : 4;
                shapes[letter.ToString()] = string.Concat(Enumerable.Range(shape, count).Select(code => (char)code));
                shape += count;
            }
        }
    }

    /// <summary>At least two letters in a row: a single one can be the arm of a face such as (•̀ᴗ•́)و.</summary>
    [GeneratedRegex(@"[\p{IsArabic}\u0750-\u077F-[\P{L}]]\p{Mn}*[\p{IsArabic}\u0750-\u077F-[\P{L}]]")]
    private static partial Regex Word();

    /// <summary>Lam and alef become one character.</summary>
    [GeneratedRegex(@"(?:\u0644\p{Mn}*[\u0622\u0623\u0625\u0627]|[\p{IsArabic}\u0750-\u077F-[\P{L}]])\p{Mn}*")]
    private static partial Regex Letter();

    /// <summary>Numbers such as -3.5, 10:30 or 50%, and words made of symbols: they are drawn as they are written.</summary>
    [GeneratedRegex(@"\G(?:(?<number>[-+$€£¥#]?\d+(?:[.,:/\-٫٬]\d+)*[%٪]?)|(?<!\S)(?!\S*[\p{L}\d]{2})[^\s\d\p{IsArabic}\u0750-\u077F\uFB50-\uFDFF\uFE70-\uFEFC]{3,}(?!\S))")]
    private static partial Regex Whole();

    /// <summary>They only tell a program that joins letters by itself what to do.</summary>
    [GeneratedRegex(@"[\u200C\u200E\u200F\u202A-\u202E\u2066-\u2069]")]
    private static partial Regex Invisible();
}
