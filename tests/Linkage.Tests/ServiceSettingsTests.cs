using System.Text.Json.Nodes;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace VrcTranslator.Tests;

public class ServiceSettingsTests
{
    [Theory]
    [InlineData(" https://api.example.com/v1/ ", "https://api.example.com/v1")]
    [InlineData("api.example.com/v1", "https://api.example.com/v1")]
    [InlineData("https://api.example.com/v1/chat/completions", "https://api.example.com/v1")]
    [InlineData("localhost:1234/v1", "http://localhost:1234/v1")]
    [InlineData("192.168.1.5:1234/v1", "http://192.168.1.5:1234/v1")]
    [InlineData("", "")]
    public void Understands_addresses_the_way_people_paste_them(string pasted, string address) =>
        Assert.Equal(address, TranslationConfig.CleanAddress(pasted));

    [Theory]
    [InlineData("")]
    [InlineData("ftp://example.com")]
    [InlineData("https://")]
    public void Says_so_before_starting_when_the_address_cannot_work(string address) =>
        Assert.Contains("地址", new TranslationConfig { BaseUrl = address, Model = "some-model" }.FindMissing());

    [Theory]
    [InlineData("http://127.0.0.1:11434/v1", true)]
    [InlineData("http://localhost:1234/v1", true)]
    [InlineData("https://[::1]:8443/v1", true)]
    [InlineData("https://api.deepseek.com/v1", false)]
    [InlineData("file:///C:/models", false)]
    [InlineData("not an address", false)]
    [InlineData("", false)]
    public void Knows_whether_a_service_runs_on_this_PC_without_throwing(string address, bool local) =>
        Assert.Equal(local, new TranslationConfig { BaseUrl = address }.IsLocal);

    [Fact]
    public void Switching_services_keeps_keys_and_models_separate_and_sets_reasoning_effort_only_for_Ollama()
    {
        var deepseek = Service.All.First(service => service.Name == "DeepSeek");
        var zhipu = Service.All.First(service => service.Name == "智谱");
        var translation = new TranslationConfig
        {
            BaseUrl = zhipu.BaseUrl,
            Model = "glm-custom",
            ApiKeyEnv = "OLD_KEY_ENV",
            ReasoningEffort = "none",
        };
        translation.SavedFor(zhipu.BaseUrl).ApiKey = "key-zhipu";

        translation.SwitchTo(deepseek.BaseUrl, "deepseek-chat");
        Assert.Equal(deepseek.BaseUrl, translation.BaseUrl);
        Assert.Equal("deepseek-chat", translation.Model);
        Assert.Equal("", translation.ApiKeyEnv);
        Assert.Equal("", translation.ResolveApiKey());
        Assert.Null(translation.ReasoningEffort);
        Assert.Equal("glm-custom", translation.Saved[zhipu.BaseUrl].Model);
        Assert.Equal("key-zhipu", translation.Saved[zhipu.BaseUrl].ApiKey);

        // Switching to Ollama turns ReasoningEffort back on; another local server does not.
        translation.SwitchTo(Service.Ollama.BaseUrl, "qwen3.5:4b");
        Assert.Equal("none", translation.ReasoningEffort);
        translation.SwitchTo("http://127.0.0.1:1234/v1");
        Assert.Null(translation.ReasoningEffort);
        Assert.Equal("", translation.Model);

        // Coming back restores the saved key and model.
        translation.SwitchTo(zhipu.BaseUrl);
        Assert.Equal("glm-custom", translation.Model);
        Assert.Equal("key-zhipu", translation.ResolveApiKey());
        Assert.Null(translation.ReasoningEffort);
    }

