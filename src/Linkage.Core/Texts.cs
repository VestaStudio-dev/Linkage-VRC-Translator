// Lets every file of the project write T("…") around a text that the player reads.
global using static VrcTranslator.Texts;

using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;

namespace VrcTranslator;

/// <summary>
/// The texts of the window in the language the player reads. They are written in Chinese in the code, and
/// Assets/texts.json has the translations of each. One that is missing there is shown in English or in Chinese.
/// </summary>
public sealed class Texts
{
    public const string Chinese = "zh", Traditional = "zh-tw", English = "en";

    /// <summary>What the player can choose from, each under its own name.</summary>
    public static readonly IReadOnlyList<(string Code, string Name)> Choices =
        [(Chinese, "简体中文"), (Traditional, "繁體中文"), (English, "English"), ("ja", "日本語"), ("ko", "한국어")];

    /// <summary>The choice that fits the language Windows is shown in.</summary>
    public static string OfWindows { get; } = Closest(CultureInfo.CurrentUICulture.Name);

    /// <summary>What somebody with this Windows most likely speaks, also when the window has no texts in that language.</summary>
    public static string SpokenOfWindows { get; } = Languages.SpokenIn(CultureInfo.CurrentUICulture.Name);

    // The command line version never changes this.
    private static volatile Texts _current = new(Chinese);

    public static string Language => _current._language;

    /// <param name="language">One of <see cref="Choices"/>; anything else follows Windows.</param>
    public static void Use(string language) => _current = new Texts(Choices.Any(choice => choice.Code == language) ? language : OfWindows);

    /// <summary>Gives a text in the language the player reads.</summary>
    public static string T(string chinese) => _current.Find(chinese);

    /// <summary>
    /// The same for a text with values in it, such as T($"大约 {size} MB"), which is listed as "大约 {0} MB". At least one
    /// of the values must not be a const string: C# puts those in by itself, and the listed text would not be found.
    /// </summary>
    public static string T(Phrase phrase) => _current.Find(phrase);

    /// <param name="culture">Name of a language as Windows has it, such as "zh-Hant-TW".</param>
    public static string Closest(string culture)
    {
        var parts = culture.Split('-');
        return parts[0] switch
        {
            "zh" => parts.Any(part => part is "Hant" or "TW" or "HK" or "MO") ? Traditional : Chinese,
            "ja" or "ko" => parts[0],
            _ => English,
        };
    }

    /// <summary>All texts with their translations. The names are the Chinese texts.</summary>
    public static JsonDocument OpenTable()
    {
        using var file = typeof(Texts).Assembly.GetManifestResourceStream("texts.json")!;
        return JsonDocument.Parse(file, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
    }

    private readonly string _language;
    private readonly Dictionary<string, string> _texts = [];

    public Texts(string language)
    {
        _language = language;
        if (language == Chinese) return;
        using var table = OpenTable();
        foreach (var text in table.RootElement.EnumerateObject())
            if (text.Value.TryGetProperty(language, out var translation) || language != Traditional && text.Value.TryGetProperty(English, out translation))
                _texts[text.Name] = translation.GetString()!;
    }

    public string Find(string chinese) => _texts.GetValueOrDefault(chinese, chinese);

    public string Find(Phrase phrase)
    {
        try
        {
            return phrase.Fill(Find(phrase.Pattern));
        }
        catch (FormatException)
        {
            // A mistake in the translation must not take the message away.
            return phrase.Fill(phrase.Pattern);
        }
    }
}

/// <summary>A text with values in it. The compiler makes one from $"…" and keeps the text and the values apart.</summary>
[InterpolatedStringHandler]
public readonly struct Phrase(int literalLength, int formattedCount)
{
    private readonly StringBuilder _pattern = new(literalLength + formattedCount * 3);
    private readonly List<object?> _values = new(formattedCount);

    public string Pattern => _pattern.ToString();

    public void AppendLiteral(string text) => _pattern.Append(text.Replace("{", "{{").Replace("}", "}}"));

    public void AppendFormatted(object? value, string? format = null)
    {
        _pattern.Append('{').Append(_values.Count).Append(format == null ? "" : ":" + format).Append('}');
        _values.Add(value);
    }

    public string Fill(string pattern) => string.Format(CultureInfo.CurrentCulture, pattern, [.. _values]);
}
