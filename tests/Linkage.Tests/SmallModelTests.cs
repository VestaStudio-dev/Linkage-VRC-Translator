using System.Net;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json.Nodes;

namespace VrcTranslator.Tests;

/// <summary>The model on this PC only translates well when it is asked in the wording it was tested with.</summary>
public class SmallModelTests
{
    private static readonly Dictionary<string, string> Glossary = AppConfig.Default().Glossary;

    [Fact]
    public void The_question_is_worded_as_in_the_comparison()
    {
        Assert.Equal("""
            请将以下简体中文文本翻译成英语，并且严格遵循所有约束要求。

            【源文】
            换个房间吧

            【约束要求】
            1. 【硬性要求】术语对应：房间 -> instance
            2. 【注意】这是朋友之间的语音聊天，译文要口语、自然
            3. 【注意】前面说过的话，只用来理解上下文，不要翻译：好卡 / 走不动了

            只输出译文，不要有任何额外说明。
            """.ReplaceLineEndings("\n"), SmallModel.Ask("换个房间吧", "zh", "en", Glossary, ["好卡", "走不动了"]));
    }

    [Theory]
    [InlineData("你的模型真好看", "zh", "ja", "模型 -> アバター")]
    [InlineData("你的模型真好看", "zh", "ko", "模型 -> 아바타")]
    [InlineData("I love your avatar", "en", "zh", "avatar -> 模型")]
    [InlineData("this world is laggy", "en", "zh", "world -> 地图")]
    [InlineData("新しいアバターだ", "ja", "zh-tw", "アバター -> 模型")]
    public void Words_of_the_game_are_given(string text, string from, string to, string expected) =>
        Assert.Contains("术语对应：" + expected, SmallModel.Ask(text, from, to, Glossary, []));

    [Theory]
    [InlineData("the whole world is crazy", "en", "zh")]
    [InlineData("I read a comic", "en", "zh")]
    // Whoever reads Mandarin needs no explanation of a Chinese word.
    [InlineData("你个模型好得意呀", "yue", "zh")]
    public void Other_words_are_left_alone(string text, string from, string to)
    {
        var question = SmallModel.Ask(text, from, to, new Dictionary<string, string>(Glossary) { ["mic"] = "麦" }, []);
        Assert.DoesNotContain("术语", question);
        Assert.DoesNotContain("意思", question);
    }

    [Fact]
    public void Names_stay_and_an_explanation_is_not_mistaken_for_a_translation()
    {
        var question = SmallModel.Ask("阿狸说yyds", "zh", "en", new Dictionary<string, string> { ["阿狸"] = "", ["yyds"] = "永远的神" }, []);
        Assert.Contains("阿狸 -> 阿狸", question);
        Assert.DoesNotContain("yyds ->", question);
        Assert.Contains("“yyds”的意思是“永远的神”", question);
    }

    [Fact]
    public void A_language_nobody_knows_is_not_named() =>
        Assert.StartsWith("请将以下文本翻译成简体中文", SmallModel.Ask("hello", "whatever language it is in", "zh", Glossary, []));

    [Fact]
    public async Task The_question_goes_to_the_engine_with_its_own_key_and_never_to_the_address_in_the_settings()
    {
        var engine = new FakeEngine("Hi");
        var config = BuiltIn();
        // Left over from another service. The engine does not need it.
        config.Translation.ApiKey = "sk-somebody-elses";
        using var translator = new ChatTranslator(config, engine) { Engine = _ => Task.FromResult(new EngineAddress("http://127.0.0.1:4567/v1", "made-up")) };

        Assert.Equal("Hi", await translator.TranslateAsync("你好", null, CancellationToken.None));
        var (address, key, body) = Assert.Single(engine.Requests);
        Assert.Equal("http://127.0.0.1:4567/v1/chat/completions", address);
        Assert.Equal("Bearer made-up", key);
        Assert.Single(body["messages"]!.AsArray());
        Assert.False(body["chat_template_kwargs"]!["enable_thinking"]!.GetValue<bool>());
    }

