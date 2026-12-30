using System.Diagnostics;
using System.Net;

namespace VrcTranslator.Tests;

public class KeyShapeTests
{
    // All of these are invented.
    private const string ZhipuKey = "0123456789abcdef0123456789abcdef.AbCdEfGhIjKlMnOp";
    private const string DeepSeekKey = "sk-0123456789abcdef0123456789abcdef";
    private const string SiliconFlowKey = "sk-abcdefghijklmnopqrstuvwxyzabcdefghijklmnopqrstuv";
    private const string QwenKey = "sk-abcdef0123456789abcdef0123456789";
    private const string OpenRouterKey = "sk-" + "or-v1-0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
    private const string GroqKey = "gsk" + "_0123456789abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOP";
    private const string GeminiKey = "AIza" + "SyAbCdEfGhIjKlMnOpQrStUvWxYz0123456";

    private const string NewGeminiKey = "AQ.Ab0123456789_abcdefghijklmnopqrstuvwxyz-ABCDEFGH";
    private const string NewQwenKey = "sk-ws-0123456789abcdefghijklmnop.qrstuvwxyz";

    // Put together here, so that no scanner takes them for real ones.
    private const string OpenAiKey = "sk-" + "proj-0123456789_abcdefghijklmnopqrstuvwxyz-ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";
    private const string ClaudeKey = "sk-" + "ant-api03-0123456789abcdefghijklmnopqrstuvwxyz_ABCDEFGHIJKLMNOPQRSTUVWXYZ-0123456789";
    private const string ArkKey = "01234567-89ab-cdef-0123-456789abcdef";
    private const string NewArkKey = "ark-" + ArkKey + "-a1b2c";

    private static Service Named(string name) => Service.All.First(service => service.Name == name);

    [Fact]
    public void Every_service_that_needs_a_key_has_guide_details_and_a_working_pattern()
    {
        var samples = new Dictionary<string, string>
        {
            ["智谱"] = ZhipuKey,
            ["DeepSeek"] = DeepSeekKey,
            ["硅基流动"] = SiliconFlowKey,
            ["通义千问"] = QwenKey,
            ["OpenRouter"] = OpenRouterKey,
            ["Groq"] = GroqKey,
            ["Gemini"] = GeminiKey,
            ["豆包"] = ArkKey,
            ["豆包海外版"] = ArkKey,
            ["OpenAI"] = OpenAiKey,
            ["Claude"] = ClaudeKey,
        };

        var keyed = Service.All.Where(service => service.NeedsKey).ToList();
        Assert.Equal(samples.Count, keyed.Count);
        Assert.False(Service.Open.NeedsKey);
        Assert.Empty(Service.Open.KeyPattern);
        foreach (var service in keyed)
        {
            Assert.NotEmpty(service.SignIn);
            Assert.NotEmpty(service.CreateButton);
            Assert.NotEmpty(service.KeyPattern);
            var match = KeyShape.Read(samples[service.Name], service);
            Assert.NotNull(match);
            Assert.Equal(samples[service.Name], match.Key);
            Assert.Null(match.OtherService);
        }
    }

    [Theory]
    [InlineData("  sk-0123456789abcdef0123456789abcdef  \r\n")]
    [InlineData("\"sk-0123456789abcdef0123456789abcdef\"")]
    [InlineData("'sk-0123456789abcdef0123456789abcdef'")]
    [InlineData("`sk-0123456789abcdef0123456789abcdef`")]
    [InlineData("“sk-0123456789abcdef0123456789abcdef”")]
    [InlineData("‘sk-0123456789abcdef0123456789abcdef’")]
    [InlineData("\" sk-0123456789abcdef0123456789abcdef \"")]
    public void Takes_a_key_out_of_whitespace_and_quotes(string copied)
    {
        var match = KeyShape.Read(copied, Named("DeepSeek"));
        Assert.Equal(new KeyMatch(DeepSeekKey), match);
    }

    [Theory]
    [InlineData("DEEPSEEK_API_KEY=" + DeepSeekKey)]
    [InlineData("DEEPSEEK_API_KEY=\"" + DeepSeekKey + "\"")]
    [InlineData("export DEEPSEEK_API_KEY='" + DeepSeekKey + "'")]
    [InlineData("export API_KEY = \"" + DeepSeekKey + "\";")]
    [InlineData("set OPENAI_API_KEY=" + DeepSeekKey)]
    [InlineData("$env:DEEPSEEK_API_KEY=\"" + DeepSeekKey + "\"")]
    public void Takes_a_key_out_of_an_environment_line(string copied)
    {
        var match = KeyShape.Read(copied, Named("DeepSeek"));
        Assert.Equal(new KeyMatch(DeepSeekKey), match);
    }

