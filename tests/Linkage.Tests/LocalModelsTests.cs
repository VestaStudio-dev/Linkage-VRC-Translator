using System.Net;
using System.Text;
using System.Text.Json.Nodes;

namespace VrcTranslator.Tests;

public class LocalModelsTests
{
    private static readonly Dictionary<string, string> Glossary = AppConfig.Default().Glossary;

    // ---- Language detection from letters ----

    [Theory]
    [InlineData("こんにちは", true, "ja")]
    [InlineData("カタカナ", true, "ja")]
    [InlineData("ｶﾀｶﾅ", true, "ja")]
    [InlineData("今日はVRChatで遊ぼう", true, "ja")]
    [InlineData("こんにちは", false, "ja")]
    [InlineData("안녕하세요", true, "ko")]
    [InlineData("ㅋㅋㅋ 진짜", true, "ko")]
    [InlineData("VRChat에서 놀자 漢字", true, "ko")]
    [InlineData("안녕하세요", false, "ko")]
    [InlineData("你好世界", true, "zh")]
    [InlineData("繁體中文", true, "zh")]
    [InlineData("我用VRChat玩", true, "zh")]
    [InlineData("哈利・波特", true, "zh")]
    [InlineData("你好世界", false, "zh")]
    [InlineData("Hello, world!", true, "en")]
    [InlineData("Bonjour, ça va ?", true, "en")]
    [InlineData("Hello, world!", false, null)]
    [InlineData("Bonjour, ça va ?", false, null)]
    [InlineData("Привет мир", true, null)]
    [InlineData("VRChat Привет", true, null)]
    [InlineData("مرحبا", true, null)]
    [InlineData("สวัสดี", true, null)]
    [InlineData("12345 !?!", true, null)]
    [InlineData("", true, null)]
    public void Tells_language_from_letters(string text, bool assumeEnglish, string? expected) =>
        Assert.Equal(expected, Languages.FromLetters(text, assumeEnglish));

    // ---- LMT-60 prompts ----

    [Fact]
    public void Lmt_prompt_uses_exact_template_and_language_names()
    {
        Assert.Equal(
            "Translate the following text from Chinese into English:\nChinese: 你好\nEnglish:",
            SmallModel.AskLmt("你好", "zh", "en", new Dictionary<string, string>()));
        Assert.Equal(
            "Translate the following text from Chinese into Traditional Chinese:\nChinese: 这个软件\nTraditional Chinese:",
            SmallModel.AskLmt("这个软件", "zh", "zh-tw", new Dictionary<string, string>()));
        Assert.Equal(
            "Translate the following text from Yue Chinese into Japanese:\nYue Chinese: 你好呀\nJapanese:",
            SmallModel.AskLmt("你好呀", "yue", "ja", new Dictionary<string, string>()));
    }

    [Fact]
    public void Lmt_prompt_fills_detected_script_or_omits_source_for_uncertain_scripts()
    {
        Assert.Equal(
            "Translate the following text from Japanese into Chinese:\nJapanese: こんにちは\nChinese:",
            SmallModel.AskLmt("こんにちは", Languages.Any, "zh", new Dictionary<string, string>()));
        Assert.Equal(
            "Translate the following text from Korean into English:\nKorean: 안녕하세요\nEnglish:",
            SmallModel.AskLmt("안녕하세요", "whatever language it is in", "en", new Dictionary<string, string>()));
        Assert.Equal(
            "Translate the following text from Chinese into English:\nChinese: 你好\nEnglish:",
            SmallModel.AskLmt("你好", Languages.Any, "en", new Dictionary<string, string>()));

        // Latin and other scripts can be many languages, so LMT is asked without naming a source language.
        Assert.Equal(
            "Translate the following text into Chinese:\nBonjour, comment ça va ?\nChinese:",
            SmallModel.AskLmt("Bonjour, comment ça va ?", Languages.Any, "zh", new Dictionary<string, string>()));
        Assert.Equal(
            "Translate the following text into English:\nПривет\nEnglish:",
            SmallModel.AskLmt("Привет", Languages.Any, "en", new Dictionary<string, string>()));
    }

    // ---- Replacing terms in source text ----

