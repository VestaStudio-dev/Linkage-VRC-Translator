using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace VrcTranslator.Tests;

/// <summary>Tests <see cref="Service.Open"/> (Bilibili Index-Translate), which needs no key or account.</summary>
[Collection("Interface language")]
public sealed class OpenServiceTests : IDisposable
{
    public void Dispose() => Texts.Use(Texts.Chinese);

    [Fact]
    public async Task Request_sends_one_user_instruction_with_usage_and_no_thinking()
    {
        var api = new FakeApi(_ => Reply("Let's switch instances"));
        var config = OpenConfig();
        using var translator = new ChatTranslator(config, api) { Meter = null };
        translator.Remember("好卡", "So laggy");

        Assert.Equal("Let's switch instances", await translator.TranslateAsync("换个房间吧", null, CancellationToken.None));

        var (request, body) = Assert.Single(api.Calls);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("https://index-translate.bilibili.com/v1/chat/completions", request.RequestUri!.ToString());
        Assert.Equal(Service.Open.DefaultModel, (string?)body["model"]);
        Assert.True((bool)body["stream"]!);
        Assert.True((bool)body["stream_options"]!["include_usage"]!);
        Assert.False((bool)body["chat_template_kwargs"]!["enable_thinking"]!);
        Assert.Equal(0, (double)body["temperature"]!);

        var message = Assert.Single(body["messages"]!.AsArray())!.AsObject();
        Assert.Equal("user", (string?)message["role"]);
        var content = (string)message["content"]!;
        Assert.Contains("【源文】\n换个房间吧", content);
        Assert.Contains("房间 -> instance", content);
        Assert.Contains("好卡", content);
    }

    [Fact]
    public async Task Never_sends_an_authorization_header_even_when_a_key_is_saved()
    {
        var api = new FakeApi(_ => Reply("Hello"));
        var deepseek = Service.All.First(service => service.Name == "DeepSeek");
        var config = OpenConfig();
        config.Translation.SavedFor(deepseek.BaseUrl).ApiKey = "sk-deepseek-secret-123456";
        // Even a leftover key on the open service itself must never go out.
        config.Translation.SavedFor(Service.Open.BaseUrl).ApiKey = "sk-leftover-secret-123456";
        config.Translation.ApiKey = "sk-plain-secret-123456";

        using var translator = new ChatTranslator(config, api) { Meter = null };
        Assert.Equal("Hello", await translator.TranslateAsync("你好", null, CancellationToken.None));

        var (request, _) = Assert.Single(api.Calls);
        Assert.Null(request.Headers.Authorization);
        Assert.False(request.Headers.Contains("Authorization"));
    }

    [Fact]
    public void Needs_no_key_to_be_ready()
    {
        var translation = new TranslationConfig { BaseUrl = Service.Open.BaseUrl, Model = Service.Open.DefaultModel };
        Assert.Null(translation.FindMissing());

        translation.Model = "";
        Assert.NotNull(translation.FindMissing());
    }

    [Fact]
    public void Choosing_the_open_service_marks_its_tier_in_use_and_ends_first_use()
    {
        var config = AppConfig.Default();
        config.Translation.Model = "";
        Assert.True(Tiers.IsUndecided(config));
        Assert.Null(Tiers.InUse(config, _ => false));

        config.Translation.SwitchTo(Service.Open.BaseUrl, Service.Open.DefaultModel);
        Assert.False(Tiers.IsUndecided(config));
        Assert.Equal(TierKind.Open, Tiers.InUse(config, _ => false));

        // Moving on to another service later does not look like a first start again.
        config.Translation.SwitchTo(Service.Best.BaseUrl);
        Assert.False(Tiers.IsUndecided(config));
    }

