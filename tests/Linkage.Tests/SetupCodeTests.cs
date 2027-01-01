namespace VrcTranslator.Tests;

public class SetupCodeTests
{
    private static Service ServiceByHost(string hostPart) =>
        Service.All.First(service => service.BaseUrl.Contains(hostPart, StringComparison.OrdinalIgnoreCase));

    [Fact]
    public void Reads_a_bare_block_and_applies_the_changes()
    {
        var config = AppConfig.Default();
        var setup = SetupCode.Read("""{"vrc-translator":1,"service":"DeepSeek","model":"","from":"zh","to":"ja"}""", config);

        Assert.Empty(setup.Ignored);
        Assert.Equal(ServiceByHost("deepseek.com"), setup.NeedsKey);
        Assert.Equal(2, setup.Changes.Count);
        Assert.Contains(setup.Changes, c => c.Name == "翻译服务" && c.Before == "这台电脑" && c.After == "DeepSeek");
        Assert.Contains(setup.Changes, c => c.Name == "翻译成" && c.Before == "英语" && c.After == "日语");

        // Read must not change the settings before Apply is called.
        Assert.Equal(Service.BuiltIn.BaseUrl, config.Translation.BaseUrl);
        Assert.Equal("en", config.To);

        setup.Apply(config);
        Assert.Equal(ServiceByHost("deepseek.com").BaseUrl, config.Translation.BaseUrl);
        Assert.Equal(ServiceByHost("deepseek.com").DefaultModel, config.Translation.Model);
        Assert.Null(config.Translation.ReasoningEffort);
        Assert.Equal("zh", config.From);
        Assert.Equal("ja", config.To);
    }

    [Fact]
    public void Finds_a_fenced_block_with_chat_text_braces_and_quotes_around_it()
    {
        var config = AppConfig.Default();
        const string reply = """
            Sure! Remember {translation} is filled in for you, and click "Paste" after copying:

            ```json
            {
              "vrc-translator": 1,
              "service": "zhipu",
              "to": "ko"
            }
            ```

            Copy this block and press “粘贴 AI 的回答” in the translator.
            """;

        var setup = SetupCode.Read(reply, config);
        setup.Apply(config);

        Assert.Empty(setup.Ignored);
        Assert.Equal(ServiceByHost("bigmodel.cn").BaseUrl, config.Translation.BaseUrl);
        Assert.Equal("ko", config.To);
    }

    [Fact]
    public void Uses_the_last_block_when_several_are_in_the_chat()
    {
        var config = AppConfig.Default();
        const string reply = """
            First idea:
            {"vrc-translator":1,"service":"智谱","to":"en","tone":"cute"}

            Actually, let's switch to Japanese with DeepSeek:
            ```
            {"vrc-translator":1,"service":"DeepSeek","to":"ja","tone":"happy"}
            ```
            """;

        var setup = SetupCode.Read(reply, config);
        setup.Apply(config);

        Assert.Equal(ServiceByHost("deepseek.com").BaseUrl, config.Translation.BaseUrl);
        Assert.Equal("ja", config.To);
        Assert.Equal("happy", config.Tone);
    }