    [Theory]
    [InlineData("DeepSeek", OpenRouterKey, "OpenRouter")]
    [InlineData("硅基流动", OpenRouterKey, "OpenRouter")]
    [InlineData("通义千问", OpenRouterKey, "OpenRouter")]
    [InlineData("智谱", GroqKey, "Groq")]
    [InlineData("DeepSeek", GeminiKey, "Gemini")]
    [InlineData("DeepSeek", NewGeminiKey, "Gemini")]
    [InlineData("DeepSeek", NewQwenKey, "通义千问")]
    [InlineData("硅基流动", NewQwenKey, "通义千问")]
    [InlineData("OpenRouter", GroqKey, "Groq")]
    [InlineData("Groq", GeminiKey, "Gemini")]
    [InlineData("Gemini", OpenRouterKey, "OpenRouter")]
    [InlineData("DeepSeek", OpenAiKey, "OpenAI")]
    [InlineData("硅基流动", OpenAiKey, "OpenAI")]
    [InlineData("硅基流动", ClaudeKey, "Claude")]
    [InlineData("OpenAI", ClaudeKey, "Claude")]
    [InlineData("Claude", OpenAiKey, "OpenAI")]
    [InlineData("豆包", OpenAiKey, "OpenAI")]
    [InlineData("OpenAI", OpenRouterKey, "OpenRouter")]
    [InlineData("DeepSeek", "export OPENROUTER_API_KEY=\"" + OpenRouterKey + "\"", "OpenRouter")]
    public void Recognises_another_services_distinct_prefix(string chosen, string copied, string detected)
    {
        var match = KeyShape.Read(copied, Named(chosen));
        Assert.NotNull(match);
        Assert.Equal(Named(detected), match.OtherService);
        Assert.False(string.IsNullOrWhiteSpace(match.Key));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   \r\n\t  ")]
    [InlineData("你好，今天去哪个世界玩？")]
    [InlineData("Your avatar is so cute!")]
    [InlineData("my key is " + DeepSeekKey)]
    [InlineData(DeepSeekKey + "\nsecond line")]
    [InlineData("https://platform.deepseek.com/api_keys")]
    [InlineData("https://api.deepseek.com/v1")]
    [InlineData("https://example.com/callback?api_key=" + GeminiKey)]
    [InlineData("sk-or-")]
    [InlineData("gsk_short")]
    [InlineData("AIza")]
    [InlineData("sk-0123456789abcdef 0123456789abcdef")]
    public void Ignores_ordinary_text_addresses_and_empty_clipboard(string copied)
    {
        foreach (var service in Service.All.Where(service => service.NeedsKey))
            Assert.Null(KeyShape.Read(copied, service));
    }

    [Fact]
    public void Knows_the_newer_shapes_too()
    {
        Assert.Equal(new KeyMatch(NewGeminiKey), KeyShape.Read(NewGeminiKey, Named("Gemini")));
        Assert.Equal(new KeyMatch(NewQwenKey), KeyShape.Read(NewQwenKey, Named("通义千问")));
        Assert.Equal(new KeyMatch(NewArkKey), KeyShape.Read(NewArkKey, Named("豆包")));
        Assert.Equal(new KeyMatch(NewArkKey), KeyShape.Read(NewArkKey, Named("豆包海外版")));
    }

    [Fact]
    public void Ignores_null_and_services_that_need_no_key()
    {
        Assert.Null(KeyShape.Read(null, Named("DeepSeek")));
        Assert.Null(KeyShape.Read(DeepSeekKey, Service.Ollama));
        Assert.Null(KeyShape.Read(DeepSeekKey, Service.Open));
    }

    [Fact]
    public void Rejects_very_long_text_without_backtracking()
    {
        string[] huge =
        [
            new('a', 200_000),
            "sk-" + new string('a', 200_000),
            new string('0', 200_000) + "." + new string('a', 100),
            "API_KEY=" + new string('a', 200_000),
            new string(' ', 200_000),
            "sk-or-" + new string('a', 400) + "!",
            new string('a', 450) + "." + new string('b', 40),
        ];

        var watch = Stopwatch.StartNew();
        foreach (var text in huge)
            foreach (var service in Service.All.Where(service => service.NeedsKey))
                Assert.Null(KeyShape.Read(text, service));
        Assert.True(watch.Elapsed < TimeSpan.FromMilliseconds(500), $"Took {watch.Elapsed.TotalMilliseconds:0} ms");
    }

    [Theory]
    [InlineData("custom-key-12345", "custom-key-12345")]
    [InlineData("  \"custom-key-12345\"  ", "custom-key-12345")]
    [InlineData("MY_KEY=custom-key-12345", "custom-key-12345")]
    [InlineData("base64token123456==", "base64token123456==")]
    [InlineData("0123456789", "0123456789")]
    public void Accepts_unknown_shapes_when_entered_by_hand(string entered, string expected) =>
        Assert.Equal(expected, KeyShape.ReadManual(entered));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("123456789")]
    [InlineData("has a space inside")]
    [InlineData("has\ttab\tinside")]
    [InlineData("line1\nline2")]
    [InlineData("这是一句没有空格的中文而已")]
    [InlineData("sk-ant-" + "admin01-0123456789abcdefghijklmnop")]
    [InlineData("sk-ant-" + "oat01-0123456789abcdefghijklmnop")]
    [InlineData("sk-admin-" + "0123456789abcdefghijklmnop")]
    public void Rejects_too_short_or_spaced_manual_keys(string? entered) =>
        Assert.Null(KeyShape.ReadManual(entered));

