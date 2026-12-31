using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using NAudio.CoreAudioApi;

namespace VrcTranslator;

/// <summary>
/// Reads translations aloud, with the voices built into Windows or a <see cref="NaturalVoice"/>. Played into a
/// virtual sound cable that is set as VRChat's microphone, other players can hear them.
/// </summary>
public sealed class VoiceOutput : IDisposable
{
    // SpeechVoiceSpeakFlags
    private const int Async = 1, PurgeBeforeSpeak = 2, NotXml = 16;

    /// <summary>With more than this waiting, reading everything would fall ever further behind.</summary>
    private const int MaxWaiting = 2;

    private readonly BlockingCollection<string> _texts = [];
    private readonly Thread _thread;
    private readonly TaskCompletionSource _finished = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly object _lock = new();
    private volatile bool _stopping;
    private ISpeaker? _speaker;

    private readonly Func<ISpeaker>? _natural;
    private readonly Func<ISpeaker> _windows;
    private readonly Action<string> _failed;
    private readonly Echo _echo = new();
    private readonly Func<bool> _isHeardHere;

    /// <summary>
    /// How long to wait before a natural voice that has failed gets another chance, when Windows cannot speak either.
    /// </summary>
    public TimeSpan TryAgainAfter { get; init; } = TimeSpan.FromSeconds(30);

    /// <param name="language">Code of the language that is read aloud.</param>
    /// <param name="models">Where natural voices are.</param>
    /// <param name="failed">Called with the reason when it cannot speak, or not with the voice that was chosen.</param>
    /// <param name="microphone">Current microphone setting, so automatic output picking avoids feeding back into it.</param>
    public VoiceOutput(VoiceConfig config, string language, ModelFiles models, Action<string> failed, string microphone = "")
        : this(Natural(config, language, models, microphone), () => new WindowsSpeaker(config, language, microphone), failed, () => !DeviceOutput.IsCable(config.Device, microphone)) { }

    /// <param name="natural">Preferred when there is one; the other is used when it fails.</param>
    /// <param name="isHeardHere">Whether it comes out of loudspeakers or headphones, and not only in the game.</param>
    public VoiceOutput(Func<ISpeaker>? natural, Func<ISpeaker> windows, Action<string> failed, Func<bool>? isHeardHere = null)
    {
        (_natural, _windows, _failed, _isHeardHere) = (natural, windows, failed, isHeardHere ?? (() => true));
        _thread = new Thread(Run) { IsBackground = true, Name = "Voice output" };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
    }

    private static Func<ISpeaker>? Natural(VoiceConfig config, string language, ModelFiles models, string microphone)
    {
        if (NaturalVoices.Pick(config.Name, language, models) is not { } voice) return null;
        return () => models.Has(voice.Model.Package)
            ? new NaturalSpeaker(config, voice, language, models, microphone)
            : throw new UserFacingException("还没有下载，请在设置里下载。");
    }

    /// <summary>Waits until everything was said. Nothing can be added afterwards.</summary>
    public Task FinishAsync()
    {
        _texts.CompleteAdding();
        return _finished.Task;
    }

    public void Say(string text)
    {
        if (_stopping) return;
        while (_texts.Count >= MaxWaiting && _texts.TryTake(out _)) { }
        try
        {
            _texts.Add(text);
        }
        catch (InvalidOperationException)
        {
            // It has stopped, and the reason was already reported.
        }
    }

    /// <summary>Whether the microphone has only heard what is being read aloud, which would be translated and read again.</summary>
    public bool IsEcho(Utterance heard) => _echo.IsEcho(heard.Text, heard.EndedAt) && _isHeardHere();

