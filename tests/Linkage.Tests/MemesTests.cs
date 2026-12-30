using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace VrcTranslator.Tests;

public class MemesTests
{
    private static readonly string[] LanguagesSupported = ["zh", "en", "ja", "ko"];

    [Fact]
    public void Every_entry_is_complete_and_no_form_appears_twice_in_one_language()
    {
        Assert.NotEmpty(Memes.All);
        var seen = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);

        foreach (var entry in Memes.All)
        {
            Assert.Contains(entry.Lang, LanguagesSupported);
            counts[entry.Lang] = counts.GetValueOrDefault(entry.Lang) + 1;
            Assert.False(string.IsNullOrWhiteSpace(entry.Means), $"Missing means for {entry.Lang}: {string.Join(", ", entry.Say)}");
            Assert.Equal(entry.Means.Trim(), entry.Means);
            Assert.NotEmpty(entry.Say);

            if (!seen.TryGetValue(entry.Lang, out var forms)) seen[entry.Lang] = forms = new(StringComparer.Ordinal);
            foreach (var form in entry.Say)
            {
                Assert.False(string.IsNullOrWhiteSpace(form), $"Empty form in {entry.Lang}");
                Assert.Equal(form.Trim(), form);
                var normalized = Memes.Normalize(form);
                Assert.True(forms.Add(normalized), $"Duplicate form in {entry.Lang}: {form}");
            }

            // Own language should not have an equivalent, and at least one other language must.
            Assert.Null(entry.Equivalent(entry.Lang));
            var equivalents = LanguagesSupported.Where(code => code != entry.Lang).Select(entry.Equivalent).Where(eq => eq != null).ToList();
            Assert.NotEmpty(equivalents);
            Assert.All(equivalents, eq =>
            {
                Assert.False(string.IsNullOrWhiteSpace(eq));
                Assert.Equal(eq!.Trim(), eq);
            });
        }

        Assert.InRange(counts["zh"], 140, 220);
        Assert.InRange(counts["en"], 120, 200);
        Assert.InRange(counts["ja"], 60, 120);
        Assert.InRange(counts["ko"], 60, 120);

