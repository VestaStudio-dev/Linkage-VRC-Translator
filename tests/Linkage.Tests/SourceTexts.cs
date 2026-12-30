using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace VrcTranslator.Tests;

/// <param name="Text">As it is listed in texts.json, with {0} for the first value.</param>
/// <param name="Problem">Why this text would not be translated on the screen, or null when it is.</param>
internal sealed record SourceText(string Place, string Text, string? Problem);

/// <summary>Finds the Chinese texts in the source code of the window, so that none can be forgotten.</summary>
internal static partial class SourceTexts
{
    private static readonly string[] Wrappers = ["T", "UserFacingException"];

    public static bool HasWords(string text) => text.Any(c => c is >= '\u3400' and <= '\u9FFF');

    /// <summary>Also true for a text that has nothing but the wide punctuation of Chinese, such as "（{0}）".</summary>
    public static bool IsChinese(string text) => HasWords(text) || text.Any(c => c is >= '\u3001' and <= '\u303F' or >= '\uFF00' and <= '\uFFEF');

    public static IReadOnlyList<SourceText> All { get; } = FindAll();

    private static List<SourceText> FindAll([CallerFilePath] string here = "")
    {
        var source = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src"));
        var files = new[] { "Linkage.Core", "Linkage" }.SelectMany(project => Directory.GetFiles(Path.Combine(source, project), "*", SearchOption.AllDirectories))
            // Building leaves files of its own there, which nobody wrote and nobody translates.
            .Where(file => Path.GetRelativePath(source, file).Split(Path.DirectorySeparatorChar)[1] is not ("obj" or "bin"));
        return files.SelectMany(file => Path.GetExtension(file) switch
        {
            // SmallModel.cs holds prompts for the local model itself, and AudioDevices.cs matches Windows' device names.
            ".cs" when Path.GetFileName(file) is not ("Texts.cs" or "SmallModel.cs" or "AudioDevices.cs") => InCode(Path.GetFileName(file), File.ReadAllText(file)),
            ".xaml" => InXaml(Path.GetFileName(file), XDocument.Load(file, LoadOptions.SetLineInfo)),
            _ => [],
        }).Where(text => IsChinese(text.Text)).ToList();
    }

    private static IEnumerable<SourceText> InXaml(string file, XDocument page)
    {
        foreach (var element in page.Descendants())
        {
            var place = $"{file}:{((System.Xml.IXmlLineInfo)element).LineNumber}";
            var problem = element.AncestorsAndSelf().Any(e => e.Name.LocalName is "DataTemplate" or "ControlTemplate" or "Setter" or "ResourceDictionary")
                ? "is inside a template or style, which Wording.cs cannot reach: bind it to a property that gives T(\"…\"), as CopyHint in Line.cs does" : null;
            foreach (var attribute in element.Attributes())
                yield return new SourceText(place, attribute.Value.StartsWith("{}") ? attribute.Value[2..] : attribute.Value, problem);
            foreach (var text in element.Nodes().OfType<XText>()) yield return new SourceText(place, text.Value.Trim(), problem);
        }
    }

    public static IReadOnlyList<SourceText> InCode(string file, string code)
    {
        var found = new List<SourceText>();
        new Reader(file, code, found).ReadCode(0, inValue: false);
        return found;
    }

    /// <summary>Knows just enough C# to tell texts from comments and to see what is around a text.</summary>
    private sealed partial class Reader(string file, string code, List<SourceText> found)
    {
        /// <param name="inValue">Whether this is a value inside an interpolated text, which ends at its bracket or format.</param>
        /// <returns>Where it ended.</returns>
        public int ReadCode(int at, bool inValue)
        {
            // For every open bracket the name of the function it belongs to, or an empty text for one that only groups.
            var open = new Stack<string>();
            while (at < code.Length)
            {
                if (inValue && open.Count == 0 && code[at] is ('}' or ':')) return at;
                if (Comment().Match(code, at) is { Success: true } skipped) at += skipped.Length;
                else if (TextStart().Match(code, at) is { Success: true } start) at = ReadText(at, start, open);
                else
                {
                    if (code[at] is '(' or '[' or '{') open.Push(code[at] == '(' ? NameBefore(at) : "…");
                    else if (code[at] is ')' or ']' or '}') open.TryPop(out _);
                    at++;
                }
            }
            return at;
        }

