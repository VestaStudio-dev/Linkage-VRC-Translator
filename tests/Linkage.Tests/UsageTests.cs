using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace VrcTranslator.Tests;

public sealed class UsageTests : IDisposable
{
    private const string OpenAi = "https://api.openai.com/v1", Gemini = "https://generativelanguage.googleapis.com/v1beta/openai",
        Groq = "https://api.groq.com/openai/v1", OpenRouter = "https://openrouter.ai/api/v1", Zhipu = "https://open.bigmodel.cn/api/paas/v4",
        Doubao = "https://ark.cn-beijing.volces.com/api/v3", Claude = "https://api.anthropic.com/v1", DeepSeek = "https://api.deepseek.com/v1";

    private readonly string _folder = Directory.CreateTempSubdirectory("vrc-usage-").FullName;
    private DateTime _now = new(2026, 12, 30, 20, 0, 0);

    private string File => Path.Combine(_folder, "usage.json");

    private UsageMeter Meter(bool isKept = false) => new(isKept ? File : null) { Now = () => _now };

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    // ---- Counting ----

    [Fact]
    public async Task What_a_service_says_about_its_use_is_counted()
    {
        var meter = Meter();
        await TranslateAsync(Config(OpenAi, "gpt-6-luna"), meter, """data: {"choices":[],"usage":{"prompt_tokens":1000000,"completion_tokens":200000}}""");

        Assert.Equal((1, 1_200_000), (meter.Today.Requests, meter.Today.Tokens));
        Assert.Equal(0.1 + 0.1, meter.Today.Dollars, 6);
    }

    [Fact]
    public async Task Use_is_asked_for_only_where_services_know_the_question()
    {
        foreach (var (address, model, asks) in new[] { (OpenAi, "gpt-6-luna", true), (Gemini, "gemini-3.5-flash-lite", true), (Doubao, "doubao-seed-2-1-lite-260915", true),
                     (Service.Open.BaseUrl, Service.Open.DefaultModel, true), (Zhipu, "glm-4-flash-250414", false),
                     (OpenRouter, "deepseek/deepseek-v4.1-flash", false), ("https://test.invalid/v1", "x", false) })
        {
            var body = Assert.Single((await TranslateAsync(Config(address, model), Meter())).Calls);
            Assert.Equal(asks, (bool?)body["stream_options"]?["include_usage"] ?? false);
        }
    }

    [Fact]
    public async Task Without_numbers_it_is_estimated()
    {
        var meter = Meter();
        await TranslateAsync(Config(OpenAi, "gpt-6-luna"), meter);
        Assert.InRange(meter.Today.Tokens, 100, 400);
        Assert.InRange(meter.Today.Dollars, 0.00001, 0.0001);
    }

    [Fact]
    public async Task Claude_tells_both_numbers_in_different_parts()
    {
        var meter = Meter();
        var api = new FakeApi(
            """data: {"type":"message_start","message":{"usage":{"input_tokens":300,"output_tokens":1}}}""",
            """data: {"type":"content_block_delta","delta":{"type":"text_delta","text":"Hello"}}""",
            """data: {"type":"message_delta","delta":{"stop_reason":"end_turn"},"usage":{"output_tokens":12}}""");
        using var translator = new ChatTranslator(Config(Claude, "claude-haiku-5-5"), api) { Meter = meter };
        Assert.Equal("Hello", await translator.TranslateAsync("你好", null, CancellationToken.None));
        Assert.Equal(312, meter.Today.Tokens);
    }

    [Fact]
    public async Task OpenRouter_tells_what_it_really_took()
    {
        var meter = Meter();
        await TranslateAsync(Config(OpenRouter, "deepseek/deepseek-v4.1-flash"), meter, """data: {"choices":[{"delta":{"content":""}}],"usage":{"prompt_tokens":300,"completion_tokens":9,"cost":0.0123}}""");
        Assert.Equal(0.0123, meter.Today.Dollars, 6);
    }

    [Fact]
    public async Task A_request_that_is_turned_down_costs_nothing()
    {
        var meter = Meter();
        using var translator = new ChatTranslator(Config(OpenAi, "gpt-6-luna"), new FailingApi()) { Meter = meter };
        await Assert.ThrowsAsync<UserFacingException>(() => translator.TranslateAsync("你好", null, CancellationToken.None));
        Assert.Equal(0, meter.Today.Requests);
    }

