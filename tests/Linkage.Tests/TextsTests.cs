using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace VrcTranslator.Tests;

/// <summary>
/// Compares the texts in the source code with src/Linkage.Core/Assets/texts.json. When one of these fails after
/// a new feature, its message lists what to add there, ready to be copied, or where a T(…) is missing.
/// </summary>
public partial class TextsTests
{
    private static readonly string[] Translated = Texts.Choices.Select(choice => choice.Code).Where(code => code != Texts.Chinese).ToArray();

    /// <summary>Files with lists of names, which are translated where they are shown instead of where they are written.</summary>
    private static readonly string[] Lists = ["Languages.cs", "Tones.cs", "ChatboxFrame.cs", "Services.cs", "HardwareAdvice.cs", "NowPlaying.cs", "Prices.cs", "UsageMode.cs"];

    /// <summary>Nobody reads these as part of the window: sentences to try a translation with, instructions for the Chinese model, and a face.</summary>
    private static readonly string[] NotForReading =
    [
        "そのアバターかわいい！どこで買ったの？", "你个模型好得意呀，喺边度买㗎？", "你这个模型好可爱，哪里买的？", "你這個模型好可愛，哪裡買的？", "大家好，今天玩什么？",
        "(｀皿´)",
        "可爱、俏皮、爱撒娇", "撩人、暧昧、爱逗人", "特别开心、有活力", "生气、不耐烦", "沮丧、没精神",
        "译文的语气要让人一听就觉得说话的人{0}，但是意思不变，问句还是问句。语气的例子：",
    ];

    private static readonly Dictionary<string, Dictionary<string, string>> Table = ReadTable();

    /// <summary>What needs a translation. Placeholders have entries of their own, so a template of nothing else needs none.</summary>
    private static IEnumerable<SourceText> Used => SourceTexts.All.Where(text => !NotForReading.Contains(text.Text))
        .Where(text => SourceTexts.HasWords(Placeholder().Replace(text.Text, "")) || text.Problem == null && Placeholder().Replace(text.Text, "") == text.Text);

    private static IEnumerable<string> UsedPlaceholders => SourceTexts.All.SelectMany(text => Placeholder().Matches(text.Text)).Select(name => name.Value);

    private static Dictionary<string, Dictionary<string, string>> ReadTable()
    {
        using var table = Texts.OpenTable();
        var texts = new Dictionary<string, Dictionary<string, string>>();
        foreach (var text in table.RootElement.EnumerateObject())
            Assert.True(texts.TryAdd(text.Name, text.Value.EnumerateObject().ToDictionary(t => t.Name, t => t.Value.GetString()!)), $"Listed twice: {text.Name}");
        return texts;
    }

