using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.WebSockets;
using System.Text;

namespace VrcTranslator.Tests;

/// <summary>Uses a local server that answers as Pulsoid's documentation describes. The real one needs an account.</summary>
public sealed class HeartRateTests : IDisposable
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);
    private readonly CancellationTokenSource _stop = new();

    [Theory]
    [InlineData("""{ "type": "heart_rate", "timestamp": "2026-10-17T12:00:00.123Z", "heartRate": { "bpm": 85 } }""", 85)]
    [InlineData("""{ "measured_at": 1625310655000, "data": { "heart_rate": 40 } }""", 40)] // The older address.
    [InlineData("""{ "type": "heart_rate", "heartRate": { "bpm": 85.4 } }""", 85)]
    [InlineData("""{ "type": "heart_rate", "heartRate": { "bpm": 0 } }""", null)]
    [InlineData("""{ "type": "heart_rate", "heartRate": { "bpm": 256 } }""", null)]
    [InlineData("""{ "type": "heart_rate", "heartRate": { "bpm": "85" } }""", null)]
    [InlineData("""{ "type": "heart_rate", "heartRate": null }""", null)]
    [InlineData("""{ "type": "battery_level", "timestamp": "2026-10-17T12:00:00.123Z", "batteryLevel": { "percent": 67 } }""", null)]
    [InlineData("""{ "type": "ingestion_pause", "ingestionPause": { "id": "3f6b", "ends_at": "2026-10-17T12:05:00Z" } }""", null)]
    [InlineData("[85]", null)]
    [InlineData("85", null)]
    [InlineData("hello", null)]
    [InlineData("", null)]
    public void Reads_only_messages_about_the_heart_rate(string message, int? beats) => Assert.Equal(beats, HeartRate.Parse(message));

    [Fact]
    public async Task Shows_the_newest_value_and_keeps_the_token_out_of_the_address()
    {
        using var pulsoid = new FakePulsoid();
        var heart = new HeartRate(pulsoid.Config);
        Assert.Null(heart.Current);
        Assert.Equal("", heart.Text);
        _ = heart.RunAsync(_stop.Token);

        await pulsoid.SendAsync(85);
        await UntilAsync(() => heart.Current == 85);
        await pulsoid.SendAsync(121);
        await UntilAsync(() => heart.Text == "121");

        var (address, authorization) = Assert.Single(pulsoid.Requests);
        Assert.Equal("Bearer good-token", authorization);
        Assert.DoesNotContain("good-token", address);
    }

    [Fact]
    public async Task Puts_together_a_message_that_arrives_in_pieces()
    {
        using var pulsoid = new FakePulsoid();
        var heart = new HeartRate(pulsoid.Config);
        _ = heart.RunAsync(_stop.Token);

        await pulsoid.SendTextAsync("""{"type":"heart_rate","heart""", end: false);
        await pulsoid.SendTextAsync("""Rate":{"bpm":99}}""");
        await UntilAsync(() => heart.Current == 99);
    }

    [Fact]
    public async Task Forgets_an_old_value()
    {
        using var pulsoid = new FakePulsoid();
        var heart = new HeartRate(pulsoid.Config) { Recent = TimeSpan.FromMilliseconds(500) };
        _ = heart.RunAsync(_stop.Token);

        await pulsoid.SendAsync(85);
        await UntilAsync(() => heart.Current == 85);
        await UntilAsync(() => heart.Current == null);
        Assert.Equal("", heart.Text);
        Assert.True(heart.IsConnected);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Connects_again_after_the_connection_is_lost(bool politely)
    {
        using var pulsoid = new FakePulsoid();
        var heart = new HeartRate(pulsoid.Config) { RetryInterval = TimeSpan.FromMilliseconds(20) };
        _ = heart.RunAsync(_stop.Token);
        await pulsoid.SendAsync(85);
        await UntilAsync(() => heart.Current == 85);

        await pulsoid.DropAsync(politely);
        await pulsoid.SendAsync(90);
        await UntilAsync(() => heart.Current == 90);
        Assert.Equal(2, pulsoid.Requests.Count);
    }

    [Fact]
    public async Task Connects_again_when_the_connection_has_gone_silent()
    {
        using var pulsoid = new FakePulsoid();
        var heart = new HeartRate(pulsoid.Config) { RetryInterval = TimeSpan.FromMilliseconds(20), QuietLimit = TimeSpan.FromMilliseconds(300) };
        _ = heart.RunAsync(_stop.Token);
        await pulsoid.SendAsync(85);
        await UntilAsync(() => heart.Current == 85);
        await UntilAsync(() => pulsoid.Requests.Count >= 2);
    }

    [Fact]
    public async Task Waits_longer_and_longer_while_the_connection_keeps_failing()
    {
        using var pulsoid = new FakePulsoid { HangsUp = true };
        var heart = new HeartRate(pulsoid.Config) { RetryInterval = TimeSpan.FromMilliseconds(100) };
        _ = heart.RunAsync(_stop.Token);

        // Attempts come after 0, 100, 300, 700 and 1500 ms. Without waiting it would be hundreds.
        await UntilAsync(() => pulsoid.Requests.Count >= 3);
        await Task.Delay(700);
        Assert.InRange(pulsoid.Requests.Count, 3, 5);
    }

    [Fact]
    public async Task Says_once_that_Pulsoid_is_out_of_reach_and_recovers()
    {
        using var pulsoid = new FakePulsoid { Refusal = 503 };
        var heart = new HeartRate(pulsoid.Config) { RetryInterval = TimeSpan.FromMilliseconds(5) };
        var problems = new ConcurrentQueue<string>();
        heart.Problem += problems.Enqueue;
        _ = heart.RunAsync(_stop.Token);

        await UntilAsync(() => pulsoid.Requests.Count >= 6);
        Assert.Contains("连不上 Pulsoid", Assert.Single(problems));

        pulsoid.Refusal = 0;
        await pulsoid.SendAsync(85);
        await UntilAsync(() => heart.Current == 85);
    }

    [Theory]
    [InlineData(401, "不认这个 token")]
    [InlineData(403, "不认这个 token")]
    [InlineData(402, "BRO")]
    [InlineData(400, "data:heart_rate:read")]
    public async Task Explains_a_token_that_cannot_work_and_stops_trying(int status, string expected)
    {
        using var pulsoid = new FakePulsoid { Refusal = status };
        var error = await Assert.ThrowsAsync<UserFacingException>(() => new HeartRate(pulsoid.Config).RunAsync(_stop.Token).WaitAsync(Patience));
        Assert.Contains(expected, error.Message);
        Assert.Single(pulsoid.Requests);
    }

    [Theory]
    [InlineData("", "还没有填")]
    [InlineData("我的token", "不认这个 token")]
    [InlineData("two words", "不认这个 token")]
    public async Task Does_not_even_ask_with_an_impossible_token(string token, string expected)
    {
        using var pulsoid = new FakePulsoid();
        pulsoid.Config.Pulsoid.ApiKey = token;
        var error = await Assert.ThrowsAsync<UserFacingException>(() => new HeartRate(pulsoid.Config).RunAsync(_stop.Token).WaitAsync(Patience));
        Assert.Contains(expected, error.Message);
        Assert.Empty(pulsoid.Requests);
    }

    [Fact]
    public async Task Stops_at_once_when_asked()
    {
        using var pulsoid = new FakePulsoid();
        var heart = new HeartRate(pulsoid.Config);
        var running = heart.RunAsync(_stop.Token);
        await UntilAsync(() => heart.IsConnected);
        _stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running.WaitAsync(Patience));
    }

    [Fact]
    public void Is_off_at_first_and_keeps_the_token_encrypted()
    {
        Assert.False(AppConfig.Default().HeartRate.Enabled);
        Assert.False(AppConfig.Default().Avatar.Enabled);

        var path = Path.GetTempFileName();
        try
        {
            new AppConfig { HeartRate = { Enabled = true, Pulsoid = { ApiKey = "secret-token" } } }.Save(path);
            Assert.DoesNotContain("secret-token", File.ReadAllText(path));
            Assert.Equal("secret-token", AppConfig.Load(path).HeartRate.Pulsoid.ApiKey);
        }
        finally { File.Delete(path); }
    }

    // ---- In the chatbox ----

    [Theory]
    [InlineData("♡ {心率}", "85", "♡ 85")]
    [InlineData("♡ {心率}", "", "")]
    [InlineData("♡ {心率} bpm\nAFK", "", "AFK")]
    [InlineData("♪ {歌名} ♡{心率}", "", "♪ Song")]
    [InlineData("♪ {歌名} ♡{心率}", "85", "♪ Song ♡85")]
    public void Idle_text_leaves_the_heart_rate_out_while_there_is_none(string template, string heartRate, string expected) =>
        Assert.Equal(expected, ChatboxFrame.FillIdle(template, "Song", heartRate));

    [Theory]
    [InlineData("{译文}\n♡ {心率}", "85", "Hi\n♡ 85")]
    [InlineData("{译文}\n♡ {心率}", "", "Hi")]
    [InlineData("{译文} ♡{心率}bpm", "85", "Hi ♡85bpm")]
    [InlineData("{译文} ♡{心率}bpm", "", "Hi")]
    [InlineData("♡{心率}{译文}", "", "Hi")]
    public void Frames_never_lose_the_translation_with_the_heart_rate(string template, string heartRate, string expected) =>
        Assert.Equal([expected], ChatboxFrame.Layout(template, "Hi", "你好", "", Chatbox.MaxLength, heartRate));

    [Fact]
    public void What_somebody_says_is_not_mistaken_for_the_placeholder() =>
        Assert.Equal(["{心率}\n85"], ChatboxFrame.Layout("{译文}\n{心率}", "{心率}", "", "", Chatbox.MaxLength, "85"));

    private static async Task UntilAsync(Func<bool> condition)
    {
        using var limit = new CancellationTokenSource(Patience);
        while (!condition()) await Task.Delay(10, limit.Token);
    }

    public void Dispose() => _stop.Cancel();
}