    [Fact]
    public async Task A_question_that_nobody_waits_for_is_still_paid_for()
    {
        var meter = Meter();
        using var translator = new ChatTranslator(Config(OpenAi, "gpt-6-luna"), new SilentAtFirst()) { Meter = meter, AnswerLimit = TimeSpan.FromMilliseconds(50) };
        await translator.TranslateAsync("你好", null, CancellationToken.None);
        Assert.Equal(2, meter.Today.Requests);
    }

    [Theory]
    [InlineData("http://127.0.0.1:11434/v1")]
    [InlineData("http://localhost:1234/v1")]
    public async Task This_PC_is_never_counted(string address)
    {
        var meter = Meter();
        await TranslateAsync(Config(address, "qwen"), meter);
        Assert.Equal(0, meter.Today.Requests);
        Assert.Null(UsageView.Of(Config(address, "qwen").Translation, meter));
    }

    // ---- Prices ----

    [Fact]
    public void Every_model_to_choose_from_has_a_price()
    {
        foreach (var service in Service.All.Where(service => !service.IsLocal))
            foreach (var model in service.Choices.Select(choice => choice.Id).Append(service.DefaultModel).Append(service.PaidModel))
                Assert.True(Prices.Of(service, model) is { IsGuess: false }, $"{service.Name} {model}");
    }

    [Fact]
    public void The_recommended_model_is_a_cheap_one()
    {
        foreach (var service in Service.All.Where(service => service.Choices.Count > 0))
        {
            var prices = service.Choices.Select(choice => Prices.Of(service, choice.Id)!.Value.Of(330, 26)).ToList();
            Assert.True(prices[0] <= prices.Min() * 4, service.Name);
        }
    }

    [Fact]
    public void An_unknown_model_counts_as_an_expensive_one_and_an_unknown_service_not_at_all()
    {
        Assert.True(Prices.Of(Gemini, "gemini-9-ultra") is { IsGuess: true, IsFree: false });
        Assert.Null(Prices.Of("https://my.example.com/v1", "anything"));
    }

    [Theory]
    [InlineData(2, true)] // Wednesday, 10:00 in Beijing.
    [InlineData(5, false)] // 13:00
    [InlineData(12, false)] // 20:00
    [InlineData(74, false)] // Saturday, 10:00
    public void DeepSeek_costs_half_while_few_people_work(int hoursUtc, bool isFull)
    {
        var service = Service.Find(DeepSeek);
        var time = new DateTime(2026, 12, 30, 0, 0, 0, DateTimeKind.Utc).AddHours(hoursUtc);
        Assert.Equal(Prices.Of(service, "deepseek-flash")!.Value.Input / (isFull ? 1 : 2), Prices.Now(service, "deepseek-flash", time)!.Value.Input);
        // The others do not look at the clock.
        Assert.Equal(Prices.Of(OpenAi, "gpt-6-luna"), Prices.Now(Service.Find(OpenAi), "gpt-6-luna", time));
    }

    [Fact]
    public void Prices_are_told_in_sentences()
    {
        Texts.Use(Texts.Chinese);
        Assert.Matches(@"^\$1 大约翻 \d\d,000 句。$", Prices.Of(OpenAi, "gpt-6-luna")!.Value.InWords(UsageMode.Normal));
        Assert.Equal("免费。", Prices.Of(Zhipu, "glm-4-flash-250414")!.Value.InWords(UsageMode.Normal));
        Assert.Equal("免费。", Prices.Of(Service.Open, Service.Open.DefaultModel)!.Value.InWords(UsageMode.Normal));
        var price = Prices.Of(OpenAi, "gpt-6-luna")!.Value;
        Assert.True(price.SentencesPerUnit(UsageMode.Save) > price.SentencesPerUnit(UsageMode.Normal));
        Assert.True(price.SentencesPerUnit(UsageMode.Normal) > price.SentencesPerUnit(UsageMode.Best));
    }

    // ---- The limit ----

