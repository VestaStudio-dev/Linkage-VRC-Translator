using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace VrcTranslator.Tests;

/// <summary>Showing what was said as it is, without a translation and without anything that translates.</summary>
[Collection("Interface language")]
public sealed class OnlySubtitlesTests : IDisposable
{
    private readonly UdpClient _vrchat = new(new IPEndPoint(IPAddress.Loopback, 0));
    private readonly ConcurrentQueue<string> _shown = [];
    private readonly Observer _observer = new();
    /// <summary>A service that nobody has set up, languages that would be the same, and a second language that must stay out.</summary>
    private readonly AppConfig _config = new() { OnlySubtitles = true, From = "zh", To = "zh", AlsoTo = ["en", "ja"], Tone = "cute" };

    static OnlySubtitlesTests() => Unattended.Silent = true;

    public OnlySubtitlesTests()
    {
        _config.Translation.SwitchTo(Service.All.First(service => service.NeedsKey).BaseUrl, "");
        _config.Translation.ApiKey = "";
        _config.Speech.ModelDir = Path.Combine(Path.GetTempPath(), "nothing here");
        _config.Chatbox = new ChatboxConfig { Port = ((IPEndPoint)_vrchat.Client.LocalEndPoint!).Port, MinIntervalMs = 1, PageHoldMs = 1 };
        _ = ListenAsync();
    }