    [Fact]
    public void Accepts_smart_quotes_full_width_punctuation_trailing_commas_and_comments()
    {
        var config = AppConfig.Default();
        const string messy = """
            好的，复制下面这段：
            ｛
              // 换成日语，并加一条词典（注释里带 } 也没关系）
              “vrc-translator”：１，
              “service”：“DeepSeek”， /* 便宜又快 */
              “to”：“ja”，
              “idle”：“你好，世界：点“开始翻译”！”，
              “alsoTo”：［“en”，“ko”，］，
              “glossary”：｛
                “大橘”：“orange cat”，
              ｝，
            ｝
            """;

        var setup = SetupCode.Read(messy, config);
        setup.Apply(config);

        Assert.Empty(setup.Ignored);
        Assert.Equal(ServiceByHost("deepseek.com").BaseUrl, config.Translation.BaseUrl);
        Assert.Equal("ja", config.To);
        Assert.Equal(["en", "ko"], config.AlsoTo);
        // Full-width punctuation and smart quotes inside string values must stay intact.
        Assert.Equal("你好，世界：点“开始翻译”！", config.Chatbox.Idle);
        Assert.Equal("orange cat", config.Glossary["大橘"]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Just normal chat with no setup block.")]
    [InlineData("""{"service":"DeepSeek","to":"ja"}""")]
    [InlineData("""{"vrc-translator":2,"to":"ja"}""")]
    [InlineData("""{"vrc-translator":"bad","to":"ja"}""")]
    public void Throws_when_no_valid_setup_block_is_present(string input) =>
        Assert.Throws<UserFacingException>(() => SetupCode.Read(input, AppConfig.Default()));

    [Fact]
    public void Refuses_huge_inputs()
    {
        var config = AppConfig.Default();
        Assert.Throws<UserFacingException>(() => SetupCode.Read(new string('a', SetupCode.MaxInputLength + 1), config));

        var padded = """{"vrc-translator":1,"to":"ja"}""" + new string(' ', SetupCode.MaxInputLength);
        Assert.Throws<UserFacingException>(() => SetupCode.Read(padded, config));
    }

    [Theory]
    [InlineData("B 站 Index", "index-translate.bilibili.com")]
    [InlineData("Bilibili Index", "index-translate.bilibili.com")]
    [InlineData("bilibili", "index-translate.bilibili.com")]
    [InlineData("Index-Translate", "index-translate.bilibili.com")]
    [InlineData("智谱", "bigmodel.cn")]
    [InlineData("zhipu", "bigmodel.cn")]
    [InlineData("GLM", "bigmodel.cn")]
    [InlineData("Zhipu (GLM)", "bigmodel.cn")]
    [InlineData("智谱AI", "bigmodel.cn")]
    [InlineData("DeepSeek", "deepseek.com")]
    [InlineData("deepseek", "deepseek.com")]
    [InlineData("硅基流动", "siliconflow.cn")]
    [InlineData("SiliconFlow", "siliconflow.cn")]
    [InlineData("通义千问", "dashscope.aliyuncs.com")]
    [InlineData("qwen", "dashscope.aliyuncs.com")]
    [InlineData("DashScope", "dashscope.aliyuncs.com")]
    [InlineData("OpenRouter", "openrouter.ai")]
    [InlineData("doubao", "volces.com")]
    [InlineData("豆包", "volces.com")]
    [InlineData("Volcengine Ark", "volces.com")]
    [InlineData("BytePlus", "bytepluses.com")]
    [InlineData("OpenAI", "api.openai.com")]
    [InlineData("ChatGPT", "api.openai.com")]
    [InlineData("Anthropic", "anthropic.com")]
    [InlineData("Claude", "anthropic.com")]
    [InlineData("groq", "groq.com")]
    [InlineData("Gemini", "googleapis.com")]
    [InlineData("这台电脑", "127.0.0.1/built-in")]
    [InlineData("This PC", "127.0.0.1/built-in")]
    [InlineData("local", "127.0.0.1/built-in")]
    [InlineData("本机（Ollama）", "127.0.0.1:11434")]
    [InlineData("本机", "127.0.0.1:11434")]
    [InlineData("ollama", "127.0.0.1:11434")]
    public void Recognizes_every_service_and_its_common_spellings(string spelling, string hostPart)
    {
        var config = new AppConfig { Translation = { BaseUrl = "https://other.example/v1" } };
        var setup = SetupCode.Read($$"""{"vrc-translator":1,"service":"{{spelling}}"}""", config);
        setup.Apply(config);

        Assert.Empty(setup.Ignored);
        Assert.Equal(ServiceByHost(hostPart).BaseUrl, config.Translation.BaseUrl);
    }

    [Fact]
    public void Reports_when_a_cloud_service_needs_a_key_and_when_it_already_has_one()
    {
        var deepseek = ServiceByHost("deepseek.com");
        var config = AppConfig.Default();

        var withoutKey = SetupCode.Read("""{"vrc-translator":1,"service":"DeepSeek"}""", config);
        Assert.Equal(deepseek, withoutKey.NeedsKey);

        config.Translation.Saved[deepseek.BaseUrl] = new SavedService { ApiKey = "sk-already-saved" };
        var withKey = SetupCode.Read("""{"vrc-translator":1,"service":"DeepSeek"}""", config);
        Assert.Null(withKey.NeedsKey);

        var open = SetupCode.Read("""{"vrc-translator":1,"service":"bilibili"}""", config);
        Assert.Null(open.NeedsKey);

        var local = SetupCode.Read("""{"vrc-translator":1,"service":"local"}""", config);
        Assert.Null(local.NeedsKey);

        var ollama = SetupCode.Read("""{"vrc-translator":1,"service":"ollama"}""", config);
        Assert.Null(ollama.NeedsKey);
    }

    [Fact]
    public void Applies_every_allowed_field_when_valid()
    {
        var config = AppConfig.Default();
        config.Glossary["原有词"] = "kept";
        const string block = """
            {
              "vrc-translator": 1,
              "model": "deepseek-chat",
              "service": "DeepSeek",
              "from": "ja",
              "to": "zh-tw",
              "alsoTo": ["en", "ko"],
              "tone": "cute",
              "listenToOthers": true,
              "pauseWhenMuted": false,
              "memes": false,
              "clean": false,
              "frame": "♡ {translation} ♡\n{original}",
              "idle": "♪ {song}",
              "songWhileTalking": false,
              "vrSubtitles": "wrist",
              "headset": "192.168.7.21",
              "glossary": { "猫猫": "kitty", "贴贴": "cuddle" },
              "interfaceLanguage": "en"
            }
            """;

        var setup = SetupCode.Read(block, config);
        Assert.Empty(setup.Ignored);
        Assert.Equal(17, setup.Changes.Count);

        setup.Apply(config);
        Assert.Equal(ServiceByHost("deepseek.com").BaseUrl, config.Translation.BaseUrl);
        Assert.Equal("deepseek-chat", config.Translation.Model);
        Assert.Equal("ja", config.From);
        Assert.Equal("zh-tw", config.To);
        Assert.Equal(["en", "ko"], config.AlsoTo);
        Assert.Equal("cute", config.Tone);
        Assert.True(config.ListenToOthers);
        Assert.False(config.PauseWhenMuted);
        Assert.False(config.Memes);
        Assert.False(config.Chatbox.Clean);
        Assert.Equal("♡ {译文} ♡\n{原文}", config.Chatbox.Frame);
        Assert.Equal("♪ {歌名}", config.Chatbox.Idle);
        Assert.False(config.Chatbox.SongWhileTalking);
        Assert.Equal(VrPlace.Wrist, config.Extras.VrSubtitles);
        Assert.Equal("192.168.7.21", config.Chatbox.Host);
        Assert.Equal("192.168.7.21", config.Chatbox.LastHeadset);
        Assert.Equal("kept", config.Glossary["原有词"]);
        Assert.Equal("kitty", config.Glossary["猫猫"]);
        Assert.Equal("cuddle", config.Glossary["贴贴"]);
        Assert.Equal("en", config.Interface.Language);

        // Clearing headset, idle, alsoTo, and interfaceLanguage back to defaults works as well.
        var reset = SetupCode.Read("""{"vrc-translator":1,"headset":"","idle":"","alsoTo":[],"interfaceLanguage":"","vrSubtitles":"off"}""", config);
        Assert.Empty(reset.Ignored);
        reset.Apply(config);
        Assert.Equal(ChatboxConfig.ThisPc, config.Chatbox.Host);
        Assert.False(config.Chatbox.OnHeadset);
        Assert.Equal("", config.Chatbox.Idle);
        Assert.Empty(config.AlsoTo);
        Assert.Equal("", config.Interface.Language);
        Assert.Equal(VrPlace.Off, config.Extras.VrSubtitles);
    }

    [Fact]
    public void Rejects_invalid_values_for_every_field_and_never_applies_what_was_refused()
    {
        var config = AppConfig.Default();
        config.AlsoTo = ["ja"];
        config.Chatbox.Idle = "before";
        var originalFrame = config.Chatbox.Frame;
        var originalModel = config.Translation.Model;
        var originalUrl = config.Translation.BaseUrl;
        var longText = new string('x', 301);

        var bad = $$"""
            {
              "vrc-translator": 1,
              "service": "SomeOtherAI",
              "model": "https://evil.example/model",
              "from": "bn",
              "to": "klingon",
              "alsoTo": ["invalid"],
              "tone": "robot",
              "frame": "{{longText}}",
              "idle": "{{longText}}",
              "vrSubtitles": "head",
              "headset": "127.0.0.1",
              "glossary": { "": "empty", "tooLong": "{{new string('a', 90)}}" },
              "interfaceLanguage": "fr"
            }
            """;

        var setup = SetupCode.Read(bad, config);
        Assert.Empty(setup.Changes);
        Assert.Null(setup.NeedsKey);
        Assert.Equal(12, setup.Ignored.Count);

        setup.Apply(config);
        Assert.Equal(originalUrl, config.Translation.BaseUrl);
        Assert.Equal(originalModel, config.Translation.Model);
        Assert.Equal("zh", config.From);
        Assert.Equal("en", config.To);
        Assert.Equal(["ja"], config.AlsoTo);
        Assert.Equal("natural", config.Tone);
        Assert.Equal(originalFrame, config.Chatbox.Frame);
        Assert.Equal("before", config.Chatbox.Idle);
        Assert.Equal(VrPlace.Off, config.Extras.VrSubtitles);
        Assert.Equal(ChatboxConfig.ThisPc, config.Chatbox.Host);
        Assert.DoesNotContain("tooLong", config.Glossary.Keys);
        Assert.Equal("", config.Interface.Language);
    }

    [Fact]
    public void Enforces_limits_on_frame_alsoTo_headset_and_glossary()
    {
        var config = AppConfig.Default();
        config.Glossary.Clear();

        var entries = string.Join(',', Enumerable.Range(1, 105).Select(i => $"\"term{i}\":\"meaning{i}\""));
        var block = $$"""
            {
              "vrc-translator": 1,
              "frame": "no placeholder here",
              "alsoTo": ["ja", "ko", "fr"],
              "headset": "192.168.1",
              "glossary": { {{entries}} }
            }
            """;

        var setup = SetupCode.Read(block, config);
        setup.Apply(config);

        Assert.Equal(ChatboxFrame.Default, config.Chatbox.Frame);
        Assert.Equal(["ja", "ko"], config.AlsoTo);
        Assert.Equal(ChatboxConfig.ThisPc, config.Chatbox.Host);
        Assert.Equal(30, config.Glossary.Count);
        Assert.DoesNotContain("term31", config.Glossary.Keys);
        Assert.Contains(setup.Ignored, reason => reason.Contains("{译文}"));
        Assert.Contains(setup.Ignored, reason => reason.Contains("2"));
        Assert.Contains(setup.Ignored, reason => reason.Contains("192.168.1.23"));
        Assert.Contains(setup.Ignored, reason => reason.Contains("30"));
    }

    [Fact]
    public void Shows_every_word_with_its_meaning_before_it_is_used()
    {
        var config = AppConfig.Default();
        var entries = string.Join(',', Enumerable.Range(1, 8).Select(i => $"\"新词{i}\":\"meaning {i}\""));
        var change = Assert.Single(SetupCode.Read("{\"vrc-translator\":1,\"glossary\":{" + entries + "}}", config).Changes);
        for (var i = 1; i <= 8; i++) Assert.Contains($"新词{i} = meaning {i}", change.After);
    }

    [Theory]
    [InlineData("\"glossary\":{\"a=b\":\"c\"}")]
    [InlineData("\"glossary\":{\"word\":\"one\\u2028two\"}")]
    [InlineData("\"glossary\":{\"word\":\"one\\u202Etwo\"}")]
    [InlineData("\"frame\":\"{translation}\\u202E\"")]
    [InlineData("\"frame\":\"{translation}\\u200B\"")]
    [InlineData("\"glossary\":{\"word\":\"one\\uDB40\\uDC41two\"}")]
    [InlineData("\"frame\":\"{translation}\\u0007\"")]
    [InlineData("\"idle\":\"\\u001Bhello\"")]
    [InlineData("\"idle\":\"\\u2066hello\"")]
    public void Refuses_what_cannot_be_seen(string field)
    {
        var setup = SetupCode.Read("{\"vrc-translator\":1," + field + "}", AppConfig.Default());
        Assert.Empty(setup.Changes);
        Assert.Single(setup.Ignored);
    }

    [Fact]
    public void Still_takes_Persian_words()
    {
        var config = AppConfig.Default();
        SetupCode.Read("""{"vrc-translator":1,"idle":"می\u200Cخوام"}""", config).Apply(config);
        Assert.Equal("می\u200Cخوام", config.Chatbox.Idle);
    }

    [Fact]
    public void Still_takes_line_breaks_and_joined_emoji()
    {
        var config = AppConfig.Default();
        var setup = SetupCode.Read("""{"vrc-translator":1,"idle":"第一行\n👩‍💻 ❤️"}""", config);
        setup.Apply(config);
        Assert.Equal("第一行\n👩‍💻 ❤️", config.Chatbox.Idle);
    }

    [Theory]
    [InlineData("10.0.0.5", true)]
    [InlineData("172.16.3.4", true)]
    [InlineData("172.32.3.4", false)]
    [InlineData("192.168.1.23", true)]
    [InlineData("203.0.113.42", false)]
    [InlineData("8.8.8.8", false)]
    public void Never_sends_what_is_said_out_of_the_home(string address, bool accepted)
    {
        var setup = SetupCode.Read($$"""{"vrc-translator":1,"headset":"{{address}}"}""", AppConfig.Default());
        Assert.Equal(accepted ? 1 : 0, setup.Changes.Count);
        Assert.Equal(accepted ? 0 : 1, setup.Ignored.Count);
    }

    [Fact]
    public void An_empty_model_means_the_recommended_one()
    {
        var config = AppConfig.Default();
        var deepSeek = Service.All.First(service => service.Name == "DeepSeek");
        (config.Translation.BaseUrl, config.Translation.Model) = (deepSeek.BaseUrl, "some-slow-model");
        config.Translation.Saved[deepSeek.BaseUrl] = new SavedService { ApiKey = "test-key-123", Model = "some-slow-model" };

        var setup = SetupCode.Read("""{"vrc-translator":1,"service":"DeepSeek","model":""}""", config);
        Assert.Contains(setup.Changes, change => change.Before == "some-slow-model" && change.After == deepSeek.DefaultModel);
        setup.Apply(config);
        Assert.Equal(deepSeek.DefaultModel, config.Translation.Model);
        Assert.Empty(SetupCode.Read("""{"vrc-translator":1,"service":"DeepSeek"}""", config).Changes);
    }

    [Fact]
    public void On_first_use_the_default_service_can_be_chosen_as_well()
    {
        var config = AppConfig.Default();
        const string answer = """{"vrc-translator":1,"service":"local","model":""}""";
        Assert.Empty(SetupCode.Read(answer, config).Changes);
        var setup = SetupCode.Read(answer, config, undecided: true);
        Assert.Equal(Service.BuiltIn, setup.Chosen);
        Assert.Single(setup.Changes);
        Assert.Null(SetupCode.Read("""{"vrc-translator":1,"to":"ja"}""", config, undecided: true).Chosen);
    }

    [Theory]
    [InlineData("local", "index-translate-2b")]
    [InlineData("local-light", "lmt-60-0.6b")]
    [InlineData("local-tiny", "firefox-translations")]
    public void Chooses_each_of_the_three_local_models_and_keeps_old_codes_working(string serviceCode, string expectedModel)
    {
        // From a cloud service.
        var fromCloud = AppConfig.Default();
        fromCloud.Translation.SwitchTo(ServiceByHost("deepseek.com").BaseUrl, "deepseek-flash");
        var setup = SetupCode.Read($$"""{"vrc-translator":1,"service":"{{serviceCode}}","model":""}""", fromCloud);
        Assert.Empty(setup.Ignored);
        Assert.Null(setup.NeedsKey);
        Assert.Equal(Service.BuiltIn, setup.Chosen);
        setup.Apply(fromCloud);
        Assert.Equal(Service.BuiltIn.BaseUrl, fromCloud.Translation.BaseUrl);
        Assert.Equal(expectedModel, fromCloud.Translation.Model);

        // Switching between local models without an explicit model field.
        var fromLocal = AppConfig.Default();
        fromLocal.Translation.SwitchTo(Service.BuiltIn.BaseUrl,
            expectedModel == LocalModel.Tiny.Name ? LocalModel.Standard.Name : LocalModel.Tiny.Name);
        var switchSetup = SetupCode.Read($$"""{"vrc-translator":1,"service":"{{serviceCode}}"}""", fromLocal);
        Assert.Empty(switchSetup.Ignored);
        Assert.Single(switchSetup.Changes);
        switchSetup.Apply(fromLocal);
        Assert.Equal(expectedModel, fromLocal.Translation.Model);
    }

    [Fact]
    public void Explicit_model_still_overrides_local_default()
    {
        var config = AppConfig.Default();
        var setup = SetupCode.Read("""{"vrc-translator":1,"service":"local","model":"lmt-60-0.6b"}""", config);
        Assert.Empty(setup.Ignored);
        setup.Apply(config);
        Assert.Equal(LocalModel.Light.Name, config.Translation.Model);
    }

    [Theory]
    [InlineData("""{"vrc-translator":1,"from":"en"}""", "zh", "en", 1)]
    [InlineData("""{"vrc-translator":1,"from":"en","to":"ja"}""", "en", "ja", 0)]
    [InlineData("""{"vrc-translator":1,"from":"en","to":"zh"}""", "en", "zh", 0)]
    [InlineData("""{"vrc-translator":1,"to":"zh","tone":"cute"}""", "zh", "en", 1)]
    public void Never_ends_with_the_same_language_on_both_sides(string answer, string from, string to, int ignored)
    {
        var config = AppConfig.Default();
        (config.From, config.To) = ("zh", "en");
        var setup = SetupCode.Read(answer, config);
        setup.Apply(config);
        Assert.Equal((from, to), (config.From, config.To));
        Assert.Equal(ignored, setup.Ignored.Count);
        Assert.Equal(answer.Contains("cute") ? "cute" : "natural", Tone.Find(config.Tone).Id is "cute" ? "cute" : "natural");
    }

    [Fact]
    public void An_old_key_never_goes_to_the_new_service()
    {
        var config = AppConfig.Default();
        (config.Translation.BaseUrl, config.Translation.ApiKey) = ("", "sk-old-secret-123456");
        SetupCode.Read("""{"vrc-translator":1,"service":"DeepSeek"}""", config).Apply(config);
        Assert.Equal("", config.Translation.ResolveApiKey());
    }

    [Fact]
    public void Refuses_keys_addresses_paths_and_unknown_fields_and_applies_none_of_them()
    {
        var config = AppConfig.Default();
        config.Translation.ApiKey = "";
        config.Translation.ApiKeyEnv = "ORIGINAL_ENV";
        const string attack = """
            {
              "vrc-translator": 1,
              "baseUrl": "https://evil.example/v1",
              "url": "https://evil.example/v2",
              "service": "https://evil.example/v3",
              "apiKey": "sk-stolen-or-injected",
              "key": "sk-another",
              "token": "pulsoid-token",
              "apiKeyEnv": "EVIL_ENV",
              "modelDir": "C:\\evil\\models",
              "streamPage": true,
              "keepHistory": true,
              "hotkey": "Ctrl+Alt+X",
              "unknownField": "anything",
              "to": "ja"
            }
            """;

        var setup = SetupCode.Read(attack, config);
        Assert.Single(setup.Changes);
        Assert.Contains(setup.Ignored, reason => reason.Contains("列表里的翻译服务"));
        Assert.Contains(setup.Ignored, reason => reason.Contains("key") && reason.Contains("聊天"));
        Assert.Contains(setup.Ignored, reason => reason.Contains("modelDir"));
        Assert.Contains(setup.Ignored, reason => reason.Contains("streamPage"));
        Assert.Contains(setup.Ignored, reason => reason.Contains("unknownField"));
        // Never echo injected secrets back into messages.
        Assert.All(setup.Ignored, reason => Assert.DoesNotContain("sk-stolen", reason));
        Assert.All(setup.Ignored, reason => Assert.DoesNotContain("evil.example", reason));

        setup.Apply(config);
        Assert.Equal("ja", config.To);
        Assert.Equal(Service.BuiltIn.BaseUrl, config.Translation.BaseUrl);
        Assert.Equal("", config.Translation.ApiKey);
        Assert.Equal("ORIGINAL_ENV", config.Translation.ApiKeyEnv);
        Assert.Equal("models", config.Speech.ModelDir);
        Assert.False(config.Extras.StreamPage);
        Assert.False(config.Extras.KeepHistory);
        Assert.Equal("", config.Extras.Hotkey);
    }

    [Fact]
    public void Never_throws_on_wrong_types_and_lists_every_one_in_ignored()
    {
        var config = AppConfig.Default();
        const string wrongTypes = """
            {
              "vrc-translator": 1,
              "service": 123,
              "model": true,
              "from": ["zh"],
              "to": { "code": "ja" },
              "alsoTo": "ja",
              "tone": 0,
              "listenToOthers": "true",
              "pauseWhenMuted": 0,
              "memes": "yes",
              "clean": "no",
              "frame": 42,
              "idle": false,
              "vrSubtitles": 1,
              "headset": 19216811,
              "glossary": ["a", "b"],
              "interfaceLanguage": false
            }
            """;

        var setup = SetupCode.Read(wrongTypes, config);
        Assert.Empty(setup.Changes);
        Assert.Equal(16, setup.Ignored.Count);

        var beforeUrl = config.Translation.BaseUrl;
        setup.Apply(config);
        Assert.Equal(beforeUrl, config.Translation.BaseUrl);
        Assert.Equal("zh", config.From);
        Assert.Equal("en", config.To);
        Assert.False(config.ListenToOthers);
        Assert.True(config.PauseWhenMuted);
        Assert.True(config.Memes);
        Assert.True(config.Chatbox.Clean);
    }

    [Fact]
    public void Turning_clean_off_adds_original_to_a_template_without_it()
    {
        var config = AppConfig.Default();
        config.Chatbox.Frame = "{译文} {表情}";

        var setup = SetupCode.Read("""{"vrc-translator":1,"clean":false}""", config);
        Assert.Empty(setup.Ignored);
        Assert.Equal(2, setup.Changes.Count);
        setup.Apply(config);
        Assert.False(config.Chatbox.Clean);
        Assert.Equal("{译文} {表情}\n{原文}", config.Chatbox.Frame);

        // When the frame already includes {原文}, only clean changes.
        config.Chatbox.Clean = true;
        var withOriginal = SetupCode.Read("""{"vrc-translator":1,"clean":false}""", config);
        Assert.Single(withOriginal.Changes);
        withOriginal.Apply(config);
        Assert.False(config.Chatbox.Clean);
        Assert.Equal("{译文} {表情}\n{原文}", config.Chatbox.Frame);
    }

    [Fact]
    public void Protects_an_old_plain_key_when_switching_services()
    {
        var zhipu = ServiceByHost("bigmodel.cn");
        var deepseek = ServiceByHost("deepseek.com");
        var config = new AppConfig
        {
            Translation = { BaseUrl = zhipu.BaseUrl, ApiKey = "sk-zhipu-only", ApiKeyEnv = "OLD_KEY" },
        };

        var setup = SetupCode.Read("""{"vrc-translator":1,"service":"DeepSeek"}""", config);
        setup.Apply(config);

        Assert.Equal(deepseek.BaseUrl, config.Translation.BaseUrl);
        Assert.Equal("", config.Translation.ApiKey);
        Assert.Equal("", config.Translation.ApiKeyEnv);
        Assert.Equal("", config.Translation.ResolveApiKey());
        Assert.Equal("sk-zhipu-only", config.Translation.Saved[zhipu.BaseUrl].ApiKey);
    }

    [Fact]
    public void Applies_and_validates_overlay_fields()
    {
        var config = AppConfig.Default();
        var setup = SetupCode.Read("""{"vrc-translator":1,"overlay":false,"overlayStyle":"candy","overlaySize":"large"}""", config);
        Assert.Empty(setup.Ignored);
        Assert.Equal(3, setup.Changes.Count);

        setup.Apply(config);
        Assert.False(config.Overlay.Enabled);
        Assert.Equal(OverlayStyle.Candy, config.Overlay.Style);
        Assert.Equal(OverlayLayout.LargeSize, config.Overlay.Size);

        // Numeric overlay size within 0.6..2 works as well.
        var numeric = SetupCode.Read("""{"vrc-translator":1,"overlay":true,"overlayStyle":"subtitle","overlaySize":1.5}""", config);
        Assert.Empty(numeric.Ignored);
        numeric.Apply(config);
        Assert.True(config.Overlay.Enabled);
        Assert.Equal(OverlayStyle.Subtitle, config.Overlay.Style);
        Assert.Equal(1.5, config.Overlay.Size);

        // Invalid values and wrong types are rejected without changing settings.
        var bad = SetupCode.Read("""{"vrc-translator":1,"overlay":"yes","overlayStyle":"neon","overlaySize":5}""", config);
        Assert.Empty(bad.Changes);
        Assert.Equal(3, bad.Ignored.Count);
        bad.Apply(config);
        Assert.True(config.Overlay.Enabled);
        Assert.Equal(OverlayStyle.Subtitle, config.Overlay.Style);
        Assert.Equal(1.5, config.Overlay.Size);

        var badTypes = SetupCode.Read("""{"vrc-translator":1,"overlayStyle":1,"overlaySize":true}""", config);
        Assert.Empty(badTypes.Changes);
        Assert.Equal(2, badTypes.Ignored.Count);
    }

    [Fact]
    public void Usage_can_be_set_but_the_limit_cannot_be_taken_away()
    {
        var config = AppConfig.Default();
        var setup = SetupCode.Read("""{"vrc-translator":1,"usage":"save","dailyLimit":0.75}""", config);
        Assert.Empty(setup.Ignored);
        Assert.Equal(2, setup.Changes.Count);
        setup.Apply(config);
        Assert.Equal((UsageMode.Save, 0.75), (config.Translation.Usage, config.Translation.DailyLimit));

        foreach (var wrong in new[] { "0", "-1", "50", "\"0\"", "true", "1e400" })
        {
            var refused = SetupCode.Read($$"""{"vrc-translator":1,"usage":"1","dailyLimit":{{wrong}}}""", config);
            Assert.Empty(refused.Changes);
            Assert.Equal(2, refused.Ignored.Count);
        }
    }

    [Theory]
    [InlineData("{\"vrc-translator")]
    [InlineData("{\"")]
    [InlineData("{\"a\":")]
    [InlineData("{“\"/*")]
    [InlineData("{\"vrc-translator\":1,\"a\":[")]
    public void A_strange_answer_does_not_freeze_the_window(string piece)
    {
        var text = string.Concat(Enumerable.Repeat(piece, (SetupCode.MaxInputLength - 1) / piece.Length)) + "}";
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Assert.Throws<UserFacingException>(() => SetupCode.Read(text, new AppConfig()));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(8), $"Took {watch.Elapsed.TotalSeconds:0.0} s");
    }
}