    public static IReadOnlyList<string> Devices()
    {
        using var devices = new MMDeviceEnumerator();
        var names = new List<string>();
        foreach (var device in devices.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
            using (device) names.Add(device.FriendlyName);
        names.Sort();
        return names;
    }

    /// <summary>Names of the installed voices that speak a language.</summary>
    public static IReadOnlyList<string> Voices(string language)
    {
        dynamic voice = CreateVoice();
        return VoicesFor((object)voice, language).Select(token => token.Name).ToList();
    }

    /// <summary>Windows' numbers for languages, without the part that tells the country.</summary>
    private static readonly Dictionary<string, int> Numbers = new()
    {
        ["ar"] = 0x01, ["zh"] = 0x04, ["zh-tw"] = 0x04, ["yue"] = 0x04, ["de"] = 0x07, ["en"] = 0x09, ["es"] = 0x0A, ["fr"] = 0x0C,
        ["it"] = 0x10, ["ja"] = 0x11, ["ko"] = 0x12, ["nl"] = 0x13, ["pl"] = 0x15, ["pt"] = 0x16, ["ru"] = 0x19, ["sv"] = 0x1D,
        ["th"] = 0x1E, ["tr"] = 0x1F, ["ur"] = 0x20, ["id"] = 0x21, ["uk"] = 0x22, ["fa"] = 0x29, ["vi"] = 0x2A, ["hi"] = 0x39,
        ["ms"] = 0x3E, ["sw"] = 0x41, ["bn"] = 0x45, ["ta"] = 0x49, ["te"] = 0x4A, ["mr"] = 0x4E, ["fil"] = 0x64,
    };

    private const int Taiwan = 0x0404, HongKong = 0x0C04, Macau = 0x1404;

    /// <param name="attribute">Windows' numbers in hexadecimal, such as "409;9".</param>
    public static bool Speaks(string attribute, string language) => attribute.Split(';').Any(part =>
        int.TryParse(part, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var number)
        && Numbers.TryGetValue(language, out var wanted) && (number & 0x3FF) == wanted
        && language switch
        {
            "yue" => number is HongKong or Macau,
            "zh-tw" => number == Taiwan,
            "zh" => number is not (Taiwan or HongKong or Macau),
            _ => true,
        });

    private void Run()
    {
        try
        {
            var natural = _natural != null;
            long? failedAt = null;
            string? complaint = null;
            // Find out at once whether it is going to work, not only when somebody has said something.
            Attempt(null);
            foreach (var text in _texts.GetConsumingEnumerable())
            {
                if (_stopping) break;
                Attempt(text);
            }

            void Attempt(string? text)
            {
                if (_stopping) return;
                if (failedAt is { } at && Stopwatch.GetElapsedTime(at) >= TryAgainAfter)
                {
                    DiscardSpeaker();
                    (natural, failedAt) = (true, null);
                }
                try
                {
                    try
                    {
                        var speaker = _speaker ?? Create(natural ? _natural! : _windows);
                        if (speaker == null || _stopping) return;
                        if (text == null) speaker.Prepare();
                        else Say(speaker, text);
                    }
                    catch (Exception e) when (natural && !_stopping && e is not SoundOutputException)
                    {
                        // Loading it takes too long to do that again for every sentence.
                        natural = false;
                        var speaker = UseWindows(e);
                        if (text != null && speaker != null && !_stopping) Say(speaker, text);
                    }
                    if (text != null) complaint = null;
                }
                catch (Exception e)
                {
                    if (_natural != null && !natural) failedAt ??= Stopwatch.GetTimestamp();
                    // Keep a loaded natural voice when only the device failed; a Windows voice binds its device once.
                    if (e is not SoundOutputException) DiscardSpeaker();
                    // The first one may tell about both voices, and the next only about the one that is still tried.
                    if (complaint?.Contains(e.Message) == true) return;
                    if (!_stopping) _failed(e.Message);
                    complaint = e.Message;
                }
            }

            void Say(ISpeaker speaker, string text)
            {
                _echo.Started(text);
                try
                {
                    speaker.Say(text);
                }
                catch
                {
                    _echo.Forget();
                    throw;
                }
                _echo.Ended();
            }
        }
        finally
        {
            // Here, because the voice may still be at work when Dispose stops waiting.
            DiscardSpeaker();
            _finished.TrySetResult();
        }
    }

    private ISpeaker? Create(Func<ISpeaker> make)
    {
        if (_stopping) return null;
        var created = make();
        lock (_lock)
        {
            if (!_stopping) return _speaker = created;
        }
        created.Stop();
        created.Dispose();
        return null;
    }

    private void DiscardSpeaker()
    {
        ISpeaker? speaker;
        lock (_lock)
        {
            speaker = _speaker;
            _speaker = null;
        }
        speaker?.Dispose();
    }

    private ISpeaker? UseWindows(Exception reason)
    {
        DiscardSpeaker();
        ISpeaker? speaker;
        try
        {
            speaker = Create(_windows);
        }
        catch (Exception e) when (e.Message != reason.Message)
        {
            throw new UserFacingException($"自然的声音用不了：{reason.Message}{e.Message}");
        }
        if (speaker != null && !_stopping)
            _failed(T($"自然的声音用不了：{reason.Message}先用 Windows 的声音念。"));
        return speaker;
    }

    /// <summary>One of the voices that come with Windows.</summary>
    private sealed class WindowsSpeaker : ISpeaker
    {
        private readonly dynamic _voice;
        private volatile bool _stopped;

        public WindowsSpeaker(VoiceConfig config, string language, string microphone = "")
        {
            dynamic voice = CreateVoice();
            var voices = VoicesFor((object)voice, language);
            if (voices.Count == 0)
                throw new UserFacingException(NaturalVoices.ModelFor(language) != null
                    ? T($"Windows 里还没有{Languages.Name(language)}的声音，念不出来。可以在设置里下载自然的声音，或者在 Windows 设置的“语音”里添加。")
                    : T($"Windows 里还没有{Languages.Name(language)}的声音，念不出来。可以在 Windows 设置的“语音”里添加。"));
            voice.Voice = (voices.Find(token => token.Name == config.Name) ?? voices[0]).Com;
            voice.Rate = Math.Clamp(config.Speed, -10, 10);
            voice.Volume = Math.Clamp(config.Volume, 0, 100);

            if (config.Device.Length == 0)
            {
                var picked = DeviceOutput.PickAutomatic(microphone)
                    ?? throw new UserFacingException("Windows 里没有可以播放声音的设备。");
                var outputs = Tokens((object)voice.GetAudioOutputs());
                var matched = outputs.Find(device => device.Id.EndsWith(picked.Id, StringComparison.OrdinalIgnoreCase))
                    ?? outputs.Find(device => device.Name == picked.Name);
                if (matched != null) voice.AudioOutput = matched.Com;
                else if (AudioDevices.IsCable(picked))
                    throw new UserFacingException($"找不到用来念译文的声音设备“{picked.Name}”。");
            }
            else if (config.Device != AudioDevices.WindowsDefault)
                // Never fall back to the speakers, where the microphone would hear it and translate it again.
                voice.AudioOutput = Tokens((object)voice.GetAudioOutputs()).Find(device => device.Name == config.Device)?.Com
                    ?? throw new UserFacingException($"找不到用来念译文的声音设备“{config.Device}”。");
            _voice = voice;
        }

        public void Say(string text)
        {
            if (_stopped) return;
            _voice.Speak(text, Async | NotXml);
            while (!(bool)_voice.WaitUntilDone(100))
                if (_stopped) _voice.Speak("", PurgeBeforeSpeak);
        }

        public void Stop() => _stopped = true;

        public void Dispose() { }
    }

    private static dynamic CreateVoice() =>
        Activator.CreateInstance(Type.GetTypeFromProgID("SAPI.SpVoice") ?? throw new UserFacingException("这台电脑的 Windows 没有语音合成功能。"))!;

    /// <summary>A voice or sound device, as Windows' speech functions describe it.</summary>
    private sealed record Token(object Com, string Id, string Name);

    private static List<Token> VoicesFor(object voice, string language) =>
        Tokens((object)((dynamic)voice).GetVoices()).FindAll(token => Speaks((string)((dynamic)token.Com).GetAttribute("Language"), language));

    private static List<Token> Tokens(object list)
    {
        dynamic tokens = list;
        var items = new List<Token>();
        for (var i = 0; i < (int)tokens.Count; i++)
        {
            object token = tokens.Item(i);
            items.Add(new Token(token, (string)((dynamic)token).Id, (string)((dynamic)token).GetDescription()));
        }
        return items;
    }

    public void Dispose()
    {
        ISpeaker? speaker;
        lock (_lock)
        {
            _stopping = true;
            speaker = _speaker;
        }
        while (_texts.TryTake(out _)) { }
        _texts.CompleteAdding();
        speaker?.Stop();
        _thread.Join(TimeSpan.FromSeconds(2));
    }
}
