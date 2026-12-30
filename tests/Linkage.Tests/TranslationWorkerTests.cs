using System.Diagnostics;

namespace VrcTranslator.Tests;

public class TranslationWorkerTests
{
    [Fact]
    public async Task Results_keep_the_order_of_the_sentences_even_when_the_first_is_slowest()
    {
        var log = await RunAsync(async text =>
        {
            await Task.Delay(text == "a" ? 100 : 0);
            return text.ToUpperInvariant();
        }, Said("a"), Said("b"), Said("c"));

        Assert.Equal(["a -> A", "b -> B", "c -> C"], log);
    }

    [Fact]
    public async Task A_failed_sentence_does_not_stop_the_next_ones()
    {
        var log = await RunAsync(text => text switch
        {
            "a" => throw new UserFacingException("bad key"),
            "b" => throw new InvalidOperationException("unexpected"),
            _ => Task.FromResult("fine"),
        }, Said("a"), Said("b"), Said("c"));

        Assert.Equal(["a failed: bad key", "b failed: unexpected", "c -> fine"], log);
    }

    [Theory]
    [InlineData(true, 2)]
    [InlineData(false, 1)]
    public async Task Only_retryable_failures_are_retried_and_only_once(bool retryable, int expectedCalls)
    {
        var calls = 0;
        var log = await RunAsync(_ =>
        {
            calls++;
            throw new UserFacingException("down", retryable);
        }, Said("a"));

        Assert.Equal(["a failed: down"], log);
        Assert.Equal(expectedCalls, calls);
    }

    [Fact]
    public async Task A_successful_retry_counts_as_a_normal_result()
    {
        var calls = 0;
        var log = await RunAsync(_ => ++calls == 1
            ? throw new UserFacingException("busy", retryable: true)
            : Task.FromResult("fine"), Said("a"));

        Assert.Equal(["a -> fine"], log);
    }

    [Fact]
    public async Task Sentences_that_waited_too_long_are_reported_and_not_translated()
    {
        var translated = new List<string>();
        var log = await RunAsync(text =>
        {
            translated.Add(text);
            return Task.FromResult("fine");
        }, Said("old", secondsAgo: 60), Said("new"));

        Assert.Equal(2, log.Count);
        Assert.StartsWith("old failed: ", log[0]);
        Assert.Equal("new -> fine", log[1]);
        Assert.Equal(["new"], translated);
    }

