using System.Diagnostics;
using System.Runtime.InteropServices;
using NAudio;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace VrcTranslator;

/// <summary>Produces 16 kHz mono samples in [-1, 1].</summary>
public interface IAudioSource
{
    const int SampleRate = 16000;

    /// <summary>Delivers audio to <paramref name="onAudio"/> until the source ends or is cancelled.</summary>
    Task RunAsync(Action<float[]> onAudio, CancellationToken cancel);
}

/// <param name="Number">WaveIn device number, or -1 for Windows' default.</param>
/// <param name="Id">Device id to watch for changes, or null when a fixed device was named.</param>
/// <param name="Label">What is shown to the player once audio arrives.</param>
internal sealed record PickedMicrophone(int Number, string? Id, string Label);

/// <summary>
/// Records the microphone and recovers by itself: headsets drop off and reconnect all the time, and in VR
/// nobody is there to restart the program.
/// </summary>
public sealed class MicrophoneSource(string nameFilter) : IAudioSource
{
    private static readonly TimeSpan OpeningLimit = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan GapLimit = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(2);

    /// <summary>Replaces <see cref="AudioDevices.Read"/> in tests.</summary>
    public Func<(IReadOnlyList<SoundDevice> Devices, string? Usual, string? Calls)>? ReadDevices { get; init; }

    /// <summary>Replaces <see cref="AudioDevices.PickMicrophone"/> in tests.</summary>
    public Func<IReadOnlyList<SoundDevice>, string?, string?, SoundDevice?> PickDevice { get; init; } = AudioDevices.PickMicrophone;

    /// <summary>Replaces <see cref="AudioDevices.RecordingNumber"/> in tests.</summary>
    public Func<string, int?> FindNumber { get; init; } = AudioDevices.RecordingNumber;

    /// <summary>Replaces <see cref="AudioDevices.AreMicrophonesForbidden"/> in tests.</summary>
    public Func<bool> IsForbidden { get; init; } = AudioDevices.AreMicrophonesForbidden;

    public event Action<string>? Connected;
    public event Action<string>? Lost;

    /// <summary>Raised once when the microphone works but delivers no sound at all, as when it is muted.</summary>
    public event Action? Silent;

    private bool IsAutomatic => nameFilter.Length == 0;

    public static IEnumerable<string> ListNames() =>
        Enumerable.Range(0, WaveInEvent.DeviceCount).Select(i => WaveInEvent.GetCapabilities(i).ProductName);

