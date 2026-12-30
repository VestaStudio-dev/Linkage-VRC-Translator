using System.IO.Pipes;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace VrcTranslator.Tests;

public class ChatTranslatorTests
{
    [Fact]
    public async Task Request_has_the_shape_of_an_OpenAI_chat_call()
    {
        var api = new FakeApi(_ => Reply("Hello"));
        var config = Config();
        config.Translation.BaseUrl = "https://test.invalid/v1/";
        config.Translation.Model = "some-model";
        config.Glossary["小桃"] = "Momo";
        await TranslateAsync(api, config, "你好");

        var (request, body) = Assert.Single(api.Calls);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("https://test.invalid/v1/chat/completions", request.RequestUri!.ToString());
        Assert.Equal("some-model", (string?)body["model"]);
        Assert.True((bool)body["stream"]!);
        Assert.Equal(0.3, (double)body["temperature"]!);

        var (role, prompt) = Messages(body)[0];
        Assert.Equal("system", role);
        Assert.Contains("from Simplified Chinese into English", prompt);
        Assert.Contains("小桃: Momo", prompt);
        Assert.Equal([("user", "你好")], Messages(body).Skip(1));
    }

    [Fact]
    public void A_name_on_its_own_in_the_glossary_reaches_the_prompt()
    {
        var config = Config();
        config.Glossary["小桃"] = "小桃";
        Assert.Contains("- 小桃: 小桃", ChatTranslator.BuildSystemPrompt(config));
    }

    [Theory]
    [InlineData("none", true)]
    [InlineData(null, false)]
    public async Task Reasoning_effort_is_sent_only_when_set(string? effort, bool sent)
    {
        var api = new FakeApi(_ => Reply("Hello"));
        var config = Config();
        config.Translation.ReasoningEffort = effort;
        await TranslateAsync(api, config, "你好");

        Assert.Equal(sent, api.Calls[0].Body.ContainsKey("reasoning_effort"));
        Assert.Equal(effort, (string?)api.Calls[0].Body["reasoning_effort"]);
    }

    [Fact]
    public async Task Earlier_sentences_are_sent_as_chat_turns_up_to_the_limit()
    {
        var api = new FakeApi(call => Reply($"T{call}"));
        var config = Config();
        config.Translation.ContextTurns = 2;
        await TranslateAsync(api, config, "S1", "S2", "S3", "S4");

        Assert.Equal([("user", "S1"), ("assistant", "T1"), ("user", "S2")], Messages(api.Calls[1].Body).Skip(1));
        Assert.Equal([("user", "S2"), ("assistant", "T2"), ("user", "S3"), ("assistant", "T3"), ("user", "S4")],
            Messages(api.Calls[3].Body).Skip(1));
    }

    [Theory]
    [InlineData(0, 5)] // No turns kept.
    [InlineData(6, 0)] // Everything is already too old.
    public async Task Context_can_be_turned_off(int turns, double minutes)
    {
        var api = new FakeApi(_ => Reply("Hello"));
        var config = Config();
        config.Translation.ContextTurns = turns;
        config.Translation.ContextMinutes = minutes;
        await TranslateAsync(api, config, "S1", "S2");

        Assert.Equal([("user", "S2")], Messages(api.Calls[1].Body).Skip(1));
    }

    [Fact]
    public async Task A_new_tone_applies_to_the_next_sentence()
    {
        var api = new FakeApi(_ => Reply("Hello"));
        var config = Config();
        using var translator = new ChatTranslator(config, api);
        await TranslateAsync(translator, "S1");
        config.Tone = "cute";
        await TranslateAsync(translator, "S2");

        Assert.DoesNotContain("cute", Messages(api.Calls[0].Body).First().Item2);
        Assert.Contains("cute", Messages(api.Calls[1].Body).First().Item2);
    }