    [Theory]
    [InlineData("换个房间吧", "zh", "en", "换个instance吧")]
    [InlineData("你的模型真好看", "zh", "ja", "你的アバター真好看")]
    [InlineData("你的模型真好看", "zh", "ko", "你的아바타真好看")]
    [InlineData("I love your avatar", "en", "zh", "I love your 模型")]
    [InlineData("this world is laggy", "en", "zh", "this 地图 is laggy")]
    [InlineData("this world is laggy", "en", "zh-tw", "this 世界 is laggy")]
    [InlineData("VRChat模型", "zh", "en", "VRChat avatar")]
    [InlineData("模型VRChat", "zh", "en", "avatar VRChat")]
    [InlineData("VRChat模型is cute", "zh", "en", "VRChat avatar is cute")]
    [InlineData("VRChat 模型 is cute", "zh", "en", "VRChat avatar is cute")]
    [InlineData("模型房间", "zh", "en", "avatar instance")]
    [InlineData("VRChatアバター", "ja", "zh", "VRChat模型")]
    [InlineData("VRChat模型", "zh", "ja", "VRChatアバター")]
    [InlineData("VRChat模型", "zh", "ko", "VRChat 아바타")]
    [InlineData("模型！", "zh", "en", "avatar！")]
    public void Replaces_glossary_terms_with_spacing_only_where_target_uses_spaces(
        string text, string from, string to, string expected) =>
        Assert.Equal(expected, SmallModel.ReplaceTerms(text, from, to, Glossary));

    [Fact]
    public void Replaces_longest_terms_first_skips_notes_and_respects_boundaries()
    {
        var glossary = new Dictionary<string, string>
        {
            ["大模型"] = "big avatar",
            ["模型"] = "avatar",
            ["mic"] = "麦",
            ["yyds"] = "永远的神", // Note only for en, because "永远的神" is not written in English.
            ["阿狸"] = "",
        };
        Assert.Equal("看看大avatar", SmallModel.ReplaceTerms("看看大模型", "zh", "en", new Dictionary<string, string> { ["模型"] = "avatar" }));
        Assert.Equal("看看big avatar", SmallModel.ReplaceTerms("看看大模型", "zh", "en", glossary));
        Assert.Equal("阿狸说yyds", SmallModel.ReplaceTerms("阿狸说yyds", "zh", "en", glossary, useMemes: false));
        Assert.Equal("I read a comic", SmallModel.ReplaceTerms("I read a comic", "en", "zh", glossary));
    }

    [Fact]
    public void Replaces_non_ambiguous_memes_and_respects_switches()
    {
        var empty = new Dictionary<string, string>();
        Assert.Equal("他真的是the GOAT", SmallModel.ReplaceTerms("他真的是yyds", "zh", "en", empty));
        Assert.Equal("他真的是yyds", SmallModel.ReplaceTerms("他真的是yyds", "zh", "en", empty, useMemes: false));
        Assert.Equal("他真的是yyds", SmallModel.ReplaceTerms("他真的是yyds", "zh", "en", empty, isWritten: true));
        Assert.Equal("我去草地上", SmallModel.ReplaceTerms("我去草地上", "zh", "en", empty));
        Assert.Equal("他真的是yyds", SmallModel.ReplaceTerms("他真的是yyds", "zh", "fr", empty));
        Assert.Equal("他真的是my friend", SmallModel.ReplaceTerms("他真的是yyds", "zh", "en", new Dictionary<string, string> { ["yyds"] = "my friend" }));
    }

    // ---- Packages and Firefox config ----

    [Theory]
    [InlineData("zh", "en", 7)]
    [InlineData("en", "zh", 7)]
    [InlineData("zh-tw", "en", 7)]
    [InlineData("yue", "en", 7)]
    [InlineData("ja", "en", 7)]
    [InlineData("ko", "en", 6)]
    [InlineData("zh", "ja", 14)]
    [InlineData("zh", "ko", 13)]
    [InlineData("ja", "ko", 13)]
    [InlineData("zh", "zh-tw", 0)]
    [InlineData("yue", "zh", 0)]
    public void Packages_match_each_supported_language_pair(string from, string to, int tinyFiles)
    {
        Assert.Equal(ModelFiles.Translation, LocalModel.Standard.Package(from, to));
        Assert.Equal(ModelFiles.LightTranslation, LocalModel.Light.Package(from, to));

        var tiny = LocalModel.Tiny.Package(from, to);
        Assert.NotNull(tiny);
        Assert.Equal(tinyFiles, tiny!.Files.Length);
        if (tinyFiles > 0) Assert.InRange(tiny.Megabytes, 115, 270);
        else Assert.Equal(0, tiny.Megabytes);
    }

