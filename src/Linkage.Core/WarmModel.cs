namespace VrcTranslator;

/// <summary>
/// Loads a model on this PC before the first sentence needs it, and keeps it loaded. The sentences alone would
/// not manage that: they are given up after a few seconds, and then Ollama gives up loading as well.
/// </summary>
public sealed class WarmModel(ChatTranslator translator)
{
    // Ollama unloads idle models after five minutes. Memory that nobody touches for long, Windows takes away.
    private static readonly TimeSpan KeepInterval = TimeSpan.FromMinutes(4);

    private readonly SemaphoreSlim _now = new(0, 1);
    private bool _failing;

    public TimeSpan RetryInterval { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>Tells once what is wrong, however often it is tried again, and null as soon as it works again.</summary>
    public event Action<string?>? ProblemChanged;

    /// <summary>Returns once the model has answered, and fails when waiting for it is pointless.</summary>
    public async Task LoadAsync(CancellationToken cancel)
    {
        while (!await TryAsync(cancel))
        {
            if (translator.NeedsDownload) throw new UserFacingException("翻译模型不完整，需要重新下载。");
            await Task.Delay(RetryInterval, cancel);
        }
    }

    /// <summary>Works until it is cancelled.</summary>
    public async Task KeepAsync(CancellationToken cancel)
    {
        while (true)
        {
            await _now.WaitAsync(_failing ? RetryInterval : KeepInterval, cancel);
            await TryAsync(cancel);
        }
    }

    /// <summary>Has a look right away, because a sentence has failed.</summary>
    public void CheckNow()
    {
        if (_now.CurrentCount == 0) _now.Release();
    }

    private async Task<bool> TryAsync(CancellationToken cancel)
    {
        try
        {
            await translator.WarmUpAsync(cancel);
            if (_failing) ProblemChanged?.Invoke(null);
            _failing = false;
        }
        catch (Exception e)
        {
            cancel.ThrowIfCancellationRequested();
            if (!_failing) ProblemChanged?.Invoke(T($"这台电脑上的翻译还没准备好，会自动重试：{e.Message}"));
            _failing = true;
        }
        return !_failing;
    }
}