/// <summary>Follows https://docs.pulsoid.net/heart-rate-and-sensor-data/read-data-via-websocket-v2.md</summary>
internal sealed class FakePulsoid : IDisposable
{
    private readonly HttpListener _listener = new();
    private readonly SemaphoreSlim _connected = new(0);
    private volatile WebSocket? _socket;

    public HeartRateConfig Config { get; } = new() { Enabled = true, Pulsoid = { ApiKey = "good-token" } };
    public ConcurrentQueue<(string Address, string? Authorization)> Requests { get; } = [];

    /// <summary>Status that connections are refused with; 0 accepts them.</summary>
    public volatile int Refusal;

    /// <summary>Accepts every connection and ends it right away.</summary>
    public bool HangsUp { get; init; }

    public FakePulsoid()
    {
        int port;
        using (var probe = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0))
        {
            probe.Start();
            port = ((IPEndPoint)probe.LocalEndpoint).Port;
        }
        _listener.Prefixes.Add($"http://127.0.0.1:{port}/");
        _listener.Start();
        Config.Address = $"ws://127.0.0.1:{port}/api/v2/data/real_time";
        _ = ServeAsync();
    }

    private async Task ServeAsync()
    {
        try
        {
            while (true)
            {
                var context = await _listener.GetContextAsync();
                Requests.Enqueue((context.Request.Url!.ToString(), context.Request.Headers["Authorization"]));
                if (Refusal != 0)
                {
                    context.Response.StatusCode = Refusal;
                    context.Response.Close("""{"error_code":"7005","error_message":"token_not_found"}"""u8.ToArray(), willBlock: false);
                    continue;
                }
                _socket = (await context.AcceptWebSocketAsync(null)).WebSocket;
                if (HangsUp) _socket.Abort();
                else _connected.Release();
            }
        }
        catch (Exception e) when (e is HttpListenerException or ObjectDisposedException) { }
    }

    public Task SendAsync(int beats) =>
        SendTextAsync($$"""{ "type": "heart_rate", "timestamp": "2026-10-17T12:00:00.123Z", "heartRate": { "bpm": {{beats}} } }""");

    /// <summary>Waits for somebody to be connected first.</summary>
    public async Task SendTextAsync(string message, bool end = true)
    {
        Assert.True(await _connected.WaitAsync(TimeSpan.FromSeconds(10)), "Nobody connected.");
        await _socket!.SendAsync(Encoding.UTF8.GetBytes(message), WebSocketMessageType.Text, end, default);
        _connected.Release();
    }

    public async Task DropAsync(bool politely)
    {
        await _connected.WaitAsync();
        if (politely) await _socket!.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", default);
        else _socket!.Abort();
    }

    public void Dispose() => _listener.Close();
}