    [Theory]
    [InlineData("zh", "fr")]
    [InlineData("fr", "en")]
    [InlineData("es", "de")]
    [InlineData("ru", "ja")]
    public void Unsupported_pairs_have_no_tiny_package_but_still_work_for_light_and_small(string from, string to)
    {
        Assert.Null(LocalModel.Tiny.Package(from, to));
        Assert.Null(FirefoxModels.Way(from, to));
        Assert.Equal(ModelFiles.LightTranslation, LocalModel.Light.Package(from, to));
        Assert.Equal(ModelFiles.Translation, LocalModel.Standard.Package(from, to));
    }

    [Fact]
    public void Firefox_config_matches_expected_format_for_single_and_split_vocabs()
    {
        Assert.Equal("""
            relative-paths: true
            models:
            - model.zhen.intgemm.alphas.bin
            vocabs:
            - vocab.zhen.spm
            - vocab.zhen.spm
            shortlist:
            - lex.50.50.zhen.s2t.bin
            - false
            beam-size: 1
            normalize: 1.0
            word-penalty: 0
            max-length-break: 128
            mini-batch-words: 1024
            workspace: 128
            max-length-factor: 2.0
            skip-cost: true
            cpu-threads: 0
            quiet: true
            quiet-translation: true
            gemm-precision: int8shiftAlphaAll
            """.ReplaceLineEndings("\n") + "\n", FirefoxModels.Config("zh-en"));

        Assert.Equal("""
            relative-paths: true
            models:
            - model.enzh.intgemm.alphas.bin
            vocabs:
            - srcvocab.enzh.spm
            - trgvocab.enzh.spm
            shortlist:
            - lex.50.50.enzh.s2t.bin
            - false
            beam-size: 1
            normalize: 1.0
            word-penalty: 0
            max-length-break: 128
            mini-batch-words: 1024
            workspace: 128
            max-length-factor: 2.0
            skip-cost: true
            cpu-threads: 0
            quiet: true
            quiet-translation: true
            gemm-precision: int8shiftAlphaAll
            """.ReplaceLineEndings("\n") + "\n", FirefoxModels.Config("en-zh"));

        foreach (var direction in new[] { "zh-en", "en-zh", "ja-en", "en-ja", "ko-en", "en-ko" })
        {
            var config = FirefoxModels.Config(direction);
            Assert.Contains("relative-paths: true\n", config);
            Assert.Contains("gemm-precision: int8shiftAlphaAll\n", config);
        }
    }

    // ---- Chinese script conversion ----

    [Fact]
    public void Converts_between_simplified_and_traditional_Chinese()
    {
        Assert.Equal("這個軟件很好用，謝謝你！", FirefoxEngine.ToTraditional("这个软件很好用，谢谢你！"));
        Assert.Equal("这个软体很好用，谢谢你！", FirefoxEngine.ToSimplified("這個軟體很好用，謝謝你！"));
        Assert.Equal("", FirefoxEngine.ToTraditional(""));
        Assert.Equal("", FirefoxEngine.ToSimplified(""));
    }

    // ---- Choosing the engine in ChatTranslator ----

    [Theory]
    [InlineData("index-translate-2b")]
    [InlineData("")]
    [InlineData("some-unknown-model")]
    public async Task Standard_empty_or_unknown_model_name_uses_Index_Translate_prompt(string modelName)
    {
        var api = new FakeHttp("Hello");
        var config = BuiltIn(modelName);
        using var translator = new ChatTranslator(config, api)
        {
            Engine = _ => Task.FromResult(new EngineAddress("http://127.0.0.1:4567/v1", "k")),
        };
        translator.Remember("前一句", "previous");
        Assert.Equal("Hello", await translator.TranslateAsync("换个房间吧", null, CancellationToken.None));

        var content = api.Bodies.Single()["messages"]![0]!["content"]!.GetValue<string>();
        Assert.Contains("请将以下简体中文文本翻译成英语", content);
        Assert.Contains("前一句", content);
    }

