using System.Diagnostics;

namespace VrcTranslator.Tests;

public class VrOverlayTests
{
    private const uint NoDevice = uint.MaxValue;
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("""{"runtime":null}""")]
    [InlineData("""{"runtime":"C:\\SteamVR"}""")]
    [InlineData("""{"runtime":{}}""")]
    [InlineData("""{"runtime":[null, 123, {}, [], true, ""]}""")]
    public void Broken_openvrpaths_means_not_installed(string text) =>
        Assert.Empty(VrOverlay.ReadRuntimeFolders(text));

    [Fact]
    public void Valid_runtime_folders_are_read_and_non_text_entries_are_skipped() =>
        Assert.Equal(["C:\\SteamVR", "D:\\SteamVR"],
            VrOverlay.ReadRuntimeFolders("""{"runtime":[null, "C:\\SteamVR", 42, "D:\\SteamVR", {}]}"""));

    [Fact]
    public async Task Reconnects_when_vrserver_disappears_without_a_quit_event()
    {
        var servers = new[] { 100 };
        var connections = new List<FakeConnection>();
        var overlay = new VrOverlay(VrPlace.Eyes)
        {
            LookAgain = TimeSpan.FromMilliseconds(40),
            Pace = TimeSpan.FromMilliseconds(10),
            RunningServers = () => Volatile.Read(ref servers),
            Connect = _ =>
            {
                var connection = new FakeConnection();
                lock (connections) connections.Add(connection);
                return connection;
            },
        };

        using var stop = new CancellationTokenSource();
        var running = overlay.RunAsync(stop.Token);

        await UntilAsync(() => { lock (connections) return connections.Count == 1; });

        // vrserver vanishes without sending QuitEvent, then starts again with a new process id.
        Volatile.Write(ref servers, []);
        await UntilAsync(() => connections[0].Disposed);

        Volatile.Write(ref servers, [200]);
        await UntilAsync(() => { lock (connections) return connections.Count == 2; });

        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running.WaitAsync(Patience));
        Assert.True(connections[1].Disposed);
    }

    [Fact]
    public async Task Wrist_hides_while_left_controller_is_off_and_shows_when_it_comes_on_in_time()
    {
        var controller = NoDevice;
        var connected = false;
        var connection = new FakeConnection(() => Volatile.Read(ref controller));
        var overlay = new VrOverlay(VrPlace.Wrist)
        {
            LookAgain = TimeSpan.FromSeconds(5),
            Pace = TimeSpan.FromMilliseconds(10),
            Stay = TimeSpan.FromMilliseconds(600),
            RunningServers = () => [100],
            Connect = _ => { Volatile.Write(ref connected, true); return connection; },
        };

        using var stop = new CancellationTokenSource();
        var running = overlay.RunAsync(stop.Token);
        await UntilAsync(() => Volatile.Read(ref connected));

        overlay.Show([1, 2, 3, 4], 1, 1);
        await Task.Delay(50);
        Assert.False(connection.Visible);
        Assert.Equal(0, connection.ShowCount);

        // Left controller comes on within Stay: the waiting subtitle appears on it.
        Volatile.Write(ref controller, 3u);
        await UntilAsync(() => connection.Visible);
        Assert.Equal(3u, connection.AttachedTo);
        Assert.Equal(1, connection.UploadCount);

        // Left controller goes off again: nothing stays visible.
        Volatile.Write(ref controller, NoDevice);
        await UntilAsync(() => !connection.Visible);

        // Controller comes back on still within Stay: subtitle returns without uploading again.
        Volatile.Write(ref controller, 4u);
        await UntilAsync(() => connection.Visible);
        Assert.Equal(4u, connection.AttachedTo);
        Assert.Equal(1, connection.UploadCount);

        // After Stay elapses, it hides.
        await UntilAsync(() => !connection.Visible);

        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running.WaitAsync(Patience));
    }

    [Fact]
    public async Task Wrist_does_not_show_a_subtitle_that_expired_while_the_controller_was_off()
    {
        var controller = NoDevice;
        var connection = new FakeConnection(() => Volatile.Read(ref controller));
        var overlay = new VrOverlay(VrPlace.Wrist)
        {
            LookAgain = TimeSpan.FromSeconds(5),
            Pace = TimeSpan.FromMilliseconds(10),
            Stay = TimeSpan.FromMilliseconds(80),
            RunningServers = () => [100],
            Connect = _ => connection,
        };

        using var stop = new CancellationTokenSource();
        var running = overlay.RunAsync(stop.Token);

        overlay.Show([1, 2, 3, 4], 1, 1);
        await Task.Delay(150);

        Volatile.Write(ref controller, 3u);
        await UntilAsync(() => connection.AttachedTo == 3u);
        await Task.Delay(40);
        Assert.False(connection.Visible);
        Assert.Equal(0, connection.ShowCount);

        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running.WaitAsync(Patience));
    }

    private static async Task UntilAsync(Func<bool> condition)
    {
        for (var clock = Stopwatch.StartNew(); !condition(); await Task.Delay(10))
            Assert.True(clock.Elapsed < Patience, "Took too long.");
    }

    private sealed class FakeConnection(Func<uint>? device = null) : VrOverlay.IConnection
    {
        public uint AttachedTo { get; private set; } = NoDevice;
        public bool Visible { get; private set; }
        public int ShowCount { get; private set; }
        public int UploadCount { get; private set; }
        public bool Disposed { get; private set; }

        public bool PollQuit() => false;
        public uint DeviceOf(int role) => device?.Invoke() ?? NoDevice;
        public void Attach(uint target) => AttachedTo = target;
        public void SetPicture(byte[] pixels, int width, int height) => UploadCount++;
        public void Show() { Visible = true; ShowCount++; }
        public void Hide() => Visible = false;
        public void Dispose() => Disposed = true;
    }
}
