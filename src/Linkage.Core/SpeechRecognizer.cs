using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading.Channels;
using SherpaOnnx;

namespace VrcTranslator;

/// <param name="EndedAt"><see cref="Stopwatch"/> timestamp of when the sentence was judged finished.</param>
/// <param name="Emotion">Id of the <see cref="Tone"/> the voice sounded like; null when neutral or unclear.</param>
/// <param name="Language">Code of the language that was heard, such as "en".</param>
/// <param name="Speaker">Who it was, when speakers are being told apart.</param>
public sealed record Utterance(
    string Text, long EndedAt, TimeSpan RecognitionTime, string? Emotion = null, string? Language = null,
    bool IsMusic = false, Speaker? Speaker = null);

/// <summary>
/// Cuts live audio into sentences and recognizes them on the CPU. Everything runs on one worker,
/// so results always come out in the order they were spoken.
/// </summary>
public sealed class SpeechRecognizer : IDisposable
{
    private const int VadWindow = 512;

    /// <summary>Audio kept from before speech is detected, because detection lags the first syllable.</summary>
    private const int LeadIn = IAudioSource.SampleRate / 2;

    /// <summary>A pause this long, in seconds, is probably the end of a sentence but not certainly.</summary>
    private const float LikelyEnd = 0.15f;

    /// <summary>After a question people wait for the answer, so a pause this long, in seconds, is certainly its end.</summary>
    private const float QuestionEnd = 0.3f;

    /// <summary>Speech without any pause is cut after this many times <see cref="SpeechConfig.MaxSpeech"/>.</summary>
    private const float LongestSpeech = 1.5f;

    /// <summary>When recognition takes longer than this, doing it for display as well would delay the real result.</summary>
    private static readonly TimeSpan FastEnough = TimeSpan.FromMilliseconds(250);

    /// <summary>Audio that had to wait longer than this is skipped, because the conversation has moved on.</summary>
    public TimeSpan MaxDelay { get; init; } = TimeSpan.FromSeconds(12);

    /// <summary>More pieces of audio than this are waiting only when recognition cannot keep up.</summary>
    private const int Behind = 5;

    private readonly SpeechConfig _config;
    private readonly OfflineRecognizer _recognizer;
    private readonly VoiceActivityDetector _vad;
    private readonly VoiceActivityDetector _pauses;
    private readonly List<float> _unfinished = [];
    private readonly Channel<(float[] Samples, long ArrivedAt)> _audio = Channel.CreateUnbounded<(float[], long)>();
    private readonly SpeakerIdentifier? _speakers;
    private readonly string? _language;
    private Decoded? _likely;
    private int _sinceLikely;
    private TimeSpan _lastDecode;

    private sealed record Decoded(string Text, string? Emotion, string? Language, bool IsMusic)
    {
        public bool IsQuestion => Text.Length > 0 && Text[^1] is '?' or '？' or '؟';
    }

    /// <summary>Asked before each unfinished sentence is recognized for display.</summary>
    public Func<bool> WantsPartials { get; set; } = () => true;

    public event Action? SpeechStarted;
    public event Action<string>? PartialRecognized;

    /// <summary>
    /// The speaker paused and the sentence is probably complete. Followed by <see cref="Recognized"/>, nearly
    /// always with exactly this text, or by <see cref="Resumed"/> if they went on talking.
    /// </summary>
    public event Action<string>? Paused;
    public event Action? Resumed;

    public event Action<Utterance>? Recognized;

    /// <summary>Raised when something that sounded like speech contained no words.</summary>
    public event Action? NothingRecognized;

    /// <summary>Raised when this PC is too slow or too busy and something had to be skipped.</summary>
    public event Action? FellBehind;