    [Theory]
    [InlineData(null, TierKind.Open)]
    [InlineData(TierKind.Tiny, TierKind.Open)]
    [InlineData(TierKind.Light, TierKind.Open)]
    [InlineData(TierKind.Standard, TierKind.Open)]
    [InlineData(TierKind.Open, null)]
    [InlineData(TierKind.Best, null)]
    [InlineData(TierKind.Free, null)]
    public void Recommends_open_unless_an_online_tier_is_already_in_use(TierKind? active, TierKind? expected) =>
        Assert.Equal(expected, Tiers.Recommended(active));

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests, """{"error":{"message":"Rate limit exceeded"}}""")]
    [InlineData(HttpStatusCode.Forbidden, """{"error":{"message":"Forbidden"}}""")]
    [InlineData(HttpStatusCode.ServiceUnavailable, "Service Unavailable")]
    public async Task Turns_unavailable_responses_into_a_friendly_switch_suggestion(HttpStatusCode status, string body)
    {
        Texts.Use(Texts.Chinese);
        using var translator = new ChatTranslator(OpenConfig(), new FakeApi(_ => new HttpResponseMessage(status) { Content = new StringContent(body) })) { Meter = null };
        var error = await Assert.ThrowsAsync<UserFacingException>(() => translator.TranslateAsync("你好", null, CancellationToken.None));

        Assert.Equal(ServiceFailure.Closed, error.Failure);
        Assert.False(error.KeyRejected);
        Assert.Contains("换一种翻译方式", error.Message);
        Assert.Contains(((int)status).ToString(), error.Message);
        Assert.DoesNotContain("API key", error.Message);
        Assert.DoesNotContain("Service Unavailable", error.Message);
    }

    [Fact]
    public async Task Tone_changes_the_instruction_sent_to_the_open_service()
    {
        var api = new FakeApi(_ => Reply("Hi~"));
        var config = OpenConfig();
        Assert.True(Tone.Supported(config));
        using var translator = new ChatTranslator(config, api) { Meter = null };

        config.Tone = "natural";
        await translator.TranslateAsync("你好", null, CancellationToken.None);
        config.Tone = "cute";
        await translator.TranslateAsync("你好", null, CancellationToken.None);

        var naturalPrompt = (string)api.Calls[0].Body["messages"]![0]!["content"]!;
        var cutePrompt = (string)api.Calls[1].Body["messages"]![0]!["content"]!;
        Assert.NotEqual(naturalPrompt, cutePrompt);
        Assert.DoesNotContain("语气的例子", naturalPrompt);
        Assert.Contains(Tone.Find("cute").InstructionsInChinese, cutePrompt);
    }

    [Fact]
    public void Setup_code_accepts_bilibili_without_asking_for_a_key()
    {
        var config = AppConfig.Default();
        var setup = SetupCode.Read("""{"vrc-translator":1,"service":"bilibili"}""", config);

        Assert.Empty(setup.Ignored);
        Assert.Null(setup.NeedsKey);
        Assert.Equal(Service.Open, setup.Chosen);

        setup.Apply(config);
        Assert.Equal(Service.Open.BaseUrl, config.Translation.BaseUrl);
        Assert.Equal(Service.Open.DefaultModel, config.Translation.Model);
        Assert.Null(config.Translation.FindMissing());
    }

    [Fact]
    public async Task Costs_nothing_in_the_usage_view_and_never_hits_the_daily_limit()
    {
        Texts.Use(Texts.Chinese);
        var price = Prices.Of(Service.Open, Service.Open.DefaultModel);
        Assert.True(price is { IsFree: true, IsGuess: false });
        Assert.Equal(0, price!.Value.Of(1_000_000, 1_000_000));

        var meter = new UsageMeter();
        var config = OpenConfig();
        var api = new FakeApi(_ => Stream(
            Piece("Hello"),
            """data: {"choices":[],"usage":{"prompt_tokens":1000000,"completion_tokens":200000}}""",
            "data: [DONE]"));
        using (var translator = new ChatTranslator(config, api) { Meter = meter })
            Assert.Equal("Hello", await translator.TranslateAsync("你好", null, CancellationToken.None));

        Assert.Equal((1, 1_200_000, 0.0, 0.0), (meter.Today.Requests, meter.Today.Tokens, meter.Today.Dollars, meter.Today.Yuan));
        var view = UsageView.Of(config.Translation, meter);
        Assert.Equal(new UsageView(null, "今天翻了 1 次，免费", false), view);
        Assert.False(UsagePlan.HasModes(config.Translation));

        // Even after a paid service reaches today's daily limit, the open service still goes on.
        var openAi = Service.All.First(service => service.Name == "OpenAI");
        meter.Add(openAi, "gpt-6-luna", 9_000_000, 0);
        Assert.False(meter.IsOver(config.Translation, Service.Open.DefaultModel));
        Assert.False(UsageView.Of(config.Translation, meter)!.IsOver);
    }

    private static AppConfig OpenConfig()
    {
        var config = AppConfig.Default();
        config.Translation.SwitchTo(Service.Open.BaseUrl, Service.Open.DefaultModel);
        return config;
    }

    private static string Piece(string text) =>
        """data: {"choices":[{"delta":{"content":""" + JsonSerializer.Serialize(text) + "}}]}";

    private static HttpResponseMessage Reply(string text) => Stream(Piece(text), "data: [DONE]");

    private static HttpResponseMessage Stream(params string[] lines) =>
        new() { Content = new StringContent(string.Join('\n', lines) + "\n", Encoding.UTF8, "text/event-stream") };

    private sealed class FakeApi(Func<int, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<(HttpRequestMessage Request, JsonObject Body)> Calls { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            Calls.Add((request, JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancel))!.AsObject()));
            return respond(Calls.Count);
        }
    }
}
