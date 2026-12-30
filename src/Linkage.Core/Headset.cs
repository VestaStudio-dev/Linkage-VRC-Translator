using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace VrcTranslator;

public enum HeadsetAnswer
{
    /// <summary>The headset is there and did not refuse anything.</summary>
    Fine,

    /// <summary>The headset is there, but no program in it receives: VRChat is closed, or its OSC is off.</summary>
    Refused,

    /// <summary>Nothing came back. The address may be wrong, or the network does not let the two talk.</summary>
    Silent,
}

/// <summary>
/// For VRChat running in a standalone headset, without a PC. It takes the same OSC messages over the home
/// network, but nothing can be read back from it: the game answers questions only inside the headset itself.
/// </summary>
public static class Headset
{
    // Enough for a home network, even for a headset whose Wi-Fi is dozing.
    private static readonly TimeSpan Patience = TimeSpan.FromMilliseconds(600);

    /// <summary>The address in what somebody typed, or null when it is none.</summary>
    public static IPAddress? ReadAddress(string text)
    {
        text = Clean(text);
        // Windows takes "5" for 0.0.0.5 and reads numbers with a leading zero in another way than people do.
        return IPAddress.TryParse(text, out var address) && address.AddressFamily == AddressFamily.InterNetwork &&
            address.ToString() == text && address.GetAddressBytes()[0] is > 0 and < 224 ? address : null;
    }

    /// <summary>Whether an address belongs to a home network and cannot be somewhere on the internet.</summary>
    public static bool IsAtHome(IPAddress address) => address.GetAddressBytes() switch
    {
        [10, ..] or [192, 168, ..] or [169, 254, ..] => true,
        [172, var second, ..] => second is >= 16 and < 32,
        _ => false,
    };

    /// <summary>Accepts what a Chinese or Japanese keyboard makes of digits and dots.</summary>
    public static string Clean(string text) =>
        string.Concat(text.Select(c => c is >= '！' and <= '～' ? (char)(c - '！' + '!') : c is '。' or '｡' ? '.' : c)).Trim();

    /// <summary>What is wrong with an address, for the player, or null when it can be used.</summary>
    public static string? FindProblem(string text) =>
        Clean(text).Length == 0 ? T("还没填头显的 IP 地址，在设置里填。")
        : ReadAddress(text) is not { } address ? T("头显的 IP 地址不对，应该是像 192.168.1.23 这样的四个数。")
        : IsThisPc(address) ? T("这是这台电脑自己的地址，要填头显的。") : null;

    private static bool IsThisPc(IPAddress address) => IPAddress.IsLoopback(address) ||
        NetworkInterface.GetAllNetworkInterfaces().Any(card => card.GetIPProperties().UnicastAddresses.Any(own => own.Address.Equals(address)));

    /// <summary>Finds out as much as can be known from outside about whether messages arrive.</summary>
    public static async Task<HeadsetAnswer> AskAsync(IPEndPoint target)
    {
        if (await RefusesAsync(target)) return HeadsetAnswer.Refused;
        try
        {
            using var ping = new Ping();
            var reply = await ping.SendPingAsync(target.Address, (int)Patience.TotalMilliseconds * 2);
            return reply.Status == IPStatus.Success ? HeadsetAnswer.Fine : HeadsetAnswer.Silent;
        }
        catch (PingException)
        {
            return HeadsetAnswer.Silent;
        }
    }

    /// <summary>
    /// Whether the headset says that nobody receives on the port. A false can also mean that it did not answer.
    /// </summary>
    public static async Task<bool> RefusesAsync(IPEndPoint target)
    {
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        using var timeout = new CancellationTokenSource(Patience);
        try
        {
            // Changes nothing in the game.
            socket.SendTo(Chatbox.EncodeOsc("/chatbox/typing", false), target);
            await socket.ReceiveAsync(new byte[1], timeout.Token);
            return false;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch (SocketException e)
        {
            return e.SocketErrorCode == SocketError.ConnectionReset;
        }
    }
}