    [Fact]
    public async Task Progress_and_timing_belong_to_the_sentence()
    {
        var sentence = Said("a", secondsAgo: 1);
        Translated? result = null;
        var worker = new TranslationWorker(new FakeTranslator((_, onProgress) =>
        {
            onProgress?.Invoke("f");
            onProgress?.Invoke("fine");
            return Task.FromResult("fine");
        }));
        worker.Completed += translated => result = translated;
        worker.Add(sentence);
        worker.Complete();
        await worker.RunAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));

        Assert.NotNull(result);
        Assert.True(result.FirstWord >= TimeSpan.FromSeconds(1), "Time counts from the end of the sentence.");
        Assert.True(result.Total >= result.FirstWord);
    }

    [Fact]
    public async Task Cancelling_stops_the_worker_without_reporting_a_failure()
    {
        using var stop = new CancellationTokenSource();
        var failures = 0;
        var worker = new TranslationWorker(new FakeTranslator((_, _) =>
        {
            stop.Cancel();
            throw new OperationCanceledException(stop.Token);
        }));
        worker.Completed += _ => { };
        worker.Failed += (_, _) => failures++;
        worker.Add(Said("a"));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => worker.RunAsync(stop.Token).WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(0, failures);
    }

    [Fact]
    public async Task Sentences_are_translated_even_when_nobody_listens_for_results()
    {
        var calls = 0;
        var worker = new TranslationWorker(new FakeTranslator((_, _) =>
        {
            calls++;
            return Task.FromResult("fine");
        }));
        worker.Add(Said("a"));
        worker.Complete();
        await worker.RunAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task A_sentence_translated_during_the_pause_is_not_translated_again()
    {
        var calls = new List<string>();
        var translator = new FakeTranslator((text, _) =>
        {
            calls.Add(text);
            return Task.FromResult(text.ToUpperInvariant());
        });
        var worker = new TranslationWorker(translator);
        worker.Prepare("a");
        worker.Discard(); // They went on talking.
        worker.Prepare("a b");
        worker.Add(Said("a b"));
        worker.Complete();
        await worker.RunAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(["a", "a b"], calls);
        Assert.Equal(["a b -> A B"], translator.Remembered);
    }

    [Fact]
    public async Task A_failure_during_the_pause_is_tried_again_and_other_text_is_not_mixed_up()
    {
        var calls = 0;
        var log = new List<string>();
        var worker = new TranslationWorker(new FakeTranslator((text, _) =>
            ++calls == 1 ? Task.FromException<string>(new UserFacingException("busy")) : Task.FromResult(text + "!")));
        worker.Completed += result => log.Add(result.Text);
        worker.Prepare("a");
        worker.Add(Said("a"));
        worker.Prepare("b"); // Ignored: "a" is still waiting and belongs in the context.
        worker.Add(Said("c"));
        worker.Complete();
        await worker.RunAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(["a!", "c!"], log);
        Assert.Equal(3, calls);
    }

    [Fact]
    public async Task A_failure_during_the_pause_that_would_only_come_again_is_reported_at_once()
    {
        var calls = 0;
        var log = new List<string>();
        var worker = new TranslationWorker(new FakeTranslator((_, _) =>
        {
            calls++;
            return Task.FromException<string>(new UserFacingException("bad key"));
        }));
        worker.Failed += (_, reason) => log.Add(reason);
        worker.Prepare("a");
        worker.Add(Said("a"));
        worker.Complete();
        await worker.RunAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(["bad key"], log);
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task A_pause_while_the_sentence_before_is_still_translated_is_used_as_soon_as_that_is_done()
    {
        var calls = new List<string>();
        var first = new TaskCompletionSource<string>();
        var prepared = new TaskCompletionSource();
        var worker = new TranslationWorker(new FakeTranslator((text, _) =>
        {
            calls.Add(text);
            if (text == "a") return first.Task;
            prepared.TrySetResult();
            return Task.FromResult(text);
        }));
        var running = worker.RunAsync(CancellationToken.None);
        worker.Add(Said("a"));
        worker.Prepare("b");
        Assert.DoesNotContain("b", calls);
        first.SetResult("A");
        await prepared.Task.WaitAsync(TimeSpan.FromSeconds(5));

        worker.Add(Said("b"));
        worker.Complete();
        await running.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(["a", "b"], calls);
    }

    [Fact]
    public async Task What_was_prepared_ends_with_the_worker()
    {
        var translator = new Patient();
        var worker = new TranslationWorker(translator);
        worker.Prepare("a");
        worker.Complete();
        await worker.RunAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(translator.Given.IsCancellationRequested);

        worker.Prepare("b");
        Assert.Equal(1, translator.Calls);
    }

    private sealed class Patient : ITranslator
    {
        public int Calls { get; private set; }
        public CancellationToken Given { get; private set; }

        public Task<string> TranslateAsync(string text, Action<string>? onProgress, CancellationToken cancel)
        {
            (Calls, Given) = (Calls + 1, cancel);
            return new TaskCompletionSource<string>().Task;
        }

        public void Remember(string text, string translation) { }
    }

    private static Utterance Said(string text, int secondsAgo = 0) =>
        new(text, Stopwatch.GetTimestamp() - secondsAgo * Stopwatch.Frequency, TimeSpan.Zero);

    /// <summary>Runs the sentences through a worker and returns what it reported, in order.</summary>
    private static async Task<List<string>> RunAsync(Func<string, Task<string>> translate, params Utterance[] sentences)
    {
        var log = new List<string>();
        var worker = new TranslationWorker(new FakeTranslator((text, _) => translate(text)))
        {
            RetryDelay = TimeSpan.FromMilliseconds(1),
        };
        worker.Completed += result => log.Add($"{result.Source.Text} -> {result.Text}");
        worker.Failed += (source, reason) => log.Add($"{source.Text} failed: {reason}");
        foreach (var sentence in sentences) worker.Add(sentence);
        worker.Complete();
        await worker.RunAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));
        return log;
    }

    private sealed class FakeTranslator(Func<string, Action<string>?, Task<string>> translate) : ITranslator
    {
        public Task<string> TranslateAsync(string text, Action<string>? onProgress, CancellationToken cancel) =>
            translate(text, onProgress);

        public List<string> Remembered { get; } = [];
        public void Remember(string text, string translation) => Remembered.Add($"{text} -> {translation}");
    }
}
