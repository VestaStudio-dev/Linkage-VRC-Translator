using System.Net;
using System.Net.Sockets;

namespace VrcTranslator.Tests;

public sealed class ConnectionsTests
{
    private static readonly IPAddress Four = IPAddress.Parse("192.0.2.1"), OtherFour = IPAddress.Parse("192.0.2.2"),
        Six = IPAddress.Parse("2001:db8::1"), OtherSix = IPAddress.Parse("2001:db8::2");

    [Fact]
    public void Tries_the_older_kind_first_and_then_both_in_turns()
    {
        Assert.Equal([Four, Six, OtherFour, OtherSix], Connections.Order([Six, OtherSix, Four, OtherFour]));
        Assert.Equal([Six, OtherSix], Connections.Order([Six, OtherSix]));
        Assert.Empty(Connections.Order([]));
    }

    /// <summary>What .NET does by itself: it waits for a dead address until the time is over, and never asks the good one.</summary>
    [Fact]
    public async Task A_dead_address_does_not_hold_up_the_good_one()
    {
        var closed = false;
        using var found = await Connections.FirstAsync([Six, Four], async (address, stop) =>
        {
            if (address.Equals(Four)) return new Line(address, () => { });
            try
            {
                await Task.Delay(Timeout.Infinite, stop);
            }
            finally
            {
                closed = true;
            }
            throw new InvalidOperationException();
        }, TimeSpan.FromMilliseconds(20), default).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(Four, found.Address);
        Assert.True(closed);
    }

    [Fact]
    public async Task Goes_on_at_once_after_a_refusal_and_reports_it_when_nothing_is_left()
    {
        using var found = await Connections.FirstAsync([Six, Four], (address, _) =>
            address.Equals(Six) ? Task.FromException<Line>(new SocketException(10051)) : Task.FromResult(new Line(address, () => { })),
            TimeSpan.FromMinutes(1), default).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(Four, found.Address);

        var error = await Assert.ThrowsAsync<SocketException>(() => Connections.FirstAsync([Six, Four], (address, _) =>
            Task.FromException<Line>(new SocketException(10051)), TimeSpan.FromMinutes(1), default));
        Assert.Equal(10051, error.ErrorCode);
        await Assert.ThrowsAsync<SocketException>(() => Connections.FirstAsync([], (address, _) => Task.FromResult(new Line(address, () => { })), TimeSpan.Zero, default));
    }

    [Fact]
    public async Task Closes_a_second_connection_that_comes_too_late()
    {
        var (late, closed) = (new TaskCompletionSource<Line>(), new TaskCompletionSource());
        using var found = await Connections.FirstAsync([Six, Four], (address, _) =>
            address.Equals(Six) ? late.Task : Task.FromResult(new Line(address, () => { })), TimeSpan.FromMilliseconds(5), default);
        Assert.Equal(Four, found.Address);
        late.SetResult(new Line(Six, closed.SetResult));
        await closed.Task.WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task Stops_when_the_time_is_over()
    {
        using var over = new CancellationTokenSource(50);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Connections.FirstAsync<Line>([Six, Four], async (_, stop) =>
        {
            await Task.Delay(Timeout.Infinite, stop);
            throw new InvalidOperationException();
        }, TimeSpan.FromMilliseconds(5), over.Token).WaitAsync(TimeSpan.FromSeconds(10)));
    }

    /// <summary>The real thing, with a small server on this PC that only listens at one of the two addresses of "localhost".</summary>
    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("::1")]
    public async Task Reaches_a_site_whichever_of_its_addresses_works(string address)
    {
        if (address == "::1" && !Socket.OSSupportsIPv6) return;
        var server = new TcpListener(IPAddress.Parse(address), 0);
        server.Start();
        var answering = Task.Run(async () =>
        {
            using var client = await server.AcceptTcpClientAsync();
            var stream = client.GetStream();
            await stream.ReadAtLeastAsync(new byte[4096], 1);
            await stream.WriteAsync("HTTP/1.1 200 OK\r\nContent-Length: 2\r\nConnection: close\r\n\r\nok"u8.ToArray());
        });
        using var http = new HttpClient(Connections.Handler(direct: true)) { Timeout = TimeSpan.FromSeconds(10) };
        Assert.Equal("ok", await http.GetStringAsync($"http://localhost:{((IPEndPoint)server.LocalEndpoint).Port}/"));
        await answering;
        server.Stop();
    }

    private sealed record Line(IPAddress Address, Action Closed) : IDisposable
    {
        public void Dispose() => Closed();
    }
}