    [Fact]
    public async Task Light_model_uses_Lmt_prompt_without_history_and_skips_same_language()
    {
        var api = new FakeHttp("Change the instance");
        var config = BuiltIn(LocalModel.Light.Name);
        using var translator = new ChatTranslator(config, api)
        {
            Engine = _ => Task.FromResult(new EngineAddress("http://127.0.0.1:4567/v1", "k")),
        };
        translator.Remember("前一句", "previous");

        Assert.Equal("Change the instance", await translator.TranslateAsync("换个房间吧", null, CancellationToken.None));
        var body = Assert.Single(api.Bodies);
        Assert.Equal(0, body["temperature"]!.GetValue<int>());
        Assert.False(body["chat_template_kwargs"]!["enable_thinking"]!.GetValue<bool>());
        var prompt = body["messages"]![0]!["content"]!.GetValue<string>();
        Assert.Equal("Translate the following text from Chinese into English:\nChinese: 换个instance吧\nEnglish:", prompt);
        Assert.DoesNotContain("前一句", prompt);

        // Already in target language -> returned unchanged without calling the engine.
        var autoConfig = BuiltIn(LocalModel.Light.Name);
        (autoConfig.From, autoConfig.To) = (Languages.Any, "ja");
        using var autoTranslator = new ChatTranslator(autoConfig, api)
        {
            Engine = _ => Task.FromResult(new EngineAddress("http://127.0.0.1:4567/v1", "k")),
        };
        var progress = new List<string>();
        Assert.Equal("こんにちは", await autoTranslator.TranslateAsync("こんにちは", progress.Add, CancellationToken.None));
        Assert.Equal(["こんにちは"], progress);
        Assert.Single(api.Bodies);

        // Latin text with auto -> en is NOT assumed to be English, so LMT still translates it.
        autoConfig.To = "en";
        Assert.Equal("Change the instance", await autoTranslator.TranslateAsync("Bonjour", null, CancellationToken.None));
        Assert.Equal(2, api.Bodies.Count);
        Assert.StartsWith("Translate the following text into English:\n", api.Bodies[1]["messages"]![0]!["content"]!.GetValue<string>());
    }

    [Fact]
    public async Task Light_model_gives_traditional_letters_to_whoever_wants_them()
    {
        var api = new FakeHttp("让我们换个世界");
        var config = BuiltIn(LocalModel.Light.Name);
        (config.From, config.To) = ("en", "zh-tw");
        using var translator = new ChatTranslator(config, api)
        {
            Engine = _ => Task.FromResult(new EngineAddress("http://127.0.0.1:4567/v1", "k")),
        };
        var progress = new List<string>();
        Assert.Equal("讓我們換個世界", await translator.TranslateAsync("Let's go somewhere else", progress.Add, CancellationToken.None));
        Assert.NotEmpty(progress);
        Assert.Equal("讓我們換個世界", progress[^1]);
        Assert.All(progress, text => Assert.StartsWith(text, "讓我們換個世界"));
    }

    [Fact]
    public async Task Tiny_model_uses_Firefox_never_Http_and_DirectAnswer_works_for_all_three()
    {
        var http = new FakeHttp("should-not-run");
        var seen = new List<(string Config, string Input)>();
        var host = new FirefoxHost(config => new FakeFirefox(input =>
        {
            seen.Add((config, input));
            return "translated:" + input;
        }), checkFiles: false);

        using var dir = new TempDir();
        var config = BuiltIn(LocalModel.Tiny.Name);
        config.Speech.ModelDir = dir.Path;
        using var translator = new ChatTranslator(config, http) { Firefox = host };

        // Normal sentence goes through Firefox with terms replaced, never HTTP, and calls progress.
        var progress = new List<string>();
        Assert.Equal("translated:换个instance吧", await translator.TranslateAsync("换个房间吧", progress.Add, CancellationToken.None));
        Assert.Equal(["translated:换个instance吧"], progress);
        Assert.Empty(http.Bodies);
        Assert.Contains("zhen", Assert.Single(seen).Config);

        // Standalone ambiguous meme short-circuits for Tiny, Small and Light alike.
        foreach (var model in LocalModel.All)
        {
            var memeConfig = BuiltIn(model.Name);
            memeConfig.Glossary.Clear();
            memeConfig.Speech.ModelDir = dir.Path;
            using var t = new ChatTranslator(memeConfig, http) { Firefox = host };
            var memeProgress = new List<string>();
            Assert.Equal("lol", await t.TranslateAsync("嗯，草！", memeProgress.Add, CancellationToken.None));
            Assert.Equal(["lol"], memeProgress);
        }
        Assert.Empty(http.Bodies);
        Assert.Single(seen);

        // WarmUp loads the direction ahead of time.
        await translator.WarmUpAsync(CancellationToken.None);
        host.End();
    }

