using System.Net;
using System.Text;
using System.Text.Json.Nodes;

namespace VrcTranslator.Tests;

public class SignReaderTests
{
    [Fact]
    public async Task The_models_for_signs_are_not_part_of_the_program()
    {
        Assert.Equal(ModelFiles.Signs.Megabytes, Math.Ceiling(ModelFiles.Signs.Files.Sum(file => file.Size) / 1e6));
        Assert.All(ModelFiles.Signs.Files, file =>
        {
            Assert.Contains(file.Sources, source => source.StartsWith("https://modelscope.cn/models/PaddlePaddle/") && source.EndsWith("/resolve/master/inference.onnx"));
            Assert.Contains(file.Sources, source => source.StartsWith("https://hf-mirror.com/PaddlePaddle/") && source.EndsWith("/resolve/main/inference.onnx"));
        });
        Assert.Equal(3, ModelFiles.Signs.Files.Select(file => file.Path).Distinct().Count());

        var config = AppConfig.Default();
        config.Translation.Model = "m";
        config.Speech.ModelDir = Path.Combine(Path.GetTempPath(), "vrct-no-signs-" + Guid.NewGuid().ToString("N"));
        var reader = new SignReader(config) { TakePicture = _ => new Picture(new byte[64 * 64], 64, 64), Installed = () => [] };
        var error = await Assert.ThrowsAsync<UserFacingException>(() => reader.ReadAsync(CancellationToken.None));
        Assert.Contains("认字的模型", error.Message);
        Assert.False(Directory.Exists(config.Speech.ModelDir));
    }

    [Fact]
    public async Task Reads_and_translates_what_is_in_the_picture()
    {
        var api = new FakeApi("[1] 出口\n[2] 请脱鞋");
        var reader = Reader(api, "EXIT", "Please take off your shoes");
        var progress = new List<(string Status, IReadOnlyList<Sign> Signs)>();
        reader.Progress += (status, signs) => { lock (progress) progress.Add((status, signs)); };

        Assert.Equal([new Sign("EXIT", "出口"), new Sign("Please take off your shoes", "请脱鞋")], await reader.ReadAsync(default));

        // The originals are there to read before the first translation arrives.
        Assert.Contains(progress, step => step.Signs.Count == 2 && step.Signs.All(sign => sign.Translation == null));
        var messages = Assert.Single(api.Bodies)["messages"]!.AsArray();
        Assert.Equal(2, messages.Count);
        Assert.Contains("into Simplified Chinese", (string)messages[0]!["content"]!);
        Assert.Equal("[1] EXIT\n[2] Please take off your shoes", (string)messages[1]!["content"]!);
    }

    [Fact]
    public async Task Only_text_is_sent_never_the_picture()
    {
        var api = new FakeApi("[1] 出口");
        await Reader(api, "EXIT").ReadAsync(default);
        Assert.InRange(api.Bodies[0].ToJsonString().Length, 1, 4000);
        Assert.All(api.Bodies[0]["messages"]!.AsArray(), message => Assert.IsAssignableFrom<JsonValue>(message!["content"]));
    }

    [Fact]
    public async Task Nothing_is_sent_when_there_is_nothing_to_translate()
    {
        var api = new FakeApi("");
        await Assert.ThrowsAsync<UserFacingException>(() => Reader(api, "欢迎来到夜市", "500").ReadAsync(default));
        Assert.Empty(api.Bodies);
    }

    [Fact]
    public async Task No_picture_is_taken_without_a_translation_service()
    {
        var config = Config();
        config.Translation.Model = "";
        var reader = new SignReader(config) { TakePicture = _ => throw new InvalidOperationException("must not look") };
        Assert.Contains("翻译模型", (await Assert.ThrowsAsync<UserFacingException>(() => reader.ReadAsync(default))).Message);
    }

    [Theory]
    [InlineData("en", false)]
    [InlineData("ja", false)]
    [InlineData("ko", false)]
    [InlineData("th", false)] // Nothing that Windows offers would help.
    [InlineData("ru", true)]
    [InlineData("ar", true)]
    public async Task Another_language_for_Windows_is_only_suggested_when_it_would_help(string to, bool suggested)
    {
        var config = Config();
        config.To = to;
        var reader = new SignReader(config)
        {
            Installed = () => ["zh-Hans-CN"], TakePicture = _ => Picture, Api = new FakeApi("[1] 欢迎"), Look = (_, _) => new(Lines("Welcome")),
            Find = (_, _, _) => throw new InvalidOperationException("not needed"),
        };
        Assert.Equal("Welcome", Assert.Single(await reader.ReadAsync(default)).Text);
        Assert.Equal(suggested, reader.Advice != null);
    }