    [Fact]
    public void Every_text_of_the_window_is_in_the_table()
    {
        var missing = Used.Select(text => text.Text).Concat(UsedPlaceholders).Distinct().Where(text => !Table.ContainsKey(text)).ToList();
        Assert.True(missing.Count == 0, $"Add these to texts.json:\n{string.Join('\n', missing.Select(text =>
            $"  {Quote(text)}: {{\n{string.Join(",\n", Translated.Select(language => $"    \"{language}\": \"\""))}\n  }},"))}");

        static string Quote(string text) => JsonSerializer.Serialize(text, new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
    }

    [Fact]
    public void Everything_in_the_table_is_used()
    {
        var used = SourceTexts.All.Select(text => text.Text).Concat(UsedPlaceholders).ToHashSet();
        var unused = Table.Keys.Where(text => !used.Contains(text)).ToList();
        Assert.True(unused.Count == 0, $"Nothing in the code uses these texts of texts.json any more:\n{string.Join('\n', unused)}");
    }

    [Fact]
    public void Every_text_is_translated_before_it_is_shown()
    {
        var wrong = Used.Where(text => text.Problem != null && !Lists.Contains(text.Place.Split(':')[0])).ToList();
        Assert.True(wrong.Count == 0, string.Join('\n', wrong.Select(text => $"{text.Place} “{text.Text}” {text.Problem}")));
    }

    [Fact]
    public void Every_entry_has_all_languages() =>
        Assert.All(Table, text =>
        {
            Assert.Equal(Translated.Order(), text.Value.Keys.Order());
            Assert.All(text.Value.Values, translation => Assert.False(string.IsNullOrWhiteSpace(translation)));
        });

    /// <summary>A lost {0} would hide what the message is about, and an extra one would fail while it is shown.</summary>
    [Fact]
    public void Translations_have_the_same_values_and_placeholders_as_the_original() =>
        Assert.All(Table, text => Assert.All(text.Value.Values, translation => Assert.Equal(Names(text.Key), Names(translation))));

    private static IEnumerable<string> Names(string text) => Bracketed().Matches(text)
        .Select(name => Placeholders.ToStored(name.Value.Split(':')[0].TrimEnd('}') + "}")).Distinct().Order();

    /// <summary>Otherwise a template could mean two things.</summary>
    [Fact]
    public void No_two_placeholders_share_a_name()
    {
        var names = Table.Where(text => Placeholder().Match(text.Key).Length == text.Key.Length);
        Assert.All(names.SelectMany(text => text.Value.Values.Append(text.Key).Distinct().Select(name => (Name: name.ToLowerInvariant(), text.Key))).GroupBy(name => name.Name),
            name => Assert.Single(name));
    }

    [Theory]
    [InlineData("zh-CN", "zh")]
    [InlineData("zh-Hans-HK", "zh-tw")]
    [InlineData("zh-TW", "zh-tw")]
    [InlineData("zh-Hant-TW", "zh-tw")]
    [InlineData("ja-JP", "ja")]
    [InlineData("ko", "ko")]
    [InlineData("en-GB", "en")]
    [InlineData("fr-FR", "en")]
    [InlineData("", "en")]
    public void Follows_the_language_of_Windows(string windows, string expected) => Assert.Equal(expected, Texts.Closest(windows));

    [Fact]
    public void Looks_up_texts_with_and_without_values()
    {
        var (size, english) = (240, new Texts("en"));
        Assert.Equal(Table["设置"]["en"], english.Find("设置"));
        Assert.Contains("240 MB", english.Find($"要下载 {size} MB 的语音模型，只要一次。"));
        Assert.DoesNotContain("下载", english.Find($"要下载 {size} MB 的语音模型，只要一次。"));
        Assert.Equal("设置", new Texts("zh").Find("设置"));
    }

    [Theory]
    [InlineData("原文也显示")]
    [InlineData("打开后，头顶会同时显示译文和你说的原话。")]
    public void Clean_chatbox_texts_exist_in_all_five_languages(string chinese)
    {
        Assert.Equal(5, Texts.Choices.Count);
        foreach (var (code, _) in Texts.Choices)
        {
            var found = new Texts(code).Find(chinese);
            Assert.False(string.IsNullOrWhiteSpace(found));
            if (code != Texts.Chinese) Assert.NotEqual(chinese, found);
        }
    }

    [Fact]
    public void A_text_without_a_translation_is_shown_as_it_is()
    {
        var value = "{0}";
        Assert.Equal("没有翻译", new Texts("ja").Find("没有翻译"));
        Assert.Equal("没有 {翻译} {0} 0.5", new Texts("ja").Find($"没有 {{翻译}} {value} {0.5:0.0}"));
    }

    [Theory]
    [InlineData("""T("中文")""", "中文", true)]
    [InlineData("""T(a ? "中文" : b)""", "中文", true)]
    [InlineData("""T($"中文 {a:0.0} 和 {(b ? "x" : "y")}")""", "中文 {0:0.0} 和 {1}", true)]
    [InlineData("""new UserFacingException($"中文 {a}", retryable: true)""", "中文 {0}", true)]
    [InlineData("""UserFacingException F(int a) => new($"中文 {a}");""", "中文 {0}", true)]
    [InlineData("""T(a ? $"中文 {b}" : c)""", "中文 {0}", false)]
    [InlineData("""T($"中文 {b}" + "c")""", "中文 {0}", false)]
    [InlineData("""T(Find("中文"))""", "中文", false)]
    [InlineData("""Show("中文")""", "中文", false)]
    [InlineData("""T("// 中文 \"\n") /* "外文" */ """, "// 中文 \"\n", true)]
    public void Finds_the_texts_in_the_code(string code, string text, bool translated)
    {
        var found = Assert.Single(SourceTexts.InCode("a.cs", code), found => SourceTexts.IsChinese(found.Text));
        Assert.Equal((text, translated), (found.Text, found.Problem == null));
    }

    [GeneratedRegex(@"\{[^{}\s\d][^{}\s:]*\}")]
    private static partial Regex Placeholder();

    [GeneratedRegex(@"\{[^{}\s]+\}")]
    private static partial Regex Bracketed();
}