    /// <summary>
    /// Microphones with a readable name. The API used for recording cuts names off after 31 characters;
    /// the full one comes from elsewhere and is only for display.
    /// </summary>
    public static IReadOnlyList<(string Name, string FullName)> List()
    {
        using var devices = new MMDeviceEnumerator();
        var full = new List<string>();
        foreach (var device in devices.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active))
            using (device) full.Add(device.FriendlyName);
        return ListNames().Select(name =>
            (name, full.Find(f => f.StartsWith(name, StringComparison.Ordinal)) ?? name)).ToList();
    }

    public async Task RunAsync(Action<float[]> onAudio, CancellationToken cancel)
    {
        var reportedLoss = false;
        while (!cancel.IsCancellationRequested)
        {
            string reason;
            try
            {
                if (await RecordAsync(onAudio, () => reportedLoss = false, cancel)) continue;
                reason = T("录音停止了");
            }
            catch (Exception e) when (!cancel.IsCancellationRequested)
            {
                reason = Explain(e);
            }
            if (cancel.IsCancellationRequested) return;

            if (!reportedLoss) Lost?.Invoke(reason);
            reportedLoss = true;
            await Task.Delay(RetryDelay, cancel).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    internal string Explain(Exception problem) => problem is not MmException failure ? problem.Message
        : IsForbidden() ? Forbidden().Message
        : failure.Result == MmResult.AlreadyAllocated ? T("它正被别的程序独占")
        : problem.Message;

    internal static UserFacingException Forbidden() =>
        new UserFacingException("Windows 不让桌面应用用麦克风，要在 Windows 设置的“隐私和安全性 > 麦克风”里打开");

    /// <summary>Picks which microphone to open right now, without opening any audio device.</summary>
    internal PickedMicrophone Pick()
    {
        if (IsAutomatic)
        {
            var (devices, usual, calls) = ReadCapture();
            var picked = PickDevice(devices, usual, calls) ?? throw new UserFacingException("Windows 里没有可用的麦克风");
            return new PickedMicrophone(FindNumber(picked.Id) ?? -1, picked.Id, T($"{picked.Name}，自动选的"));
        }
        if (nameFilter == AudioDevices.WindowsDefault)
        {
            var (id, name) = ReadUsual() ?? throw new UserFacingException("Windows 里没有可用的麦克风");
            return new PickedMicrophone(-1, id, T($"{name}，Windows 默认"));
        }
        if (ReadDevices != null)
        {
            var matched = ReadDevices().Devices.FirstOrDefault(d => d.Name.Contains(nameFilter, StringComparison.OrdinalIgnoreCase));
            if (matched != null && FindNumber(matched.Id) is { } found) return new PickedMicrophone(found, null, matched.Name);
            throw new UserFacingException($"找不到名字包含“{nameFilter}”的麦克风");
        }
        // Look the device up every time, because its number changes when devices come and go.
        var device = ListNames().ToList().FindIndex(n => n.Contains(nameFilter, StringComparison.OrdinalIgnoreCase));
        if (device >= 0) return new PickedMicrophone(device, null, WaveInEvent.GetCapabilities(device).ProductName);
        var full = AudioDevices.Read(DataFlow.Capture).Devices.FirstOrDefault(d => d.Name.Contains(nameFilter, StringComparison.OrdinalIgnoreCase));
        if (full != null && FindNumber(full.Id) is { } number) return new PickedMicrophone(number, null, full.Name);
        throw new UserFacingException($"找不到名字包含“{nameFilter}”的麦克风");
    }

    /// <summary>Returns the device id that would be picked now, or null if reading failed or nothing is there.</summary>
    internal string? CurrentPickId()
    {
        try
        {
            if (IsAutomatic)
            {
                var (devices, usual, calls) = ReadCapture();
                return PickDevice(devices, usual, calls)?.Id;
            }
            return nameFilter == AudioDevices.WindowsDefault ? ReadUsual()?.Id : null;
        }
        catch (Exception e) when (e is COMException or InvalidOperationException)
        {
            return null;
        }
    }

    internal PickWatch Watch(string currentId) => new(currentId, immediate: !IsAutomatic);

    /// <returns>Whether another microphone should be used now, as when a headset is turned on or VRChat starts.</returns>
    private async Task<bool> RecordAsync(Action<float[]> onAudio, Action onConnected, CancellationToken cancel)
    {
        var picked = await Task.Run(Pick, cancel);
        using var capture = new WaveInEvent
        {
            DeviceNumber = picked.Number,
            WaveFormat = new WaveFormat(IAudioSource.SampleRate, 16, 1),
            BufferMilliseconds = 50,
        };
        var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var lastAudio = Stopwatch.GetTimestamp();
        var connected = false;
        var isForbidden = IsForbidden();
        var silence = new SilenceAlarm(TimeSpan.FromMinutes(1));

        capture.DataAvailable += (_, e) =>
        {
            Volatile.Write(ref lastAudio, Stopwatch.GetTimestamp());
            var samples = new float[e.BytesRecorded / 2];
            for (var i = 0; i < samples.Length; i++) samples[i] = BitConverter.ToInt16(e.Buffer, i * 2) / 32768f;
            if (!connected && samples.Length > 0 && !(isForbidden && samples.All(sample => sample == 0)))
            {
                connected = true;
                // This thread only copies audio. Being held up by the game would lose or reorder some of it.
                Thread.CurrentThread.Priority = ThreadPriority.AboveNormal;
                onConnected();
                Connected?.Invoke(picked.Label);
            }
            onAudio(samples);
            if (silence.IsDue(samples)) Silent?.Invoke();
        };
        capture.RecordingStopped += (_, e) =>
        {
            if (e.Exception != null) stopped.TrySetException(e.Exception);
            else stopped.TrySetResult();
        };

        capture.StartRecording();
        var opened = Stopwatch.GetTimestamp();
        Volatile.Write(ref lastAudio, opened);
        var watch = picked.Id != null ? Watch(picked.Id) : null;
        // Automatic picking enumerates game sessions (~50 ms), so check every 10 s instead of 2 s.
        var lookEvery = IsAutomatic ? 20 : 4;
        for (var look = 1; !cancel.IsCancellationRequested; look++)
        {
            if (await Task.WhenAny(stopped.Task, Task.Delay(500, cancel)) == stopped.Task)
            {
                await stopped.Task;
                return false;
            }
            if (watch != null && look % lookEvery == 0 && watch.ShouldSwitch(await Task.Run(CurrentPickId, cancel)))
                return true;
            if (isForbidden && !connected && Stopwatch.GetElapsedTime(opened) > GapLimit) throw Forbidden();
            // Some drivers go quiet when unplugged instead of reporting an error.
            if (Stopwatch.GetElapsedTime(Volatile.Read(ref lastAudio)) > (connected ? GapLimit : OpeningLimit))
                throw new UserFacingException("麦克风没有声音数据了");
        }
        return false;
    }

    private (IReadOnlyList<SoundDevice> Devices, string? Usual, string? Calls) ReadCapture() =>
        ReadDevices != null ? ReadDevices() : AudioDevices.Read(DataFlow.Capture);

    private (string Id, string Name)? ReadUsual()
    {
        if (ReadDevices != null)
        {
            var (devices, usual, _) = ReadDevices();
            return devices.FirstOrDefault(d => d.Id == usual) is { } found ? (found.Id, found.Name) : null;
        }
        return Default();
    }

    private static (string Id, string Name)? Default()
    {
        using var devices = new MMDeviceEnumerator();
        if (!devices.HasDefaultAudioEndpoint(DataFlow.Capture, Role.Console)) return null;
        using var device = devices.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Console);
        return (device.ID, device.FriendlyName);
    }
}