    [Fact]
    public async Task A_failed_sentence_does_not_enter_the_history()
    {
        var api = new FakeApi(call => call switch
        {
            1 => new HttpResponseMessage(HttpStatusCode.InternalServerError),
            2 => Reply(""),
            _ => Reply("Hello"),
        });
        using var translator = new ChatTranslator(Config(), api);

        await Assert.ThrowsAsync<UserFacingException>(() => TranslateAsync(translator, "S1"));
        await Assert.ThrowsAsync<UserFacingException>(() => TranslateAsync(translator, "S2")); // Empty answer.
        await TranslateAsync(translator, "S3");

        Assert.Equal([("user", "S3")], Messages(api.Calls[2].Body).Skip(1));
    }

    [Fact]
    public async Task Streamed_pieces_add_up_and_everything_else_in_the_stream_is_ignored()
    {
        var api = new FakeApi(_ => Stream(
            ": keep-alive",
            """data: {"choices":[{"delta":{"role":"assistant","content":null}}]}""",
            Piece("Hel"),
            "",
            Piece("lo,"),
            Piece(" 朋友"),
            """data: {"choices":[],"usage":{"total_tokens":9}}""",
            "data: [DONE]",
            Piece("never read")));
        var progress = new List<string>();
        using var translator = new ChatTranslator(Config(), api);

        Assert.Equal("Hello, 朋友", await translator.TranslateAsync("你好", progress.Add, CancellationToken.None));
        Assert.Equal(["Hel", "Hello,", "Hello, 朋友"], progress);
    }

    [Fact]
    public async Task Progress_is_reported_while_the_answer_is_still_arriving()
    {
        using var server = new AnonymousPipeServerStream(PipeDirection.Out);
        using var client = new AnonymousPipeClientStream(PipeDirection.In, server.ClientSafePipeHandle);
        var api = new FakeApi(_ => new HttpResponseMessage { Content = new StreamContent(client) });
        using var translator = new ChatTranslator(Config(), api);
        var firstWord = new TaskCompletionSource<string>();

        var translating = translator.TranslateAsync("你好", soFar => firstWord.TrySetResult(soFar), CancellationToken.None);
        server.Write(Encoding.UTF8.GetBytes(Piece("Hel") + "\n\n"));
        Assert.Equal("Hel", await firstWord.Task.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.False(translating.IsCompleted);

        server.Write(Encoding.UTF8.GetBytes(Piece("lo") + "\n\ndata: [DONE]\n\n"));
        Assert.Equal("Hello", await translating.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, """[{"error":{"code":404,"message":"This model models/gemini-2.5-flash-lite is no longer available to new users."}}]""")]
    [InlineData(HttpStatusCode.BadRequest, """{"error":{"message":"The model `gemini-2.5-flash-lite` has been decommissioned"}}""")]
    public async Task A_model_that_the_service_has_retired_is_replaced_by_itself(HttpStatusCode status, string answer)
    {
        var asked = new List<string>();
        var api = new Answers(request =>
        {
            if (request.RequestUri!.AbsolutePath.EndsWith("/models"))
                return new HttpResponseMessage { Content = new StringContent("""{"data":[{"id":"models/gemini-2.5-flash-lite"},{"id":"models/gemini-3-flash-lite"},{"id":"models/gemini-3.5-flash-lite"}]}""") };
            var model = (string)JsonNode.Parse(request.Content!.ReadAsStringAsync().Result)!["model"]!;
            asked.Add(model);
            return model == "gemini-3.5-flash-lite"
                ? new HttpResponseMessage { Content = new StringContent(Piece("Hello") + "\n\ndata: [DONE]\n\n") }
                : new HttpResponseMessage(status) { Content = new StringContent(answer) };
        });
        var config = Config();
        (config.Translation.BaseUrl, config.Translation.Model) = (Service.All.First(service => service.Name == "Gemini").BaseUrl, "models/gemini-2.5-flash-lite");
        config.Translation.ApiKey = "test-key";
        using var translator = new ChatTranslator(config, api);

        Assert.Equal("Hello", await translator.TranslateAsync("你好", null, CancellationToken.None));
        Assert.Equal(["models/gemini-2.5-flash-lite", "gemini-3.5-flash-lite"], asked);
        // It stays that way, also after the next start.
        Assert.Equal(("gemini-3.5-flash-lite", "gemini-3.5-flash-lite"), (translator.Model, config.Translation.Model));
    }

    [Fact]
    public async Task Gives_up_when_no_other_model_works_either()
    {
        var asked = 0;
        var api = new Answers(request =>
        {
            if (request.RequestUri!.AbsolutePath.EndsWith("/models"))
                return new HttpResponseMessage { Content = new StringContent("""{"data":[{"id":"models/gemini-3-flash-lite"},{"id":"models/gemini-3.5-flash-lite"},{"id":"models/gemini-3.6-flash-lite"},{"id":"models/gemini-3.7-flash-lite"},{"id":"models/gemini-3.8-flash-lite"}]}""") };
            asked++;
            return new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("no such model") };
        });
        var config = Config();
        (config.Translation.BaseUrl, config.Translation.Model) = (Service.All.First(service => service.Name == "Gemini").BaseUrl, "gemini-3-flash-lite");
        config.Translation.ApiKey = "test-key";
        using var translator = new ChatTranslator(config, api);

        var error = await Assert.ThrowsAsync<UserFacingException>(() => translator.TranslateAsync("你好", null, CancellationToken.None));
        Assert.Equal(ServiceFailure.NoModel, error.Failure);
        Assert.Equal(4, asked);
    }

