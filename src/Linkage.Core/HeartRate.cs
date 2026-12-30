using System.Diagnostics;
using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

namespace VrcTranslator;

/// <summary>
/// Follows the player's heart rate through Pulsoid, which gets it from most watches and chest straps.
/// https://docs.pulsoid.net/heart-rate-and-sensor-data/read-data-via-websocket-v2.md
/// </summary>
public sealed class HeartRate(HeartRateConfig config)
{
    /// <summary>Where a player can create a token by hand.</summary>
    public const string TokenPage = "https://pulsoid.net/ui/keys";

    private const string Address = "wss://dev.pulsoid.net/api/v2/data/real_time";
    private const int FailuresUntilComplaint = 3;
    private static readonly TimeSpan ConnectLimit = TimeSpan.FromSeconds(15);

    private sealed record Reading(int Beats, long ReceivedAt);
    private volatile Reading? _last;
    private volatile bool _connected;

    /// <summary>How long a value counts as current. Some watches send one only every few seconds.</summary>
    public TimeSpan Recent { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>A connection that says nothing for this long is replaced, in case it is dead.</summary>
    public TimeSpan QuietLimit { get; init; } = TimeSpan.FromMinutes(1);

    /// <summary>Pause before connecting again. It doubles until values arrive, up to 32 times.</summary>
    public TimeSpan RetryInterval { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>Beats per minute, or null without a recent value.</summary>
    // Goes by when it arrived, because the clock of the watch or phone may be wrong.
    public int? Current => _last is { } last && Stopwatch.GetElapsedTime(last.ReceivedAt) < Recent ? last.Beats : null;

    public string Text => Current?.ToString() ?? "";

    public bool IsConnected => _connected;

    /// <summary>Raised when Pulsoid stays out of reach. It keeps trying.</summary>
    public event Action<string>? Problem;

    /// <summary>Stays connected until cancelled. Fails only when the player has to change something.</summary>
    public async Task RunAsync(CancellationToken cancel)
    {
        var token = config.Pulsoid.ApiKey;
        if (token.Length == 0) throw new UserFacingException("还没有填 Pulsoid 的 token，请在设置的“心率”里填好。");
        // Anything else cannot be sent and was not copied from Pulsoid.
        if (token.Any(letter => letter is <= ' ' or > '~')) throw new UserFacingException(WrongToken);

        if (TranslationConfig.IsOpenToOthers(config.Address)) throw new UserFacingException(TranslationConfig.ExposedKey);

        var (failures, complained, buffer) = (0, false, new byte[4096]);
        while (true)
        {
            var reached = false;
            try
            {
                using var socket = await ConnectAsync(token, cancel);
                reached = _connected = true;
                while (await ReceiveAsync(socket, buffer, cancel) is { } message)
                {
                    if (Parse(message) is not { } beats) continue;
                    _last = new Reading(beats, Stopwatch.GetTimestamp());
                    (failures, complained) = (0, false);
                }
            }
            catch (Exception e) when (!cancel.IsCancellationRequested && e is WebSocketException or OperationCanceledException)
            {
                // Pulsoid says that this can happen at any time.
            }
            finally
            {
                _connected = false;
            }
            cancel.ThrowIfCancellationRequested();

            if (++failures >= FailuresUntilComplaint && !reached && !complained)
            {
                complained = true;
                Problem?.Invoke(T("连不上 Pulsoid，心率先不显示，会自动重试。在中国大陆可能需要代理。"));
            }
            await Task.Delay(RetryInterval * (1 << Math.Min(failures - 1, 5)), cancel);
        }
    }

    private async Task<ClientWebSocket> ConnectAsync(string token, CancellationToken cancel)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(ConnectLimit);
        var socket = new ClientWebSocket { Options = { CollectHttpResponseDetails = true, Proxy = new CurrentProxy() } };
        try
        {
            socket.Options.SetRequestHeader("Authorization", $"Bearer {token}");
            await socket.ConnectAsync(new Uri(config.Address.Length > 0 ? config.Address : Address), limit.Token);
            return socket;
        }
        catch (Exception e)
        {
            var refusal = e is WebSocketException ? Explain(socket.HttpStatusCode) : null;
            socket.Dispose();
            if (refusal != null) throw new UserFacingException(refusal);
            throw;
        }
    }

    private static string WrongToken => T("Pulsoid 不认这个 token，可能没有复制完整，或者已经过期。请去官网重新领一个，贴到设置的“心率”里。");

    /// <returns>What the player has to do, or null when trying again may help.</returns>
    private static string? Explain(HttpStatusCode status) => status switch
    {
        // A token that does not even look like one is answered with 403.
        HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => WrongToken,
        HttpStatusCode.PaymentRequired => T("Pulsoid 说这个账号要开通 BRO 会员，才能把心率给别的程序用。"),
        HttpStatusCode.BadRequest => T("这个 token 不能读取心率。重新领一个，权限里要有 data:heart_rate:read。"),
        _ => null,
    };

    /// <returns>The next message, or null when the connection has ended.</returns>
    private async Task<string?> ReceiveAsync(ClientWebSocket socket, byte[] buffer, CancellationToken cancel)
    {
        // Nothing from Pulsoid comes close to filling the buffer.
        for (var length = 0; length < buffer.Length;)
        {
            // After the PC has slept, the other side is gone without a word.
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            limit.CancelAfter(QuietLimit);
            var part = await socket.ReceiveAsync(buffer.AsMemory(length), limit.Token);
            if (part.MessageType == WebSocketMessageType.Close) return null;
            length += part.Count;
            if (part.EndOfMessage) return Encoding.UTF8.GetString(buffer, 0, length);
        }
        return null;
    }

    /// <returns>Beats per minute, or null for a message about something else.</returns>
    public static int? Parse(string message)
    {
        try
        {
            using var json = JsonDocument.Parse(message);
            // The second form is from the older address, which Pulsoid still offers.
            var beats = Number(json.RootElement, "heartRate", "bpm") ?? Number(json.RootElement, "data", "heart_rate");
            // A watch that is not being worn may report 0, and avatars cannot take more than 255.
            return beats is >= 1 and <= 255 ? (int)Math.Round(beats.Value) : null;
        }
        catch (JsonException)
        {
            return null;
        }

        static double? Number(JsonElement message, string group, string name) =>
            message.ValueKind == JsonValueKind.Object && message.TryGetProperty(group, out var values) &&
            values.ValueKind == JsonValueKind.Object && values.TryGetProperty(name, out var value) &&
            value.ValueKind == JsonValueKind.Number ? value.GetDouble() : null;
    }
}
