namespace VrcTranslator;

/// <summary>Says one text after another. All of it happens on the calling thread, except <see cref="Stop"/>.</summary>
public interface ISpeaker : IDisposable
{
    /// <summary>Does ahead of time what would delay the first text.</summary>
    void Prepare() { }

    /// <summary>Returns when the text was heard, or soon after <see cref="Stop"/>.</summary>
    void Say(string text);

    /// <summary>Goes silent for good. May be called from any thread.</summary>
    void Stop();
}

/// <summary>Speaks with a natural voice.</summary>
public sealed class NaturalSpeaker(VoiceConfig config, string language, Func<IVoiceEngine> load, Func<int, ISoundOutput> open) : ISpeaker
{
    /// <summary>Between sentences, in seconds.</summary>
    private const float Pause = 0.15f;

    private readonly object _lock = new();
    private IVoiceEngine? _engine;
    private ISoundOutput? _output;
    private volatile bool _stopped;

    public NaturalSpeaker(VoiceConfig config, NaturalVoice voice, string language, ModelFiles models, string microphone = "")
        : this(config, language, () => new SherpaVoice(voice, language, models), rate => new DeviceOutput(config.Device, rate, microphone)) { }

    /// <summary>
    /// The same scale that Windows' voices use, where 10 more is three times as fast. The usual 1 is the voice's own
    /// speed here, because it gets less clear when it hurries.
    /// </summary>
    private float Speed => MathF.Pow(3, (Math.Clamp(config.Speed, -10, 10) - 1) / 10f);

    public void Prepare()
    {
        if (!_stopped) _engine ??= load();
    }

    public void Say(string text)
    {
        var parts = SpokenText.Split(text, language);
        if (parts.Count == 0 || _stopped) return;
        _engine ??= load();
        if (_stopped) return;

        // Opened anew for every text, because devices come and go, and an open one keeps the PC busy.
        using var output = OnDevice(() => open(_engine.SampleRate));
        lock (_lock)
        {
            if (_stopped) return;
            _output = output;
        }
        try
        {
            var first = true;
            foreach (var part in parts)
            {
                if (_stopped) return;
                if (!first) OnDevice(() => output.Add(new float[(int)(Pause * _engine.SampleRate)]));
                first = false;
                _engine.Speak(part, Speed, samples =>
                {
                    if (_stopped) return false;
                    var louder = Louder(samples);
                    OnDevice(() => output.Add(louder));
                    return true;
                });
            }
            if (!_stopped) OnDevice(output.Finish);
        }
        finally
        {
            lock (_lock) _output = null;
        }
    }

    private static T OnDevice<T>(Func<T> call)
    {
        try { return call(); }
        catch (Exception e) when (e is not SoundOutputException) { throw new SoundOutputException(e); }
    }

    private static void OnDevice(Action call)
    {
        try { call(); }
        catch (Exception e) when (e is not SoundOutputException) { throw new SoundOutputException(e); }
    }

    private float[] Louder(float[] samples)
    {
        var volume = Math.Clamp(config.Volume, 0, 100) / 100f;
        for (var i = 0; i < samples.Length; i++) samples[i] *= volume;
        return samples;
    }

    public void Stop()
    {
        ISoundOutput? output;
        lock (_lock)
        {
            _stopped = true;
            output = _output;
        }
        output?.Stop();
    }

    public void Dispose()
    {
        _engine?.Dispose();
        _engine = null;
    }
}
