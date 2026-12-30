using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;

namespace VrcTranslator.Tests;

/// <summary>A second address of this PC stands in for a standalone headset, so nothing leaves the PC.</summary>
public sealed class HeadsetTests : IDisposable
{
    private const string Address = "127.0.0.2";
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan ShortPatience = TimeSpan.FromSeconds(2);
    private UdpClient _headset = new(new IPEndPoint(IPAddress.Parse(Address), 0));

    private IPEndPoint Target => (IPEndPoint)_headset.Client.LocalEndPoint!;
    private ChatboxConfig Config => new() { Host = Address, Port = Target.Port, MinIntervalMs = 50, Frame = "{译文}" };

    [Theory]
    [InlineData("192.168.1.23", "192.168.1.23")]
    [InlineData("  10.0.0.5 ", "10.0.0.5")]
    [InlineData("１９２。１６８．１．２３", "192.168.1.23")]
    [InlineData("", null)]
    [InlineData("5", null)]
    [InlineData("192.168.1", null)]
    [InlineData("192.168.1.256", null)]
    [InlineData("192.168.01.23", null)]
    [InlineData("0.0.0.0", null)]
    [InlineData("255.255.255.255", null)]
    [InlineData("::1", null)]
    [InlineData("quest.local", null)]
    [InlineData("192.168.1.23:9000", null)]
    public void Reads_an_address_the_way_people_type_it(string typed, string? address) =>
        Assert.Equal(address, Headset.ReadAddress(typed)?.ToString());

    [Fact]
    public void Says_what_is_wrong_with_an_address()
    {
        Assert.Contains("还没填", Headset.FindProblem(" "));
        Assert.Contains("不对", Headset.FindProblem("192.168.1"));
        Assert.Contains("电脑自己", Headset.FindProblem("127.0.0.1"));
        // Reserved for documentation, so it belongs to nobody.
        Assert.Null(Headset.FindProblem("192.0.2.1"));
    }

    [Theory]
    [InlineData("127.0.0.1", false)]
    [InlineData("localhost", false)]
    [InlineData("192.168.1.23", true)]
    [InlineData("", true)]
    public void Knows_whether_the_game_runs_on_this_PC(string host, bool onHeadset) =>
        Assert.Equal(onHeadset, new ChatboxConfig { Host = host }.OnHeadset);

    [Fact]
    public void A_missing_address_is_explained_instead_of_sending_somewhere_else()
    {
        Assert.Contains("还没填", Assert.Throws<UserFacingException>(() => new ChatboxConfig { Host = "" }.Target).Message);
        Assert.Equal(new IPEndPoint(IPAddress.Loopback, 9000), new ChatboxConfig { Host = "localhost" }.Target);
        Assert.Equal(new IPEndPoint(new IPAddress([192, 168, 1, 23]), 9000), new ChatboxConfig { Host = "192.168.1.23" }.Target);
    }

    [Fact]
    public void Target_refuses_this_PCs_own_addresses_except_the_pretend_headset()
    {
        Assert.Equal(new IPEndPoint(IPAddress.Parse(Address), 9000), new ChatboxConfig { Host = Address }.Target);
        Assert.Contains("电脑自己", Assert.Throws<UserFacingException>(() => new ChatboxConfig { Host = "127.0.0.3" }.Target).Message);

        var own = NetworkInterface.GetAllNetworkInterfaces()
            .SelectMany(card => card.GetIPProperties().UnicastAddresses)
            .Select(address => address.Address)
            .FirstOrDefault(address => address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(address));
        if (own != null)
            Assert.Contains("电脑自己", Assert.Throws<UserFacingException>(() => new ChatboxConfig { Host = own.ToString() }.Target).Message);
    }

    [Fact]
    public Task Notices_whether_the_game_receives() => AFewTimesAsync(async () =>
    {
        Assert.Equal(HeadsetAnswer.Fine, await Headset.AskAsync(Target));
        // Asking may not change anything in the game.
        Assert.Equal(Chatbox.EncodeOsc("/chatbox/typing", false), (await _headset.ReceiveAsync().WaitAsync(ShortPatience)).Buffer);

        var target = Target;
        _headset.Dispose();
        Assert.Equal(HeadsetAnswer.Refused, await Headset.AskAsync(target));
    });

    [Fact]
    public Task The_chatbox_says_when_the_headset_stops_receiving_and_when_it_is_back() => AFewTimesAsync(async () =>
    {
        var target = Target;
        using var chatbox = new Chatbox(Config);
        var changes = new ConcurrentQueue<bool>();
        chatbox.ReachableChanged += changes.Enqueue;
        var running = chatbox.RunAsync(CancellationToken.None);

        for (var i = 0; i < 3; i++) chatbox.Show($"hello {i}", "");
        for (var i = 0; i < 3; i++) Assert.Equal(Chatbox.EncodeOsc("/chatbox/input", $"hello {i}", true, false), (await _headset.ReceiveAsync().WaitAsync(ShortPatience)).Buffer);
        Assert.Empty(changes);

        _headset.Dispose();
        for (var i = 0; i < 3; i++) chatbox.Show("anybody?", "");
        await UntilAsync(() => !changes.IsEmpty);
        await Task.Delay(200);
        Assert.Equal([false], changes);

        using var again = new UdpClient(target);
        for (var i = 0; i < 3; i++) chatbox.Show("back", "");
        chatbox.Complete();
        await running.WaitAsync(ShortPatience);
        Assert.Equal([false, true], changes);
        Assert.Equal(Chatbox.EncodeOsc("/chatbox/input", "back", true, false), (await again.ReceiveAsync().WaitAsync(ShortPatience)).Buffer);
    });