        // Key ambiguous entries must be marked ambiguous, and ERP must be left out.
        foreach (var (lang, form) in new[] { ("zh", "草"), ("ja", "草"), ("en", "cap"), ("en", "cooked"), ("zh", "寄"), ("zh", "6"), ("en", "sus") })
            Assert.Contains(Memes.All, entry => entry.Lang == lang && entry.Ambiguous && entry.Say.Contains(form));
        Assert.DoesNotContain(Memes.All, entry => entry.Say.Any(form => form.Equals("erp", StringComparison.OrdinalIgnoreCase)));
    }

    [Theory]
    [InlineData("zh", "他真的是永远的神", "永远的神")]
    [InlineData("zh", "他真的是YYDS", "yyds")]
    [InlineData("zh", "他真的是ＹＹＤＳ", "yyds")]
    [InlineData("zh", "哈哈哈笑死我了", "笑死我了")]
    [InlineData("zh", "xswl这也太好笑了", "xswl")]
    [InlineData("zh", "你别挂机啊快带飞", "挂机")]
    [InlineData("en", "on god that was crazy", "on god")]
    [InlineData("en", "NO CAP that’s cap", "no cap")]
    [InlineData("en", "he is an e-boy mirror dweller with phantom touch", "mirror dweller")]
    [InlineData("ja", "それマジでwww", "www")]
    [InlineData("ja", "それな、無言勢だから助かる", "それな")]
    [InlineData("ko", "진짜 레전드 개웃겨ㅋㅋㅋ", "레전드")]
    [InlineData("ko", "풀트 켜고 월홉 가자", "풀트")]
    public void Finds_memes_in_all_four_languages(string lang, string sentence, string expectedForm)
    {
        var found = Memes.In(sentence, lang);
        Assert.Contains(found, entry => entry.Say.Any(form => form.Equals(expectedForm, StringComparison.OrdinalIgnoreCase)));
    }

    [Fact]
    public void Prefers_longest_matches_without_overlaps_and_caps_at_five()
    {
        var noCap = Memes.Find("no cap", "en", includeAmbiguous: true);
        var single = Assert.Single(noCap);
        Assert.Equal("no cap", single.Matched);

        var six = Memes.Find("兄弟666啊", "zh", includeAmbiguous: true);
        Assert.Equal("666", Assert.Single(six).Matched);

        var cooked = Memes.Find("we're cooked", "en", includeAmbiguous: true);
        Assert.Equal("we're cooked", Assert.Single(cooked).Matched);

        var kusa = Memes.Find("それ草生える", "ja", includeAmbiguous: true);
        Assert.Equal("草生える", Assert.Single(kusa).Matched);

        var ordered = Memes.Find("永远的神 挂机 笑死我了 破防 社死 带飞 摸鱼", "zh");
        Assert.Equal(Memes.MaxPerSentence, ordered.Count);
        for (var i = 1; i < ordered.Count; i++)
            Assert.True(ordered[i - 1].Length >= ordered[i].Length);
        for (var i = 0; i < ordered.Count; i++)
            for (var j = i + 1; j < ordered.Count; j++)
                Assert.True(ordered[i].Start + ordered[i].Length <= ordered[j].Start || ordered[j].Start + ordered[j].Length <= ordered[i].Start);
    }

    [Theory]
    [InlineData("en", "escape the captain and recap")]
    [InlineData("en", "the suspect wants to discuss it")]
    [InlineData("en", "a bigger egg for breakfast")]
    [InlineData("en", "from my friend")]
    [InlineData("en", "cap'n is here")]
    [InlineData("ja", "www.example.comを見て")]
    [InlineData("zh", "我16岁买60块的东西花了6.5元")]
    public void Respects_word_borders_for_Latin_letters_and_digits(string lang, string sentence) =>
        Assert.Empty(Memes.Find(sentence, lang, includeAmbiguous: true));

    [Theory]
    [InlineData("zh", "草")]
    [InlineData("zh", "草！")]
    [InlineData("zh", "嗯，草！")]
    [InlineData("zh", "哈哈草")]
    [InlineData("zh", "寄")]
    [InlineData("zh", "6")]
    [InlineData("en", "cap")]
    [InlineData("en", "uh, cap!")]
    [InlineData("en", "cooked.")]
    [InlineData("en", "bro, sus!")]
    [InlineData("ja", "えっと、草！")]
    [InlineData("ko", "아, 인정!")]
    public void Ambiguous_entries_match_when_alone_with_fillers_and_punctuation(string lang, string sentence)
    {
        var match = Assert.Single(Memes.Find(sentence, lang));
        Assert.True(match.Entry.Ambiguous);
        Assert.True(match.Alone);
    }

    [Theory]
    [InlineData("zh", "我去草地上")]
    [InlineData("zh", "我去寄快递")]
    [InlineData("zh", "我6点回家")]
    [InlineData("zh", "今天买了个镜子和抱枕")]
    [InlineData("en", "the cap is red")]
    [InlineData("en", "the chicken is cooked")]
    [InlineData("en", "he seems kinda sus")]
    [InlineData("ja", "草が生えている")]
    [InlineData("ko", "사이다 마셨어")]
    public void Ambiguous_entries_do_not_match_inside_sentences_by_default(string lang, string sentence)
    {
        Assert.Empty(Memes.In(sentence, lang));
        var forCloud = Memes.Find(sentence, lang, includeAmbiguous: true);
        Assert.NotEmpty(forCloud);
        Assert.All(forCloud, match =>
        {
            Assert.True(match.Entry.Ambiguous);
            Assert.False(match.Alone);
        });
    }

    [Theory]
    [InlineData("zh", "你好，今天天气真好")]
    [InlineData("zh", "我去草地上")]
    [InlineData("en", "the cap is red")]
    [InlineData("en", "Can we go to another world?")]
    [InlineData("en", "she is sending me a file")]
    [InlineData("ja", "そのアバターかわいい！どこで買ったの？")]
    [InlineData("ja", "りょこうでキャリーケースを持っていく")]
    [InlineData("ko", "오늘 날씨 너무 좋다")]
    [InlineData("ko", "컨트롤이 잘 안 되고 옷이 헐렁하다")]
    [InlineData("fr", "no cap gg")]
    public void Ordinary_sentences_and_other_languages_have_no_matches(string lang, string sentence) =>
        Assert.Empty(Memes.In(sentence, lang));

    [Fact]
    public void Unknown_language_finds_memes_from_other_languages_and_prefers_matching_script()
    {
        var english = Memes.Find("no cap that was great", "whatever language it is in", excludeLanguage: "zh");
        Assert.Contains(english, match => match.Entry.Lang == "en" && match.Matched == "no cap");

        var japanese = Memes.Find("マジで草", "whatever language it is in", includeAmbiguous: true, excludeLanguage: "en");
        Assert.Contains(japanese, match => match.Entry.Lang == "ja" && match.Matched == "草");
    }

    [Fact]
    public async Task Cloud_request_adds_hint_on_last_message_keeps_system_prompt_cached_and_respects_switch()
    {
        var api = new FakeApi("He really is the GOAT");
        var config = CloudConfig();
        using var translator = new ChatTranslator(config, api);

        // Sentence 1: ordinary text -> no hint.
        var first = await translator.TranslateAsync("你好", null, CancellationToken.None);
        translator.Remember("你好", first);

        // Sentence 2: has meme -> hint goes on last user message, system prompt stays identical.
        var second = await translator.TranslateAsync("他真的是yyds", null, CancellationToken.None);
        translator.Remember("他真的是yyds", second);

        // Sentence 3: turn switch off -> takes effect on the next sentence; history stays clean without hint.
        config.Memes = false;
        await translator.TranslateAsync("他真的是yyds", null, CancellationToken.None);

        var sys0 = Messages(api.Calls[0])[0].Content;
        var sys1 = Messages(api.Calls[1])[0].Content;
        var sys2 = Messages(api.Calls[2])[0].Content;
        Assert.Equal(sys0, sys1);
        Assert.Equal(sys1, sys2);

        Assert.Equal("你好", Messages(api.Calls[0])[^1].Content);
        var hinted = Messages(api.Calls[1])[^1].Content;
        Assert.StartsWith("他真的是yyds", hinted);
        Assert.Contains("yyds", hinted);
        Assert.Contains("the GOAT", hinted);
        Assert.Contains("not word by word", hinted);

        // Previous user turn in history must not carry the hint, and turning the switch off drops the new hint.
        var thirdMessages = Messages(api.Calls[2]);
        Assert.Equal(("user", "他真的是yyds"), thirdMessages[3]);
        Assert.Equal(("user", "他真的是yyds"), thirdMessages[^1]);
    }

    [Fact]
    public async Task Cloud_request_notes_when_an_entry_is_ambiguous()
    {
        var api = new FakeApi("我们完了");
        var config = CloudConfig();
        (config.From, config.To) = ("en", "zh");
        using var translator = new ChatTranslator(config, api);

        await translator.TranslateAsync("bro we are cooked", null, CancellationToken.None);
        var content = Messages(api.Calls[0])[^1].Content;
        Assert.Contains("cooked", content);
        Assert.Contains("only if it is meant as slang here", content);
    }

    [Fact]
    public async Task Own_glossary_wins_for_cloud_and_small_models_including_standalone_ambiguous()
    {
        // Cloud model: glossary wins over built-in meme.
        var api = new FakeApi("He is my friend");
        var cloud = CloudConfig();
        cloud.Glossary["yyds"] = "my friend";
        cloud.Glossary["大草"] = "Big Grass";
        using var cloudTranslator = new ChatTranslator(cloud, api);
        await cloudTranslator.TranslateAsync("他真的是yyds", null, CancellationToken.None);
        Assert.Equal("他真的是yyds", Messages(api.Calls[0])[^1].Content);
        await cloudTranslator.TranslateAsync("我们去大草玩", null, CancellationToken.None);
        Assert.Equal("我们去大草玩", Messages(api.Calls[1])[^1].Content);

        // Small model: glossary wins in Ask and suppresses standalone DirectAnswer.
        var smallQuestion = SmallModel.Ask("他真的是yyds", "zh", "en", new Dictionary<string, string> { ["yyds"] = "my friend" }, []);
        Assert.Contains("yyds -> my friend", smallQuestion);
        Assert.DoesNotContain("the GOAT", smallQuestion);

        var engine = new FakeApi("grass");
        var local = BuiltInConfig();
        local.Glossary["草"] = "grass";
        using var localTranslator = new ChatTranslator(local, engine) { Engine = _ => Task.FromResult(new EngineAddress("http://127.0.0.1:4567/v1", "k")) };
        Assert.Equal("grass", await localTranslator.TranslateAsync("草", null, CancellationToken.None));
        Assert.Single(engine.Calls);
        Assert.Contains("草 -> grass", Messages(engine.Calls[0])[0].Content);
    }

    [Fact]
    public async Task Small_model_uses_non_ambiguous_memes_short_circuits_standalone_ambiguous_and_skips_signs()
    {
        // Non-ambiguous meme inside sentence goes into SmallModel.Ask when switch is on, omitted when off or for signs.
        var withMemes = SmallModel.Ask("他真的是yyds", "zh", "en", new Dictionary<string, string>(), []);
        Assert.Contains("术语对应：yyds -> the GOAT", withMemes);
        Assert.DoesNotContain("术语对应", SmallModel.Ask("他真的是yyds", "zh", "en", new Dictionary<string, string>(), [], useMemes: false));
        Assert.DoesNotContain("术语对应", SmallModel.Ask("他真的是yyds", "zh", "en", new Dictionary<string, string>(), [], isWritten: true));
        Assert.DoesNotContain("术语对应", SmallModel.Ask("我去草地上", "zh", "en", new Dictionary<string, string>(), []));
        Assert.DoesNotContain("术语对应", SmallModel.Ask("the cap is red", "en", "zh", new Dictionary<string, string>(), []));
        Assert.DoesNotContain("术语对应", SmallModel.Ask("他真的是yyds", "zh", "fr", new Dictionary<string, string>(), []));

        // Standalone ambiguous phrase returns the equivalent directly without calling the small model.
        var engine = new FakeApi("from-engine");
        var local = BuiltInConfig();
        local.Glossary.Clear();
        using var translator = new ChatTranslator(local, engine) { Engine = _ => Task.FromResult(new EngineAddress("http://127.0.0.1:4567/v1", "k")) };
        var progress = new List<string>();
        Assert.Equal("lol", await translator.TranslateAsync("嗯，草！", progress.Add, CancellationToken.None));
        Assert.Equal(["lol"], progress);
        Assert.Empty(engine.Calls);

        // Turning the switch off disables the shortcut on the next sentence.
        local.Memes = false;
        Assert.Equal("from-engine", await translator.TranslateAsync("草", null, CancellationToken.None));
        Assert.Single(engine.Calls);

        // Signs never use memes even when the switch is on.
        local.Memes = true;
        using var signTranslator = new ChatTranslator(local, engine)
        {
            IsWritten = true,
            Engine = _ => Task.FromResult(new EngineAddress("http://127.0.0.1:4567/v1", "k")),
        };
        Assert.Equal("from-engine", await signTranslator.TranslateAsync("草", null, CancellationToken.None));
        Assert.Equal(2, engine.Calls.Count);
    }

    [Fact]
    public async Task Signs_with_cloud_model_do_not_get_meme_hints()
    {
        var api = new FakeApi("[1] 别吹牛");
        var config = CloudConfig();
        using var translator = new ChatTranslator(config, api) { Instructions = SignReader.BuildInstructions(config, ["no cap"]) };

        await translator.TranslateAsync("[1] no cap", null, CancellationToken.None);
        Assert.Equal("[1] no cap", Messages(api.Calls[0])[^1].Content);
    }

    [Fact]
    public async Task Others_listener_translates_memes_in_reverse_and_follows_switch()
    {
        var api = new FakeApi("说真的");
        var config = CloudConfig();
        (config.From, config.To) = ("zh", "en");
        var others = new OthersListener(config).ConfigForOthers();
        Assert.True(others.Memes);

        using var translator = new ChatTranslator(others, api) { UseMemes = () => config.Memes };
        await translator.TranslateAsync("no cap that avatar is nice", null, CancellationToken.None);
        Assert.Contains("no cap", Messages(api.Calls[0])[^1].Content);
        Assert.Contains("说真的", Messages(api.Calls[0])[^1].Content);

        config.Memes = false;
        await translator.TranslateAsync("no cap that avatar is nice", null, CancellationToken.None);
        Assert.Equal("no cap that avatar is nice", Messages(api.Calls[1])[^1].Content);
    }

    [Fact]
    public async Task Extra_target_language_gets_equivalents_in_that_language()
    {
        var api = new FakeApi("神");
        var config = CloudConfig();
        using var translator = new ChatTranslator(config, api, to: "ja");
        await translator.TranslateAsync("他真的是yyds", null, CancellationToken.None);

        var content = Messages(api.Calls[0])[^1].Content;
        Assert.Contains("natural Japanese: \"神\"", content);
    }

    [Fact]
    public void Searching_a_sentence_is_well_under_one_millisecond()
    {
        // Build the lazy index once before timing.
        _ = Memes.All;
        (string Lang, string Text)[] samples =
        [
            ("zh", "哈哈笑死我了，他真的是永远的神，今天带飞我们吧"),
            ("zh", "我去草地上走一走，今天天气真不错，等会儿去吃饭"),
            ("en", "no cap that mirror dweller is actually goated and hits different"),
            ("en", "the cap is red and we are going to check out another world soon"),
            ("ja", "それな、マジで無言勢だからフルトラでなでなでしてもらうとてぇてぇ"),
            ("ko", "진짜 레전드 개웃겨ㅋㅋㅋ 풀트 켜고 월홉 가자"),
            ("whatever language it is in", "no cap that was crazy, let's world hop soon"),
        ];

        const int rounds = 200;
        var watch = Stopwatch.StartNew();
        for (var i = 0; i < rounds; i++)
            foreach (var (lang, text) in samples)
                _ = Memes.In(text, lang);
        watch.Stop();

        var perSentenceMs = watch.Elapsed.TotalMilliseconds / (rounds * samples.Length);
        Assert.True(perSentenceMs < 0.25, $"Expected well under 1 ms per sentence, got {perSentenceMs:0.000} ms");
    }

    private static AppConfig CloudConfig() => new() { Translation = { BaseUrl = "https://test.invalid/v1" } };

    private static AppConfig BuiltInConfig()
    {
        var config = AppConfig.Default();
        config.Translation.SwitchTo(Service.BuiltIn.BaseUrl, LocalModel.Standard.Name);
        return config;
    }

    private static List<(string Role, string Content)> Messages(JsonObject body) =>
        body["messages"]!.AsArray().Select(m => ((string)m!["role"]!, (string)m["content"]!)).ToList();

    private sealed class FakeApi(string reply) : HttpMessageHandler
    {
        public List<JsonObject> Calls { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            Calls.Add(JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancel))!.AsObject());
            var piece = """data: {"choices":[{"delta":{"content":""" + JsonSerializer.Serialize(reply) + "}}]}";
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(piece + "\ndata: [DONE]\n", Encoding.UTF8, "text/event-stream"),
            };
        }
    }
}
