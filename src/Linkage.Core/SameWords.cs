namespace VrcTranslator;

/// <summary>Gives back what was said, for subtitles without a translation.</summary>
public sealed class SameWords : ITranslator
{
    public Task<string> TranslateAsync(string text, Action<string>? onProgress, CancellationToken cancel) => Task.FromResult(text);

    public void Remember(string text, string translation) { }
}
