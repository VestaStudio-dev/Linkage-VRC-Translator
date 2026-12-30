using System.Text.Json;

namespace VrcTranslator;

/// <summary>Notices when VRChat has loaded another avatar, by asking the game over HTTP like <see cref="MuteWatcher"/>.</summary>
/// <param name="findPorts">Gives the ports on this PC that may belong to the game.</param>
public sealed class AvatarWatcher(Func<IEnumerable<int>> findPorts) : IDisposable
{
    private readonly OscQuery _query = new();

    public TimeSpan PollInterval { get; init; } = TimeSpan.FromSeconds(1);
    public TimeSpan SearchInterval { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>Raised for every avatar except the one that is there from the start.</summary>
    public event Action? Loaded;

    public async Task RunAsync(CancellationToken cancel)
    {
        var (port, avatar) = await FindAsync(cancel);
        var (known, before) = (avatar, avatar);
        while (true)
        {
            await Task.Delay(port == null ? SearchInterval : PollInterval, cancel);
            if (port == null) (port, avatar) = await FindAsync(cancel);
            else
            {
                try
                {
                    avatar = await ReadAvatarAsync(port.Value, cancel);
                }
                catch (Exception e) when (OscQuery.IsConnectionProblem(e, cancel))
                {
                    (port, avatar) = (null, null);
                }
            }

            // The game may have been restarted, and then even the same avatar has forgotten everything.
            if (avatar == null) known = null;
            // Wait for the second look, because an avatar goes on loading for a moment.
            else if (avatar == before && avatar != known)
            {
                known = avatar;
                Loaded?.Invoke();
            }
            before = avatar;
        }
    }

    private async Task<(int? Port, string? Avatar)> FindAsync(CancellationToken cancel)
    {
        if (await _query.FindPortAsync(findPorts(), cancel) is not { } port) return (null, null);
        try
        {
            return (port, await ReadAvatarAsync(port, cancel));
        }
        catch (Exception e) when (OscQuery.IsConnectionProblem(e, cancel))
        {
            return (null, null);
        }
    }

    private async Task<string?> ReadAvatarAsync(int port, CancellationToken cancel) =>
        await _query.ReadValueAsync(port, "/avatar/change", cancel) is { ValueKind: JsonValueKind.String } value &&
        value.GetString() is { Length: > 0 } avatar ? avatar : null;

    public void Dispose() => _query.Dispose();
}
