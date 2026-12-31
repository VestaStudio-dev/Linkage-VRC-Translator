using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace VrcTranslator;

/// <summary>
/// Follows whether the player is muted, by reading the values VRChat publishes over HTTP (OSCQuery) on this PC.
/// Unlike listening for OSC messages, this gives the current state right away and needs no shared port.
/// </summary>
/// <param name="findPorts">Lists where VRChat may answer.</param>
/// <param name="isOpen">Whether VRChat runs, even when it does not answer because its OSC is off.</param>
public sealed class MuteWatcher(Func<IEnumerable<int>>? findPorts = null, Func<bool>? isOpen = null) : IDisposable
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan SearchInterval = TimeSpan.FromSeconds(2);

    private readonly Func<IEnumerable<int>> _findPorts = findPorts ?? VrchatPorts;
    private readonly Func<bool> _isOpen = isOpen ?? (findPorts == null ? () => Games().Count > 0 : () => false);
    private readonly OscQuery _query = new();
    private volatile bool _isMuted;
    private volatile bool _asked;
    private volatile bool _isGone;

    /// <summary>
    /// True until VRChat has been asked for the first time, so that nothing slips out at the start. False when it
    /// does not answer: without its OSC there is no chatbox to leak into either.
    /// </summary>
    public bool IsMuted => _isMuted || !_asked;

    /// <summary>
    /// True when VRChat was there and has been closed. Whoever quits the game and forgets this program must not have
    /// everything translated that is said in the room from then on.
    /// </summary>
    public bool IsGone => _isGone;

    /// <summary>Raised with the new state, or null when VRChat is gone.</summary>
    public event Action<bool?>? Changed;

    public async Task RunAsync(CancellationToken cancel)
    {
        int? port = null;
        bool? state = null;
        while (true)
        {
            if (port == null)
            {
                var candidates = _findPorts().ToList();
                port = await _query.FindPortAsync(candidates, cancel);
                // A game that is open but too busy to answer has not changed its state.
                if (candidates.Count == 0) Update(_isOpen() ? false : null);
            }
            if (port == null)
            {
                _asked = true;
                await Task.Delay(SearchInterval, cancel);
                continue;
            }

            try
            {
                // The value can be missing while an avatar loads. The last known state still holds then.
                if (await _query.ReadValueAsync(port.Value, "/avatar/parameters/MuteSelf", cancel) is { ValueKind: JsonValueKind.True or JsonValueKind.False } muted)
                    Update(muted.ValueKind == JsonValueKind.True);
            }
            catch (Exception e) when (OscQuery.IsConnectionProblem(e, cancel))
            {
                port = null;
            }
            _asked = true;
            await Task.Delay(PollInterval, cancel);
        }

        void Update(bool? now)
        {
            if (now == state) return;
            state = now;
            (_isMuted, _isGone) = (now == true, now == null);
            Changed?.Invoke(now);
        }
    }

    /// <summary>Lists the TCP ports VRChat listens on, from Windows' own table and without touching the game.</summary>
    internal static IEnumerable<int> VrchatPorts()
    {
        var games = Games();
        if (games.Count == 0) return [];

        var size = 0;
        GetExtendedTcpTable(IntPtr.Zero, ref size, false, AfInet, OwnerPidListener, 0);
        // Leave room for connections opened between the two calls.
        size += 4096;
        var table = Marshal.AllocHGlobal(size);
        try
        {
            if (GetExtendedTcpTable(table, ref size, false, AfInet, OwnerPidListener, 0) != 0) return [];

            var ports = new List<int>();
            var rows = Marshal.ReadInt32(table);
            for (var i = 0; i < rows; i++)
            {
                // Each row holds six 32-bit fields: state, local address, local port, remote address, remote port, process.
                var row = table + 4 + i * 24;
                if (!games.Contains(Marshal.ReadInt32(row, 20))) continue;
                // The port is stored in network byte order.
                ports.Add(Marshal.ReadByte(row, 8) << 8 | Marshal.ReadByte(row, 9));
            }
            return ports;
        }
        finally
        {
            Marshal.FreeHGlobal(table);
        }
    }

    private static HashSet<int> Games()
    {
        var games = new HashSet<int>();
        foreach (var process in Process.GetProcessesByName("VRChat"))
            using (process) games.Add(process.Id);
        return games;
    }

    private const int AfInet = 2, OwnerPidListener = 3;

    [DllImport("iphlpapi.dll")]
    private static extern uint GetExtendedTcpTable(IntPtr table, ref int size, bool sorted, int family, int kind, uint reserved);

    public void Dispose() => _query.Dispose();
}

/// <summary>
/// Replaces what is said while muted with silence, before anything is recognized. Because the sound is
/// blocked rather than the result, a sentence finished just before muting still gets translated.
/// </summary>
public sealed class MuteGate
{
    /// <summary>
    /// Given back on unmuting, because the news arrives slightly late and push-to-talk users
    /// would otherwise lose their first syllable.
    /// </summary>
    private const int LeadIn = IAudioSource.SampleRate * 3 / 10;

    private readonly Queue<float[]> _recent = new();
    private int _recentSamples;

    public IEnumerable<float[]> Pass(float[] samples, bool muted)
    {
        if (muted)
        {
            _recent.Enqueue(samples);
            _recentSamples += samples.Length;
            while (_recentSamples - _recent.Peek().Length >= LeadIn) _recentSamples -= _recent.Dequeue().Length;
            return [new float[samples.Length]];
        }

        if (_recent.Count == 0) return [samples];
        float[][] released = [.. _recent, samples];
        _recent.Clear();
        _recentSamples = 0;
        return released;
    }
}