    public void Dispose()
    {
        Texts.Use(Texts.Chinese);
        _vrchat.Dispose();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task What_was_said_shows_up_once_and_needs_no_service(bool clean)
    {
        Assert.NotNull(_config.Translation.FindMissing());
        Assert.Null(_config.FindMissing());
        _config.Chatbox.Clean = clean;

        await SayAsync("你好", "hello there");

        Assert.Equal(["你好", "hello there"], _shown);
        Assert.Empty(_observer.Problems);
        Assert.All(_observer.Translations, translation => Assert.Equal("", translation.Original));
    }

    [Fact]
    public async Task The_frame_of_the_player_stays_around_it()
    {
        (_config.Chatbox.Clean, _config.Chatbox.Frame) = (false, "♡ {译文} ♡\n{原文}");
        await SayAsync("你好");
        Assert.Equal(["♡ 你好 ♡"], _shown);
    }

    [Fact]
    public async Task A_long_sentence_takes_several_pages()
    {
        var text = new string('a', Chatbox.MaxLength) + new string('b', 20);
        await SayAsync(text);
        Assert.Equal(text, string.Concat(_shown));
        Assert.Equal(2, _shown.Count);
    }

    [Fact]
    public async Task Blocked_words_stay_private()
    {
        _config.BlockedWords = ["秘密"];
        await SayAsync("这是秘密", "你好");
        Assert.Equal(["你好"], _shown);
        Assert.Contains("秘密", Assert.Single(_observer.Problems));
    }

    [Fact]
    public async Task Typed_text_stays_exactly_as_it_was_typed()
    {
        Texts.Use(Texts.Traditional);
        await SayAsync("头发");
        Assert.Equal(["头发"], _shown);
    }

    [Fact]
    public void Everybody_else_is_assumed_to_speak_the_same_language()
    {
        (_config.From, _config.To) = ("zh", "fr");
        Assert.Equal("zh", OthersListener.LanguageOfOthers(_config));
        Assert.Same(ModelFiles.For("zh"), OthersListener.Needed(_config));
        Assert.Equal("zh", _config.Shown);
        _config.OnlySubtitles = false;
        Assert.Same(ModelFiles.For("fr"), OthersListener.Needed(_config));
        Assert.Equal("fr", _config.Shown);
    }

    [Fact]
    public void A_tone_waits_until_something_is_translated_again()
    {
        _config.Translation.SwitchTo(Service.All.First(service => service.NeedsKey).BaseUrl, "some-model");
        Assert.Equal(Tone.Natural, Tone.InUse(_config));
        _config.OnlySubtitles = false;
        Assert.Equal("cute", Tone.InUse(_config).Id);
    }

    [Fact]
    public void Is_off_from_the_start_and_is_kept()
    {
        Assert.False(AppConfig.Default().OnlySubtitles);
        var folder = Directory.CreateTempSubdirectory("vrct-subtitles-");
        try
        {
            var path = Path.Combine(folder.FullName, "config.json");
            _config.To = "ko";
            _config.Save(path);
            var again = AppConfig.Load(path);
            Assert.True(again.OnlySubtitles);
            Assert.Equal("ko", again.To);
            Assert.DoesNotContain("\"shown\"", File.ReadAllText(path), StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            folder.Delete(true);
        }
    }

    [Fact]
    public void An_AI_can_turn_it_on_without_a_service_and_with_one_language()
    {
        var config = AppConfig.Default();
        (config.From, config.To) = ("zh", "en");
        var setup = SetupCode.Read("""{"vrc-translator":1,"onlySubtitles":true,"from":"ja","to":"ja"}""", config);
        Assert.Empty(setup.Ignored);
        setup.Apply(config);
        Assert.Equal((true, "ja"), (config.OnlySubtitles, config.From));

        // The same answer without it makes no sense.
        (config.OnlySubtitles, config.From, config.To) = (false, "zh", "en");
        Assert.NotEmpty(SetupCode.Read("""{"vrc-translator":1,"tone":"cute","from":"ja","to":"ja"}""", config).Ignored);

        // And back.
        config.OnlySubtitles = true;
        SetupCode.Read("""{"vrc-translator":1,"onlySubtitles":false}""", config).Apply(config);
        Assert.False(config.OnlySubtitles);
    }

    [Theory]
    [InlineData("你这个模型好可爱，哪里买的？", "你這個模型好可愛，哪裡買的？")]
    [InlineData("为什么这么说，后来我们只有几个人", "為什麼這麼說，後來我們只有幾個人")]
    [InlineData("头发干了，出发吧", "頭髮乾了，出發吧")]
    [InlineData("他发来了三只猫，里面有只小狗", "他發來了三隻貓，裡面有隻小狗")]
    [InlineData("三天后见，太后悔了，皇后", "三天後見，太後悔了，皇后")]
    [InlineData("你在干嘛？干杯，洗干净", "你在幹嘛？乾杯，洗乾淨")]
    [InlineData("这周末一起玩游戏，吃面包，面对面", "這週末一起玩遊戲，吃麵包，面對面")]
    [InlineData("没关系，我联系你，系统太复杂了", "沒關係，我聯繫你，系統太複雜了")]
    [InlineData("台湾的台风，舍不得，小丑", "台灣的颱風，捨不得，小丑")]
    [InlineData("只有你，这只是开玩笑，那只能这样", "只有你，這只是開玩笑，那只能這樣")]
    [InlineData("hello 123 👍", "hello 123 👍")]
    [InlineData("", "")]
    public void Traditional_Chinese_is_what_people_write(string simplified, string traditional) =>
        Assert.Equal(traditional, TraditionalChinese.From(simplified));

    [Fact]
    public void Only_readers_of_traditional_Chinese_get_it_and_Japanese_stays_Japanese()
    {
        Assert.Equal("头发", TraditionalChinese.ForReader("头发", "zh"));
        Texts.Use(Texts.Traditional);
        Assert.Equal("頭髮", TraditionalChinese.ForReader("头发", "zh"));
        Assert.Equal("頭髮", TraditionalChinese.ForReader("头发", null));
        Assert.Equal("学校の図書館", TraditionalChinese.ForReader("学校の図書館", "ja"));
        Assert.Equal("学校の図書館", TraditionalChinese.ForReader("学校の図書館", null));
        Assert.Equal("zh-tw", _config.Shown);
    }

    private async Task SayAsync(params string[] sentences)
    {
        foreach (var sentence in sentences)
        {
            var before = _shown.Count;
            await new Session(_config, _observer, new SessionInput(Text: new StringReader(sentence))).RunAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));
            if (_config.BlockedWords.Exists(sentence.Contains)) continue;
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            while (string.Concat(_shown.Skip(before)).Length < sentence.Length) await Task.Delay(5, limit.Token);
        }
    }

    private async Task ListenAsync()
    {
        try
        {
            while (true)
            {
                var (address, _, rest) = OscReader.Read((await _vrchat.ReceiveAsync()).Buffer);
                if (address == "/chatbox/input") _shown.Enqueue(Encoding.UTF8.GetString(rest).TrimEnd('\0'));
            }
        }
        catch (Exception e) when (e is ObjectDisposedException or SocketException) { }
    }

    private sealed class Observer : ISessionObserver
    {
        public ConcurrentQueue<string> Problems { get; } = [];
        public ConcurrentQueue<Translated> Translations { get; } = [];

        public bool WantsHearing => false;
        public void LoadingTranslator() => Problems.Enqueue("loads something that translates");
        public void Listening(string microphone) { }
        public void Level(float peak) { }
        public void Hearing(string text) { }
        public void Translated(Translated result) => Translations.Enqueue(result);
        public void VrchatReceiving(bool receiving) { }
        public void Muted(bool? muted) { }
        public void Problem(string message) => Problems.Enqueue(message);
    }
}
