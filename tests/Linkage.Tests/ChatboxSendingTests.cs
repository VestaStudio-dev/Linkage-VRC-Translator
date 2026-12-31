using System.Diagnostics;
using System.Net;
using System.Net.Sockets;

namespace VrcTranslator.Tests;

/// <summary>Sends real packets to a socket standing in for VRChat.</summary>
public sealed class ChatboxSendingTests : IDisposable
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);
    private readonly UdpClient _vrchat = new(new IPEndPoint(IPAddress.Loopback, 0));

    [Fact]
    public async Task Sentences_arrive_in_order_and_spaced_out()
    {
        const int gap = 100;
        using var chatbox = Open(minIntervalMs: gap, pageHoldMs: gap);
        foreach (var text in new[] { "one", "two", "three", "four" }) chatbox.Show(text, "");
        chatbox.Complete();

        var clock = Stopwatch.StartNew();
        var running = chatbox.RunAsync(CancellationToken.None);
        foreach (var text in new[] { "one", "two", "three", "four" }) Assert.Equal(Input(text), await ReceiveAsync());

        // Three gaps lie before the fourth message. Timers may fire a little early, and a busy PC only adds time.
        Assert.True(clock.ElapsedMilliseconds >= 3 * gap - 50, $"All four arrived within {clock.ElapsedMilliseconds} ms.");
        await running.WaitAsync(Patience);
    }

    [Fact]
    public async Task Pages_of_one_sentence_are_held_for_reading()
    {
        using var chatbox = Open(minIntervalMs: 1, pageHoldMs: 60_000);
        using var stop = new CancellationTokenSource();
        var first = new string('a', Chatbox.MaxLength);
        chatbox.Show(first + "b", "");
        var running = chatbox.RunAsync(stop.Token);

        Assert.Equal(Input(first), await ReceiveAsync());
        await Task.Delay(200);
        Assert.Equal(0, _vrchat.Available);

        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running.WaitAsync(Patience));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task Waiting_sentences_are_never_held_back(int count)
    {
        using var chatbox = Open(minIntervalMs: 1, pageHoldMs: 60_000);
        for (var i = 0; i < count; i++) chatbox.Show($"sentence {i}", "");
        chatbox.Complete();
        var running = chatbox.RunAsync(CancellationToken.None);

        for (var i = 0; i < count; i++) Assert.Equal(Input($"sentence {i}"), await ReceiveAsync());
        await running.WaitAsync(Patience);
    }

    [Fact]
    public async Task Says_once_that_VRChat_stopped_listening_and_once_that_it_is_back()
    {
        var address = (IPEndPoint)_vrchat.Client.LocalEndPoint!;
        using var chatbox = Open();
        var changes = new System.Collections.Concurrent.ConcurrentQueue<bool>();
        chatbox.ReachableChanged += changes.Enqueue;
        var running = chatbox.RunAsync(CancellationToken.None);
        _vrchat.Dispose();

        for (var i = 0; i < 3; i++) chatbox.Show("hello", "");
        for (var clock = Stopwatch.StartNew(); changes.IsEmpty && clock.Elapsed < Patience;) await Task.Delay(10);
        await Task.Delay(200);
        Assert.Equal([false], changes);

        using var started = new UdpClient(address);
        for (var i = 0; i < 3; i++) chatbox.Show("hello again", "");
        chatbox.Complete();
        await running.WaitAsync(Patience);
        Assert.Equal([false, true], changes);
    }

    [Fact]
    public async Task Does_not_complain_while_VRChat_is_listening()
    {
        using var chatbox = Open();
        var changes = 0;
        chatbox.ReachableChanged += _ => changes++;

        chatbox.Show("hello", "");
        chatbox.Complete();
        await chatbox.RunAsync(CancellationToken.None).WaitAsync(Patience);
        Assert.Equal(0, changes);
    }

    [Fact]
    public async Task Typing_is_sent_right_away()
    {
        using var chatbox = Open();
        chatbox.SetTyping(true);
        chatbox.SetTyping(false);

        Assert.Equal(Chatbox.EncodeOsc("/chatbox/typing", true), await ReceiveAsync());
        Assert.Equal(Chatbox.EncodeOsc("/chatbox/typing", false), await ReceiveAsync());
    }

    [Fact]
    public async Task Keeps_going_while_VRChat_is_closed_and_works_once_it_starts()
    {
        var address = (IPEndPoint)_vrchat.Client.LocalEndPoint!;
        using var chatbox = Open();
        _vrchat.Dispose();

        for (var i = 0; i < 5; i++)
        {
            chatbox.SetTyping(true);
            chatbox.Show("nobody hears this", "");
        }
        chatbox.Show("last", "");
        chatbox.Complete();
        await chatbox.RunAsync(CancellationToken.None).WaitAsync(Patience);

        using var started = new UdpClient(address);
        chatbox.SetTyping(true);
        var packet = await started.ReceiveAsync().WaitAsync(Patience);
        Assert.Equal(Chatbox.EncodeOsc("/chatbox/typing", true), packet.Buffer);
    }

    [Fact]
    public async Task Clearing_empties_the_box_and_drops_what_was_to_follow()
    {
        using var chatbox = Open(minIntervalMs: 50, pageHoldMs: 60_000);
        using var stop = new CancellationTokenSource();
        var first = new string('a', Chatbox.MaxLength);
        chatbox.Show(first + "b", "");
        _ = chatbox.RunAsync(stop.Token);
        Assert.Equal(Input(first), await ReceiveAsync());

        chatbox.Clear();
        Assert.Equal(Input(""), await ReceiveAsync());
        chatbox.Show("c", "");
        Assert.Equal(Input("c"), await ReceiveAsync());
        stop.Cancel();
    }

    [Fact]
    public async Task A_sentence_right_after_the_text_for_quiet_moments_waits_its_turn()
    {
        const int gap = 300;
        using var chatbox = new Chatbox(new ChatboxConfig { Port = ((IPEndPoint)_vrchat.Client.LocalEndPoint!).Port, Frame = "{译文}", MinIntervalMs = gap })
        {
            IdleInterval = TimeSpan.FromMilliseconds(50), Idle = () => "quiet",
        };
        using var stop = new CancellationTokenSource();
        _ = chatbox.RunAsync(stop.Token);
        Assert.Equal(Input("quiet"), await ReceiveAsync());
        var clock = Stopwatch.StartNew();
        chatbox.Show("hello", "");

        // Another quiet text may have been on its way already.
        while (!(await ReceiveAsync()).SequenceEqual(Input("hello"))) clock.Restart();
        Assert.True(clock.ElapsedMilliseconds >= gap - 80, $"It came after {clock.ElapsedMilliseconds} ms.");
        stop.Cancel();
    }

    [Fact]
    public async Task What_is_wiped_while_it_waits_its_turn_is_never_seen()
    {
        using var chatbox = new Chatbox(new ChatboxConfig { Port = ((IPEndPoint)_vrchat.Client.LocalEndPoint!).Port, Frame = "{译文}", MinIntervalMs = 500 })
        {
            IdleInterval = TimeSpan.FromMilliseconds(50), Idle = () => "quiet",
        };
        using var stop = new CancellationTokenSource();
        _ = chatbox.RunAsync(stop.Token);
        Assert.Equal(Input("quiet"), await ReceiveAsync());
        chatbox.Show("wrong", "");
        await Task.Delay(150);
        chatbox.Clear();

        byte[] next;
        do next = await ReceiveAsync();
        while (next.SequenceEqual(Input("quiet")));
        Assert.Equal(Input(""), next);
        stop.Cancel();
    }

    [Fact]
    public async Task A_slow_text_for_quiet_moments_holds_nobody_up()
    {
        using var asked = new ManualResetEventSlim();
        using var answer = new ManualResetEventSlim();
        using var quick = new Chatbox(new ChatboxConfig { Port = ((IPEndPoint)_vrchat.Client.LocalEndPoint!).Port, Frame = "{译文}", MinIntervalMs = 1 })
        {
            IdleInterval = TimeSpan.FromMilliseconds(20),
            Idle = () =>
            {
                asked.Set();
                answer.Wait(TimeSpan.FromSeconds(10));
                return "";
            },
        };
        using var stop = new CancellationTokenSource();
        _ = quick.RunAsync(stop.Token);
        Assert.True(await Task.Run(() => asked.Wait(Patience)));
        quick.Show("hello", "");
        Assert.Equal(Input("hello"), await ReceiveAsync());
        answer.Set();
        stop.Cancel();
    }

    [Fact]
    public async Task Clean_mode_omits_original_and_applies_live_without_restarting()
    {
        var config = new ChatboxConfig { Port = ((IPEndPoint)_vrchat.Client.LocalEndPoint!).Port, MinIntervalMs = 1, PageHoldMs = 1 };
        Assert.True(config.Clean);
        using var chatbox = new Chatbox(config);
        var running = chatbox.RunAsync(CancellationToken.None);

        chatbox.Show("Hello", "你好", "☆");
        Assert.Equal(Input("Hello ☆"), await ReceiveAsync());

        config.Clean = false;
        chatbox.Show("Hello", "你好", "☆");
        Assert.Equal(Input("Hello ☆\n你好"), await ReceiveAsync());

        config.Clean = true;
        var longText = new string('a', 150);
        chatbox.Show(longText, "很长的原话", "");
        var first = await ReceiveAsync();
        var second = await ReceiveAsync();
        Assert.Equal(Input(longText[..Chatbox.MaxLength]), first);
        Assert.Equal(Input(longText[Chatbox.MaxLength..]), second);

        chatbox.Complete();
        await running.WaitAsync(Patience);
    }

    [Fact]
    public async Task Arabic_is_sent_the_way_it_has_to_look()
    {
        using var chatbox = Open();
        chatbox.Show("مرحبا VRChat!", "");
        chatbox.Complete();
        await chatbox.RunAsync(CancellationToken.None).WaitAsync(Patience);

        Assert.Equal(Input("!VRChat \uFE8E\uFE92\uFEA3\uFEAE\uFEE3"), await ReceiveAsync());
    }

    private Chatbox Open(int minIntervalMs = 1, int pageHoldMs = 1) => new(new ChatboxConfig
    {
        Port = ((IPEndPoint)_vrchat.Client.LocalEndPoint!).Port,
        Frame = "{译文}",
        MinIntervalMs = minIntervalMs,
        PageHoldMs = pageHoldMs,
    });

    private static byte[] Input(string text) => Chatbox.EncodeOsc("/chatbox/input", text, true, false);

    private async Task<byte[]> ReceiveAsync() => (await _vrchat.ReceiveAsync().WaitAsync(Patience)).Buffer;

    public void Dispose() => _vrchat.Dispose();
}