    /// <param name="language">Code of the spoken language, or <see cref="Languages.Any"/>.</param>
    /// <param name="package">The model to use, which has to be downloaded already.</param>
    /// <param name="speakers">Set to find out who said each sentence.</param>
    public SpeechRecognizer(SpeechConfig config, string language, ModelPackage package, ModelFiles models, SpeakerIdentifier? speakers = null)
    {
        _config = config;
        _speakers = speakers;
        if (!models.Verify(package)) throw new UserFacingException("语音模型不完整，需要重新下载。");

        var recognizer = new OfflineRecognizerConfig();
        if (package == ModelFiles.Fast)
        {
            recognizer.ModelConfig.SenseVoice.Model = models.SenseVoice;
            // Fixing the language avoids short words being recognized as another language.
            recognizer.ModelConfig.SenseVoice.Language = language;
            recognizer.ModelConfig.SenseVoice.UseInverseTextNormalization = 1;
            recognizer.ModelConfig.Tokens = models.SenseVoiceTokens;
        }
        else
        {
            recognizer.ModelConfig.Qwen3Asr.ConvFrontend = models.Qwen("conv_frontend.onnx");
            recognizer.ModelConfig.Qwen3Asr.Encoder = models.Qwen("encoder.int8.onnx");
            recognizer.ModelConfig.Qwen3Asr.Decoder = models.Qwen("decoder.int8.onnx");
            recognizer.ModelConfig.Qwen3Asr.Tokenizer = models.Qwen("tokenizer");
            // Hindi and similar scripts need several tokens for each word, and the usual limit cuts long sentences off.
            recognizer.ModelConfig.Qwen3Asr.MaxNewTokens = 256;
            _language = language == Languages.Any ? null : Languages.EnglishName(language);
        }
        recognizer.ModelConfig.NumThreads = config.Threads;
        _recognizer = new OfflineRecognizer(recognizer);

        _vad = CreateVad(config.MinSilence);
        _pauses = CreateVad(LikelyEnd);

        // The first inference is several times slower; do it before the user speaks.
        Decode(new float[IAudioSource.SampleRate]);

        VoiceActivityDetector CreateVad(float minSilence)
        {
            var vad = new VadModelConfig();
            vad.SileroVad.Model = models.VoiceActivity;
            vad.SileroVad.Threshold = config.VadThreshold;
            vad.SileroVad.MinSilenceDuration = minSilence;
            vad.SileroVad.MinSpeechDuration = 0.1f;
            vad.SileroVad.MaxSpeechDuration = config.MaxSpeech;
            vad.SileroVad.WindowSize = VadWindow;
            vad.SampleRate = IAudioSource.SampleRate;
            return new VoiceActivityDetector(vad, bufferSizeInSeconds: 60);
        }
    }

    public void AddAudio(float[] samples) => _audio.Writer.TryWrite((samples, Stopwatch.GetTimestamp()));

    /// <summary>Signals that no more audio is coming; <see cref="RunAsync"/> then finishes what is left.</summary>
    public void Complete() => _audio.Writer.TryComplete();

    public Task RunAsync(CancellationToken cancel) => Task.Run(async () =>
    {
        var speaking = false;
        var sincePartial = Stopwatch.StartNew();

        await foreach (var (samples, arrivedAt) in _audio.Reader.ReadAllAsync(cancel))
        {
            // Otherwise everything that is still waiting would be worked through first.
            cancel.ThrowIfCancellationRequested();
            if (Stopwatch.GetElapsedTime(arrivedAt) > MaxDelay)
            {
                CatchUp();
                speaking = false;
                continue;
            }

            _vad.AcceptWaveform(samples);
            _pauses.AcceptWaveform(samples);
            _unfinished.AddRange(samples);

            var detected = _vad.IsSpeechDetected();
            if (detected && !speaking)
            {
                SpeechStarted?.Invoke();
                sincePartial.Restart();
            }
            speaking = detected;

            _sinceLikely += samples.Length;
            FollowPauses(speaking);
            if (_likely is { IsQuestion: true } && _sinceLikely >= (QuestionEnd - LikelyEnd) * IAudioSource.SampleRate)
                End(arrivedAt);
            // Where several people talk at once there is never a pause, and nobody wants to wait for one.
            if (speaking && _unfinished.Count > LongestSpeech * _config.MaxSpeech * IAudioSource.SampleRate) End(arrivedAt);
            EmitFinished(arrivedAt);
            if (!speaking && _unfinished.Count > LeadIn) _unfinished.RemoveRange(0, _unfinished.Count - LeadIn);

            // Partials are only for display, so skip them whenever audio is waiting.
            if (speaking && _likely == null && _config.PartialIntervalMs > 0 && _audio.Reader.Count == 0 &&
                sincePartial.ElapsedMilliseconds >= _config.PartialIntervalMs && _lastDecode < FastEnough && WantsPartials())
            {
                var text = Decode(_unfinished.ToArray()).Text;
                if (HasWords(text)) PartialRecognized?.Invoke(text);
                sincePartial.Restart();
            }
        }

        _vad.Flush();
        EmitFinished(Stopwatch.GetTimestamp());

        void End(long arrivedAt)
        {
            _vad.Flush();
            EmitFinished(arrivedAt);
            _vad.Reset();
            _pauses.Reset();
            speaking = false;
        }
    }, cancel);