    [Fact]
    public async Task Trouble_with_Windows_is_explained()
    {
        var reader = new SignReader(Config()) { Installed = () => ["en-US"], TakePicture = _ => throw new TimeoutException("no frame") };
        Assert.Contains("再试一次", (await Assert.ThrowsAsync<UserFacingException>(() => reader.ReadAsync(default))).Message);
    }

    [Fact]
    public async Task Windows_only_helps_with_letters_that_the_program_does_not_know()
    {
        var tried = new List<string>();
        var reader = new SignReader(Config())
        {
            Installed = () => ["en-US", "ja", "ko", "ru", "de-DE"], TakePicture = _ => Picture, Api = new FakeApi("[1] 出口"),
            Look = (_, _) => new(Lines("Bbixon")),
            Find = (picture, language, _) =>
            {
                lock (tried) tried.Add(language);
                return new(new FoundText(Lines("Выход")).Fit(picture, 1920.0 / picture.Width, 0).Lines);
            },
        };
        Assert.Equal("Выход", Assert.Single(await reader.ReadAsync(default)).Text);
        // In two sizes.
        Assert.Equal(["ru", "ru"], tried);
    }

    [Fact]
    public async Task Can_be_given_up()
    {
        using var stop = new CancellationTokenSource();
        var reader = new SignReader(Config())
        {
            Installed = () => ["en-US"], TakePicture = _ => Picture,
            Look = (_, cancel) =>
            {
                stop.Cancel();
                cancel.ThrowIfCancellationRequested();
                return new([]);
            },
        };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reader.ReadAsync(stop.Token));
    }

    [Theory]
    [InlineData("[1] 出口 [2] 入口", "出口", "入口")]
    [InlineData("[1]: 出口\n[2]: 入口", "出口", "入口")]
    [InlineData("【1】出口【2】入口", "出口", "入口")]
    [InlineData("[2] 入口 [1] 出口", "出口", "入口")]
    [InlineData("[1] 出口 [2] 入口 [3] 多余", "出口", "入口 [3] 多余")]
    [InlineData("[1] - [2] 入口", null, "入口")]
    [InlineData("[1] exit! [2] 入口", null, "入口")] // The same again: it was in the player's language already.
    [InlineData("[2] 入口", null, "入口")]
    public void An_answer_is_matched_by_its_numbers(string answer, string? first, string? second)
    {
        var expected = new[] { new Sign("EXIT", first), new Sign("ENTRANCE", second) }.Where(sign => sign.Translation != null);
        Assert.Equal(expected, SignReader.Match(["EXIT", "ENTRANCE"], answer, finished: true));
    }

    [Fact]
    public void Signs_that_are_still_waiting_are_shown_meanwhile() =>
        Assert.Equal([new Sign("EXIT", "出"), new Sign("ENTRANCE", null)], SignReader.Match(["EXIT", "ENTRANCE"], "[1] 出", finished: false));

    [Fact]
    public void A_single_answer_needs_no_number() =>
        Assert.Equal([new Sign("EXIT", "出口")], SignReader.Match(["EXIT"], "出口", finished: true));

    [Fact]
    public void Only_words_that_appear_are_explained()
    {
        var config = Config();
        config.Glossary = new() { ["模型"] = "avatar", ["地图"] = "world" };
        var prompt = SignReader.BuildInstructions(config, ["Free Avatars here"]);
        Assert.Contains("- avatar: 模型", prompt);
        Assert.DoesNotContain("world: 地图", prompt);
    }

    [Fact]
    public async Task First_look_failure_waits_for_the_second_look()
    {
        using var started = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var secondFinished = false;
        var reader = new SignReader(Config())
        {
            Installed = () => ["ru"],
            MaxImageSize = () => 10000,
            TakePicture = _ => Picture,
            Look = (_, _) => new([]),
            Find = (picture, _, _) =>
            {
                if (picture.Width == Picture.Width)
                {
                    started.Wait(TimeSpan.FromSeconds(5));
                    release.Set();
                    throw new TimeoutException("first failed");
                }
                started.Set();
                release.Wait(TimeSpan.FromSeconds(5));
                Thread.Sleep(30);
                secondFinished = true;
                throw new InvalidOperationException("second failed");
            },
        };
        var error = await Assert.ThrowsAsync<UserFacingException>(() => reader.ReadAsync(default));
        Assert.True(secondFinished);
        Assert.Contains("first failed", error.Message);
    }

    [Fact]
    public async Task Pictures_above_the_limit_are_scaled_and_identical_sizes_are_only_read_once()
    {
        var askedLimit = 0;
        var seenSizes = new List<(int Width, int Height)>();
        var reader = new SignReader(Config())
        {
            Installed = () => ["en-US", "ru"],
            MaxImageSize = () => { askedLimit++; return 2600; },
            TakePicture = _ => new Picture(new byte[3440 * 1440], 3440, 1440),
            Api = new FakeApi("[1] 出口"),
            Look = (_, _) => new([]),
            Find = (picture, _, _) =>
            {
                lock (seenSizes) seenSizes.Add((picture.Width, picture.Height));
                return new(Lines("EXIT"));
            },
        };
        await reader.ReadAsync(default);
        Assert.Equal(1, askedLimit);
        Assert.Single(seenSizes);
        Assert.All(seenSizes, size => Assert.InRange(Math.Max(size.Width, size.Height), 1, 2600));
    }

    [Theory]
    [InlineData(1280, 720, 10000, 1, 2)]
    [InlineData(1920, 1080, 10000, 1, 1.5)]
    [InlineData(2560, 1440, 10000, 1, 1.5)]
    [InlineData(3840, 2160, 10000, 1, 2 / 3.0)]
    [InlineData(3440, 1440, 10000, 1, 1.5)]
    [InlineData(1920, 1080, 2600, 1, 2600.0 / 1920)]
    [InlineData(2560, 1440, 2600, 1, 2600.0 / 2560)]
    [InlineData(3840, 2160, 2600, 2600.0 / 3840, 2 / 3.0)]
    [InlineData(3440, 1440, 2600, 2600.0 / 3440, 2600.0 / 3440)]
    public void Picture_sizes_respect_the_recognizers_limit(int width, int height, int limit, double expectedFirst, double expectedOther)
    {
        var first = TextFinder.FitFactor(width, height, limit);
        var other = SignReader.OtherSize(width, height, limit);
        Assert.Equal(expectedFirst, first, 4);
        Assert.Equal(expectedOther, other, 4);
        Assert.True(Math.Max((int)(width * first), (int)(height * first)) <= limit);
        Assert.True(Math.Max((int)(width * other), (int)(height * other)) <= limit);
    }

    // ---- Languages ----

    [Theory]
    [InlineData("俄语、阿拉伯语、泰语", "zh-Hans-CN", "ja")]
    [InlineData("阿拉伯语、泰语", "ru")]
    [InlineData("泰语", "ru", "ar-SA")]
    public void What_cannot_be_read_is_named(string expected, params string[] installed) => Assert.StartsWith(expected, SignLanguages.Missing(installed));

    // ---- Helpers ----

    private static readonly Picture Picture = new(new byte[1920 * 1080], 1920, 1080);

    private static AppConfig Config() => new()
    {
        From = "zh", To = "en", Translation = new TranslationConfig { BaseUrl = "http://test.invalid/v1", Model = "some-model" },
    };

    private static SignReader Reader(FakeApi api, params string[] texts) =>
        new(Config()) { Installed = () => ["zh-Hans-CN"], TakePicture = _ => Picture, Look = (_, _) => new(Lines(texts)), Api = api };

    private static FoundLine[] Lines(params string[] texts) =>
        texts.Select((text, i) => new FoundLine([(text, new Box(960 - text.Length * 10, 530 + i * 200, text.Length * 20, 40))])).ToArray();

    private sealed class FakeApi(string answer) : HttpMessageHandler
    {
        public List<JsonObject> Bodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            Bodies.Add(JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancel))!.AsObject());
            var piece = new JsonObject { ["choices"] = new JsonArray { new JsonObject { ["delta"] = new JsonObject { ["content"] = answer } } } };
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent($"data: {piece.ToJsonString()}\n\ndata: [DONE]\n", Encoding.UTF8) };
        }
    }
}