    [Fact]
    public void Keys_that_can_do_more_than_translate_go_to_nobody()
    {
        foreach (var service in Service.All)
            foreach (var key in new[] { "sk-ant-" + "admin01-0123456789abcdefghijklmnop", "sk-ant-" + "oat01-0123456789abcdefghijklmnop", "sk-admin-" + "0123456789abcdefghijklmnop" })
            {
                Assert.Null(KeyShape.Read(key, service));
                Assert.True(KeyShape.IsOfAnother(key, service));
            }
    }

    [Theory]
    [InlineData(OpenAiKey)]
    [InlineData(ClaudeKey)]
    [InlineData(ArkKey)]
    [InlineData(NewArkKey)]
    public void Hides_the_keys_of_every_service_in_what_others_read(string key)
    {
        Assert.Equal("错误：[redacted]，请重试", Redaction.HideKeys($"错误：{key}，请重试"));
        Assert.True(Redaction.HasSecret($"key {key}", new AppConfig()));
    }

    [Fact]
    public void Recognises_a_zhipu_key_for_every_other_service()
    {
        const string key = "0123456789abcdef0123456789abcdef.AbCdEfGhIjKlMnOp";
        foreach (var service in Service.All.Where(service => service.NeedsKey))
            Assert.Equal(service.Name == "智谱" ? null : "智谱", KeyShape.Read(key, service)!.OtherService?.Name);
    }

    [Fact]
    public void Notices_a_key_that_would_fit_another_service_better()
    {
        Service Find(string name) => Service.All.First(service => service.Name == name);
        Assert.True(KeyShape.FitsAnother("sk-0123456789abcdef0123456789abcdef", Find("智谱")));
        Assert.True(KeyShape.FitsAnother("sk-0123456789abcdef0123456789abcdef", Find("Groq")));
        Assert.False(KeyShape.FitsAnother("a-new-kind-of-key-2027", Find("智谱")));
        Assert.Null(KeyShape.ReadManual("https://open.bigmodel.cn/?key=0123456789"));
    }

    [Fact]
    public void Manual_key_limit_is_300_characters()
    {
        Assert.NotNull(KeyShape.ReadManual(new string('k', 300)));
        Assert.Null(KeyShape.ReadManual(new string('k', 301)));
    }

