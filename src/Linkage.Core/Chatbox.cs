using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading.Channels;

namespace VrcTranslator;

/// <summary>
/// Shows text above the player's head through VRChat's OSC chatbox. Messages are queued and spaced out,
/// and long ones are split into pages, because VRChat limits both length and rate.
/// </summary>
public sealed class Chatbox : IDisposable
{
    /// <summary>https://docs.vrchat.com/docs/osc-as-input-controller</summary>
    public const int MaxLength = 144;

    private readonly ChatboxConfig _config;
    private readonly IPEndPoint _target;
    private readonly bool _onHeadset;
    private readonly Socket _socket;
    private readonly Channel<(string Text, bool HasMore)> _pages = Channel.CreateUnbounded<(string, bool)>();
    private readonly SemaphoreSlim _cleared = new(0);
    /// <summary>Keeps the pages of one sentence together when it is wiped at the same moment.</summary>
    private readonly object _order = new();
    private bool _reachable = true;
    private long _idleSentAt;
    private volatile bool _typing;

    /// <summary>VRChat takes messages down after about half a minute, so this also keeps them up.</summary>
    public TimeSpan IdleInterval { get; init; } = TimeSpan.FromSeconds(12);

    /// <summary>Gives the text for quiet moments, or an empty string for none.</summary>
    public Func<string>? Idle { get; set; }

    /// <summary>Gives the current heart rate for the frame, or an empty string for none.</summary>
    public Func<string>? HeartRate { get; set; }

    /// <summary>Gives the song that is playing, or an empty string for none. Has to answer at once, see <see cref="CurrentSong"/>.</summary>
    public Func<string>? Song { get; set; }

    /// <summary>Raised with false when VRChat turns out not to be listening, and with true once it is again.</summary>
    public event Action<bool>? ReachableChanged;

