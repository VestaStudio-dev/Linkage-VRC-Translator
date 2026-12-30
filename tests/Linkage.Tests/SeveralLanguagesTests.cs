namespace VrcTranslator.Tests;

public class SeveralLanguagesTests
{
    private sealed class Never : ITranslator
    {
        public async Task<string> TranslateAsync(string text, Action<string>? onProgress, CancellationToken cancel)
        {
            await Task.Delay(Timeout.Infinite, cancel);
            return "";
        }

        public void Remember(string text, string translation) { }
    }

    [Fact]
    public async Task A_language_that_takes_too_long_is_left_out()
    {
        var translator = new SeveralTranslator(new Fake("en"), [new Never(), new Fake("ko")]) { Patience = TimeSpan.FromMilliseconds(100) };
        Assert.Equal("en hi\nko hi", await translator.TranslateAsync("hi", null, default).WaitAsync(TimeSpan.FromSeconds(5)));
    }

    private sealed class Fake(string prefix, bool fails = false) : ITranslator
    {
        public List<(string, string)> Remembered { get; } = [];

        public Task<string> TranslateAsync(string text, Action<string>? onProgress, CancellationToken cancel) =>
            fails ? Task.FromException<string>(new UserFacingException("broken")) : Task.FromResult($"{prefix} {text}");

        public void Remember(string text, string translation) => Remembered.Add((text, translation));
    }

    [Fact]
    public async Task Gives_one_line_for_each_language_with_the_main_one_first()
    {
        var translator = new SeveralTranslator(new Fake("en"), [new Fake("ja"), new Fake("ko")]);
        Assert.Equal("en hi\nja hi\nko hi", await translator.TranslateAsync("hi", null, default));
    }

    [Fact]
    public async Task A_language_that_fails_does_not_stop_the_others()
    {
        var translator = new SeveralTranslator(new Fake("en"), [new Fake("ja", fails: true), new Fake("ko")]);
        Assert.Equal("en hi\nko hi", await translator.TranslateAsync("hi", null, default));
    }

    [Fact]
    public async Task Fails_when_the_main_language_fails() =>
        await Assert.ThrowsAsync<UserFacingException>(() =>
            new SeveralTranslator(new Fake("en", fails: true), [new Fake("ja")]).TranslateAsync("hi", null, default));

    [Fact]
    public void Each_language_remembers_its_own_line()
    {
        var (main, other) = (new Fake("en"), new Fake("ja"));
        new SeveralTranslator(main, [other]).Remember("hi", "en hi\nja hi");
        Assert.Equal([("hi", "en hi")], main.Remembered);
        Assert.Equal([("hi", "ja hi")], other.Remembered);
    }

    [Fact]
    public void With_a_missing_line_only_the_main_language_remembers()
    {
        var (main, first, second) = (new Fake("en"), new Fake("ja"), new Fake("ko"));
        new SeveralTranslator(main, [first, second]).Remember("hi", "en hi\nko hi");
        Assert.Equal([("hi", "en hi")], main.Remembered);
        Assert.Empty(first.Remembered);
        Assert.Empty(second.Remembered);
    }

    [Theory]
    [InlineData("zh", false)]
    [InlineData("yue", false)]
    [InlineData("zh-tw", false)]
    [InlineData("es", true)]
    [InlineData("sv", true)]
    // Nobody can be understood in Bengali yet, so there is nothing to download for it.
    [InlineData("bn", false)]
    public void Only_languages_that_need_it_ask_for_the_large_model(string language, bool large) =>
        Assert.Equal(large ? ModelFiles.ManyLanguages : ModelFiles.Fast, ModelFiles.For(language));

    [Fact]
    public void Offers_at_least_twenty_languages_each_way()
    {
        Assert.True(Languages.Spoken.Length >= 20);
        Assert.True(Languages.Targets.Count() >= 30);
        // Every language needs a name to show; an unknown code would show itself.
        Assert.All(Languages.Targets.Concat(Languages.Spoken), code => Assert.NotEqual(code, Languages.Name(code)));
    }

    /// <summary>French also works for somebody who has the Canadian voice.</summary>
    [Theory]
    [InlineData("C0C", "fr", true)]
    [InlineData("nonsense", "en", false)]
    [InlineData("409;9", "en", true)]
    [InlineData("809", "en", true)]
    [InlineData("804", "zh", true)]
    [InlineData("804", "zh-tw", false)]
    [InlineData("404", "zh-tw", true)]
    [InlineData("C04", "yue", true)]
    [InlineData("C04", "zh", false)]
    [InlineData("411", "ja", true)]
    [InlineData("411", "en", false)]
    public void Knows_which_language_a_Windows_voice_speaks(string attribute, string language, bool speaks) =>
        Assert.Equal(speaks, VoiceOutput.Speaks(attribute, language));
}
