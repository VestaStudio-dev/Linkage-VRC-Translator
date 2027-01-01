using System.Diagnostics;
using System.Threading.Channels;

namespace VrcTranslator;

public sealed record Translated(Utterance Source, string Text, TimeSpan FirstWord, TimeSpan Total)
{
    /// <summary>Whether a blocked word is in it, so that nobody but the player may see it.</summary>
    public bool IsHeldBack { get; init; }

    /// <summary>What was said, or nothing when the text is the same, which nobody has to read twice.</summary>
    public string Original => Text == Source.Text ? "" : Source.Text;
}

/// <summary>
/// Translates sentences strictly one after another, so they can never be shown out of order and each
/// one sees the previous ones as context.
/// </summary>
public sealed class TranslationWorker(ITranslator translator)
{
    private sealed record Prepared(string Text, Task<string> Result, CancellationTokenSource Stop);

    /// <summary>After an outage, sentences older than this would only confuse the conversation.</summary>
    public TimeSpan MaxAge { get; init; } = TimeSpan.FromSeconds(20);
    public TimeSpan RetryDelay { get; init; } = TimeSpan.FromMilliseconds(500);

    private readonly Channel<Utterance> _queue = Channel.CreateUnbounded<Utterance>();
    private readonly object _lock = new();
    private int _waiting;
    private bool _stopped;
    private Prepared? _prepared;
    private string? _nextToPrepare;
    private int _guesses;

    /// <summary>How often a sentence may be translated ahead of time. With a model on this PC it costs nothing.</summary>
    public Func<int> GuessesPerSentence { get; init; } = () => int.MaxValue;

    public event Action<Utterance, string>? Translating;
    public event Action<Translated>? Completed;
    public event Action<Utterance, string>? Failed;

    /// <summary>Call when somebody starts to speak.</summary>
    public void GetReady() => translator.GetReady();

    /// <summary>
    /// Starts translating a sentence that is probably finished. If it is, <see cref="Add"/> with the same
    /// text picks up the result, and the time spent waiting for the pause to end is not wasted.
    /// </summary>
    public void Prepare(string text)
    {
        lock (_lock)
        {
            Discard();
            if (_stopped) return;
            // The sentence before this one is still being translated and belongs in the context.
            if (_waiting > 0)
            {
                _nextToPrepare = text;
                return;
            }

            if (_guesses >= GuessesPerSentence()) return;
            _guesses++;
            var stop = new CancellationTokenSource();
            var result = translator.TranslateAsync(text, null, stop.Token);
            // A failure only matters if the result is used, and is handled there.
            _ = result.ContinueWith(task => task.Exception, TaskContinuationOptions.OnlyOnFaulted);
            _prepared = new Prepared(text, result, stop);
        }
    }

    /// <summary>Drops the prepared translation because the speaker went on talking.</summary>
    public void Discard()
    {
        lock (_lock)
        {
            _prepared?.Stop.Cancel();
            (_prepared, _nextToPrepare) = (null, null);
        }
    }

    public void Add(Utterance utterance)
    {
        lock (_lock) (_waiting, _nextToPrepare, _guesses) = (_waiting + 1, null, 0);
        _queue.Writer.TryWrite(utterance);
    }

    public void Complete() => _queue.Writer.TryComplete();

    public async Task RunAsync(CancellationToken cancel)
    {
        try
        {
            await TranslateAllAsync(cancel);
        }
        finally
        {
            lock (_lock)
            {
                _stopped = true;
                Discard();
            }
        }
    }

    private async Task TranslateAllAsync(CancellationToken cancel)
    {
        await foreach (var utterance in _queue.Reader.ReadAllAsync(cancel))
        {
            try
            {
                if (Stopwatch.GetElapsedTime(utterance.EndedAt) > MaxAge)
                    throw new UserFacingException("等待太久，已跳过。");

                var translated = await TranslateAsync(utterance, cancel);
                translator.Remember(utterance.Text, translated.Text);
                Completed?.Invoke(translated);
            }
            catch (Exception e) when (!cancel.IsCancellationRequested)
            {
                // Nobody is watching the window in VR, so one bad sentence must never end the session.
                Failed?.Invoke(utterance, e.Message);
            }
            finally
            {
                lock (_lock)
                    if (--_waiting == 0 && _nextToPrepare is { } next && !cancel.IsCancellationRequested) Prepare(next);
            }
        }
    }

    private async Task<Translated> TranslateAsync(Utterance utterance, CancellationToken cancel)
    {
        if (TakePrepared(utterance.Text) is { } prepared)
        {
            try
            {
                var text = await prepared.WaitAsync(cancel);
                var ready = Stopwatch.GetElapsedTime(utterance.EndedAt);
                return new Translated(utterance, text, ready, ready);
            }
            catch (Exception e) when (!cancel.IsCancellationRequested && e is not UserFacingException { Retryable: false })
            {
                // Translate it the normal way, which also retries and reports problems.
            }
        }

        for (var attempt = 1; ; attempt++)
        {
            TimeSpan? firstWord = null;
            try
            {
                var text = await translator.TranslateAsync(utterance.Text, soFar =>
                {
                    firstWord ??= Stopwatch.GetElapsedTime(utterance.EndedAt);
                    Translating?.Invoke(utterance, soFar);
                }, cancel);
                var total = Stopwatch.GetElapsedTime(utterance.EndedAt);
                return new Translated(utterance, text, firstWord ?? total, total);
            }
            catch (UserFacingException e) when (e.Retryable && attempt == 1)
            {
                await Task.Delay(RetryDelay, cancel);
            }
        }
    }

    private Task<string>? TakePrepared(string text)
    {
        lock (_lock)
        {
            if (_prepared?.Text != text)
            {
                // Something was typed meanwhile, or more was heard. It has to be translated with that.
                // What was heard after this sentence keeps its turn.
                _prepared?.Stop.Cancel();
                _prepared = null;
                return null;
            }
            var result = _prepared.Result;
            _prepared = null;
            return result;
        }
    }
}