    [Theory]
    [InlineData(401, false)]
    [InlineData(404, false)]
    [InlineData(429, true)]
    [InlineData(500, true)]
    [InlineData(503, true)]
    public async Task Only_temporary_HTTP_errors_are_retryable(int status, bool retryable)
    {
        var error = await FailAsync(_ => new HttpResponseMessage((HttpStatusCode)status)
        {
            Content = new StringContent("the reason"),
        });

        Assert.Equal(retryable, error.Retryable);
        Assert.Contains(status.ToString(), error.Message);
    }

    [Fact]
    public async Task A_failed_connection_is_retryable_and_names_the_server()
    {
        var error = await FailAsync(_ => throw new HttpRequestException("refused"));

        Assert.True(error.Retryable);
        Assert.Contains("https://test.invalid/v1", error.Message);
    }

    [Fact]
    public async Task A_connection_lost_in_the_middle_of_an_answer_is_retryable()
    {
        var error = await FailAsync(_ => new HttpResponseMessage { Content = new StreamContent(new BrokenStream()) });

        Assert.True(error.Retryable);
    }

    [Fact]
    public async Task A_server_that_never_answers_gives_a_timeout_message()
    {
        var config = Config();
        config.Translation.TimeoutSeconds = 1;
        using var translator = new ChatTranslator(config, new SilentApi());

        var error = await Assert.ThrowsAsync<UserFacingException>(
            () => TranslateAsync(translator, "你好").WaitAsync(TimeSpan.FromSeconds(8)));
        Assert.Contains("超过 1 秒", error.Message);
    }