    [Fact]
    public async Task At_the_limit_nothing_more_is_sent_until_the_player_allows_it_or_the_day_is_over()
    {
        var (meter, config) = (Meter(), Config(OpenAi, "gpt-6-luna"));
        config.Translation.DailyLimit = 0.3;
        var api = new FakeApi();
        using var translator = new ChatTranslator(config, api) { Meter = meter };
        meter.Add(Service.Find(OpenAi), "gpt-6-luna", 3_000_000, 0);

        var stopped = await Assert.ThrowsAsync<UserFacingException>(() => translator.TranslateAsync("你好", null, CancellationToken.None));
        Assert.Equal((ServiceFailure.LimitReached, false), (stopped.Failure, stopped.Retryable));
        Assert.Empty(api.Calls);

        meter.AllowMore();
        await translator.TranslateAsync("你好", null, CancellationToken.None);
        meter.Add(Service.Find(OpenAi), "gpt-6-luna", 3_000_000, 0);
        await Assert.ThrowsAsync<UserFacingException>(() => translator.TranslateAsync("你好", null, CancellationToken.None));

        // A change in the settings counts at once, without starting again.
        config.Translation.DailyLimit = 0;
        await translator.TranslateAsync("你好", null, CancellationToken.None);
        config.Translation.DailyLimit = 0.3;
        _now = _now.AddHours(5);
        await translator.TranslateAsync("你好", null, CancellationToken.None);
    }

    [Fact]
    public async Task The_last_part_of_the_limit_is_kept_for_what_the_player_says()
    {
        var (meter, config) = (Meter(), Config(OpenAi, "gpt-6-luna"));
        using var others = new ChatTranslator(config, new FakeApi()) { Meter = meter, IsForOthers = true };
        using var own = new ChatTranslator(config, new FakeApi()) { Meter = meter };
        await others.TranslateAsync("Hello", null, CancellationToken.None);
        while (UsageView.Of(config.Translation, meter)!.Part < 0.85) meter.Add(Service.Find(OpenAi), "gpt-6-luna", 10_000, 0);

        Assert.False(meter.IsOver(config.Translation, "gpt-6-luna"));
        var stopped = await Assert.ThrowsAsync<UserFacingException>(() => others.TranslateAsync("Hello", null, CancellationToken.None));
        Assert.Equal(ServiceFailure.LimitReached, stopped.Failure);
        await own.TranslateAsync("你好", null, CancellationToken.None);
        meter.AllowMore();
        await others.TranslateAsync("Hello", null, CancellationToken.None);
    }

    [Fact]
    public void Free_requests_are_shared_the_same_way()
    {
        var meter = Meter();
        var (free, open) = (Config(OpenRouter, "google/gemma-4-26b-a4b-it:free").Translation, Config(Service.Open.BaseUrl, Service.Open.DefaultModel).Translation);
        for (var i = 0; i < 39; i++) meter.Add(Service.Find(OpenRouter), free.Model, 300, 20);
        Assert.False(UsageView.IsKeptForPlayer(free, free.Model, meter));
        meter.Add(Service.Find(OpenRouter), free.Model, 300, 20);
        Assert.True(UsageView.IsKeptForPlayer(free, free.Model, meter));
        for (var i = 0; i < 9; i++) meter.Add(Service.Find(OpenRouter), free.Model, 300, 20);
        Assert.True(UsageView.IsKeptForPlayer(free, free.Model, meter));
        // It goes on answering, so this account may use more.
        meter.Add(Service.Find(OpenRouter), free.Model, 300, 20);
        Assert.False(UsageView.IsKeptForPlayer(free, free.Model, meter));
        Assert.False(UsageView.IsKeptForPlayer(open, open.Model, meter));
        Assert.False(UsageView.IsKeptForPlayer(Config("http://127.0.0.1:11434/v1", "qwen").Translation, "qwen", meter));
    }

    [Fact]
    public void What_is_free_goes_on_after_the_limit()
    {
        var meter = Meter();
        meter.Add(Service.Find(OpenAi), "gpt-6-luna", 9_000_000, 0);
        Assert.True(meter.IsOver(Config(OpenAi, "gpt-6-luna").Translation, "gpt-6-luna"));
        Assert.True(meter.IsOver(Config(Gemini, "gemini-3.5-flash-lite").Translation, "gemini-3.5-flash-lite"));
        Assert.False(meter.IsOver(Config(Zhipu, "glm-4-flash-250414").Translation, "glm-4-flash-250414"));
        Assert.False(meter.IsOver(Config(OpenRouter, "google/gemma-4-26b-a4b-it:free").Translation, "google/gemma-4-26b-a4b-it:free"));
        Assert.False(meter.IsOver(Config(Service.Open.BaseUrl, Service.Open.DefaultModel).Translation, Service.Open.DefaultModel));
        Assert.False(meter.IsOver(Config("http://127.0.0.1:11434/v1", "qwen").Translation, "qwen"));
    }