    public Chatbox(ChatboxConfig config)
    {
        _config = config;
        _target = config.Target;
        _onHeadset = config.OnHeadset;
        _socket = new(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
    }

    public void SetTyping(bool typing)
    {
        _typing = typing;
        Send(EncodeOsc("/chatbox/typing", typing));
    }

    public void Show(string translation, string original, string emoji = "")
    {
        var pages = ChatboxFrame.Layout(_config.FrameWhileTalking, translation, original, emoji, MaxLength, HeartRate?.Invoke() ?? "", _config.Clean, Song?.Invoke() ?? "");
        lock (_order)
            for (var i = 0; i < pages.Count; i++) _pages.Writer.TryWrite((pages[i], i < pages.Count - 1));
    }

    /// <summary>Takes down what is shown, and drops what was to follow it.</summary>
    public void Clear()
    {
        lock (_order)
        {
            while (_pages.Reader.TryRead(out _)) { }
            // Without any text the game hides the box. It counts as a message, so it has to wait its turn as well.
            _pages.Writer.TryWrite(("", false));
        }
        _cleared.Release();
    }

    /// <summary>Lets <see cref="RunAsync"/> return once everything queued has been sent.</summary>
    public void Complete() => _pages.Writer.TryComplete();

    public async Task RunAsync(CancellationToken cancel)
    {
        while (await WaitForPageAsync(cancel))
        {
            // As long as it has to wait it can still be wiped, so it is taken only after that.
            await FinishIdleAsync(cancel);
            while (_cleared.Wait(0)) { }
            if (!_pages.Reader.TryRead(out var page)) continue;
            var (text, hasMore) = page;
            // A headset refuses a few milliseconds after a packet arrives, so discard older errors first and check after waiting.
            if (_onHeadset) WasRefused();
            Send(text);
            if (!_onHeadset) SetReachable(IsReceiving(_target.Port));

            // Hold a page only for the rest of its own sentence. Holding whole sentences would let one
            // slow moment delay everything said after it.
            var readable = hasMore && _pages.Reader.Count <= 2;
            await Task.Delay(_config.MinIntervalMs, cancel);
            if (readable) await _cleared.WaitAsync(Math.Max(0, _config.PageHoldMs - _config.MinIntervalMs), cancel);
            if (_onHeadset) SetReachable(!WasRefused());
        }
    }

    /// <returns>False when there will be no more pages.</returns>
    private async Task<bool> WaitForPageAsync(CancellationToken cancel)
    {
        var next = _pages.Reader.WaitToReadAsync(cancel).AsTask();
        while (Idle != null && await Task.WhenAny(next, Task.Delay(IdleInterval, cancel)) != next)
        {
            cancel.ThrowIfCancellationRequested();
            if (_typing) continue;
            // Asking a music player for its song can take seconds, which no sentence should have to wait for.
            var text = Task.Run(Idle, cancel);
            if (await Task.WhenAny(next, text) == next) break;
            if (_typing || await text is not { Length: > 0 } quiet) continue;
            Send(quiet);
            _idleSentAt = Stopwatch.GetTimestamp();
        }
        return await next;
    }

    /// <summary>A sentence right after the text for quiet moments would be dropped like any other that comes too soon.</summary>
    private async Task FinishIdleAsync(CancellationToken cancel)
    {
        if (_idleSentAt == 0) return;
        var rest = TimeSpan.FromMilliseconds(_config.MinIntervalMs) - Stopwatch.GetElapsedTime(_idleSentAt);
        _idleSentAt = 0;
        if (rest > TimeSpan.Zero) await Task.Delay(rest, cancel);
    }

    // true = send now instead of opening the keyboard; false = no notification sound.
    private void Send(string text) => Send(EncodeOsc("/chatbox/input", RightToLeft.ForChatbox(text), true, false));

    /// <summary>Whether a program on this PC, normally VRChat with OSC turned on, is receiving on the port.</summary>
    public static bool IsReceiving(int port) =>
        IPGlobalProperties.GetIPGlobalProperties().GetActiveUdpListeners().Any(listener => listener.Port == port);

    private void SetReachable(bool reachable)
    {
        if (reachable == _reachable) return;
        _reachable = reachable;
        ReachableChanged?.Invoke(reachable);
    }

    /// <summary>
    /// A headset in which nobody receives says so shortly after each message, and Windows passes that on as an
    /// error of the next reading. Saying nothing is no proof that it arrived, but then nothing can be said either.
    /// </summary>
    private bool WasRefused()
    {
        var refused = false;
        try
        {
            while (_socket.LocalEndPoint != null && _socket.Poll(0, SelectMode.SelectRead))
            {
                try
                {
                    _socket.Receive(new byte[1]);
                }
                catch (SocketException e) when (e.SocketErrorCode is SocketError.ConnectionReset or SocketError.MessageSize)
                {
                    // The other one means that somebody sent something, which does not matter here.
                    refused |= e.SocketErrorCode == SocketError.ConnectionReset;
                }
            }
        }
        catch (SocketException)
        {
            // Nothing that says anything about the headset.
        }
        return refused;
    }

    public static byte[] EncodeOsc(string address, params object[] arguments)
    {
        using var packet = new MemoryStream();
        var tags = new StringBuilder(",");
        foreach (var argument in arguments)
            tags.Append(argument switch
            {
                string => 's',
                true => 'T',
                false => 'F',
                int => 'i',
                float => 'f',
                _ => throw new ArgumentException($"Unsupported OSC argument: {argument.GetType()}"),
            });

        WriteString(address);
        WriteString(tags.ToString());
        foreach (var argument in arguments)
            if (argument is string text) WriteString(text);
            else if (argument is int number) WriteNumber(number);
            else if (argument is float fraction) WriteNumber(BitConverter.SingleToInt32Bits(fraction));
        return packet.ToArray();

        // OSC strings end in at least one zero and are padded to a multiple of four bytes.
        void WriteString(string value)
        {
            var bytes = Encoding.UTF8.GetBytes(value);
            packet.Write(bytes);
            packet.Write(new byte[4 - bytes.Length % 4]);
        }

        void WriteNumber(int value)
        {
            Span<byte> bytes = stackalloc byte[4];
            BinaryPrimitives.WriteInt32BigEndian(bytes, value);
            packet.Write(bytes);
        }
    }

    private void Send(byte[] packet)
    {
        try
        {
            _socket.SendTo(packet, _target);
        }
        catch (SocketException)
        {
            // The network is briefly unavailable. The next message simply tries again.
        }
    }

    public void Dispose() => _socket.Dispose();
}
