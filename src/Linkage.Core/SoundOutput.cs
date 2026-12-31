using System.Collections.Concurrent;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace VrcTranslator;

/// <summary>Plays sound that arrives in parts. Used for one text and then disposed.</summary>
public interface ISoundOutput : IDisposable
{
    /// <summary>Returns at once; the sound follows what is already waiting.</summary>
    void Add(float[] samples);

    /// <summary>Waits until everything was heard or <see cref="Stop"/> was called.</summary>
    void Finish();

    /// <summary>Goes silent. May be called from any thread.</summary>
    void Stop();
}

/// <summary>The sound device failed, not the voice itself.</summary>
public sealed class SoundOutputException(Exception inner) : Exception(inner.Message, inner);

public sealed class DeviceOutput : ISoundOutput
{
    private const int LatencyMs = 100;

    private readonly SoundQueue _sound;
    private readonly ManualResetEventSlim _ended = new();
    private readonly MMDevice _device;
    private readonly WasapiOut _output;
    private bool _started;
    private Exception? _failure;

    /// <param name="device">Empty picks a virtual cable automatically, <see cref="AudioDevices.WindowsDefault"/> uses Windows' default, anything else is a full device name.</param>
    /// <param name="microphone">Current microphone setting, so automatic picking never plays into a cable that feeds back into it.</param>
    public DeviceOutput(string device, int sampleRate, string microphone = "")
    {
        _sound = new SoundQueue(sampleRate);
        MMDevice? found = null;
        WasapiOut? output = null;
        try
        {
            found = Find(device, microphone);
            output = new WasapiOut(found, AudioClientShareMode.Shared, useEventSync: true, LatencyMs);
            output.PlaybackStopped += (_, e) =>
            {
                _failure = e.Exception;
                _ended.Set();
            };
            // Windows converts to whatever the device uses.
            output.Init(_sound);
            (_device, _output) = (found, output);
        }
        catch
        {
            output?.Dispose();
            found?.Dispose();
            _ended.Dispose();
            throw;
        }
    }

    /// <summary>Whether what is played goes into the game through a virtual cable, where the microphone cannot hear it.</summary>
    /// <param name="device">As for the constructor.</param>
    public static bool IsCable(string device, string microphone = "")
    {
        if (device.Length == 0) return PickAutomatic(microphone) is { } picked && AudioDevices.IsCable(picked);
        var (outputs, usual, _) = AudioDevices.Read(DataFlow.Render);
        return outputs.FirstOrDefault(output => device == AudioDevices.WindowsDefault ? output.Id == usual : output.Name == device) is { } found
            && AudioDevices.IsCable(found);
    }

    /// <summary>Picks the output device for reading aloud automatically, never looping back into the microphone in use.</summary>
    public static SoundDevice? PickAutomatic(string microphone = "")
    {
        var (outputs, usualOutput, _) = AudioDevices.Read(DataFlow.Render);
        var (microphones, usualMic, callsMic) = AudioDevices.Read(DataFlow.Capture);
        return PickAutomatic(outputs, usualOutput, microphones, usualMic, callsMic, microphone);
    }

    /// <summary>Picks the output device for reading aloud from already read device lists.</summary>
    public static SoundDevice? PickAutomatic(
        IReadOnlyList<SoundDevice> outputs, string? usualOutput,
        IReadOnlyList<SoundDevice> microphones, string? usualMic, string? callsMic,
        string microphone = "")
    {
        var active = ActiveMicrophone(microphones, usualMic, callsMic, microphone);
        var safe = outputs.Where(output => !FeedsBack(output, active)).ToList();
        return AudioDevices.PickCable(safe, microphones) ?? safe.Find(output => output.Id == usualOutput);
    }

