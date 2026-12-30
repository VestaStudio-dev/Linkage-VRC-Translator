namespace VrcTranslator.Tests;

/// <summary>The language is the same for the whole program, so nothing else may run while these change it.</summary>
[CollectionDefinition("Interface language", DisableParallelization = true)]
public class InterfaceLanguageCollection;

[Collection("Interface language")]
public sealed class InterfaceLanguageTests : IDisposable
{
    public void Dispose() => Texts.Use(Texts.Chinese);

    [Fact]
    public void Problems_are_told_in_the_chosen_language()
    {
        var name = "Yeti";
        Texts.Use("en");
        Assert.Equal("no microphone has “Yeti” in its name", new UserFacingException($"找不到名字包含“{name}”的麦克风").Message);
        Assert.Equal("The translation service sent back nothing.", new UserFacingException("翻译服务返回了空结果。").Message);
        Texts.Use("ko");
        Assert.Equal("일본어", Languages.Name("ja"));
    }

    [Fact]
    public void An_unknown_choice_follows_Windows()
    {
        Texts.Use("xx");
        Assert.Equal(Texts.OfWindows, Texts.Language);
    }

    [Fact]
    public void A_template_is_shown_in_the_language_of_the_player_and_stored_in_one()
    {
        const string stored = "♪ {歌名} ♪\n{时间} {unknown}";
        Texts.Use("en");
        Assert.Equal("♪ {song} ♪\n{time} {unknown}", Placeholders.ToShown(stored));
        Texts.Use("ja");
        Assert.Equal("♪ {曲名} ♪\n{時刻} {unknown}", Placeholders.ToShown(stored));
        Assert.Equal(stored, Placeholders.ToStored(Placeholders.ToShown(stored)));
    }

    /// <summary>For settings written by hand, or taken from a friend.</summary>
    [Theory]
    [InlineData("{song}")]
    [InlineData("{Song}")]
    [InlineData("{曲名}")]
    [InlineData("{노래}")]
    [InlineData("{歌名}")]
    public void Templates_work_with_the_names_of_any_language(string name) =>
        Assert.Equal("♪ Song", ChatboxFrame.FillIdle(new ChatboxConfig { Idle = $"♪ {name}" }.Idle, "Song"));

    [Fact]
    public void A_new_player_starts_with_the_language_they_read()
    {
        Assert.All(Texts.Choices, choice =>
        {
            var config = AppConfig.DefaultFor(choice.Code);
            Assert.Contains(config.From, Languages.Fast);
            Assert.NotEqual(config.From, config.To);
            Assert.Equal(choice.Code.StartsWith("zh"), config.Glossary.Count > 0);
        });
        Assert.Equal("ja", AppConfig.DefaultFor("ja").From);
    }

    [Theory]
    [InlineData("zh-CN", "zh", "en")]
    [InlineData("zh-Hans-SG", "zh", "en")]
    [InlineData("zh-TW", "zh", "en")]
    [InlineData("zh-HK", "yue", "en")]
    [InlineData("zh-Hant-MO", "yue", "en")]
    [InlineData("ja-JP", "ja", "en")]
    [InlineData("ko-KR", "ko", "en")]
    [InlineData("en-GB", "en", "ja")]
    [InlineData("es-MX", "es", "en")]
    [InlineData("pt-BR", "pt", "en")]
    [InlineData("fil-PH", "fil", "en")]
    // No speech model knows these.
    [InlineData("uk-UA", "en", "ja")]
    [InlineData("", "en", "ja")]
    public void A_new_player_speaks_the_language_of_their_Windows(string culture, string from, string to)
    {
        var config = AppConfig.DefaultFor(Texts.Closest(culture), Languages.SpokenIn(culture));
        Assert.Equal((from, to), (config.From, config.To));
        Assert.Contains(config.From, Languages.Spoken);
    }

    [Fact]
    public void What_others_say_is_written_the_way_the_player_reads_it()
    {
        Texts.Use(Texts.Traditional);
        Assert.Equal("zh-tw", Languages.WrittenForm("zh"));
        Assert.Equal("ja", Languages.WrittenForm("ja"));
        Texts.Use(Texts.Chinese);
        Assert.Equal("zh", Languages.WrittenForm("zh"));
    }
}