/// <summary>Decides whether to switch to another microphone. Automatic picking waits for two looks in a row to agree.</summary>
internal sealed class PickWatch(string currentId, bool immediate)
{
    private string? _candidate;

    public bool ShouldSwitch(string? nextId)
    {
        if (nextId == null || nextId == currentId)
        {
            _candidate = null;
            return false;
        }
        if (immediate || nextId == _candidate) return true;
        _candidate = nextId;
        return false;
    }
}

/// <summary>Notices a microphone that delivers perfect silence, which a real, unmuted one hardly ever does.</summary>
public sealed class SilenceAlarm(TimeSpan limit)
{
    private long _silentSamples;
    private bool _raised;

    /// <summary>True exactly once: when the limit is first reached.</summary>
    public bool IsDue(ReadOnlySpan<float> samples)
    {
        _silentSamples = samples.ContainsAnyExcept(0f) ? 0 : _silentSamples + samples.Length;
        if (_raised || _silentSamples < limit.TotalSeconds * IAudioSource.SampleRate) return false;
        return _raised = true;
    }
}

/// <summary>Plays a WAV file through the pipeline at real speed, so timings match live use.</summary>
public sealed class WavFileSource(string path) : IAudioSource
{
    private const int ChunkSamples = IAudioSource.SampleRate * 30 / 1000;

    public async Task RunAsync(Action<float[]> onAudio, CancellationToken cancel)
    {
        using var reader = new WaveFileReader(path);
        var samples = reader.ToSampleProvider();
        ISampleProvider mono = samples.WaveFormat.Channels == 2 ? new StereoToMonoSampleProvider(samples) : samples;
        var resampled = new WdlResamplingSampleProvider(mono, IAudioSource.SampleRate);

        var clock = Stopwatch.StartNew();
        long sent = 0;
        var buffer = new float[ChunkSamples];
        int read;
        while ((read = resampled.Read(buffer, 0, buffer.Length)) > 0)
        {
            onAudio(buffer[..read]);
            sent += read;
            var ahead = sent * 1000 / IAudioSource.SampleRate - clock.ElapsedMilliseconds;
            if (ahead > 0) await Task.Delay((int)ahead, cancel);
        }
    }
}