    [Fact]
    public async Task Every_sentence_asks_for_the_engine_because_it_may_have_been_started_again()
    {
        var (engine, starts) = (new FakeEngine("Hi"), 0);
        using var translator = new ChatTranslator(BuiltIn(), engine) { Engine = _ => Task.FromResult(new EngineAddress($"http://127.0.0.1:{5000 + ++starts}/v1", "k")) };
        await translator.TranslateAsync("一", null, CancellationToken.None);
        await translator.TranslateAsync("二", null, CancellationToken.None);
        Assert.Equal(["http://127.0.0.1:5001/v1/chat/completions", "http://127.0.0.1:5002/v1/chat/completions"], engine.Requests.Select(request => request.Address));
    }

    [Fact]
    public async Task Without_the_model_it_says_where_to_get_it()
    {
        var config = BuiltIn();
        config.Speech.ModelDir = Path.Combine(Path.GetTempPath(), "vrc-translator-no-models");
        using var translator = new ChatTranslator(config);
        Assert.Empty(await translator.ListModelsAsync(CancellationToken.None));
        var error = await Assert.ThrowsAsync<UserFacingException>(() => translator.TranslateAsync("你好", null, CancellationToken.None));
        Assert.Contains("下载", error.Message);
    }

    [Fact]
    public async Task Signs_are_translated_one_after_the_other()
    {
        var engine = new FakeEngine("出口");
        var config = BuiltIn();
        var reader = new SignReader(config)
        {
            Installed = () => ["en-US", "zh-Hans-CN"], TakePicture = _ => new Picture(new byte[1920 * 1080 * 4], 1920, 1080),
            Look = (_, _) => new([new FoundLine([("Exit", new Box(900, 500, 120, 40))]), new FoundLine([("Mirror", new Box(900, 700, 120, 40))])]),
            Api = engine, Engine = _ => Task.FromResult(new EngineAddress("http://127.0.0.1:4567/v1", "k")),
        };
        var signs = await reader.ReadAsync(CancellationToken.None);
        Assert.Equal(2, signs.Count);
        Assert.Equal(2, engine.Requests.Count);
        Assert.All(engine.Requests, request => Assert.Contains("牌子", request.Body["messages"]![0]!["content"]!.GetValue<string>()));
    }

    [Theory]
    [InlineData(4, 2)]
    [InlineData(8, 2)]
    [InlineData(12, 4)]
    [InlineData(32, 4)]
    public void Most_of_the_processor_stays_with_the_game(int processors, int threads) => Assert.Equal(threads, EngineProcess.Threads(processors));

    [Fact]
    public void The_engine_is_complete()
    {
        var folder = Path.Combine(Path.GetDirectoryName(Here())!, "..", "..", "packaging", "engine");
        foreach (var file in new[] { "llama-server.exe", "llama.dll", "ggml-cpu-x64.dll", "ggml-cpu-haswell.dll", "libomp.dll", "LICENSE-LLVM-OpenMP",
                     // A fresh Windows does not have these.
                     "msvcp140.dll", "vcruntime140.dll", "vcruntime140_1.dll" })
            Assert.True(File.Exists(Path.Combine(folder, file)), file);
    }

    private static string Here([CallerFilePath] string path = "") => path;

    private static AppConfig BuiltIn()
    {
        var config = AppConfig.Default();
        config.Translation.SwitchTo(Service.BuiltIn.BaseUrl, LocalModel.Standard.Name);
        return config;
    }

    private sealed class FakeEngine(string answer) : HttpMessageHandler
    {
        public List<(string Address, string Key, JsonObject Body)> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            Requests.Add((request.RequestUri!.AbsoluteUri, request.Headers.Authorization!.ToString(), JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancel))!.AsObject()));
            var piece = new JsonObject { ["choices"] = new JsonArray { new JsonObject { ["delta"] = new JsonObject { ["content"] = answer } } } };
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent($"data: {piece.ToJsonString()}\n\ndata: [DONE]\n", Encoding.UTF8) };
        }
    }
}