    [Fact]
    public void Switching_away_protects_a_key_written_in_the_file_by_hand()
    {
        var path = Path.GetTempFileName();
        try
        {
            var zhipu = Service.All.First(service => service.Name == "智谱");
            var deepseek = Service.All.First(service => service.Name == "DeepSeek");
            File.WriteAllText(path, $$$"""{"translation":{"baseUrl":"{{{zhipu.BaseUrl}}}","model":"glm-4-flash","apiKey":"sk-typed-by-hand"}}""");
            var translation = AppConfig.Load(path).Translation;

            translation.SwitchTo(deepseek.BaseUrl, deepseek.DefaultModel);
            Assert.Equal("", translation.ApiKey);
            Assert.Equal("", translation.ResolveApiKey());
            Assert.Equal("sk-typed-by-hand", translation.Saved[zhipu.BaseUrl].ApiKey);
            Assert.NotEmpty(translation.Saved[zhipu.BaseUrl].ProtectedKey);

            // A hand-written key without an address is cleared and never attached to the next service.
            var orphan = new TranslationConfig { BaseUrl = "", ApiKey = "sk-orphan" };
            orphan.SwitchTo(deepseek.BaseUrl);
            Assert.Equal("", orphan.ApiKey);
            Assert.Equal("", orphan.ResolveApiKey());
            Assert.DoesNotContain("", orphan.Saved.Keys);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void A_key_written_in_the_file_by_hand_replaces_the_one_before()
    {
        var service = Service.All.First(s => s.NeedsKey);
        var translation = new TranslationConfig { BaseUrl = service.BaseUrl, ApiKey = "new-key" };
        translation.SavedFor(service.BaseUrl).ApiKey = "old-key";
        Assert.Equal("new-key", translation.ResolveApiKey());

        translation.ProtectPlainKey();
        Assert.Equal("", translation.ApiKey);
        Assert.Equal("new-key", translation.ResolveApiKey());
    }

    [Fact]
    public async Task Keeps_a_key_with_its_service_while_the_settings_are_being_changed()
    {
        var config = new AppConfig { Translation = Use("https://a.example/v1", "model-a", "key-a") };
        var sent = new Recorder();
        using var translator = new ChatTranslator(config, sent);

        config.Translation.BaseUrl = "https://b.example/v1";
        config.Translation.Model = "";
        await translator.TranslateAsync("你好", null, CancellationToken.None);

        Assert.Equal("a.example", sent.Request!.RequestUri!.Host);
        Assert.Equal("key-a", sent.Request.Headers.Authorization!.Parameter);
        Assert.Contains("model-a", sent.Body);
    }

    [Fact]
    public void Explains_a_key_that_was_not_copied_cleanly()
    {
        var config = new AppConfig { Translation = Use("https://a.example/v1", "model-a", "key，a") };
        Assert.Contains("API key", Assert.Throws<UserFacingException>(() => new ChatTranslator(config)).Message);
    }

    [Theory]
    [InlineData(401, "API key")]
    [InlineData(402, "余额")]
    [InlineData(404, "model-a")]
    [InlineData(429, "太多")]
    [InlineData(400, "too long")]
    public async Task Turns_errors_of_the_service_into_something_to_do(int status, string expected)
    {
        var config = new AppConfig { Translation = Use("https://a.example/v1", "model-a", "key-a") };
        using var translator = new ChatTranslator(config, new Recorder((HttpStatusCode)status, """{"error":{"message":"too long key-a"}}"""));
        var error = await Assert.ThrowsAsync<UserFacingException>(() => translator.TranslateAsync("你好", null, CancellationToken.None));
        Assert.Contains(expected, error.Message);
        Assert.DoesNotContain("{", error.Message);
        Assert.DoesNotContain("key-a", error.Message);
    }

    [Theory]
    [InlineData("密钥sk-1234567890abcdef不对", "密钥[redacted]不对")]
    [InlineData("Incorrect key sk-12345****cdef.", "Incorrect key [redacted]")]
    [InlineData("a task-force and a disk-space-problem", "a task-force and a disk-space-problem")]
    public void Hides_everything_that_looks_like_a_key(string text, string expected) => Assert.Equal(expected, Redaction.HideKeys(text));

    [Fact]
    public void Tells_a_copied_key_from_other_text_and_from_the_keys_of_others()
    {
        const string key = "sk-1234567890abcdef1234567890abcdef";
        Assert.True(KeyShape.IsJust(key, $" export API_KEY=\"{key}\" "));
        Assert.False(KeyShape.IsJust(key, $"my notes: {key}"));
        Assert.False(KeyShape.IsJust(key, null));

        var deepSeek = Service.All.First(service => service.Name == "DeepSeek");
        Assert.False(KeyShape.IsOfAnother(key, deepSeek));
        Assert.True(KeyShape.IsOfAnother("sk-or-v1-" + new string('a', 64), deepSeek));
        Assert.True(KeyShape.IsOfAnother("sk-ant-1234567890", deepSeek));
        // A shape nobody knows may be a new one.
        Assert.False(KeyShape.IsOfAnother("something-new-0123", deepSeek));
    }

    [Fact]
    public void Neither_shows_a_password_in_an_address_nor_loses_a_key_written_by_hand()
    {
        Assert.False(TranslationConfig.IsAddress("https://name:password@api.example.com/v1"));
        var config = Use("https://api.example.com/v1", "model-a", "key-a");
        config.ApiKey = "  ";
        config.ProtectPlainKey();
        Assert.Equal("key-a", config.ResolveApiKey());
        config.ApiKey = " key-b ";
        config.ProtectPlainKey();
        Assert.Equal(("key-b", ""), (config.ResolveApiKey(), config.ApiKey));
    }

    [Fact]
    public void Leaves_no_second_file_with_keys_when_saving_fails()
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        try
        {
            // A folder with this name cannot be replaced by a file.
            var path = Path.Combine(folder, "config.json");
            Directory.CreateDirectory(path);
            Assert.ThrowsAny<Exception>(() => new AppConfig { Translation = Use("https://api.example.com/v1", "model-a", "key-a") }.Save(path));
            Assert.Empty(Directory.GetFiles(folder));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Theory]
    [InlineData("http://api.example.com/v1", true)]
    [InlineData("http://8.8.8.8/v1", true)]
    [InlineData("http://172.32.0.1/v1", true)]
    // .NET itself turns this name into localhost before it connects.
    [InlineData("http://loopback/v1", false)]
    [InlineData("http://[2001:db8::1]/v1", true)]
    [InlineData("https://api.example.com/v1", false)]
    [InlineData("http://localhost:1234/v1", false)]
    [InlineData("http://127.0.0.1:1234/v1", false)]
    [InlineData("http://192.168.1.20:1234/v1", false)]
    [InlineData("http://172.16.0.1/v1", false)]
    [InlineData("http://10.0.0.5/v1", false)]
    [InlineData("http://[fe80::1]/v1", false)]
    public void Never_sends_a_key_where_others_can_read_it(string address, bool refused)
    {
        var config = new AppConfig { Translation = Use(address, "model-a", "key-a") };
        Assert.Equal(refused, config.Translation.FindMissing() != null);
        if (address.Contains("loopback")) Assert.Equal("localhost", new Uri(address).IdnHost);
        if (refused) Assert.Contains("https", Assert.Throws<UserFacingException>(() => new ChatTranslator(config)).Message);
        else new ChatTranslator(config).Dispose();

        // Without a key there is nothing to give away.
        config.Translation = Use(address, "model-a", "");
        Assert.Null(config.Translation.FindMissing());
        new ChatTranslator(config).Dispose();
    }

    [Theory]
    [InlineData(null, "qwen3-embedding:0.6b", "qwen2.5-coder:32b")]
    [InlineData("qwen3:14b", "qwen3-embedding:0.6b", "gemma3:12b", "qwen3:14b")]
    [InlineData("qwen3.5:4b", "qwen3:14b", "qwen3.5:4b")]
    public void Suggests_only_models_that_can_chat(string? expected, params string[] installed) =>
        Assert.Equal(expected, Service.Ollama.Suggest(installed));

    [Theory]
    [InlineData("gemini-3.5-flash-lite", "gemini-2.5-flash-lite", "gemini-3.5-flash-lite", "gemini-3.5-flash")]
    [InlineData("gemini-4-flash-lite", "gemini-2.5-flash-lite", "gemini-3-flash-lite", "gemini-4-flash-lite", "gemini-4-flash-lite-image")]
    [InlineData("gemini-3-flash", "gemini-2.0-flash", "gemini-3-flash", "gemini-2.5-pro")]
    public void The_newest_model_is_suggested_not_the_first_in_the_list(string expected, params string[] offered) =>
        Assert.Equal(expected, Service.All.First(service => service.BaseUrl.Contains("googleapis")).Suggest(offered));

    [Fact]
    public void Built_in_service_uses_its_own_model()
    {
        Assert.True(Service.BuiltIn.IsLocal);
        Assert.Equal(LocalModel.Standard.Name, Service.BuiltIn.DefaultModel);
        Assert.Equal(LocalModel.Standard.Name, Service.BuiltIn.Suggest([LocalModel.Standard.Name]));
        Assert.Empty(Service.BuiltIn.Tag);
    }

    [Fact]
    public void Every_cloud_service_has_a_default_that_it_would_suggest_itself()
    {
        foreach (var service in Service.All.Where(service => !service.IsLocal))
        {
            Assert.Equal(service.DefaultModel, service.Suggest([service.DefaultModel]));
            Assert.NotEmpty(service.Note);
            Assert.NotEmpty(service.Tag);
            Assert.InRange(service.Tag.Length, 1, 16);
        }
        Assert.Empty(Service.Ollama.Tag);
    }

    [Theory]
    [InlineData("B 站 Index", "Index-Translate-35B-A3B", "chat_template_kwargs", """{"enable_thinking":false}""")]
    [InlineData("DeepSeek", "deepseek-flash", "thinking", """{"type":"disabled"}""")]
    [InlineData("通义千问", "qwen3.8-flash", "enable_thinking", "false")]
    [InlineData("硅基流动", "Qwen/Qwen3.5-4B", "enable_thinking", "false")]
    [InlineData("OpenRouter", "google/gemma-4-26b-a4b-it:free", "reasoning", """{"enabled":false}""")]
    [InlineData("OpenRouter", "deepseek/deepseek-v4.1-flash", "reasoning", """{"enabled":false}""")]
    [InlineData("Groq", "openai/gpt-oss-20b", "reasoning_effort", "\"low\"")]
    [InlineData("豆包", "doubao-seed-2-1-lite-260915", "thinking", """{"type":"disabled"}""")]
    [InlineData("豆包", "doubao-seed-2-0-mini-260428", "thinking", """{"type":"disabled"}""")]
    [InlineData("豆包", "doubao-seed-2-2-turbo-261215", "thinking", """{"type":"disabled"}""")]
    [InlineData("豆包", "doubao-seed-2-1-pro-260915", "thinking", """{"type":"disabled"}""")]
    [InlineData("豆包", "ep-20261230-abcde", "thinking", """{"type":"disabled"}""")]
    [InlineData("豆包海外版", "seed-2-0-lite-260428", "thinking", """{"type":"disabled"}""")]
    [InlineData("豆包海外版", "dola-seed-2-1-turbo-260628", "thinking", """{"type":"disabled"}""")]
    [InlineData("OpenAI", "gpt-6-luna", "reasoning_effort", "\"none\"")]
    [InlineData("OpenAI", "gpt-6.1-terra", "reasoning_effort", "\"none\"")]
    [InlineData("OpenAI", "gpt-6.2-sol", "reasoning_effort", "\"low\"")]
    [InlineData("OpenAI", "gpt-6.3-astra", "reasoning_effort", "\"low\"")]
    public async Task Stops_models_from_thinking_first(string name, string model, string field, string value)
    {
        var service = Service.All.First(service => service.Name == name);
        var sent = new Recorder();
        using var translator = new ChatTranslator(new AppConfig { Translation = Quiet(service, model) }, sent);
        await translator.TranslateAsync("你好", null, CancellationToken.None);
        Assert.Contains($"\"{field}\":{value}", sent.Body);
    }

    [Theory]
    [InlineData("智谱", "glm-4-flash-250414")]
    [InlineData("Gemini", "gemini-3.5-flash-lite")]
    [InlineData("硅基流动", "tencent/Hunyuan-MT-7B")]
    [InlineData("豆包", "doubao-seed-translation-250915")]
    public async Task Sends_nothing_unknown_to_models_that_may_refuse_it(string name, string model)
    {
        var service = Service.All.First(service => service.Name == name);
        var sent = new Recorder();
        using var translator = new ChatTranslator(new AppConfig { Translation = Quiet(service, model) }, sent);
        await translator.TranslateAsync("你好", null, CancellationToken.None);
        Assert.DoesNotContain("think", sent.Body.Split("\"messages\"")[0] + sent.Body.Split("\"temperature\"")[1]);
        Assert.DoesNotContain("\"reasoning", sent.Body);
    }

    [Fact]
    public async Task OpenAI_is_not_sent_what_its_new_models_refuse()
    {
        var sent = new Recorder();
        using var translator = new ChatTranslator(new AppConfig { Translation = Quiet(Named("OpenAI"), "gpt-6-luna") }, sent);
        Assert.Equal("hello", await translator.TranslateAsync("你好", null, CancellationToken.None));
        Assert.DoesNotContain("temperature", sent.Body);
        Assert.Equal("https://api.openai.com/v1/chat/completions", sent.Request!.RequestUri!.ToString());
    }

    [Theory]
    [InlineData("claude-haiku-5-5", "\"thinking\":{\"type\":\"disabled\"}", "output_config")]
    [InlineData("claude-sonnet-5-6", "\"output_config\":{\"effort\":\"low\"}", "thinking")]
    [InlineData("claude-opus-5-6", "\"output_config\":{\"effort\":\"low\"}", "thinking")]
    public async Task Talks_to_Claude_in_its_own_way(string model, string expected, string unknown)
    {
        const string answer = """
            event: message_start
            data: {"type":"message_start","message":{"id":"msg_1","type":"message","role":"assistant","content":[]}}

            event: content_block_start
            data: {"type":"content_block_start","index":0,"content_block":{"type":"text","text":""}}

            event: ping
            data: {"type":"ping"}

            event: content_block_delta
            data: {"type":"content_block_delta","index":0,"delta":{"type":"thinking_delta","thinking":"hmm"}}

            event: content_block_delta
            data: {"type":"content_block_delta","index":0,"delta":{"type":"text_delta","text":"Hello "}}

            event: content_block_delta
            data: {"type":"content_block_delta","index":0,"delta":{"type":"text_delta","text":"there"}}

            event: message_delta
            data: {"type":"message_delta","delta":{"stop_reason":"end_turn"},"usage":{"output_tokens":3}}

            event: message_stop
            data: {"type":"message_stop"}
            """;
        var sent = new Recorder(answer: answer);
        var claude = Named("Claude");
        var config = new AppConfig { Translation = Quiet(claude, model) };
        config.Translation.SavedFor(claude.BaseUrl).ApiKey = "test-key-123";
        using var translator = new ChatTranslator(config, sent);
        translator.Remember("早", "Morning");
        var seen = new List<string>();
        Assert.Equal("Hello there", await translator.TranslateAsync("你好", seen.Add, CancellationToken.None));
        Assert.Equal(["Hello", "Hello there"], seen);

        Assert.Equal("https://api.anthropic.com/v1/messages", sent.Request!.RequestUri!.ToString());
        Assert.Equal("test-key-123", Assert.Single(sent.Request.Headers.GetValues("x-api-key")));
        Assert.Equal("2026-10-21", Assert.Single(sent.Request.Headers.GetValues("anthropic-version")));
        Assert.Null(sent.Request.Headers.Authorization);

        var body = JsonNode.Parse(sent.Body)!.AsObject();
        Assert.Contains("interpret", (string)body["system"]!);
        Assert.Equal(["user", "assistant", "user"], body["messages"]!.AsArray().Select(message => (string)message!["role"]!));
        Assert.True((int)body["max_tokens"]! > 1000);
        Assert.True((bool)body["stream"]!);
        Assert.Contains(expected, sent.Body);
        Assert.False(body.ContainsKey(unknown));
        Assert.False(body.ContainsKey("temperature"));
        Assert.False(body.ContainsKey("reasoning_effort"));
    }

    [Theory]
    [InlineData("Claude", "claude-haiku-5-5", "data: {\"type\":\"message_delta\",\"delta\":{\"stop_reason\":\"refusal\"}}\n\n")]
    [InlineData("豆包", "doubao-seed-2-1-lite-260915", "data: {\"choices\":[{\"delta\":{\"content\":\"\"},\"finish_reason\":\"content_filter\"}]}\n\n")]
    public async Task Says_so_when_a_service_does_not_want_to_translate_something(string name, string model, string answer)
    {
        using var translator = new ChatTranslator(new AppConfig { Translation = Quiet(Named(name), model) }, new Recorder(answer: answer));
        var error = await Assert.ThrowsAsync<UserFacingException>(() => translator.TranslateAsync("你好", null, CancellationToken.None));
        Assert.Contains("敏感", error.Message);
    }

    [Fact]
    public async Task Says_so_when_a_service_refuses_words_before_it_begins()
    {
        using var translator = new ChatTranslator(new AppConfig { Translation = Quiet(Named("豆包"), "doubao-seed-2-1-lite-260915") },
            new Recorder(HttpStatusCode.BadRequest, """{"error":{"code":"InputTextSensitiveContentDetected","message":"The request failed because the input text may contain sensitive information."}}"""));
        var error = await Assert.ThrowsAsync<UserFacingException>(() => translator.TranslateAsync("你好", null, CancellationToken.None));
        Assert.Contains("敏感", error.Message);
    }

    [Fact]
    public async Task Never_tells_players_to_get_around_a_service_that_is_closed_to_them()
    {
        foreach (var service in Service.All.Where(service => service.IsClosedToChina))
        {
            using var translator = new ChatTranslator(new AppConfig { Translation = Quiet(service, service.DefaultModel) },
                new Recorder(HttpStatusCode.Forbidden, """{"error":{"code":"unsupported_country_region_territory","message":"Country, region, or territory not supported"}}"""));
            var error = await Assert.ThrowsAsync<UserFacingException>(() => translator.TranslateAsync("你好", null, CancellationToken.None));
            Assert.Equal(ServiceFailure.NotHere, error.Failure);
            Assert.DoesNotContain("代理", error.Message);
            Assert.DoesNotContain("代理", service.Note);
            Assert.False(service.WorksInChina);
        }
    }

    [Fact]
    public void Knows_which_services_are_closed_to_mainland_China() =>
        Assert.Equal(["Claude", "Gemini", "OpenAI", "豆包海外版"], Service.All.Where(service => service.IsClosedToChina).Select(service => service.Name).Order(StringComparer.Ordinal));

    [Theory]
    [InlineData("DeepSeek", HttpStatusCode.Unauthorized, true, false)]
    [InlineData("硅基流动", HttpStatusCode.Unauthorized, true, true)]
    // The account is the problem there, and a new key would be turned down as well.
    [InlineData("硅基流动", HttpStatusCode.Forbidden, false, false)]
    public async Task Asks_for_a_new_key_where_that_helps(string name, HttpStatusCode status, bool asksForNew, bool tellsDate)
    {
        var service = Named(name);
        using var translator = new ChatTranslator(new AppConfig { Translation = Quiet(service, service.DefaultModel) }, new Recorder(status, """{"message":"no"}"""));
        var error = await Assert.ThrowsAsync<UserFacingException>(() => translator.TranslateAsync("你好", null, CancellationToken.None));
        Assert.True(error.KeyRejected);
        Assert.Equal(asksForNew, error.Message.Contains("新建一个 key"));
        Assert.Equal(tellsDate, error.Message.Contains("2027 年 1 月 1 日"));
        Assert.Contains(((int)status).ToString(), error.Message);
    }

    [Fact]
    public void Offers_the_recommended_model_first()
    {
        var withChoices = Service.All.Where(service => service.Choices.Count > 0).ToList();
        Assert.Equal(["Claude", "Gemini", "OpenAI", "豆包", "豆包海外版", "通义千问"], withChoices.Select(service => service.Name).Order(StringComparer.Ordinal));
        foreach (var service in withChoices)
        {
            Assert.Equal(service.DefaultModel, service.Choices[0].Id);
            Assert.StartsWith("推荐", service.Choices[0].About);
            Assert.Equal(service.Choices.Count, service.Choices.Select(choice => choice.Id).Distinct().Count());
            Assert.All(service.Choices.Where(choice => choice.Id != "gemini-3.5-flash-lite"), choice => Assert.NotNull(service.StopThinking(choice.Id)));
            Assert.Equal(service.Choices[1], service.FindChoice(service.Choices[1].Id));
            // Whoever picked a cheap model is never moved to an expensive one.
            Assert.All(service.Choices.Where(choice => choice.About.Contains("倍") && !choice.About.Contains(" 2 倍")), choice => Assert.Null(service.Suggest([choice.Id])));
        }
        Assert.Null(Service.Ollama.FindChoice("qwen3.5:4b"));
    }

    [Theory]
    [InlineData("豆包", "doubao-seed-2-3-lite-270101", "doubao-seed-2-0-lite-260428", "doubao-seed-2-3-lite-270101", "doubao-seed-2-1-pro-260915")]
    [InlineData("豆包", "doubao-seed-2-1-lite-260915", "doubao-seed-2-0-lite-260428", "doubao-seed-2-1-lite-260915", "doubao-seed-2-2-turbo-261215")]
    [InlineData("OpenAI", "gpt-7-luna", "gpt-5.6-luna", "gpt-7-luna", "gpt-6.2-sol", "gpt-realtime-3")]
    [InlineData("Claude", "claude-haiku-5-5", "claude-haiku-4-5-20251001", "claude-haiku-5-5", "claude-opus-5-6")]
    public void Finds_the_next_cheap_model_when_one_is_retired(string name, string expected, params string[] offered) =>
        Assert.Equal(expected, Named(name).Suggest(offered));

    private static Service Named(string name) => Service.All.First(service => service.Name == name);

    [Fact]
    public void Orders_services_by_region_with_open_first_and_this_PC_last()
    {
        Assert.Equal(["B 站 Index", "OpenRouter", "DeepSeek", "Gemini", "Groq", "OpenAI", "Claude", "豆包海外版", "智谱", "豆包", "硅基流动", "通义千问", "这台电脑", "本机（Ollama）"],
            Service.ForRegion(inMainlandChina: false).Select(service => service.Name));
        Assert.Equal(["B 站 Index", "智谱", "DeepSeek", "豆包", "硅基流动", "通义千问", "OpenRouter", "Groq", "Gemini", "OpenAI", "Claude", "豆包海外版", "这台电脑", "本机（Ollama）"],
            Service.ForRegion(inMainlandChina: true).Select(service => service.Name));
        Assert.Equal(Service.ForRegion(Region.IsMainlandChina), Service.All);
    }

    [Fact]
    public void Suggests_paid_OpenRouter_models_only_when_the_account_has_credit()
    {
        var openRouter = Service.All.First(service => service.Name == "OpenRouter");
        string[] models =
        [
            "anthropic/claude-haiku-4.5",
            "deepseek/deepseek-v4.1-flash",
            "google/gemini-3.5-flash-lite",
            "google/gemma-4-26b-a4b-it:free",
            "qwen/qwen3.8-flash",
        ];

        Assert.Equal("google/gemma-4-26b-a4b-it:free", openRouter.Suggest(models));
        Assert.Equal("google/gemma-4-26b-a4b-it:free", openRouter.Suggest(models, paid: false));
        Assert.Null(openRouter.Suggest(["deepseek/deepseek-v4.1-flash", "google/gemini-3.5-flash-lite"], paid: false));
        Assert.Equal("meta-llama/llama-4:free", openRouter.Suggest(["deepseek/deepseek-v4.1-flash", "meta-llama/llama-4:free"], paid: false));

        Assert.Equal("deepseek/deepseek-v4.1-flash", openRouter.Suggest(models, paid: true));
        Assert.Equal("deepseek/deepseek-v4.2-flash",
            openRouter.Suggest(["google/gemini-3.5-flash-lite", "deepseek/deepseek-v4.2-flash", "google/gemma-4-26b-a4b-it:free"], paid: true));
        Assert.Equal("google/gemini-3.5-flash-lite",
            openRouter.Suggest(["google/gemini-3.5-flash-lite", "qwen/qwen3.8-flash", "google/gemma-4-26b-a4b-it:free"], paid: true));
        Assert.Equal("qwen/qwen3.8-flash",
            openRouter.Suggest(["qwen/qwen3.8-flash", "google/gemma-4-26b-a4b-it", "google/gemma-4-26b-a4b-it:free"], paid: true));
        Assert.Equal("google/gemma-4-26b-a4b-it",
            openRouter.Suggest(["google/gemma-4-26b-a4b-it", "google/gemma-4-26b-a4b-it:free"], paid: true));
        Assert.Equal("google/gemma-4-26b-a4b-it:free", openRouter.Suggest(["google/gemma-4-26b-a4b-it:free"], paid: true));
    }

    [Fact]
    public void Auto_picked_free_model_gives_way_after_topping_up_while_a_typed_model_stays()
    {
        var openRouter = Service.All.First(service => service.Name == "OpenRouter");
        var gemini = Service.All.First(service => service.Name == "Gemini");
        string[] models =
        [
            "anthropic/claude-haiku-4.5",
            "deepseek/deepseek-v4.1-flash",
            "google/gemma-4-26b-a4b-it:free",
            "meta-llama/llama-4:free",
        ];

        // First test without credit picks the free model automatically.
        Assert.Equal(("google/gemma-4-26b-a4b-it:free", true), openRouter.ChooseModel(models, "", paid: false));
        // Retrying without topping up keeps the free model and still marks it automatic.
        Assert.Equal(("google/gemma-4-26b-a4b-it:free", true),
            openRouter.ChooseModel(models, "google/gemma-4-26b-a4b-it:free", paid: false, wasAutoFree: true));
        // After topping up, an automatic free model (default or fallback) upgrades to the paid model.
        Assert.Equal(("deepseek/deepseek-v4.1-flash", false),
            openRouter.ChooseModel(models, "google/gemma-4-26b-a4b-it:free", paid: true, wasAutoFree: true));
        Assert.Equal(("deepseek/deepseek-v4.1-flash", false),
            openRouter.ChooseModel(models, "meta-llama/llama-4:free", paid: true, wasAutoFree: true));
        // First test with credit picks the paid model right away.
        Assert.Equal(("deepseek/deepseek-v4.1-flash", false), openRouter.ChooseModel(models, "", paid: true));

        // Any model the player typed on purpose wins, whether paid or free.
        Assert.Equal(("anthropic/claude-haiku-4.5", false),
            openRouter.ChooseModel(models, "anthropic/claude-haiku-4.5", paid: true, wasAutoFree: false));
        Assert.Equal(("google/gemma-4-26b-a4b-it:free", false),
            openRouter.ChooseModel(models, "google/gemma-4-26b-a4b-it:free", paid: true, wasAutoFree: false));

        // Other services still prefer their own default when nothing was saved.
        Assert.Equal(("gemini-3.5-flash-lite", false),
            gemini.ChooseModel(["gemini-2.5-flash-lite", "gemini-3.5-flash-lite"], "", paid: false));
    }

    [Fact]
    public void Remembers_when_a_saved_model_was_picked_as_a_free_fallback_and_clears_it_on_change()
    {
        var openRouter = Service.All.First(service => service.Name == "OpenRouter");
        var path = Path.GetTempFileName();
        try
        {
            var config = new AppConfig();
            config.Translation.SwitchTo(openRouter.BaseUrl, openRouter.DefaultModel);
            config.Translation.SavedFor(openRouter.BaseUrl).AutoFreeModel = openRouter.DefaultModel;
            Assert.True(config.Translation.SavedFor(openRouter.BaseUrl).IsAutoFree);
            Assert.True(config.Translation.Copy().SavedFor(openRouter.BaseUrl).IsAutoFree);

            config.Save(path);
            var loaded = AppConfig.Load(path);
            Assert.True(loaded.Translation.SavedFor(openRouter.BaseUrl).IsAutoFree);

            // Property order in JSON does not matter.
            File.WriteAllText(path, $$"""{"translation":{"saved":{"{{openRouter.BaseUrl}}":{"autoFreeModel":"m:free","model":"m:free"} } } }""");
            Assert.True(AppConfig.Load(path).Translation.SavedFor(openRouter.BaseUrl).IsAutoFree);

            // Typing another model in Settings turns the automatic-free mark off and omits it when saving.
            loaded.Translation.SavedFor(openRouter.BaseUrl).Model = "anthropic/claude-haiku-4.5";
            Assert.False(loaded.Translation.SavedFor(openRouter.BaseUrl).IsAutoFree);
            loaded.Save(path);
            Assert.DoesNotContain("autoFreeModel", File.ReadAllText(path));

            // SetupCode marks the default free model automatic, but leaves an explicit model alone.
            var byAi = AppConfig.Default();
            SetupCode.Read("""{"vrc-translator":1,"service":"OpenRouter"}""", byAi).Apply(byAi);
            Assert.True(byAi.Translation.SavedFor(openRouter.BaseUrl).IsAutoFree);

            var explicitByAi = AppConfig.Default();
            SetupCode.Read($$"""{"vrc-translator":1,"service":"OpenRouter","model":"{{openRouter.DefaultModel}}"}""", explicitByAi).Apply(explicitByAi);
            Assert.False(explicitByAi.Translation.SavedFor(openRouter.BaseUrl).IsAutoFree);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData(HttpStatusCode.OK, """{"data":{"is_free_tier":false}}""", true)]
    [InlineData(HttpStatusCode.OK, """{"data":{"is_free_tier":false,"label":"my-key"}}""", true)]
    [InlineData(HttpStatusCode.OK, """{"data":{"is_free_tier":true}}""", false)]
    [InlineData(HttpStatusCode.OK, """{"data":{}}""", false)]
    [InlineData(HttpStatusCode.OK, """{"data":{"is_free_tier":null}}""", false)]
    [InlineData(HttpStatusCode.OK, """{"data":{"is_free_tier":"false"}}""", false)]
    [InlineData(HttpStatusCode.OK, """{"data":{"is_free_tier":0}}""", false)]
    [InlineData(HttpStatusCode.OK, """{"data":null}""", false)]
    [InlineData(HttpStatusCode.OK, "{}", false)]
    [InlineData(HttpStatusCode.OK, "[]", false)]
    [InlineData(HttpStatusCode.OK, "null", false)]
    [InlineData(HttpStatusCode.OK, "not json sk-or-v1-secret1234567890abcdef", false)]
    [InlineData(HttpStatusCode.Unauthorized, """{"error":{"message":"bad key sk-or-v1-secret1234567890abcdef"}}""", false)]
    [InlineData(HttpStatusCode.Forbidden, "forbidden", false)]
    [InlineData(HttpStatusCode.NotFound, "not found", false)]
    [InlineData(HttpStatusCode.TooManyRequests, "slow down", false)]
    [InlineData(HttpStatusCode.InternalServerError, "boom", false)]
    public async Task Reads_credit_status_from_key_endpoint_and_treats_any_failure_or_unknown_as_no(
        HttpStatusCode status, string body, bool expected)
    {
        var openRouter = Service.All.First(service => service.Name == "OpenRouter");
        var handler = new KeyHandler(status, body);
        using var translator = new ChatTranslator(
            new AppConfig { Translation = Use(openRouter.BaseUrl, openRouter.DefaultModel, "sk-or-v1-secret1234567890abcdef") },
            handler);

        Assert.Equal(expected, await translator.HasCreditAsync(CancellationToken.None));
        Assert.Equal(HttpMethod.Get, handler.Request!.Method);
        Assert.Equal("https://openrouter.ai/api/v1/key", handler.Request.RequestUri!.ToString());
        Assert.Equal("Bearer sk-or-v1-secret1234567890abcdef", handler.Request.Headers.Authorization?.ToString());
    }

    [Fact]
    public async Task Credit_check_returns_false_without_a_key_or_when_the_network_or_timeout_fails()
    {
        var openRouter = Service.All.First(service => service.Name == "OpenRouter");
        var noKeyHandler = new KeyHandler(HttpStatusCode.OK, """{"data":{"is_free_tier":false}}""");
        using (var noKey = new ChatTranslator(new AppConfig { Translation = Use(openRouter.BaseUrl, openRouter.DefaultModel, "") }, noKeyHandler))
        {
            Assert.False(await noKey.HasCreditAsync(CancellationToken.None));
            Assert.Null(noKeyHandler.Request);
        }

        using (var offline = new ChatTranslator(
            new AppConfig { Translation = Use(openRouter.BaseUrl, openRouter.DefaultModel, "sk-or-v1-secret1234567890abcdef") },
            new ThrowingHandler(() => new HttpRequestException("refused sk-or-v1-secret1234567890abcdef"))))
            Assert.False(await offline.HasCreditAsync(CancellationToken.None));

        using (var timedOut = new ChatTranslator(
            new AppConfig { Translation = Use(openRouter.BaseUrl, openRouter.DefaultModel, "sk-or-v1-secret1234567890abcdef") },
            new ThrowingHandler(() => new TaskCanceledException("timeout"))))
            Assert.False(await timedOut.HasCreditAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Credit_check_uses_the_same_client_and_never_follows_redirects()
    {
        using var trap = new TcpListener(IPAddress.Loopback, 0);
        trap.Start();
        var trapHit = false;
        var trapTask = Task.Run(async () =>
        {
            try
            {
                using var accepted = await trap.AcceptTcpClientAsync();
                trapHit = true;
            }
            catch (SocketException) { }
        });

        using var server = new TcpListener(IPAddress.Loopback, 0);
        server.Start();
        var port = ((IPEndPoint)server.LocalEndpoint).Port;
        var trapPort = ((IPEndPoint)trap.LocalEndpoint).Port;
        var responses = new Queue<string>(
        [
            $"HTTP/1.1 302 Found\r\nLocation: http://127.0.0.1:{trapPort}/steal\r\nContent-Length: 0\r\nConnection: close\r\n\r\n",
            "HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: 31\r\nConnection: close\r\n\r\n{\"data\":{\"is_free_tier\":false}}",
        ]);
        var seenAuth = "";
        var serverTask = Task.Run(async () =>
        {
            while (responses.Count > 0)
            {
                using var client = await server.AcceptTcpClientAsync();
                using var stream = client.GetStream();
                var buffer = new byte[4096];
                var read = await stream.ReadAsync(buffer);
                var req = Encoding.ASCII.GetString(buffer, 0, read);
                if (req.Contains("Authorization:", StringComparison.OrdinalIgnoreCase)) seenAuth = req;
                await stream.WriteAsync(Encoding.ASCII.GetBytes(responses.Dequeue()));
            }
        });

        var config = new AppConfig { Translation = Use($"http://127.0.0.1:{port}/v1", "m", "sk-or-v1-secret1234567890abcdef") };
        using var translator = new ChatTranslator(config);

        // First call gets 302 and must refuse the redirect; second call gets 200 and reads is_free_tier:false.
        Assert.False(await translator.HasCreditAsync(CancellationToken.None));
        Assert.True(await translator.HasCreditAsync(CancellationToken.None));
        await serverTask.WaitAsync(TimeSpan.FromSeconds(5));
        trap.Stop();
        await trapTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(trapHit);
        Assert.Contains("Bearer sk-or-v1-secret1234567890abcdef", seenAuth);
    }

    [Theory]
    [InlineData("sk-or-v1-secret1234567890abcdef")]
    [InlineData("custom-secret-token-99887766")]
    public async Task Never_puts_a_key_in_any_error_message(string key)
    {
        var openRouter = Service.All.First(service => service.Name == "OpenRouter");
        var config = new AppConfig { Translation = Use(openRouter.BaseUrl, openRouter.DefaultModel, key) };

        using (var badTranslate = new ChatTranslator(config, new Recorder(HttpStatusCode.BadRequest, $"{{\"error\":{{\"message\":\"rejected {key}\"}}}}")))
        {
            var error = await Assert.ThrowsAsync<UserFacingException>(() => badTranslate.TranslateAsync("你好", null, CancellationToken.None));
            Assert.DoesNotContain(key, error.Message);
        }

        using (var badModels = new ChatTranslator(config, new KeyHandler(HttpStatusCode.InternalServerError, $"{{\"error\":{{\"message\":\"bad {key}\"}}}}")))
        {
            var error = await Assert.ThrowsAsync<UserFacingException>(() => badModels.ListModelsAsync(CancellationToken.None));
            Assert.DoesNotContain(key, error.Message);
        }

        using (var brokenModels = new ChatTranslator(config, new ThrowingHandler(() => new HttpRequestException($"proxy failed for {key}"))))
        {
            var error = await Assert.ThrowsAsync<UserFacingException>(() => brokenModels.ListModelsAsync(CancellationToken.None));
            Assert.DoesNotContain(key, error.Message);
        }

        using (var brokenTranslate = new ChatTranslator(config, new ThrowingHandler(() => new HttpRequestException($"proxy failed for {key}"))))
        {
            var error = await Assert.ThrowsAsync<UserFacingException>(() => brokenTranslate.TranslateAsync("你好", null, CancellationToken.None));
            Assert.DoesNotContain(key, error.Message);
        }
    }

    private static TranslationConfig Quiet(Service service, string model)
    {
        var translation = Use(service.BaseUrl, model, "key-a");
        translation.ReasoningEffort = null;
        return translation;
    }

    private static TranslationConfig Use(string address, string model, string key) =>
        new() { BaseUrl = address, Model = model, Saved = { [address] = new SavedService { ApiKey = key } } };

    private sealed class KeyHandler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public HttpRequestMessage? Request { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            Request = request;
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
        }
    }

    private sealed class ThrowingHandler(Func<Exception> create) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel) =>
            throw create();
    }

    private sealed class Recorder(HttpStatusCode status = HttpStatusCode.OK, string? answer = null) : HttpMessageHandler
    {
        public HttpRequestMessage? Request { get; private set; }
        public string Body { get; private set; } = "";

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            (Request, Body) = (request, await request.Content!.ReadAsStringAsync(cancel));
            return new HttpResponseMessage(status)
            {
                Content = new StringContent(answer ?? "data: {\"choices\":[{\"delta\":{\"content\":\"hello\"}}]}\n\ndata: [DONE]\n\n"),
            };
        }
    }
}

public class ChatboxAddressTests
{
    [Theory]
    [InlineData("127.0.0.1", "127.0.0.1")]
    [InlineData("localhost", "127.0.0.1")]
    [InlineData("192.168.1.20", "192.168.1.20")]
    public void The_address_of_VRChat_can_be_a_number_or_this_PC(string host, string expected) =>
        Assert.Equal(expected, new ChatboxConfig { Host = host }.Target.Address.ToString());

    [Fact]
    public void Anything_else_is_explained() =>
        Assert.Contains("192.168.1.23", Assert.Throws<UserFacingException>(() => new ChatboxConfig { Host = "my-quest" }.Target).Message);
}