    [Fact]
    public Task The_first_refused_sentence_is_noticed_without_waiting_for_a_second_one() => AFewTimesAsync(async () =>
    {
        using var chatbox = new Chatbox(Config);
        var changed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        chatbox.ReachableChanged += reachable => changed.TrySetResult(reachable);

        _headset.Dispose();
        chatbox.Show("only one", "");
        chatbox.Complete();
        await chatbox.RunAsync(CancellationToken.None).WaitAsync(ShortPatience);

        Assert.False(await changed.Task.WaitAsync(ShortPatience));
    });

    [Fact]
    public Task The_first_good_sentence_after_a_refusal_clears_it() => AFewTimesAsync(async () =>
    {
        var target = Target;
        using var chatbox = new Chatbox(Config);
        var refused = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var recovered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        chatbox.ReachableChanged += reachable => (reachable ? recovered : refused).TrySetResult();
        var running = chatbox.RunAsync(CancellationToken.None);

        _headset.Dispose();
        chatbox.Show("anybody?", "");
        await refused.Task.WaitAsync(ShortPatience);

        using var again = new UdpClient(target);
        chatbox.Show("back", "");
        chatbox.Complete();

        await recovered.Task.WaitAsync(ShortPatience);
        await running.WaitAsync(ShortPatience);
        Assert.Equal(Chatbox.EncodeOsc("/chatbox/input", "back", true, false), (await again.ReceiveAsync().WaitAsync(ShortPatience)).Buffer);
    });

    [Fact]
    public async Task The_chatbox_remembers_that_it_was_created_for_a_headset()
    {
        // Something listens on 127.0.0.1 at the same port, so IsReceiving would say true, while 127.0.0.2 refuses.
        using var onThisPc = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        var config = new ChatboxConfig { Host = Address, Port = ((IPEndPoint)onThisPc.Client.LocalEndPoint!).Port, MinIntervalMs = 50, Frame = "{译文}" };
        using var chatbox = new Chatbox(config);
        config.Host = ChatboxConfig.ThisPc;

        var changed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        chatbox.ReachableChanged += reachable => changed.TrySetResult(reachable);
        chatbox.Show("hello", "");
        chatbox.Complete();
        await chatbox.RunAsync(CancellationToken.None).WaitAsync(Patience);

        Assert.False(await changed.Task.WaitAsync(Patience));
    }

    [Theory]
    [InlineData(16, 8, true)]
    [InlineData(8, 8, true)]
    [InlineData(6, 8, false)]
    [InlineData(16, 4, false)]
    public void Built_in_model_needs_less_memory_when_VRChat_runs_on_a_headset(double memoryGb, int threads, bool room) =>
        Assert.Equal(room, new Hardware("", 0, memoryGb, threads).HasRoomForModel(onHeadset: true));

    [Fact]
    public async Task An_avatar_in_the_headset_gets_everything_again_and_again()
    {
        // It cannot be asked which avatar it is, and a new one knows none of the values.
        using var avatar = new AvatarParameters(Config) { RepeatInterval = TimeSpan.FromMilliseconds(500) };
        using var stop = new CancellationTokenSource();
        var running = avatar.RunAsync(() => "happy", null, stop.Token);

        var received = new List<string>();
        while (received.Count(name => name == "Translator_On") < 3) received.Add(Name((await _headset.ReceiveAsync().WaitAsync(Patience)).Buffer));
        Assert.Equal(["Translator_Busy", "Translator_On", "Translator_Tone"], received.Distinct().Order());

        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running.WaitAsync(Patience));

        static string Name(byte[] packet) => Encoding.ASCII.GetString(packet).Split('\0')[0].Split('/')[^1];
    }

    /// <summary>Now and then Windows keeps to itself that nobody receives at a port, so one silence proves nothing.</summary>
    private async Task AFewTimesAsync(Func<Task> test)
    {
        for (var left = 5; ; left--)
            try
            {
                await test();
                return;
            }
            catch (Exception e) when (left > 0 && e is (TimeoutException or Xunit.Sdk.XunitException))
            {
                _headset.Dispose();
                _headset = new(new IPEndPoint(IPAddress.Parse(Address), 0));
            }
    }

    private static async Task UntilAsync(Func<bool> condition)
    {
        for (var clock = Stopwatch.StartNew(); !condition(); await Task.Delay(10))
            Assert.True(clock.Elapsed < Patience, "Took too long.");
    }

    public void Dispose() => _headset.Dispose();
}