    private static SoundDevice? ActiveMicrophone(
        IReadOnlyList<SoundDevice> microphones, string? usual, string? calls, string filter) =>
        filter.Length == 0 ? AudioDevices.PickMicrophone(microphones, usual, calls)
        : filter == AudioDevices.WindowsDefault ? microphones.FirstOrDefault(device => device.Id == usual)
        : microphones.FirstOrDefault(device => device.Name.Contains(filter, StringComparison.OrdinalIgnoreCase));

    /// <summary>Only a virtual cable routes its output directly back into the capture device of the same adapter.</summary>
    private static bool FeedsBack(SoundDevice output, SoundDevice? microphone) =>
        microphone != null && AudioDevices.IsCable(output) && output.Adapter == microphone.Adapter;

    private static MMDevice Find(string name, string microphone)
    {
        using var devices = new MMDeviceEnumerator();
        if (name == AudioDevices.WindowsDefault)
            return devices.HasDefaultAudioEndpoint(DataFlow.Render, Role.Console)
                ? devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Console)
                : throw new UserFacingException("Windows 里没有可以播放声音的设备。");
        if (name.Length == 0)
        {
            var picked = PickAutomatic(microphone) ?? throw new UserFacingException("Windows 里没有可以播放声音的设备。");
            return FindBy(devices, device => device.ID == picked.Id)
                ?? throw new UserFacingException("Windows 里没有可以播放声音的设备。");
        }
        // Never fall back to the speakers, where the microphone would hear it and translate it again.
        return FindBy(devices, device => device.FriendlyName == name)
            ?? throw new UserFacingException($"找不到用来念译文的声音设备“{name}”。");
    }

    private static MMDevice? FindBy(MMDeviceEnumerator devices, Func<MMDevice, bool> match)
    {
        MMDevice? found = null;
        foreach (var device in devices.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
        {
            if (found == null && match(device)) found = device;
            else device.Dispose();
        }
        return found;
    }

    public void Add(float[] samples)
    {
        _sound.Add(samples);
        if (_started) return;
        _started = true;
        _output.Play();
    }

    public void Finish()
    {
        // The device stops a little before the end of what it was given.
        _sound.Add(new float[_sound.WaveFormat.SampleRate * LatencyMs / 1000]);
        _sound.Complete();
        if (_started) _ended.Wait();
        if (_failure != null) throw _failure;
    }

    public void Stop() => _sound.Stop();

    public void Dispose()
    {
        _sound.Stop();
        _output.Dispose();
        _device.Dispose();
        _ended.Dispose();
    }
}

/// <summary>Sound on its way to a device. One thread adds to it, another one reads.</summary>
public sealed class SoundQueue(int sampleRate) : ISampleProvider
{
    private readonly ConcurrentQueue<float[]> _waiting = new();
    private float[] _current = [];
    private int _position;
    private volatile bool _complete, _stopped;

    public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, 1);

    public void Add(float[] samples) => _waiting.Enqueue(samples);

    /// <summary>Nothing is added any more.</summary>
    public void Complete() => _complete = true;

    /// <summary>The rest is not wanted any more.</summary>
    public void Stop() => _stopped = true;

    /// <summary>Gives silence while the voice is not ready yet, and nothing, which ends the playback, after the end.</summary>
    public int Read(float[] buffer, int offset, int count)
    {
        var filled = 0;
        while (filled < count && !_stopped)
        {
            if (_position == _current.Length)
            {
                // Read this before looking at what is waiting, or the last part could be missed.
                var complete = _complete;
                if (_waiting.TryDequeue(out var next)) (_current, _position) = (next, 0);
                else if (complete) return filled;
                else
                {
                    for (; filled < count; filled++) buffer[offset + filled] = 0;
                    return count;
                }
                continue;
            }
            // One by one: NAudio passes a byte[] disguised as float[], which Array.Copy and Array.Clear do not treat as numbers.
            while (filled < count && _position < _current.Length) buffer[offset + filled++] = _current[_position++];
        }
        return _stopped ? 0 : filled;
    }
}
