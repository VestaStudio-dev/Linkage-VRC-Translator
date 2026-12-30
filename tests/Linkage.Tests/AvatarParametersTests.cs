using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace VrcTranslator.Tests;

/// <summary>Sends real packets to a socket standing in for VRChat.</summary>
public sealed class AvatarParametersTests : IDisposable
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);
    private readonly UdpClient _vrchat = new(new IPEndPoint(IPAddress.Loopback, 0));
    private readonly CancellationTokenSource _stop = new();
    private readonly List<int> _ports = [];
    private string _tone = "natural";

    [Fact]
    public void Numbers_are_sent_with_the_highest_byte_first() => Assert.Equal(
        [.. "/a\0\0,isfT\0\0\0"u8, 0, 0, 1, 2, .. "x\0\0\0"u8, 0x3F, 0, 0, 0], Chatbox.EncodeOsc("/a", 258, "x", 0.5f, true));

    [Fact]
    public async Task A_tone_has_the_exact_bytes_VRChat_expects()
    {
        _tone = "angry";
        using var avatar = Start();
        await ReceiveAsync(); // Translator_On
        await ReceiveAsync(); // Translator_Busy
        Assert.Equal([.. "/avatar/parameters/Translator_Tone\0\0,i\0\0"u8, 0, 0, 0, 4], await ReceiveAsync());
    }

    [Fact]
    public async Task Sends_everything_once_and_then_only_what_changes()
    {
        using var avatar = Start();
        Assert.Equal([("Translator_On", true), ("Translator_Busy", false), ("Translator_Tone", 0)], await NextAsync(3));

        for (var i = 0; i < 5; i++) avatar.SetBusy(true);
        avatar.SetBusy(false);
        Assert.Equal([("Translator_Busy", true), ("Translator_Busy", false)], await NextAsync(2));

        await Task.Delay(1500);
        Assert.Equal(0, _vrchat.Available);
        _tone = "sad";
        Assert.Equal([("Translator_Tone", 5)], await NextAsync(1));
    }

    [Fact]
    public async Task Puts_back_whatever_is_not_neutral()
    {
        _tone = "cute";
        using (var avatar = Start())
        {
            avatar.SetBusy(true);
            await NextAsync(4);
            await StopAsync();
        }
        Assert.Equal([("Translator_On", false), ("Translator_Busy", false), ("Translator_Tone", 0)], await NextAsync(3));
        await Task.Delay(100);
        Assert.Equal(0, _vrchat.Available);
    }

    [Fact]
    public async Task Shows_the_heart_rate_in_every_common_form_and_takes_it_back()
    {
        using var pulsoid = new FakePulsoid();
        var heart = new HeartRate(pulsoid.Config) { Recent = TimeSpan.FromSeconds(2) };
        _ = heart.RunAsync(_stop.Token);
        await pulsoid.SendAsync(153);
        while (heart.Current == null) await Task.Delay(10);
        using var avatar = Start(heart);

        var now = await FollowAsync(values => values.GetValueOrDefault("HR") is 153 && values.ContainsKey("hundredsHR") && values.GetValueOrDefault("isHRBeat") is true);
        Assert.Equal(0.6f, now["HRPercent"]);
        Assert.Equal((true, true), (now["isHRConnected"], now["isHRActive"]));
        Assert.Equal((3, 5, 1), (now["onesHR"], now["tensHR"], now["hundredsHR"]));
        // Everything that is sent has to be in the list that avatar makers get to see.
        Assert.Equal(AvatarParameters.Status.Concat(AvatarParameters.HeartRates).Select(parameter => parameter.Name).Order(), now.Keys.Order());

        now = await FollowAsync(values => values.GetValueOrDefault("HR") is 0 && values.GetValueOrDefault("hundredsHR") is 0 && values.GetValueOrDefault("isHRBeat") is false);
        Assert.Equal((0f, false, false), (now["HRPercent"], now["isHRConnected"], now["isHRActive"]));
    }

    [Fact]
    public async Task The_heart_beats_at_its_own_speed()
    {
        using var pulsoid = new FakePulsoid();
        var heart = new HeartRate(pulsoid.Config);
        _ = heart.RunAsync(_stop.Token);
        await pulsoid.SendAsync(240);
        while (heart.Current == null) await Task.Delay(10);
        using var avatar = Start(heart);

        var beats = 0;
        for (var clock = System.Diagnostics.Stopwatch.StartNew(); clock.Elapsed < TimeSpan.FromSeconds(2);)
            if (_vrchat.Available == 0) await Task.Delay(5);
            else if ((await NextAsync(1))[0] is ("isHRBeat", true)) beats++;
        // Four times a second, or somewhat less on a busy PC.
        Assert.InRange(beats, 3, 9);
    }

    [Fact]
    public async Task Tells_a_new_avatar_everything_again()
    {
        using var game = new FakeVrchat { Avatar = "avtr_1" };
        lock (_ports) _ports.Add(game.Port);
        _tone = "happy";
        using var avatar = Start();
        await NextAsync(3);
        await Task.Delay(300);
        Assert.Equal(0, _vrchat.Available); // The avatar from the start has just been told.

        game.Avatar = ""; // Loading.
        await Task.Delay(100);
        game.Avatar = "avtr_2";
        Assert.Equal([("Translator_On", true), ("Translator_Busy", false), ("Translator_Tone", 3)], await NextAsync(3));
        await Task.Delay(300);
        Assert.Equal(0, _vrchat.Available);
    }

    [Fact]
    public async Task Tells_the_same_avatar_again_after_VRChat_was_restarted()
    {
        using var game = new FakeVrchat { Avatar = "avtr_1" };
        lock (_ports) _ports.Add(game.Port);
        using var avatar = Start();
        await NextAsync(3);
        while (game.Asked < 3) await Task.Delay(10);
        game.Dispose();
        await Task.Delay(200);
        Assert.Equal(0, _vrchat.Available);

        using var restarted = new FakeVrchat { Avatar = "avtr_1" };
        lock (_ports) _ports[0] = restarted.Port;
        Assert.Equal(("Translator_On", true), (await NextAsync(3))[0]);
    }

    [Fact]
    public async Task Skips_ports_that_are_not_VRChat_when_watching_avatars()
    {
        using var other = new FakeVrchat { Name = "Something else", Avatar = "avtr_wrong" };
        using var game = new FakeVrchat { Avatar = "avtr_1" };
        lock (_ports) _ports.AddRange([other.Port, game.Port]);
        using var avatar = Start();
        await NextAsync(3);
        while (game.Asked < 2) await Task.Delay(10);
        Assert.Equal(0, other.Asked);

        game.Avatar = "avtr_2";
        Assert.Equal(("Translator_On", true), (await NextAsync(3))[0]);
    }

    [Fact]
    public void Every_tone_has_its_own_number_and_the_natural_one_is_neutral()
    {
        Assert.Equal(0, AvatarParameters.NumberOf("natural"));
        Assert.Equal(Tone.All.Count, Tone.All.Select(tone => AvatarParameters.NumberOf(tone.Id)).Distinct().Count());
    }

    private AvatarParameters Start(HeartRate? heart = null)
    {
        var watcher = new AvatarWatcher(() => { lock (_ports) return _ports.ToArray(); })
        {
            PollInterval = TimeSpan.FromMilliseconds(20), SearchInterval = TimeSpan.FromMilliseconds(20),
        };
        var avatar = new AvatarParameters(new ChatboxConfig { Port = ((IPEndPoint)_vrchat.Client.LocalEndPoint!).Port }, watcher);
        _running = avatar.RunAsync(() => _tone, heart, _stop.Token);
        return avatar;
    }

    private Task _running = Task.CompletedTask;

    private async Task StopAsync()
    {
        _stop.Cancel();
        await _running.WaitAsync(Patience).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
    }

    private async Task<byte[]> ReceiveAsync() => (await _vrchat.ReceiveAsync().WaitAsync(Patience)).Buffer;

    private async Task<List<(string Name, object Value)>> NextAsync(int count)
    {
        var values = new List<(string, object)>();
        while (values.Count < count) values.Add(OscReader.Parameter(await ReceiveAsync()));
        return values;
    }

    private async Task<Dictionary<string, object>> FollowAsync(Predicate<Dictionary<string, object>> until)
    {
        var values = new Dictionary<string, object>();
        while (!until(values))
        {
            var (name, value) = OscReader.Parameter(await ReceiveAsync());
            values[name] = value;
        }
        return values;
    }

    public void Dispose()
    {
        _stop.Cancel();
        _vrchat.Dispose();
    }

    /// <summary>Answers like VRChat's OSCQuery server.</summary>
    private sealed class FakeVrchat : IDisposable
    {
        private readonly HttpListener _listener = new();

        public int Port { get; }
        public string Name { get; init; } = "VRChat-Client-ABC123";
        public volatile string Avatar = "";
        public volatile int Asked;

        public FakeVrchat()
        {
            using (var probe = new TcpListener(IPAddress.Loopback, 0))
            {
                probe.Start();
                Port = ((IPEndPoint)probe.LocalEndpoint).Port;
            }
            _listener.Prefixes.Add($"http://127.0.0.1:{Port}/");
            _listener.Start();
            _ = ServeAsync();
        }

        private async Task ServeAsync()
        {
            try
            {
                while (true)
                {
                    var context = await _listener.GetContextAsync();
                    string body;
                    if (context.Request.Url!.Query == "?HOST_INFO")
                    {
                        body = $$"""{"NAME":"{{Name}}","OSC_IP":"127.0.0.1","OSC_PORT":9000,"OSC_TRANSPORT":"UDP"}""";
                    }
                    else
                    {
                        Asked++;
                        var value = Avatar.Length > 0 ? $"\"{Avatar}\"" : "";
                        body = $$"""{"FULL_PATH":"/avatar/change","ACCESS":1,"TYPE":"s","VALUE":[{{value}}]}""";
                        if (context.Request.Url.AbsolutePath != "/avatar/change") context.Response.StatusCode = 404;
                    }
                    context.Response.Close(Encoding.UTF8.GetBytes(body), willBlock: false);
                }
            }
            catch (Exception e) when (e is HttpListenerException or ObjectDisposedException) { }
        }

        public void Dispose() => _listener.Close();
    }
}

/// <summary>Reads packets back without the code that wrote them.</summary>
internal static class OscReader
{
    public static (string Address, string Tags, byte[] Values) Read(byte[] packet)
    {
        var address = Text(packet, 0);
        var start = address.Length / 4 * 4 + 4;
        var tags = Text(packet, start);
        return (address, tags, packet[(start + tags.Length / 4 * 4 + 4)..]);
    }

    public static (string Name, object Value) Parameter(byte[] packet)
    {
        var (address, tags, rest) = Read(packet);
        const string prefix = "/avatar/parameters/";
        Assert.StartsWith(prefix, address);
        return (address[prefix.Length..], tags switch
        {
            ",T" => true,
            ",F" => false,
            ",i" => BinaryPrimitives.ReadInt32BigEndian(rest),
            ",f" => BinaryPrimitives.ReadSingleBigEndian(rest),
            _ => throw new InvalidDataException(tags),
        });
    }

    private static string Text(byte[] packet, int start) => Encoding.UTF8.GetString(packet, start, Array.IndexOf(packet, (byte)0, start) - start);
}