    /// <summary>Forgets the sentence it is in and all waiting audio except the newest.</summary>
    private void CatchUp()
    {
        while (_audio.Reader.TryPeek(out var next) && Stopwatch.GetElapsedTime(next.ArrivedAt) > TimeSpan.FromSeconds(1)) _audio.Reader.TryRead(out _);
        _vad.Reset();
        _pauses.Reset();
        _unfinished.Clear();
        if (_likely != null) Resumed?.Invoke();
        _likely = null;
        NothingRecognized?.Invoke();
        FellBehind?.Invoke();
    }

    private void FollowPauses(bool speaking)
    {
        var paused = false;
        while (!_pauses.IsEmpty())
        {
            _pauses.Pop();
            paused = true;
        }

        if (_likely != null && _pauses.IsSpeechDetected())
        {
            _likely = null;
            Resumed?.Invoke();
        }
        if (!paused || !speaking || !_config.PrepareEarly || _pauses.IsSpeechDetected()) return;
        // The pause is already in the past, and the waiting audio may well show that they went on talking.
        if (_audio.Reader.Count > Behind) return;

        var heard = Decode(_unfinished.ToArray());
        if (!HasWords(heard.Text)) return;
        (_likely, _sinceLikely) = (heard, 0);
        PartialRecognized?.Invoke(heard.Text);
        Paused?.Invoke(heard.Text);
    }

    private void EmitFinished(long endedAt)
    {
        while (!_vad.IsEmpty())
        {
            var segment = _vad.Front();
            _vad.Pop();
            _unfinished.Clear();

            // If nothing was said since the pause, what was heard then is the whole sentence. A word too short to
            // be noticed by itself still makes the sentence end later.
            var usual = (_config.MinSilence - LikelyEnd + 0.15f) * IAudioSource.SampleRate;
            var heard = _likely != null && _sinceLikely <= usual ? _likely : Decode(segment.Samples);
            _likely = null;
            if (HasWords(heard.Text))
                Recognized?.Invoke(new Utterance(heard.Text, endedAt, Stopwatch.GetElapsedTime(endedAt),
                    heard.Emotion, heard.Language, heard.IsMusic, _speakers?.Identify(segment.Samples, heard.IsMusic)));
            else NothingRecognized?.Invoke();
        }
    }

    private Decoded Decode(float[] samples)
    {
        var started = Stopwatch.GetTimestamp();
        using var stream = _recognizer.CreateStream();
        if (_language != null) stream.SetOption("language", _language);
        stream.AcceptWaveform(IAudioSource.SampleRate, samples);
        _recognizer.Decode(stream);
        _lastDecode = Stopwatch.GetElapsedTime(started);
        var text = stream.Result.Text.Trim();
        var (language, emotion, sound) = ReadTags(stream);
        return new Decoded(text, emotion, language, sound == "BGM");
    }

    private static bool HasWords(string text) => text.Any(char.IsLetterOrDigit);

    /// <summary>The model also judges language, mood and kind of sound, which the library's C# classes leave out.</summary>
    private static (string? Language, string? Emotion, string? Sound) ReadTags(OfflineStream stream)
    {
        var result = SherpaOnnxGetOfflineStreamResult(stream.Handle);
        if (result == IntPtr.Zero) return default;
        try
        {
            var head = Marshal.PtrToStructure<ResultHead>(result);
            var emotion = Read(head.Emotion)?.ToUpperInvariant() switch
            {
                "HAPPY" => "happy",
                "SAD" => "sad",
                "ANGRY" => "angry",
                _ => null,
            };
            return (Read(head.Language), emotion, Read(head.Sound));
        }
        finally
        {
            SherpaOnnxDestroyOfflineRecognizerResult(result);
        }

        // Tags look like <|en|>.
        static string? Read(IntPtr tag) => Marshal.PtrToStringUTF8(tag)?.Trim('<', '|', '>');
    }

    /// <summary>The first fields of SherpaOnnxOfflineRecognizerResult in sherpa-onnx's c-api.h.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct ResultHead
    {
        public IntPtr Text, Timestamps;
        public int Count;
        public IntPtr Tokens, TokensArray, Json, Language, Emotion, Sound;
    }

    [DllImport("sherpa-onnx-c-api")] private static extern IntPtr SherpaOnnxGetOfflineStreamResult(IntPtr stream);
    [DllImport("sherpa-onnx-c-api")] private static extern void SherpaOnnxDestroyOfflineRecognizerResult(IntPtr result);

    public void Dispose()
    {
        _vad.Dispose();
        _pauses.Dispose();
        _recognizer.Dispose();
    }
}