    [Theory]
    [InlineData(401, """{"error":{"message":"Invalid API key"}}""", ServiceFailure.WrongKey)]
    [InlineData(400, """{"error":{"message":"API key not valid"}}""", ServiceFailure.WrongKey)]
    [InlineData(402, """{"error":{"message":"Insufficient Balance"}}""", ServiceFailure.NoBalance)]
    [InlineData(403, """{"message":"Your balance is insufficient"}""", ServiceFailure.NoBalance)]
    [InlineData(429, """{"error":{"code":"1113","message":"quota"}}""", ServiceFailure.NoBalance)]
    [InlineData(403, """{"error":{"message":"Real-name verification required"}}""", ServiceFailure.NotAllowed)]
    [InlineData(429, """{"error":{"message":"Rate limit exceeded"}}""", ServiceFailure.None)]
    [InlineData(500, """{"error":{"message":"Server error"}}""", ServiceFailure.None)]
    [InlineData(502, "<html>The load balancer could not reach the server</html>", ServiceFailure.None)]
    [InlineData(403, """{"error":{"code":"AllocationQuota.FreeTierOnly","message":"The free tier of the model has been exhausted."}}""", ServiceFailure.NoBalance)]
    [InlineData(400, """{"error":{"code":"Arrearage","message":"Access denied, please make sure your account is in good standing."}}""", ServiceFailure.NoBalance)]
    [InlineData(403, """{"error":{"code":"AccessDenied.Unpurchased","message":"Access to model denied."}}""", ServiceFailure.NotAllowed)]
    [InlineData(400, """{"error":{"code":400,"message":"User location is not supported for the API use.","status":"FAILED_PRECONDITION"}}""", ServiceFailure.NotHere)]
    [InlineData(403, """{"error":{"message":"Access denied. Please check your network settings."}}""", ServiceFailure.NotHere)]
    [InlineData(404, """{"error":{"code":"ModelNotOpen","message":"Your account 21 has not activated the model doubao-seed. Please activate the model service in the Ark Console.","type":"NotFound"}}""", ServiceFailure.NotActivated)]
    [InlineData(404, """{"error":{"code":"InvalidEndpointOrModel.NotFound","message":"The model or endpoint x does not exist or you do not have access to it."}}""", ServiceFailure.NoModel)]
    [InlineData(429, """{"error":{"code":"SetLimitExceeded","message":"Your account [21] has reached the set usage limit for the [x] model, and the model service has been paused."}}""", ServiceFailure.FreeUsedUp)]
    [InlineData(429, """{"error":{"code":"QuotaExceeded","message":"Your account [21] has exhausted its free trial quota for the [x] model."}}""", ServiceFailure.FreeUsedUp)]
    [InlineData(403, """{"error":{"code":"AccountOverdueError","message":"The request failed because your account has an overdue balance."}}""", ServiceFailure.NoBalance)]
    [InlineData(401, """{"error":{"code":"AuthenticationError","message":"The API key format is incorrect."}}""", ServiceFailure.WrongKey)]
    [InlineData(429, """{"error":{"code":"insufficient_quota","message":"You exceeded your current quota, please check your plan and billing details."}}""", ServiceFailure.NoBalance)]
    [InlineData(403, """{"error":{"code":"unsupported_country_region_territory","message":"Country, region, or territory not supported"}}""", ServiceFailure.NotHere)]
    [InlineData(400, """{"type":"error","error":{"type":"invalid_request_error","message":"Your credit balance is too low to access the Anthropic API."}}""", ServiceFailure.NoBalance)]
    [InlineData(403, """{"error":{"type":"forbidden","message":"Request not allowed"}}""", ServiceFailure.NotHere)]
    [InlineData(404, """{"type":"error","error":{"type":"not_found_error","message":"model: claude-haiku-9"}}""", ServiceFailure.NoModel)]
    public async Task Tells_cloud_service_failures_apart(int status, string body, ServiceFailure expected)
    {
        var config = new AppConfig
        {
            Translation = { BaseUrl = "https://api.example.com/v1", Model = "m", Saved = { ["https://api.example.com/v1"] = new SavedService { ApiKey = "test-key-123" } } },
        };
        using var translator = new ChatTranslator(config, new FakeAnswer((HttpStatusCode)status, body));
        var error = await Assert.ThrowsAsync<UserFacingException>(() => translator.TranslateAsync("你好", null, CancellationToken.None));
        Assert.Equal(expected, error.Failure);
    }

    [Theory]
    [InlineData(400, """{"error":{"message":"API key not valid: test-key-***"}}""", true, "API key")]
    [InlineData(403, """{"error":{"message":"Access denied. Please check your network settings."}}""", false, "地区")]
    [InlineData(403, """{"error":{"code":"AllocationQuota.FreeTierOnly"}}""", false, "余额")]
    public async Task Explains_what_is_really_wrong(int status, string body, bool rejected, string expected)
    {
        var config = new AppConfig
        {
            Translation = { BaseUrl = "https://api.example.com/v1", Model = "m", Saved = { ["https://api.example.com/v1"] = new SavedService { ApiKey = "test-key-123" } } },
        };
        using var translator = new ChatTranslator(config, new FakeAnswer((HttpStatusCode)status, body));
        var error = await Assert.ThrowsAsync<UserFacingException>(() => translator.TranslateAsync("你好", null, CancellationToken.None));
        Assert.Equal(rejected, error.KeyRejected);
        Assert.Contains(expected, error.Message);
        Assert.DoesNotContain("test-key-", error.Message);
    }

    [Fact]
    public async Task Marks_connection_failures_and_bad_characters_clearly()
    {
        var bad = new AppConfig
        {
            Translation = { BaseUrl = "https://api.example.com/v1", Model = "m", Saved = { ["https://api.example.com/v1"] = new SavedService { ApiKey = "bad key" } } },
        };
        Assert.Equal(ServiceFailure.WrongKey, Assert.Throws<UserFacingException>(() => new ChatTranslator(bad)).Failure);

        var good = new AppConfig
        {
            Translation = { BaseUrl = "https://api.example.com/v1", Model = "m", Saved = { ["https://api.example.com/v1"] = new SavedService { ApiKey = "test-key-123" } } },
        };
        using var translator = new ChatTranslator(good, new OfflineHandler());
        var error = await Assert.ThrowsAsync<UserFacingException>(() => translator.TranslateAsync("你好", null, CancellationToken.None));
        Assert.Equal(ServiceFailure.Unreachable, error.Failure);
    }

    private sealed class FakeAnswer(HttpStatusCode status, string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel) =>
            Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
    }

    private sealed class OfflineHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel) =>
            throw new HttpRequestException("offline");
    }
}
