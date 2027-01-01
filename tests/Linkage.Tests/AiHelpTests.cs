namespace VrcTranslator.Tests;

[Collection("Interface language")]
public sealed class AiHelpTests : IDisposable
{
    public void Dispose() => Texts.Use(Texts.Chinese);

    [Fact]
    public void Lists_every_service_and_every_allowed_field()
    {
        var question = AiHelp.Question(AppConfig.Default(), new Hardware("GPU", 8, 16, 8), null);

        foreach (var service in Service.All)
            Assert.Contains(service.Name, question);

        string[] fields =
        [
            "vrc-translator", "service", "model", "from", "to", "onlySubtitles", "alsoTo", "tone",
            "listenToOthers", "pauseWhenMuted", "memes", "clean", "frame", "idle", "songWhileTalking", "vrSubtitles",
            "overlay", "overlayStyle", "overlaySize",
            "usage", "dailyLimit", "headset", "glossary", "interfaceLanguage",
        ];
        foreach (var field in fields)
            Assert.Contains($"`{field}`", question);

        Assert.Contains("clean `true`", question);
        Assert.Contains("原文也显示", question);
        Assert.Contains("Action Menu", question);
        Assert.Contains("OSC", question);
        Assert.Contains("粘贴 AI 的回答", question);
        Assert.Contains("\"bilibili\"", question);
        Assert.Contains("\"local\"", question);
        Assert.Contains("\"local-light\"", question);
        Assert.Contains("\"local-tiny\"", question);
        Assert.Contains("485 MB", question);
        Assert.Contains("120–260 MB", question);
    }

    [Fact]
    public void Includes_current_situation_without_keys_addresses_paths_or_speech()
    {
        var config = AppConfig.Default();
        config.From = "zh";
        config.To = "ja";
        config.Translation.BaseUrl = "http://192.168.55.66:1234/v1";
        config.Translation.Model = "my-model";
        config.Translation.ApiKey = "sk-plain-secret-key-987654";
        config.Translation.ApiKeyEnv = "MY_PRIVATE_API_KEY_ENV";
        config.Translation.Saved["https://api.deepseek.com/v1"] = new SavedService { ApiKey = "sk-saved-deepseek-123456" };
        config.HeartRate.Pulsoid = new SavedService { ApiKey = "pulsoid-secret-token-777" };
        config.HeartRate.Address = "http://10.0.0.99:8080";
        config.Speech.ModelDir = @"C:\Users\SecretPlayer\PrivateModels";
        config.Chatbox.Host = "192.168.1.23";
        config.Chatbox.LastHeadset = "192.168.1.24";
        config.Microphone = "SecretPlayer's Mic";
        config.Glossary["秘密外号"] = "secret nickname";
        config.BlockedWords.Add("secret-blocked-word");

        var problem = @"没能翻译“我刚才偷偷说的话”：连不上翻译服务 http://192.168.55.66:1234/v1，key sk-plain-secret-key-987654，留在 C:\Users\SecretPlayer\config.json.broken";
        var question = AiHelp.Question(config, new Hardware("Secret GPU", 12, 32, 8), problem);

        // Situation details are present.
        Assert.Contains("32 GB memory, 8 processor threads", question);
        Assert.Contains("API key saved: yes", question);
        Assert.Contains("Standalone headset mode: yes", question);
        Assert.Contains("Japanese", question);
        Assert.Contains("my-model", question);

        // Sensitive data from config or problem must never appear.
        string[] forbidden =
        [
            "sk-plain-secret-key-987654",
            "sk-saved-deepseek-123456",
            "pulsoid-secret-token-777",
            "MY_PRIVATE_API_KEY_ENV",
            "192.168.55.66",
            "192.168.1.23",
            "192.168.1.24",
            "10.0.0.99",
            "SecretPlayer",
            "PrivateModels",
            "config.json.broken",
            "我刚才偷偷说的话",
            "秘密外号",
            "secret nickname",
            "secret-blocked-word",
            "SecretPlayer's Mic",
        ];
        foreach (var secret in forbidden)
            Assert.DoesNotContain(secret, question);

        // No IPv4 address or Windows drive path anywhere in the question.
        Assert.DoesNotMatch(@"\b\d{1,3}(?:\.\d{1,3}){3}\b", question);
        Assert.DoesNotMatch(@"[A-Za-z]:\\", question);
    }

