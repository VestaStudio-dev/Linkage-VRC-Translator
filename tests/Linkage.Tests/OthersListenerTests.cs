namespace VrcTranslator.Tests;

[Collection("Interface language")]
public sealed class OthersListenerTests : IDisposable
{
    public void Dispose() => Texts.Use(Texts.Chinese);

    [Fact]
    public void Reverses_the_glossary_without_failing_when_two_terms_share_a_meaning()
    {
        var config = AppConfig.Default();
        config.From = "zh";
        config.To = "en";
        config.Glossary = new Dictionary<string, string>
        {
            ["模型"] = "avatar",
            ["皮套"] = "avatar",
            ["贴贴"] = "cuddle",
        };

        var others = new OthersListener(config).ConfigForOthers();

        Assert.Equal("zh", others.To);
        Assert.Equal(config.Memes, others.Memes);
        Assert.Same(config.Translation, others.Translation);
        Assert.Equal(2, others.Glossary.Count);
        Assert.Equal("模型", others.Glossary["avatar"]);
        Assert.Equal("贴贴", others.Glossary["cuddle"]);
    }

    [Fact]
    public void Writes_traditional_Chinese_when_the_window_uses_it()
    {
        Texts.Use(Texts.Traditional);
        var chinese = new OthersListener(new AppConfig { From = "zh", To = "en" }).ConfigForOthers();
        var japanese = new OthersListener(new AppConfig { From = "ja", To = "en" }).ConfigForOthers();

        Assert.Equal("zh-tw", chinese.To);
        Assert.Contains("Traditional Chinese", ChatTranslator.BuildSystemPrompt(chinese));
        Assert.Equal("ja", japanese.To);
    }
}