    [Fact]
    public void Free_requests_of_a_day_are_counted_against_their_number_and_cost_nothing()
    {
        Texts.Use(Texts.Chinese);
        var (meter, config) = (Meter(), Config(Groq, "openai/gpt-oss-20b"));
        for (var i = 0; i < 50; i++) meter.Add(Service.Find(Groq), "openai/gpt-oss-20b", 300, 20);
        Assert.Equal(0, meter.Today.Dollars);
        Assert.Equal((0.5, "今天 50 / 100 次，免费"), (UsageView.Of(config.Translation, meter)!.Part!.Value, UsageView.Of(config.Translation, meter)!.Text));

        // Only an account with money in it gets this far.
        for (var i = 0; i < 60; i++) meter.Add(Service.Find(Groq), "openai/gpt-oss-20b", 300, 20);
        Assert.True(meter.Today.Dollars > 0);
        Assert.StartsWith("今天约", UsageView.Of(config.Translation, meter)!.Text);
    }

    [Fact]
    public void The_bar_shows_the_money_of_the_service()
    {
        Texts.Use(Texts.Chinese);
        var (meter, config) = (Meter(), Config(OpenAi, "gpt-6-luna"));
        Assert.Equal("今天约 $0.00 / $0.30", UsageView.Of(config.Translation, meter)!.Text);
        meter.Add(Service.Find(OpenAi), "gpt-6-luna", 10_000, 0);
        Assert.Equal("今天约 < $0.01 / $0.30", UsageView.Of(config.Translation, meter)!.Text);
        meter.Add(Service.Find(OpenAi), "gpt-6-luna", 2_490_000, 0);
        var view = UsageView.Of(config.Translation, meter)!;
        Assert.Equal(("今天约 $0.25 / $0.30", true, false), (view.Text, view.IsClose, view.IsOver));
        config.Translation.DailyLimit = 0;
        Assert.Equal(("今天约 $0.25", null), (UsageView.Of(config.Translation, meter)!.Text, UsageView.Of(config.Translation, meter)!.Part));

        var yuan = Config(Doubao, "doubao-seed-2-1-lite-260915");
        Assert.Equal("今天约 ¥1.75 / ¥2", UsageView.Of(yuan.Translation, meter)!.Text);
    }

    // ---- Keeping it ----

    [Fact]
    public void Numbers_are_kept_for_a_month_and_nothing_else_is()
    {
        using (var meter = Meter(isKept: true))
        {
            for (var day = 0; day < 40; day++)
            {
                _now = _now.AddDays(1);
                meter.Add(Service.Find(OpenAi), "gpt-6-luna", 1_000_000, 0, forOthers: day % 2 == 0);
            }
        }
        var again = Meter(isKept: true);
        Assert.Equal((1, 0.1), (again.Today.Requests, Math.Round(again.Today.Dollars, 6)));
        Assert.Equal((30, 3.0, 15), (again.Month.Requests, Math.Round(again.Month.Dollars, 6), again.Month.ForOthers));
        Assert.Equal(31, JsonNode.Parse(System.IO.File.ReadAllText(File))!.AsObject().Count);
        Assert.False(System.IO.File.Exists(File + ".part"));
    }

