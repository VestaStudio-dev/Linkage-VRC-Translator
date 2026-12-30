using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using SherpaOnnx;

namespace VrcTranslator;

/// <summary>Turns text into sound. Used by one thread at a time.</summary>
public interface IVoiceEngine : IDisposable
{
    int SampleRate { get; }

    /// <param name="speed">1 is the voice's own speed, 2 is twice as fast.</param>
    /// <param name="onAudio">Receives the sound in one or more parts, and returns false to stop.</param>
    void Speak(string text, float speed, Func<float[], bool> onAudio);
}

/// <summary>A natural voice, computed on the processor.</summary>
public sealed class SherpaVoice : IVoiceEngine
{
    private readonly OfflineTts _tts;
    private readonly OfflineTtsGenerationConfig _how = new();

    /// <summary>Makes the voices as loud as the ones that come with Windows.</summary>
    private const float Boost = 1.5f;

    public int SampleRate { get; }

    /// <param name="threads">Four save a tenth of a second and cost twice as much processor time, which the game needs more.</param>
    /// <param name="steps">How often the sound is refined. With 8 or 12, speech recognition understood it no better than with 5.</param>
    public SherpaVoice(NaturalVoice voice, string language, ModelFiles models, int threads = 2, int steps = 5)
    {
        var package = voice.Model.Package;
        // The speech library ends the whole program when it is given a damaged file.
        if (!models.Verify(package)) throw new UserFacingException("文件不完整，请在设置里重新下载。");

        // Paths stay as they are: made absolute, they could contain a user name that the library cannot read.
        string At(string name) => models.Find(package.Files.First(file => file.Path.EndsWith("/" + name)));

        var config = new OfflineTtsConfig();
        config.Model.NumThreads = threads;
        config.Model.Supertonic.TtsJson = At("tts.json");
        config.Model.Supertonic.UnicodeIndexer = At("unicode_indexer.bin");
        config.Model.Supertonic.VoiceStyle = At("voice.bin");
        config.Model.Supertonic.DurationPredictor = At("duration_predictor.int8.onnx");
        config.Model.Supertonic.TextEncoder = At("text_encoder.int8.onnx");
        config.Model.Supertonic.VectorEstimator = At("vector_estimator.int8.onnx");
        config.Model.Supertonic.Vocoder = At("vocoder.int8.onnx");
        _how.Extra["lang"] = language;
        _how.NumSteps = steps;
        _how.Sid = voice.Speaker;

        _tts = new OfflineTts(config);
        // The library's own class does not notice that creating it has failed, and crashes later.
        if (HandleOf(_tts).Handle == IntPtr.Zero)
        {
            _tts.Dispose();
            throw new UserFacingException("没能启动，可能是内存不够。");
        }
        SampleRate = _tts.SampleRate;
    }

    public void Speak(string text, float speed, Func<float[], bool> onAudio)
    {
        _how.Speed = speed;
        Exception? failure = null;
        _tts.GenerateWithConfig(text, _how, (samples, count, _, _) =>
        {
            // An exception must not pass through the library's own code.
            try
            {
                var part = new float[count];
                Marshal.Copy(samples, part, 0, count);
                var boost = Math.Min(Boost, 0.95f / Math.Max(part.Length == 0 ? 0 : part.Max(MathF.Abs), 0.01f));
                for (var i = 0; i < count; i++) part[i] *= boost;
                return onAudio(part) ? 1 : 0;
            }
            catch (Exception e)
            {
                failure = e;
                return 0;
            }
        }).Dispose();
        if (failure != null) throw failure;
    }

    public void Dispose() => _tts.Dispose();

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_handle")]
    private static extern ref HandleRef HandleOf(OfflineTts tts);
}