    [Fact]
    public async Task Tiny_handles_Chinese_variants_unsupported_languages_and_unknown_source()
    {
        using var dir = new TempDir();
        var opened = new List<string>();
        var inputs = new List<string>();
        var host = new FirefoxHost(config =>
        {
            opened.Add(config);
            return new FakeFirefox(input =>
            {
                inputs.Add(input);
                return config.Contains("enzh") ? "这个软件很好用" : "good software";
            });
        }, checkFiles: false);

        // Chinese -> Traditional Chinese: only converts, never loads a model.
        Assert.Equal("這個軟件", await host.TranslateAsync(dir.Path, "这个软件", "zh", "zh-tw", Glossary, false, false, default));
        Assert.Equal("这个软体", await host.TranslateAsync(dir.Path, "這個軟體", "zh-tw", "zh", Glossary, false, false, default));
        Assert.Equal("這個軟件", await host.TranslateAsync(dir.Path, "这个软件", "yue", "zh-tw", Glossary, false, false, default));
        Assert.Empty(opened);

        // zh-tw -> en simplifies before translating.
        Assert.Equal("good software", await host.TranslateAsync(dir.Path, "換個房間吧", "zh-tw", "en", Glossary, false, false, default));
        Assert.Equal("换个instance吧", inputs.Single());

        // en -> zh-tw converts output to Traditional after translating.
        Assert.Equal("這個軟件很好用", await host.TranslateAsync(dir.Path, "Great software", "en", "zh-tw", Glossary, false, false, default));

        // yue -> en reuses the already loaded zh-en service.
        Assert.Equal("good software", await host.TranslateAsync(dir.Path, "你好", "yue", "en", Glossary, false, false, default));
        Assert.Equal(2, opened.Count);

        // zh -> ja goes over English, with the zh-en model that is there already and English words put in.
        inputs.Clear();
        await host.TranslateAsync(dir.Path, "换个房间吧", "zh", "ja", Glossary, false, false, default);
        Assert.Equal(["换个instance吧", "good software"], inputs);
        Assert.Equal(3, opened.Count);

        // English goes in as it is: these models stumble over Chinese words in an English sentence.
        inputs.Clear();
        await host.TranslateAsync(dir.Path, "This world is bussin, lol", "en", "zh", Glossary, false, true, default);
        Assert.Equal(["This world is bussin, lol"], inputs);

        // Unsupported language throws the friendly message.
        var unsupported = await Assert.ThrowsAsync<UserFacingException>(() =>
            host.TranslateAsync(dir.Path, "你好", "zh", "fr", Glossary, false, false, default));
        Assert.Contains("中、英、日、韩", unsupported.Message);

        var unsupportedTargetAny = await Assert.ThrowsAsync<UserFacingException>(() =>
            host.TranslateAsync(dir.Path, "Hello", Languages.Any, "fr", Glossary, false, false, default));
        Assert.Contains("中、英、日、韩", unsupportedTargetAny.Message);

        // Unknown source with unknown script or same language returns text unchanged.
        Assert.Equal("Привет", await host.TranslateAsync(dir.Path, "Привет", Languages.Any, "zh", Glossary, false, false, default));
        Assert.Equal("你好", await host.TranslateAsync(dir.Path, "你好", Languages.Any, "zh", Glossary, false, false, default));
        Assert.Equal("這個軟件", await host.TranslateAsync(dir.Path, "这个软件", Languages.Any, "zh-tw", Glossary, false, false, default));
        Assert.Equal("Hello", await host.TranslateAsync(dir.Path, "Hello", Languages.Any, "en", Glossary, false, false, default));

        host.End();
    }

    [Fact]
    public async Task Tiny_keeps_only_a_few_models_in_memory_and_drops_broken_letters()
    {
        using var dir = new TempDir();
        var (opened, live) = (new List<string>(), 0);
        var host = new FirefoxHost(config =>
        {
            opened.Add(config);
            live++;
            return new FakeFirefox(_ => "fine \uFFFD", () => live--);
        }, checkFiles: false);
        Task<string> Say(string from, string to) => host.TranslateAsync(dir.Path, "a", from, to, Glossary, false, false, default);

        Assert.Equal("fine", await Say("zh", "en"));
        await Say("en", "zh");
        await Say("ja", "zh");
        await Say("ko", "zh");
        Assert.Equal((4, 4), (opened.Count, live));
        await Say("zh", "en");
        // Makes room by letting go of the one that was not used for the longest time, Japanese.
        await Say("en", "ja");
        Assert.Equal((5, 4), (opened.Count, live));
        await Say("zh", "en");
        await Say("ko", "zh");
        Assert.Equal(5, opened.Count);
        await Say("ja", "en");
        Assert.Equal((6, 4), (opened.Count, live));
        host.End();
        Assert.Equal(0, live);
    }

