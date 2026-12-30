using System.Diagnostics;
using System.Net;
using System.Net.Sockets;

namespace VrcTranslator;

/// <summary>
/// Tells the player's avatar what the translator is doing, so that its lights, faces or animations can react.
/// VRChat ignores values that an avatar has no parameter for.
/// </summary>
public sealed class AvatarParameters : IDisposable
{
    private const string On = "Translator_On", Busy = "Translator_Busy", ToneNumber = "Translator_Tone";
    // The names HRtoVRChat introduced. MagicChatbox and TTS Voice Wizard use them too, so avatars made for those work as they are.
    private const string Rate = "HR", RatePercent = "HRPercent", RateConnected = "isHRConnected", RateActive = "isHRActive", Beat = "isHRBeat";
    private const string Ones = "onesHR", Tens = "tensHR", Hundreds = "hundredsHR";

    // Avatars rely on the position of each tone. Only ever add new ones at the end.
    private static readonly string[] Tones = ["natural", "cute", "flirty", "happy", "angry", "sad"];

    /// <summary>What an avatar maker has to know.</summary>
    public static IReadOnlyList<(string Name, string Type, string Meaning)> Status =>
    [
        (On, "Bool", T("翻译器开着")),
        (Busy, "Bool", T("你在说话，或者正在翻译")),
        // The space does not break, so that a number stays with its name in a narrow window.
        (ToneNumber, "Int", string.Join(T("、"), Tones.Select((id, number) => $"{number}\u00A0{T(Tone.Find(id).Name)}"))),
    ];

    public static IReadOnlyList<(string Name, string Type, string Meaning)> HeartRates =>
    [
        (Rate, "Int", T("心率")),
        (RatePercent, "Float", T("心率除以 255，从 0 到 1")),
        (RateConnected, "Bool", T("有心率可以显示")),
        (RateActive, "Bool", T("和上一个一样")),
        (Beat, "Bool", T("跟着心跳一开一关")),
        (Ones, "Int", T("心率的个位")),
        (Tens, "Int", T("心率的十位")),
        (Hundreds, "Int", T("心率的百位")),
    ];

    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);

    /// <summary>How often a headset gets everything again, since it cannot be asked whether the avatar has changed.</summary>
    public TimeSpan RepeatInterval { get; init; } = TimeSpan.FromSeconds(10);

    private readonly IPEndPoint _target;
    private readonly Socket _socket;
    private readonly AvatarWatcher _watcher;
    private readonly bool _onHeadset;
    private readonly Dictionary<string, object> _sent = [];

    public AvatarParameters(ChatboxConfig config, AvatarWatcher? watcher = null)
    {
        _target = config.Target;
        _onHeadset = config.OnHeadset;
        _socket = new(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        // Looking for the game among all programs is slow, so first see whether anybody is listening at all.
        _watcher = watcher ?? new AvatarWatcher(() => !_onHeadset && Chatbox.IsReceiving(config.Port) ? MuteWatcher.VrchatPorts() : []);
        // A freshly loaded avatar knows none of the values, and not all of them change soon.
        _watcher.Loaded += Repeat;
    }

    /// <param name="tone">Gives the id of the chosen <see cref="Tone"/>, which can change at any time.</param>
    public async Task RunAsync(Func<string> tone, HeartRate? heartRate, CancellationToken cancel)
    {
        Set(On, true);
        SetBusy(false);
        var watching = _watcher.RunAsync(cancel);
        var beating = heartRate == null ? Task.CompletedTask : BeatAsync(heartRate, cancel);
        var repeated = Stopwatch.GetTimestamp();
        try
        {
            while (true)
            {
                if (_onHeadset && Stopwatch.GetElapsedTime(repeated) >= RepeatInterval)
                {
                    Repeat();
                    repeated = Stopwatch.GetTimestamp();
                }
                Set(ToneNumber, NumberOf(tone()));
                if (heartRate != null) ShowRate(heartRate.Current ?? 0);
                await Task.Delay(Interval, cancel);
            }
        }
        finally
        {
            await Task.WhenAll(watching, beating).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    public void SetBusy(bool busy) => Set(Busy, busy);

    public static int NumberOf(string tone) => Math.Max(0, Array.IndexOf(Tones, tone));

    private void ShowRate(int beats)
    {
        Set(Rate, beats);
        Set(RatePercent, beats / 255f);
        Set(RateConnected, beats > 0);
        Set(RateActive, beats > 0);
        Set(Ones, beats % 10);
        Set(Tens, beats / 10 % 10);
        Set(Hundreds, beats / 100);
    }

    private async Task BeatAsync(HeartRate heartRate, CancellationToken cancel)
    {
        while (true)
        {
            var beats = heartRate.Current;
            var half = beats == null ? Interval : TimeSpan.FromMinutes(0.5) / beats.Value;
            Set(Beat, beats != null);
            await Task.Delay(half, cancel);
            Set(Beat, false);
            await Task.Delay(half, cancel);
        }
    }

    private void Set(string name, object value)
    {
        lock (_sent)
        {
            if (_sent.TryGetValue(name, out var before) && before.Equals(value)) return;
            _sent[name] = value;
            Send(name, value);
        }
    }

    private void Repeat()
    {
        lock (_sent)
            foreach (var (name, value) in _sent) Send(name, value);
    }

    private void Send(string name, object value)
    {
        try
        {
            _socket.SendTo(Chatbox.EncodeOsc($"/avatar/parameters/{name}", value), _target);
        }
        catch (SocketException)
        {
            // The network is briefly unavailable. Avatars are only decoration.
        }
    }

    /// <summary>Leaves the avatar as if the translator had never been there.</summary>
    public void Dispose()
    {
        lock (_sent)
            foreach (var (name, value) in _sent.ToList())
                Set(name, value switch { bool => false, int => 0, _ => 0f });
        _watcher.Dispose();
        _socket.Dispose();
    }
}
