using System.Net;

namespace VrcTranslator.Tests;

/// <summary>A model on this PC takes longer to load than a sentence may take, so it has to be loaded beforehand.</summary>
public class WarmModelTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);

    [Fact]
    public async Task Tries_until_the_model_answers_and_tells_only_once_what_was_wrong()
    {
        var server = new Server { Failures = 3 };
        using var translator = Open(server);
        var problems = new List<string?>();
        var model = new WarmModel(translator) { RetryInterval = TimeSpan.FromMilliseconds(5) };
        model.ProblemChanged += problems.Add;

        await model.LoadAsync(CancellationToken.None).WaitAsync(Patience);
        Assert.Equal(4, server.Calls);
        Assert.Equal(2, problems.Count);
        Assert.Contains("not ready", problems[0]);
        Assert.Null(problems[1]);
    }

    [Fact]
    public async Task Gives_up_when_the_model_has_to_be_downloaded_again()
    {
        var config = AppConfig.Default();
        config.Speech.ModelDir = Path.Combine(Path.GetTempPath(), "vrc-no-models-here");
        using var translator = new ChatTranslator(config);
        await Assert.ThrowsAsync<UserFacingException>(() => new WarmModel(translator).LoadAsync(CancellationToken.None).WaitAsync(Patience));
    }

    [Fact]
    public async Task Looks_again_at_once_after_a_sentence_has_failed()
    {
        var server = new Server();
        using var translator = Open(server);
        using var stop = new CancellationTokenSource();
        var model = new WarmModel(translator);
        await model.LoadAsync(stop.Token).WaitAsync(Patience);
        var keeping = model.KeepAsync(stop.Token);
        await Task.Delay(100);
        Assert.Equal(1, server.Calls);

        // Several at once are one reason to look.
        server.Next = new TaskCompletionSource();
        for (var i = 0; i < 3; i++) model.CheckNow();
        await server.Next.Task.WaitAsync(Patience);
        Assert.InRange(server.Calls, 2, 3);

        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => keeping.WaitAsync(Patience));
    }

    [Fact]
    public async Task Stops_trying_when_nobody_wants_to_listen_any_more()
    {
        using var translator = Open(new Server { Failures = int.MaxValue });
        using var stop = new CancellationTokenSource(50);
        var model = new WarmModel(translator) { RetryInterval = TimeSpan.FromMilliseconds(5) };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => model.LoadAsync(stop.Token).WaitAsync(Patience));
    }

    private static ChatTranslator Open(HttpMessageHandler server)
    {
        var config = AppConfig.Default();
        config.Translation.SwitchTo(Service.Ollama.BaseUrl, "m");
        return new ChatTranslator(config, server);
    }

    private sealed class Server : HttpMessageHandler
    {
        private int _calls;
        public int Calls => _calls;
        public int Failures { get; init; }
        public TaskCompletionSource? Next { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            cancel.ThrowIfCancellationRequested();
            var failed = Interlocked.Increment(ref _calls) <= Failures;
            Next?.TrySetResult();
            return Task.FromResult(new HttpResponseMessage(failed ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.OK)
            {
                Content = new StringContent(failed ? """{"error":{"message":"not ready"}}""" : "{}"),
            });
        }
    }
}