    [Fact]
    public async Task Tiny_unknown_source_returns_text_untranslated_when_direction_files_are_missing()
    {
        using var dir = new TempDir();
        var host = new FirefoxHost(_ => throw new InvalidOperationException("must not open"));

        // No files on disk: unknown source returns original text (not replaced with glossary terms).
        Assert.Equal("このアバターかわいい", await host.TranslateAsync(dir.Path, "このアバターかわいい", Languages.Any, "zh", Glossary, false, false, default));
        Assert.Equal("Your avatar is cute", await host.TranslateAsync(dir.Path, "Your avatar is cute", "whatever language it is in", "zh", Glossary, false, false, default));

        // Known source with missing files throws download message.
        var error = await Assert.ThrowsAsync<UserFacingException>(() =>
            host.TranslateAsync(dir.Path, "你好", "zh", "en", Glossary, false, false, default));
        Assert.Contains("下载", error.Message);
    }

    [Fact]
    public async Task Tiny_verifies_checksums_deletes_damaged_files_and_serializes_sentences()
    {
        using var dir = new TempDir();
        var step = FirefoxModels.Step("zh-en")!;
        var models = new ModelFiles(dir.Path);
        foreach (var file in step.Files)
        {
            var path = models.Find(file);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var stream = File.Create(path);
            stream.SetLength(file.Size); // Right size, wrong SHA-256!
        }

        var opened = 0;
        var checkedHost = new FirefoxHost(_ => { opened++; return new FakeFirefox(s => s); });
        await Assert.ThrowsAsync<UserFacingException>(() =>
            checkedHost.TranslateAsync(dir.Path, "你好", "zh", "en", Glossary, false, false, default));
        Assert.Equal(0, opened);
        Assert.All(step.Files, file => Assert.False(File.Exists(models.Find(file))));

        // Serialization, caching, background execution and linger unload.
        var (inFlight, maxInFlight, disposed) = (0, 0, 0);
        var callerThread = Environment.CurrentManagedThreadId;
        var ranOnDifferentThread = false;
        var fastHost = new FirefoxHost(_ => new FakeFirefox(input =>
        {
            if (Environment.CurrentManagedThreadId != callerThread) ranOnDifferentThread = true;
            var now = Interlocked.Increment(ref inFlight);
            int prev;
            do { prev = maxInFlight; } while (now > prev && Interlocked.CompareExchange(ref maxInFlight, now, prev) != prev);
            Thread.Sleep(15);
            Interlocked.Decrement(ref inFlight);
            return "ok:" + input;
        }, () => Interlocked.Increment(ref disposed)), lingerTime: TimeSpan.FromMilliseconds(50), checkFiles: false);

        using (fastHost.Use())
        {
            var tasks = Enumerable.Range(0, 6).Select(i =>
                fastHost.TranslateAsync(dir.Path, $"句{i}", "zh", "en", Glossary, false, false, default));
            await Task.WhenAll(tasks);
            Assert.Equal(1, maxInFlight);
            Assert.True(ranOnDifferentThread);
            Assert.Equal(0, disposed);
        }

        // After the last user leaves, the linger timer frees loaded services.
        for (var i = 0; i < 40 && Volatile.Read(ref disposed) == 0; i++) await Task.Delay(25);
        Assert.Equal(1, Volatile.Read(ref disposed));
    }

    [Fact]
    public async Task ListModelsAsync_returns_downloaded_local_models_best_first()
    {
        using var dir = new TempDir();
        var config = BuiltIn(LocalModel.Standard.Name);
        config.Speech.ModelDir = dir.Path;

        using var translator = new ChatTranslator(config);
        Assert.Empty(await translator.ListModelsAsync(CancellationToken.None));

        CreateDummy(dir.Path, LocalModel.Tiny.Package("zh", "en")!);
        Assert.Equal([LocalModel.Tiny.Name], await translator.ListModelsAsync(CancellationToken.None));

        CreateDummy(dir.Path, ModelFiles.LightTranslation);
        Assert.Equal([LocalModel.Light.Name, LocalModel.Tiny.Name], await translator.ListModelsAsync(CancellationToken.None));

        CreateDummy(dir.Path, ModelFiles.Translation);
        Assert.Equal([LocalModel.Standard.Name, LocalModel.Light.Name, LocalModel.Tiny.Name], await translator.ListModelsAsync(CancellationToken.None));

        // Unsupported pair for Tiny leaves it out even though zh-en files exist.
        using var french = new ChatTranslator(config, to: "fr");
        Assert.Equal([LocalModel.Standard.Name, LocalModel.Light.Name], await french.ListModelsAsync(CancellationToken.None));
    }