    [Fact]
    public void Names_the_paste_button_in_the_players_interface_language()
    {
        var config = AppConfig.Default();
        var hardware = new Hardware("", 24, 32, 16);

        Texts.Use("en");
        var english = AiHelp.Question(config, hardware, null);
        Assert.Contains("English", english);
        Assert.Contains($"press “{Texts.T("粘贴 AI 的回答")}” in the translator", english);
        Assert.DoesNotContain("粘贴 AI 的回答", english);

        Texts.Use("ja");
        var japanese = AiHelp.Question(config, hardware, null);
        Assert.Contains("Japanese", japanese);
        Assert.Contains($"press “{Texts.T("粘贴 AI 的回答")}” in the translator", japanese);
    }

    [Theory]
    [InlineData("没能翻译“我刚才说的话”：翻译服务返回 429", "我刚才说的话", "429")]
    [InlineData("沒能翻譯「我剛才說的話」：翻譯服務傳回 429", "我剛才說的話", "429")]
    [InlineData("Couldn't translate “my private words”: The translation service answered 429", "my private words", "429")]
    [InlineData("「いま話したこと」を翻訳できませんでした：翻訳サービスの返事 429", "いま話したこと", "429")]
    [InlineData("‘방금 한 말’을(를) 번역하지 못했어요: 번역 서비스의 응답 429", "방금 한 말", "429")]
    public void Strips_spoken_text_from_failed_translation_problems_in_any_language(string problem, string spoken, string reason)
    {
        var question = AiHelp.Question(AppConfig.Default(), new Hardware("", 8, 16, 8), problem);
        Assert.DoesNotContain(spoken, question);
        Assert.Contains(reason, question);
    }

    [Theory]
    [InlineData(@"设置没能保存：C:\Users\John Doe\AppData\Local\VrcTranslator\config.json.broken 打不开", "Doe", "config.json")]
    [InlineData(@"找不到 \\server\my share\secret folder\x.txt", "secret", "share")]
    [InlineData("连不上 [2001:db8::17]:443", "2001", "db8")]
    [InlineData("连不上 fe80::1ff:fe23:4567:890a", "fe80", "890a")]
    [InlineData("错误 0123456789abcdef0123456789abcdef.AbCd-fGh_jKlMnOp", "0123456", "jKlMn")]
    [InlineData("没能翻译“他说：“明天见”：真的吗”：没有连上", "明天", "真的")]
    [InlineData("‘어제 만난 친구’\u2060을(를) 번역하지 못했어요: 시간 초과", "어제", "친구")]
    public void Nothing_private_slips_through(string problem, string first, string second)
    {
        var question = AiHelp.Question(AppConfig.Default(), new Hardware("", 24, 32, 16), problem);
        var last = question.Split('\n').First(line => line.StartsWith("- Last problem:", StringComparison.Ordinal));
        Assert.DoesNotContain(first, last);
        Assert.DoesNotContain(second, last);
    }

    [Fact]
    public void Says_which_service_the_player_is_busy_with()
    {
        var (config, hardware) = (AppConfig.Default(), new Hardware("", 24, 32, 16));
        string Line(string question) => question.Split('\n').First(line => line.StartsWith("- Translation service:", StringComparison.Ordinal));
        Assert.Contains("This PC", Line(AiHelp.Question(config, hardware)));
        Assert.Contains("not chosen yet", Line(AiHelp.Question(config, hardware, undecided: true)));
        var trying = Line(AiHelp.Question(config, hardware, "402", undecided: true, trying: Service.All.First(service => service.Name == "OpenRouter")));
        Assert.Contains("OpenRouter", trying);
        Assert.DoesNotContain("This PC", trying);
        Assert.DoesNotContain("Ollama", trying);

        config.Translation.SwitchTo(Service.Open.BaseUrl, Service.Open.DefaultModel);
        var open = AiHelp.Question(config, hardware);
        Assert.Contains("Bilibili Index / B 站 Index", Line(open));
        Assert.Contains("- API key saved: no (this service needs no key)", open);
    }