    /// <summary>After the PC changes from one network to another, the old connection just stays silent.</summary>
    [Fact]
    public async Task An_online_service_that_stays_silent_is_asked_again()
    {
        var api = new SilentAtFirst();
        using var translator = new ChatTranslator(Config(), api) { AnswerLimit = TimeSpan.FromMilliseconds(100) };
        Assert.Equal("Hello", await translator.TranslateAsync("你好", null, default).WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(2, api.Calls);
    }

    [Fact]
    public async Task An_endless_answer_is_stopped()
    {
        var error = await FailAsync(_ => Stream([.. Enumerable.Repeat(Piece("and then she said "), 1000)]));
        Assert.Contains("跳过", error.Message);
    }

    [Fact]
    public async Task An_error_in_the_middle_does_not_leave_half_a_sentence()
    {
        var error = await FailAsync(_ => Stream(Piece("I do not"), """data: {"error":{"message":"overloaded","code":502}}"""));
        Assert.Contains("overloaded", error.Message);
    }

    [Fact]
    public async Task An_error_in_the_middle_does_not_show_a_key()
    {
        var error = await FailAsync(_ => Stream("""data: {"error":{"message":"bad key sk-1234567890abcdef"}}"""));
        Assert.DoesNotContain("1234567890", error.Message);
    }

    [Theory]
    [InlineData("""{"choices":null}""")]
    [InlineData("""{"choices":[{"delta":null}]}""")]
    [InlineData("""{"choices":[{"delta":{"content":[]}}]}""")]
    [InlineData("[]")]
    [InlineData("null")]
    public async Task Unusual_pieces_are_skipped(string data)
    {
        using var translator = new ChatTranslator(Config(), new FakeApi(_ => Stream("data: " + data, Piece("Hello"), "data: [DONE]")));
        Assert.Equal("Hello", await translator.TranslateAsync("你好", null, default));
    }

    [Fact]
    public async Task A_negative_number_of_turns_means_none()
    {
        var api = new FakeApi(_ => Reply("Hello"));
        var config = Config();
        config.Translation.ContextTurns = -1;
        await TranslateAsync(api, config, "S1", "S2");
        Assert.Equal([("user", "S2")], Messages(api.Calls[1].Body).Skip(1));
    }

    [Fact]
    public async Task Quitting_is_not_reported_as_a_timeout()
    {
        using var stop = new CancellationTokenSource();
        using var translator = new ChatTranslator(Config(), new SilentApi());
        var translating = translator.TranslateAsync("你好", null, stop.Token);
        stop.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => translating.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task Key_comes_from_the_environment_variable_before_the_config_file()
    {
        const string variable = "VRC_TRANSLATOR_TEST_KEY";
        var config = Config();
        config.Translation.ApiKeyEnv = variable;
        config.Translation.ApiKey = "from-file";

        Assert.Equal("Bearer from-file", await SentKeyAsync());
        Environment.SetEnvironmentVariable(variable, "from-env");
        try { Assert.Equal("Bearer from-env", await SentKeyAsync()); }
        finally { Environment.SetEnvironmentVariable(variable, null); }

        config.Translation.ApiKey = "";
        Assert.Null(await SentKeyAsync());

        async Task<string?> SentKeyAsync()
        {
            var api = new FakeApi(_ => Reply("Hello"));
            await TranslateAsync(api, config, "你好");
            return api.Calls[0].Request.Headers.Authorization?.ToString();
        }
    }

    [Theory]
    [InlineData("Hello", "Hello")]
    [InlineData("  Hello \n", "Hello")]
    [InlineData("one\ntwo\r\n\r\nthree", "one two three")]
    [InlineData("<think>hmm\nwell</think>\n\nHello", "Hello")]
    [InlineData("<think>a</think>Hel<think>b</think>lo", "Hello")]
    [InlineData("<think>still going", "")]
    [InlineData("The user wants…\n</think>\n\nHello", "Hello")]
    [InlineData("\"Hello\"", "Hello")]
    [InlineData("“Hello”", "Hello")]
    [InlineData("「こんにちは」", "こんにちは")]
    [InlineData("He said \"hi\"", "He said \"hi\"")]
    [InlineData("\"Hi\" and \"bye\"", "\"Hi\" and \"bye\"")]
    [InlineData("\"", "\"")]
    [InlineData("\"\"", "")]
    [InlineData("", "")]
    public void Clean_keeps_only_the_translation(string raw, string expected) =>
        Assert.Equal(expected, ChatTranslator.Clean(raw));

    private static AppConfig Config() => new() { Translation = { BaseUrl = "https://test.invalid/v1" } };

    private static async Task TranslateAsync(HttpMessageHandler api, AppConfig config, params string[] sentences)
    {
        using var translator = new ChatTranslator(config, api);
        foreach (var sentence in sentences) await TranslateAsync(translator, sentence);
    }

    /// <summary>Translates and remembers, like <see cref="TranslationWorker"/> does.</summary>
    private static async Task TranslateAsync(ChatTranslator translator, string text) =>
        translator.Remember(text, await translator.TranslateAsync(text, null, CancellationToken.None));

    private static async Task<UserFacingException> FailAsync(Func<int, HttpResponseMessage> respond)
    {
        using var translator = new ChatTranslator(Config(), new FakeApi(respond));
        return await Assert.ThrowsAsync<UserFacingException>(() => TranslateAsync(translator, "你好"));
    }

    private static List<(string Role, string Content)> Messages(JsonObject body) =>
        body["messages"]!.AsArray().Select(m => ((string)m!["role"]!, (string)m["content"]!)).ToList();

    private static string Piece(string text) =>
        """data: {"choices":[{"delta":{"content":""" + JsonSerializer.Serialize(text) + "}}]}";

    [Fact]
    public async Task An_answer_that_breaks_off_inside_a_piece_is_worth_another_try()
    {
        using var translator = new ChatTranslator(Config(), new FakeApi(_ => Stream(Piece("Hel"), "data: {\"choices\":[{\"del")));
        Assert.True((await Assert.ThrowsAsync<UserFacingException>(() => translator.TranslateAsync("你好", null, CancellationToken.None))).Retryable);
    }

    private static HttpResponseMessage Reply(string text) => Stream(Piece(text), "data: [DONE]");

    private static HttpResponseMessage Stream(params string[] lines) =>
        new() { Content = new StringContent(string.Join("\n", lines) + "\n", Encoding.UTF8, "text/event-stream") };

    /// <summary>Records every request; <paramref name="respond"/> gets the number of the call, from 1.</summary>
    [Theory]
    [InlineData("https://test.invalid/v1", 1)]
    [InlineData("http://127.0.0.1:11434/v1", 0)]
    public void Speaking_connects_once_to_an_online_service_and_never_to_this_PC(string address, int expected)
    {
        var requests = new List<HttpMethod>();
        var config = Config();
        config.Translation.BaseUrl = address;
        using var translator = new ChatTranslator(config, new Recording(requests));
        translator.GetReady();
        translator.GetReady();

        Assert.Equal(Enumerable.Repeat(HttpMethod.Head, expected), requests);
    }

    [Fact]
    public async Task Speaking_soon_after_a_sentence_needs_no_new_connection()
    {
        var requests = new List<HttpMethod>();
        var config = Config();
        config.Translation.BaseUrl = "https://test.invalid/v1";
        using var translator = new ChatTranslator(config, new Recording(requests));
        await translator.TranslateAsync("你好", null, CancellationToken.None);
        translator.GetReady();

        Assert.Equal([HttpMethod.Post], requests);
    }

    [Fact]
    public async Task A_service_that_cannot_be_reached_is_no_problem_until_there_is_a_sentence()
    {
        var config = Config();
        config.Translation.BaseUrl = "https://test.invalid/v1";
        using var translator = new ChatTranslator(config, new Broken());
        translator.GetReady();

        await Assert.ThrowsAsync<UserFacingException>(() => translator.TranslateAsync("你好", null, CancellationToken.None));
    }

    private sealed class Recording(List<HttpMethod> requests) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            requests.Add(request.Method);
            return Task.FromResult(Reply("Hello"));
        }
    }

    private sealed class Broken : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel) =>
            throw new HttpRequestException("no network");
    }

    private sealed class Answers(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel) => Task.FromResult(answer(request));
    }

    private sealed class FakeApi(Func<int, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<(HttpRequestMessage Request, JsonObject Body)> Calls { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            Calls.Add((request, JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancel))!.AsObject()));
            return respond(Calls.Count);
        }
    }

    private sealed class SilentAtFirst : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            if (++Calls == 1) await Task.Delay(Timeout.Infinite, cancel);
            return Reply("Hello");
        }
    }

    private sealed class SilentApi : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            await Task.Delay(Timeout.Infinite, cancel);
            throw new InvalidOperationException();
        }
    }

    /// <summary>Delivers one piece, then fails as a dropped connection does.</summary>
    private sealed class BrokenStream() : MemoryStream(Encoding.UTF8.GetBytes(Piece("Hel") + "\n"))
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancel = default) =>
            await base.ReadAsync(buffer, cancel) is > 0 and var read ? read : throw new IOException("connection reset");
    }
}