    // ---- Switching models in EngineHost (pretend engine) ----

    [Fact]
    public async Task Switching_models_ends_the_old_one_first_and_never_runs_two_at_once()
    {
        var (live, maxLive, starts) = (0, 0, 0);
        var host = new EngineHost(async (_, model, cancel) =>
        {
            var id = Interlocked.Increment(ref starts);
            var now = Interlocked.Increment(ref live);
            int prev;
            do { prev = maxLive; } while (now > prev && Interlocked.CompareExchange(ref maxLive, now, prev) != prev);
            try
            {
                await Task.Delay(30, cancel);
                return new FakeEngine(new EngineAddress($"http://127.0.0.1:{6000 + id}/v1", model.Name),
                    () => Interlocked.Decrement(ref live));
            }
            catch
            {
                Interlocked.Decrement(ref live);
                throw;
            }
        }, lingerTime: TimeSpan.FromMilliseconds(50));

        using var dir = new TempDir();
        using (host.Use())
        {
            var light1 = await host.GetAsync(dir.Path, LocalModel.Standard, CancellationToken.None);
            var light2 = await host.GetAsync(dir.Path, LocalModel.Standard, CancellationToken.None);
            Assert.Equal(light1, light2);
            Assert.Equal(1, Volatile.Read(ref live));

            // Switching stops Light before starting Small.
            var small = await host.GetAsync(dir.Path, LocalModel.Light, CancellationToken.None);
            Assert.Equal(LocalModel.Light.Name, small.Key);
            Assert.Equal(1, Volatile.Read(ref live));
            Assert.Equal(1, Volatile.Read(ref maxLive));

            // Asking for Light then Small rapidly after each other never leaves two running.
            var first = host.GetAsync(dir.Path, LocalModel.Standard, CancellationToken.None);
            await Task.Delay(5);
            var second = host.GetAsync(dir.Path, LocalModel.Light, CancellationToken.None);
            try { await first; } catch (OperationCanceledException) { }
            var finalAddress = await second;
            Assert.Equal(LocalModel.Light.Name, finalAddress.Key);
            Assert.Equal(1, Volatile.Read(ref live));
            Assert.Equal(1, Volatile.Read(ref maxLive));
        }

        // Linger timer stops the engine after the last user leaves.
        for (var i = 0; i < 40 && Volatile.Read(ref live) > 0; i++) await Task.Delay(25);
        Assert.Equal(0, Volatile.Read(ref live));
    }

    [Fact]
    public async Task Same_model_asked_concurrently_shares_one_start_and_End_cancels_in_flight()
    {
        using var allowStart = new ManualResetEventSlim();
        var (live, starts) = (0, 0);
        var host = new EngineHost(async (_, model, cancel) =>
        {
            Interlocked.Increment(ref starts);
            Interlocked.Increment(ref live);
            try
            {
                await Task.Run(() => allowStart.Wait(cancel), cancel);
                return new FakeEngine(new EngineAddress("http://127.0.0.1:6100/v1", model.Name),
                    () => Interlocked.Decrement(ref live));
            }
            catch
            {
                Interlocked.Decrement(ref live);
                throw;
            }
        });

        using var dir = new TempDir();
        var a = host.GetAsync(dir.Path, LocalModel.Light, CancellationToken.None);
        var b = host.GetAsync(dir.Path, LocalModel.Light, CancellationToken.None);
        allowStart.Set();
        var results = await Task.WhenAll(a, b);
        Assert.Equal(results[0], results[1]);
        Assert.Equal(1, starts);
        Assert.Equal(1, Volatile.Read(ref live));

        host.End();
        Assert.Equal(0, Volatile.Read(ref live));
    }

    // ---- Real Firefox models (optional, skipped unless VRCT_FIREFOX_MODELS is set) ----