    [Fact]
    public void Leaves_no_gap_in_the_text()
    {
        foreach (var (code, _) in Texts.Choices)
        {
            Texts.Use(code);
            Assert.DoesNotContain("{{", AiHelp.Question(AppConfig.Default(), new Hardware("", 24, 32, 16)));
        }
    }

    [Fact]
    public void A_time_of_day_is_not_taken_for_an_address() =>
        Assert.Equal("at 12:30:45 it stopped", Redaction.Apply("at 12:30:45 it stopped", AppConfig.Default()));

    [Fact]
    public void Half_typed_addresses_do_not_ruin_the_text()
    {
        var config = AppConfig.Default();
        config.Translation.BaseUrl = "a";
        config.Chatbox.Host = "1";
        config.Chatbox.LastHeadset = "ab";
        config.HeartRate.Address = "xyz";

        Assert.Equal("a 1 ab xyz stayed intact", Redaction.Apply("a 1 ab xyz stayed intact", config));

        config.Translation.BaseUrl = "my.host";
        config.Chatbox.Host = "quest4";
        config.Chatbox.LastHeadset = "pico4";
        config.HeartRate.Address = "hr.local";
        Assert.Equal("[address] [ip] [ip] [address]", Redaction.Apply("my.host quest4 pico4 hr.local", config));
        // Most messages about a failed connection only name the server.
        config.Translation.BaseUrl = "https://home.example.net:1234/v1";
        config.HeartRate.Address = "http://watch.example.net/hr";
        Assert.Equal("[address] ([address]:1234) [address]", Redaction.Apply("https://home.example.net:1234/v1 (home.example.net:1234) watch.example.net", config));
    }

    [Fact]
    public void Strips_blocked_words_and_user_names_from_problems()
    {
        var config = AppConfig.Default();
        var hardware = new Hardware("", 8, 16, 8);

        var blocked = AiHelp.Question(config, hardware, "这句里有你屏蔽的词“不该说的话”，没有发出去。");
        Assert.DoesNotContain("不该说的话", blocked);
        Assert.Contains("blocked word", blocked);

        if (Environment.UserName.Length >= 3)
        {
            var withUser = AiHelp.Question(config, hardware, $"用户{Environment.UserName}的设置出错了");
            Assert.DoesNotContain(Environment.UserName, withUser);
        }
    }

    [Theory]
    [InlineData(16, 8, false, "16 GB memory, 8 processor threads", "strong enough for the built-in local model")]
    [InlineData(8, 8, false, "8 GB memory, 8 processor threads", "probably too weak for the built-in local model")]
    [InlineData(8, 8, true, "8 GB memory, 8 processor threads", "strong enough for the built-in local model")]
    [InlineData(6, 8, true, "6 GB memory, 8 processor threads", "probably too weak for the built-in local model")]
    [InlineData(16, 4, false, "16 GB memory, 4 processor threads", "probably too weak for the built-in local model")]
    public void Includes_memory_and_threads_with_matching_advice(double memoryGb, int threads, bool onHeadset, string expectedHardware, string expectedAdvice)
    {
        var config = AppConfig.Default();
        if (onHeadset) config.Chatbox.Host = "192.168.1.23";
        var question = AiHelp.Question(config, new Hardware("GPU", 8, memoryGb, threads), null);
        Assert.Contains(expectedHardware, question);
        Assert.Contains(expectedAdvice, question);
    }
}