    [Fact]
    public async Task Neither_the_key_nor_what_was_said_gets_into_the_file()
    {
        var config = Config(OpenAi, "gpt-6-luna");
        config.Translation.ApiKey = "sk-proj-secret";
        using (var meter = Meter(isKept: true)) await TranslateAsync(config, meter);
        var kept = System.IO.File.ReadAllText(File);
        Assert.Contains("gpt-6-luna", kept);
        Assert.DoesNotContain("secret", kept);
        Assert.DoesNotContain("Hello", kept);
        Assert.DoesNotContain("你好", kept);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{ not json")]
    [InlineData("null")]
    [InlineData("""{"2026-12-30":null}""")]
    [InlineData("""{"2026-12-30":{"dollars":-5,"models":null}}""")]
    public void A_damaged_file_starts_again(string content)
    {
        System.IO.File.WriteAllText(File, content);
        using var meter = Meter(isKept: true);
        Assert.Equal(0, meter.Today.Requests);
        meter.Add(Service.Find(OpenAi), "gpt-6-luna", 1, 1);
        Assert.Equal(1, meter.Today.Requests);
    }

    // ---- Using less ----

    [Fact]
    public void What_is_sent_grows_with_the_mode_and_stays_small()
    {
        var config = Config(OpenAi, "gpt-6-luna");
        foreach (var (word, meaning) in AppConfig.Default().Glossary) config.Glossary[word] = meaning;
        config.Glossary["小桃"] = "Momo";
        config.Tone = "cute";
        var sizes = new List<double>();
        foreach (var plan in UsagePlan.All)
        {
            config.Translation.Usage = plan.Mode;
            var prompt = ChatTranslator.BuildSystemPrompt(config, text: "这个地图好漂亮");
            sizes.Add(UsageBill.Estimate(prompt));
            Assert.Contains("地图: world", prompt);
            // Names are always there, because the recognizer writes them in many ways.
            Assert.Contains("小桃: Momo", prompt);
            Assert.Equal(plan.AllWords, prompt.Contains("手柄"));
            Assert.Contains("cute", prompt);
        }
        Assert.Equal(sizes.Order(), sizes);
        Assert.InRange(sizes[0], 100, 260);
        Assert.InRange(sizes[1], 250, 520);
    }

    [Fact]
    public void The_promised_number_of_sentences_fits_what_is_really_sent()
    {
        var config = Config(OpenAi, "gpt-6-luna");
        foreach (var (word, meaning) in AppConfig.Default().Glossary) config.Glossary[word] = meaning;
        foreach (var plan in UsagePlan.All)
        {
            config.Translation.Usage = plan.Mode;
            // Fifteen or so for a sentence and its translation each, and a few around every message.
            var tokens = UsageBill.Estimate(ChatTranslator.BuildSystemPrompt(config, text: "我们换一个地图吧")) + Math.Min(plan.Turns, 6) * 38 + 20;
            Assert.True(plan.Tokens.Input >= tokens && plan.Tokens.Input < tokens * 1.8, $"{plan.Name}: {tokens:0}");
        }
    }

    [Theory]
    [InlineData(UsageMode.Save, 1)]
    [InlineData(UsageMode.Normal, 3)]
    [InlineData(UsageMode.Best, 6)]
    public async Task Fewer_earlier_sentences_go_along_when_saving(UsageMode mode, int turns)
    {
        var config = Config(OpenAi, "gpt-6-luna");
        // A change counts at once for what was said before.
        config.Translation.Usage = UsageMode.Best;
        var api = new FakeApi();
        using var translator = new ChatTranslator(config, api) { Meter = null };
        for (var i = 0; i < 8; i++) translator.Remember($"S{i}", $"T{i}");
        config.Translation.Usage = mode;
        await translator.TranslateAsync("你好", null, CancellationToken.None);
        Assert.Equal(1 + 2 * turns + 1, api.Calls[0]["messages"]!.AsArray().Count);
    }

    [Theory]
    [InlineData(OpenAi, "gpt-6-luna", UsageMode.Normal, 1)]
    [InlineData(OpenAi, "gpt-6-luna", UsageMode.Save, 0)]
    [InlineData(Gemini, "gemini-3.5-flash-lite", UsageMode.Normal, 0)]
    [InlineData(Gemini, "gemini-3.5-flash-lite", UsageMode.Best, 1)]
    [InlineData(OpenRouter, "google/gemma-4-26b-a4b-it:free", UsageMode.Normal, 0)]
    [InlineData(OpenRouter, "deepseek/deepseek-v4.1-flash", UsageMode.Normal, 1)]
    [InlineData("https://index-translate.bilibili.com/v1", "Index-Translate-35B-A3B", UsageMode.Save, 1)]
    [InlineData("http://127.0.0.1:11434/v1", "qwen", UsageMode.Save, int.MaxValue)]
    public void Asking_ahead_of_time_depends_on_what_it_costs(string address, string model, UsageMode mode, int expected)
    {
        var config = Config(address, model).Translation;
        config.Usage = mode;
        Assert.Equal(expected, UsagePlan.GuessesPerSentence(config));
    }

    [Fact]
    public void Open_service_has_no_usage_modes_and_stays_normal()
    {
        var open = Config(Service.Open.BaseUrl, Service.Open.DefaultModel).Translation;
        open.Usage = UsageMode.Save;
        Assert.False(UsagePlan.HasModes(open));
        Assert.Equal(UsageMode.Normal, UsagePlan.Of(open).Mode);
        Assert.True(UsagePlan.HasModes(Config(OpenAi, "gpt-6-luna").Translation));
        Assert.False(UsagePlan.HasModes(Config("http://127.0.0.1:11434/v1", "qwen").Translation));
    }

    [Fact]
    public void A_sentence_is_only_translated_ahead_of_time_as_often_as_allowed()
    {
        var translator = new Counting();
        var worker = new TranslationWorker(translator) { GuessesPerSentence = () => 1 };
        worker.Prepare("我觉得");
        worker.Discard();
        worker.Prepare("我觉得这个");
        Assert.Equal(1, translator.Calls);

        translator = new Counting();
        worker = new TranslationWorker(translator) { GuessesPerSentence = () => 0 };
        worker.Prepare("我觉得");
        Assert.Equal(0, translator.Calls);
    }

    [Fact]
    public async Task The_same_short_sentence_is_only_asked_for_once()
    {
        var (config, api, meter) = (Config(OpenAi, "gpt-6-luna"), new FakeApi(), Meter());
        using var translator = new ChatTranslator(config, api) { Meter = meter, ReusesAnswers = true };
        string? shown = null;
        Assert.Equal("Hello", await translator.TranslateAsync("哈哈哈", null, CancellationToken.None));
        Assert.Equal("Hello", await translator.TranslateAsync("哈哈哈", soFar => shown = soFar, CancellationToken.None));
        Assert.Equal(("Hello", 1, 1), (shown, api.Calls.Count, meter.Today.Requests));

        // Another tone needs other words, and a long sentence hardly comes twice.
        config.Tone = "cute";
        await translator.TranslateAsync("哈哈哈", null, CancellationToken.None);
        Assert.Equal(2, api.Calls.Count);
        var story = new string('好', 40);
        await translator.TranslateAsync(story, null, CancellationToken.None);
        await translator.TranslateAsync(story, null, CancellationToken.None);
        Assert.Equal(4, api.Calls.Count);
    }

    [Fact]
    public void Settings_keep_the_mode_and_the_limit()
    {
        var path = Path.Combine(_folder, "config.json");
        var config = AppConfig.Default();
        Assert.Equal((UsageMode.Normal, 0.3), (config.Translation.Usage, config.Translation.DailyLimit));
        (config.Translation.Usage, config.Translation.DailyLimit) = (UsageMode.Save, 1.5);
        config.Save(path);
        Assert.Equal((UsageMode.Save, 1.5), (AppConfig.Load(path).Translation.Usage, AppConfig.Load(path).Translation.DailyLimit));

        System.IO.File.WriteAllText(path, """{"translation":{"dailyLimit":-3}}""");
        Assert.Equal(0.3, AppConfig.Load(path).Translation.DailyLimit);
    }

    // ---- Helpers ----

    private static AppConfig Config(string address, string model) => new() { Translation = { BaseUrl = address, Model = model, ReasoningEffort = null } };

    private static async Task<FakeApi> TranslateAsync(AppConfig config, UsageMeter meter, params string[] more)
    {
        var api = new FakeApi([Piece("Hello"), .. more]);
        using var translator = new ChatTranslator(config, api) { Meter = meter };
        Assert.Equal("Hello", await translator.TranslateAsync("你好", null, CancellationToken.None));
        return api;
    }

    private static string Piece(string text) => """data: {"choices":[{"delta":{"content":""" + JsonSerializer.Serialize(text) + "}}]}";

    private static HttpResponseMessage Answer(IEnumerable<string> lines) =>
        new() { Content = new StringContent(string.Join('\n', lines) + "\ndata: [DONE]\n", Encoding.UTF8, "text/event-stream") };

    private sealed class FakeApi(params string[] lines) : HttpMessageHandler
    {
        public List<JsonObject> Calls { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            Calls.Add(JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancel))!.AsObject());
            return Answer(lines.Length > 0 ? lines : [Piece("Hello")]);
        }
    }

    private sealed class FailingApi : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.TooManyRequests) { Content = new StringContent("{}") });
    }

    private sealed class SilentAtFirst : HttpMessageHandler
    {
        private int _calls;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            if (++_calls == 1) await Task.Delay(Timeout.Infinite, cancel);
            return Answer([Piece("Hello")]);
        }
    }

    private sealed class Counting : ITranslator
    {
        public int Calls { get; private set; }

        public Task<string> TranslateAsync(string text, Action<string>? onProgress, CancellationToken cancel)
        {
            Calls++;
            return new TaskCompletionSource<string>().Task;
        }

        public void Remember(string text, string translation) { }
    }
}