    [FirefoxModelsFact]
    public async Task Real_Firefox_models_translate_single_pivot_traditional_and_Chinese_path()
    {
        var modelDir = Environment.GetEnvironmentVariable("VRCT_FIREFOX_MODELS")!;
        using var use = FirefoxEngine.Use();
        try
        {
            // Direct zh -> en with glossary replacement.
            var en = await FirefoxEngine.TranslateAsync(modelDir, "你的模型真好看", "zh", "en", Glossary, false, false, CancellationToken.None);
            Assert.Contains("avatar", en, StringComparison.OrdinalIgnoreCase);

            // Direct en -> zh-tw outputs Traditional Chinese.
            var tw = await FirefoxEngine.TranslateAsync(modelDir, "This software is very useful.", "en", "zh-tw", Glossary, false, false, CancellationToken.None);
            Assert.Equal(FirefoxEngine.ToTraditional(tw), tw);

            // Two-step pivot zh -> ja through English.
            var ja = await FirefoxEngine.TranslateAsync(modelDir, "你好，很高兴认识你。", "zh", "ja", Glossary, false, false, CancellationToken.None);
            Assert.Equal("ja", Languages.FromLetters(ja));

            // Unknown source language: English translates, Russian stays untranslated.
            var fromAuto = await FirefoxEngine.TranslateAsync(modelDir, "Hello, friend!", Languages.Any, "zh", Glossary, false, false, CancellationToken.None);
            Assert.Equal("zh", Languages.FromLetters(fromAuto));
            Assert.Equal("Привет мир", await FirefoxEngine.TranslateAsync(modelDir, "Привет мир", Languages.Any, "zh", Glossary, false, false, CancellationToken.None));

            // Path with Chinese characters and spaces works.
            using var unicodeDir = new TempDir("vrct_测试 用户_");
            var srcStep = FirefoxModels.Step("zh-en")!;
            var srcModels = new ModelFiles(modelDir);
            var dstModels = new ModelFiles(unicodeDir.Path);
            foreach (var file in srcStep.Files)
            {
                var dst = dstModels.Find(file);
                Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
                File.Copy(srcModels.Find(file), dst, overwrite: true);
            }
            var fromUnicodePath = await FirefoxEngine.TranslateAsync(unicodeDir.Path, "你好世界", "zh", "en", Glossary, false, false, CancellationToken.None);
            Assert.Contains("Hello", fromUnicodePath, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            FirefoxEngine.End();
        }
    }

    // ---- Helpers ----

    private static AppConfig BuiltIn(string model)
    {
        var config = AppConfig.Default();
        config.Translation.BaseUrl = Service.BuiltIn.BaseUrl;
        config.Translation.Model = model;
        return config;
    }

    private static void CreateDummy(string modelDir, ModelPackage package)
    {
        var models = new ModelFiles(modelDir);
        foreach (var file in package.Files)
        {
            var path = models.Find(file);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var stream = File.Create(path);
            stream.SetLength(file.Size);
        }
    }

    private sealed class FirefoxModelsFactAttribute : FactAttribute
    {
        public FirefoxModelsFactAttribute()
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("VRCT_FIREFOX_MODELS")))
                Skip = "Set VRCT_FIREFOX_MODELS to a models folder with firefox-translations/ to run.";
        }
    }

    private sealed class FakeEngine(EngineAddress address, Action onDispose) : IEngine
    {
        private int _disposed;
        public EngineAddress Address => address;
        public bool HasEnded => Volatile.Read(ref _disposed) != 0;
        public void Dispose() { if (Interlocked.Exchange(ref _disposed, 1) == 0) onDispose(); }
    }

    private sealed class FakeFirefox(Func<string, string> translate, Action? onDispose = null) : IFirefoxService
    {
        public string Translate(string text) => translate(text);
        public void Dispose() => onDispose?.Invoke();
    }

    private sealed class FakeHttp(string answer) : HttpMessageHandler
    {
        public List<JsonObject> Bodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            Bodies.Add(JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancel))!.AsObject());
            var piece = new JsonObject { ["choices"] = new JsonArray { new JsonObject { ["delta"] = new JsonObject { ["content"] = answer } } } };
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent($"data: {piece.ToJsonString()}\n\ndata: [DONE]\n", Encoding.UTF8),
            };
        }
    }

    private sealed class TempDir(string prefix = "vrct-local-") : IDisposable
    {
        public string Path { get; } = Directory.CreateTempSubdirectory(prefix).FullName;
        public void Dispose() { if (Directory.Exists(Path)) Directory.Delete(Path, recursive: true); }
    }
}
