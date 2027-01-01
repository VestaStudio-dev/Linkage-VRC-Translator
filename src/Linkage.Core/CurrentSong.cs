namespace VrcTranslator;

/// <summary>
/// Remembers the song that is playing. Asking a music player for it can take seconds, which no sentence should have
/// to wait for, so it is asked while somebody is still talking.
/// </summary>
public sealed class CurrentSong(Func<string> ask)
{
    private volatile string _last = "";
    private int _asking;

    /// <summary>What was playing when it was last asked, or an empty string for nothing.</summary>
    public string Last => _last;

    /// <summary>Asks now and waits for the answer.</summary>
    public string Ask() => _last = ask();

    /// <summary>Asks without waiting. While it is still being asked, another time would not be faster.</summary>
    public void Refresh()
    {
        if (Interlocked.Exchange(ref _asking, 1) == 1) return;
        Task.Run(() =>
        {
            try
            {
                Ask();
            }
            finally
            {
                Interlocked.Exchange(ref _asking, 0);
            }
        });
    }
}
