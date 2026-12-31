using System.Net;
using System.Text;

namespace VrcTranslator.Tests;

public sealed class MuteWatcherTests : IDisposable
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);
    private readonly CancellationTokenSource _stop = new();
    private volatile bool _isOpen;
    private readonly List<int> _ports = [];
    private bool? _state;

    [Fact]
    public async Task Knows_the_state_from_the_start_and_follows_changes()
    {
        using var game = new FakeVrchat { Muted = "true" };
        using var watcher = Watch(game.Port);

        await UntilAsync(() => _state == true);
        Assert.True(watcher.IsMuted);
        game.Muted = "false";
        await UntilAsync(() => !watcher.IsMuted);
        game.Muted = "true";
        await UntilAsync(() => _state == true);
    }

    [Fact]
    public async Task Stays_muted_while_the_value_is_missing_or_the_game_is_too_busy()
    {
        using var game = new FakeVrchat { Muted = "true" };
        using var watcher = Watch(game.Port);
        await UntilAsync(() => _state == true);

        game.Muted = ""; // An avatar is loading.
        await Task.Delay(400);
        Assert.True(watcher.IsMuted);

        game.Stop(); // Still listed as running, but not answering.
        await Task.Delay(400);
        Assert.True(watcher.IsMuted);
    }

    [Fact]
    public async Task Forgets_the_state_when_VRChat_closes_and_finds_it_again()
    {
        using var game = new FakeVrchat { Muted = "true" };
        using var watcher = Watch(game.Port);
        await UntilAsync(() => _state == true);

        Assert.False(watcher.IsGone);
        lock (_ports) _ports.Clear();
        game.Stop();
        await UntilAsync(() => _state != true);
        // Nothing that is said in the room after the game was closed may be translated.
        Assert.True(watcher.IsGone);

        using var restarted = new FakeVrchat { Muted = "true" };
        lock (_ports) _ports.Add(restarted.Port);
        await UntilAsync(() => _state == true);
        Assert.False(watcher.IsGone);
    }

    [Fact]
    public async Task Skips_ports_that_are_not_the_game()
    {
        using var other = new FakeVrchat { Name = "Something else", Muted = "false" };
        using var game = new FakeVrchat { Muted = "true" };
        using var watcher = Watch(other.Port, game.Port);
        await UntilAsync(() => _state == true);
    }

    [Fact]
    public async Task Counts_as_muted_until_the_game_was_asked_for_the_first_time()
    {
        using var game = new FakeVrchat { Muted = "false" };
        using var watcher = Watch(game.Port);
        Assert.True(watcher.IsMuted);
        await UntilAsync(() => !watcher.IsMuted);
        Assert.False(_state);
    }

    [Fact]
    public async Task Does_not_count_as_muted_without_the_game()
    {
        using var watcher = Watch();
        await UntilAsync(() => !watcher.IsMuted);
        Assert.Null(_state);
        // Some use it without the game, for example only with the subtitles for a stream.
        Assert.False(watcher.IsGone);
    }

    [Fact]
    public async Task A_game_without_its_OSC_is_not_gone()
    {
        using var game = new FakeVrchat { Muted = "true" };
        _isOpen = true;
        using var watcher = Watch(game.Port);
        await UntilAsync(() => _state == true);
        lock (_ports) _ports.Clear();
        game.Stop();
        await UntilAsync(() => _state == false);
        Assert.False(watcher.IsMuted || watcher.IsGone);
        _isOpen = false;
        await UntilAsync(() => watcher.IsGone);
        Assert.Null(_state);
    }

    private MuteWatcher Watch(params int[] ports)
    {
        _ports.AddRange(ports);
        var watcher = new MuteWatcher(() => { lock (_ports) return _ports.ToArray(); }, () => _isOpen);
        watcher.Changed += state => _state = state;
        _ = watcher.RunAsync(_stop.Token);
        return watcher;
    }

    private static async Task UntilAsync(Func<bool> condition)
    {
        using var limit = new CancellationTokenSource(Patience);
        while (!condition()) await Task.Delay(10, limit.Token);
    }

    public void Dispose() => _stop.Cancel();

    /// <summary>Answers like VRChat's OSCQuery server; the JSON was copied from a running game.</summary>
    private sealed class FakeVrchat : IDisposable
    {
        private HttpListener _listener = new();

        public int Port { get; private set; }
        public string Name { get; init; } = "VRChat-Client-ABC123";
        public volatile string Muted = "false";

        public FakeVrchat()
        {
            // Another program can take the free port in the moment before it is used here.
            for (var attempt = 0; ; attempt++)
            {
                using (var probe = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0))
                {
                    probe.Start();
                    Port = ((IPEndPoint)probe.LocalEndpoint).Port;
                }
                _listener = new HttpListener();
                _listener.Prefixes.Add($"http://127.0.0.1:{Port}/");
                try
                {
                    _listener.Start();
                    break;
                }
                catch (HttpListenerException) when (attempt < 5) { }
            }
            _ = ServeAsync();
        }

        private async Task ServeAsync()
        {
            try
            {
                while (true)
                {
                    var context = await _listener.GetContextAsync();
                    var body = context.Request.Url!.Query == "?HOST_INFO"
                        ? $$"""{"NAME":"{{Name}}","OSC_IP":"127.0.0.1","OSC_PORT":9000,"OSC_TRANSPORT":"UDP"}"""
                        : $$"""{"FULL_PATH":"/avatar/parameters/MuteSelf","ACCESS":1,"TYPE":"T","VALUE":[{{Muted}}]}""";
                    context.Response.Close(Encoding.UTF8.GetBytes(body), willBlock: false);
                }
            }
            catch (Exception e) when (e is HttpListenerException or ObjectDisposedException) { }
        }

        public void Stop() => _listener.Close();
        public void Dispose() => Stop();
    }
}

public sealed class MuteGateTests
{
    private const int Chunk = IAudioSource.SampleRate / 20;

    [Fact]
    public void Unmuted_audio_passes_unchanged()
    {
        var samples = Audio(0.5f);
        Assert.Same(samples, Assert.Single(new MuteGate().Pass(samples, muted: false)));
    }

    [Fact]
    public void Muted_audio_becomes_silence_of_the_same_length()
    {
        var passed = Assert.Single(new MuteGate().Pass(Audio(0.5f), muted: true));
        Assert.Equal(new float[Chunk], passed);
    }

    [Fact]
    public void Unmuting_gives_back_only_the_last_moment()
    {
        var gate = new MuteGate();
        for (var i = 1; i <= 100; i++) gate.Pass(Audio(i), muted: true);

        // 300 ms are the last six chunks; everything said earlier stays private.
        Assert.Equal([95f, 96, 97, 98, 99, 100, 101], gate.Pass(Audio(101), muted: false).Select(chunk => chunk[0]));
        Assert.Equal([102f], gate.Pass(Audio(102), muted: false).Select(chunk => chunk[0]));
    }

    private static float[] Audio(float value) => Enumerable.Repeat(value, Chunk).ToArray();
}
