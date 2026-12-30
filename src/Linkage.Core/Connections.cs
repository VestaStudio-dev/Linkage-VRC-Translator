using System.Net;
using System.Net.Sockets;

namespace VrcTranslator;

/// <summary>
/// Connects the way browsers do. .NET tries the addresses of a site one after the other and waits for each, so a
/// home network whose IPv6 is broken, which is common in mainland China, looks as if every site were down.
/// </summary>
public static class Connections
{
    /// <summary>How long an address may stay silent before the next one is tried beside it.</summary>
    private static readonly TimeSpan HeadStart = TimeSpan.FromMilliseconds(300);

    /// <param name="direct">Leaves out the proxy that Windows is set to.</param>
    public static SocketsHttpHandler Handler(bool direct = false) => new()
    {
        ConnectCallback = async (context, cancel) =>
        {
            var addresses = Order(await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, cancel));
            var socket = await FirstAsync(addresses, (address, stop) => ConnectAsync(address, context.DnsEndPoint.Port, stop), HeadStart, cancel);
            return new NetworkStream(socket, ownsSocket: true);
        },
        Proxy = direct ? null : new CurrentProxy(),
        UseProxy = !direct,
    };

    /// <summary>
    /// IPv4 first, because IPv6 that lets short messages through and swallows long ones cannot be told from a good
    /// one while connecting. Then both kinds in turns.
    /// </summary>
    internal static IReadOnlyList<IPAddress> Order(IReadOnlyCollection<IPAddress> addresses)
    {
        var (four, six) = (addresses.Where(a => a.AddressFamily == AddressFamily.InterNetwork).ToArray(),
                           addresses.Where(a => a.AddressFamily == AddressFamily.InterNetworkV6).ToArray());
        return Enumerable.Range(0, Math.Max(four.Length, six.Length)).SelectMany(i => four.Skip(i).Take(1).Concat(six.Skip(i).Take(1))).ToArray();
    }

    /// <summary>Tries each address a little after the one before it, and takes whichever answers first.</summary>
    internal static async Task<T> FirstAsync<T>(
        IReadOnlyList<IPAddress> addresses, Func<IPAddress, CancellationToken, Task<T>> connect, TimeSpan headStart, CancellationToken cancel)
        where T : IDisposable
    {
        using var others = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        var (running, next) = (new List<Task<T>>(), 0);
        Exception? problem = null;
        try
        {
            while (true)
            {
                if (next < addresses.Count) running.Add(connect(addresses[next++], others.Token));
                if (running.Count == 0) throw problem ?? new SocketException((int)SocketError.HostNotFound);

                var finished = await Task.WhenAny(running.Append(next < addresses.Count ? Wait() : Never(cancel)));
                cancel.ThrowIfCancellationRequested();
                if (finished is not Task<T> answer || !running.Remove(answer)) continue;
                if (answer.IsCompletedSuccessfully) return answer.Result;
                problem = answer.Exception?.InnerException;
            }
        }
        finally
        {
            others.Cancel();
            // One that answers too late must not stay open.
            foreach (var late in running)
                _ = late.ContinueWith(task => { if (task.IsCompletedSuccessfully) task.Result.Dispose(); else _ = task.Exception; }, TaskScheduler.Default);
        }

        Task Wait() => Task.Delay(headStart, others.Token);
        static Task Never(CancellationToken cancel) => Task.Delay(Timeout.Infinite, cancel);
    }

    private static async Task<Socket> ConnectAsync(IPAddress address, int port, CancellationToken cancel)
    {
        var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(address, port, cancel);
            return socket;
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }
}
