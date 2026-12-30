namespace VrcTranslator;

/// <summary>Translates into several languages at once. The result has one line for each, the main one first.</summary>
public sealed class SeveralTranslator(ITranslator main, IReadOnlyList<ITranslator> others) : ITranslator
{
    /// <summary>How long the main language, which most people read, waits for the others.</summary>
    public TimeSpan Patience { get; init; } = TimeSpan.FromSeconds(2);

    public async Task<string> TranslateAsync(string text, Action<string>? onProgress, CancellationToken cancel)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        // A local model works through these one by one, so the main language is asked first.
        var first = main.TranslateAsync(text, onProgress, stop.Token);
        var rest = others.Select(translator => translator.TranslateAsync(text, null, stop.Token)).ToList();
        try
        {
            var lines = new List<string> { await first };
            var enough = Task.Delay(Patience, stop.Token);
            foreach (var translation in rest)
            {
                try
                {
                    if (await Task.WhenAny(translation, enough) == translation) lines.Add(await translation);
                }
                catch (Exception) when (!cancel.IsCancellationRequested)
                {
                    // One language less is better than nothing at all.
                }
            }
            return string.Join('\n', lines);
        }
        finally
        {
            stop.Cancel();
            await ((Task)Task.WhenAll(rest)).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    public void GetReady()
    {
        main.GetReady();
        foreach (var translator in others) translator.GetReady();
    }

    public void Remember(string text, string translation)
    {
        var lines = translation.Split('\n');
        main.Remember(text, lines[0]);
        // When a language failed, it is not known which line belongs to which.
        if (lines.Length != others.Count + 1) return;
        for (var i = 0; i < others.Count; i++) others[i].Remember(text, lines[i + 1]);
    }
}