        private string NameBefore(int at)
        {
            var before = Name().Match(code[Math.Max(0, at - 80)..at]);
            if (!before.Success) return "";
            var name = before.Value.Trim();
            if (name != "new") return name;
            // Target-typed new(…) in a method returning UserFacingException still invokes its translating constructor.
            var context = code[Math.Max(0, at - 140)..at];
            var boundary = context.LastIndexOfAny([';', '{', '}']);
            var declaration = boundary >= 0 ? context[(boundary + 1)..] : context;
            return declaration.Contains("UserFacingException", StringComparison.Ordinal) ? "UserFacingException" : name;
        }

        private int ReadText(int begin, Match start, Stack<string> open)
        {
            var (values, exact, quotes) = (start.Groups[1].Value.Count(c => c == '$'), start.Groups[1].Value.Contains('@'), start.Groups[2].Length);
            // Two quotes are an empty text, except at the start of a longer one.
            if (quotes == 2) return begin + start.Length;
            var raw = quotes >= 3;
            var (text, count, at) = (new StringBuilder(), 0, begin + start.Length);
            while (true)
            {
                if (raw ? code.AsSpan(at).StartsWith(start.Groups[2].Value) : code[at] == '"' && !(exact && code[at + 1] == '"')) break;
                var brackets = values == 0 || code[at] is not ('{' or '}') ? 0 : code.AsSpan(at).IndexOfAnyExcept(code[at]);
                if (brackets > 0 && code[at] == '{' && (raw ? brackets >= values : brackets % 2 == 1))
                {
                    at += brackets;
                    text.Append(new string('{', brackets - values)).Append('{').Append(count++);
                    at = ReadCode(at, inValue: true);
                    while (code[at] != '}') text.Append(code[at++]);
                    text.Append('}');
                    at += raw ? values : 1;
                }
                else if (brackets > 0) (_, at) = (text.Append(code, at, brackets), at + brackets);
                else if (raw || code[at] != '\\' && code[at] != '"' || exact && code[at] != '"') text.Append(code[at++]);
                else if (exact) (_, at) = (text.Append('"'), at + 2);
                else
                {
                    var escape = Escape().Match(code, at);
                    text.Append(Regex.Unescape(escape.Value));
                    at += escape.Length;
                }
            }
            var end = at + (raw ? quotes : 1);
            // Regular expressions match outside text and are never shown to the player.
            if (open.FirstOrDefault(name => name.Length > 0) == "GeneratedRegex") return end;
            // Doubled brackets without any value next to them are just brackets.
            var result = values > 0 && count == 0 ? text.Replace("{{", "{").Replace("}}", "}").ToString() : text.ToString();
            found.Add(new SourceText($"{file}:{code.AsSpan(0, begin).Count('\n') + 1}", result, WhatIsWrong(begin, end, count > 0, open)));
            return end;
        }

        private string? WhatIsWrong(int begin, int end, bool hasValues, Stack<string> open)
        {
            var function = open.FirstOrDefault(name => name.Length > 0);
            if (!Wrappers.Contains(function)) return "is not translated: put T(…) around it";
            // Otherwise the values are filled in before the translation is looked up, and nothing is found.
            var alone = code[..begin].TrimEnd().EndsWith('(') && code[end..].TrimStart() is [',' or ')', ..] && open.Peek().Length > 0;
            return hasValues && !alone ? $"has values and is only a part of what is in the brackets: put a T(…) of its own around it" : null;
        }

        [GeneratedRegex("""\G(//[^\n]*|/\*.*?\*/|'(\\.[^']*|[^\\])')""", RegexOptions.Singleline)]
        private static partial Regex Comment();

        [GeneratedRegex("""\G([$@]*)("+)""")]
        private static partial Regex TextStart();

        [GeneratedRegex("""\G\\(u[0-9a-fA-F]{4}|x[0-9a-fA-F]{1,4}|.)""")]
        private static partial Regex Escape();

        [GeneratedRegex(@"[\w>\])]+\s*$")]
        private static partial Regex Name();
    }
}
