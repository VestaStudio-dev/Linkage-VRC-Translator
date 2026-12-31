using System.Numerics.Tensors;
using SherpaOnnx;

namespace VrcTranslator;

/// <summary>Tells voices apart and numbers people in the order they are first heard.</summary>
public sealed class SpeakerIdentifier(string model) : IDisposable
{
    /// <summary>As loud as somebody nearby. Someone far away or turned down would otherwise sound like somebody else.</summary>
    private const float Loudness = 0.08f;

    /// <summary>More does not make it any clearer whose voice it is, and only takes longer.</summary>
    private const int Enough = 6 * IAudioSource.SampleRate;

    private readonly SpeakerEmbeddingExtractor _extractor =
        new(new SpeakerEmbeddingExtractorConfig { Model = model, NumThreads = 2 });

    public Voices Voices { get; } = new();

    /// <param name="hasMusic">Whether there is music in it, which leaves only voices that are known already.</param>
    /// <returns>Null when there is too little to tell.</returns>
    public Speaker? Identify(float[] samples, bool hasMusic = false)
    {
        using var stream = _extractor.CreateStream();
        stream.AcceptWaveform(IAudioSource.SampleRate, SameLoudness(Middle(samples)));
        stream.InputFinished();
        if (!_extractor.IsReady(stream)) return null;
        var seconds = samples.Length / (float)IAudioSource.SampleRate;
        return hasMusic ? Voices.AddIfKnown(_extractor.Compute(stream), seconds) : Voices.Add(_extractor.Compute(stream), seconds);
    }

    private static float[] Middle(float[] samples) => samples.Length <= Enough ? samples : samples.AsSpan((samples.Length - Enough) / 2, Enough).ToArray();

    internal static float[] SameLoudness(float[] samples)
    {
        if (samples.Length == 0) return samples;
        var loudness = TensorPrimitives.Norm(samples) / MathF.Sqrt(samples.Length);
        var loudest = Math.Abs(TensorPrimitives.MaxMagnitude(samples));
        if (loudness < 1e-6f) return samples;
        var same = new float[samples.Length];
        TensorPrimitives.Multiply(samples, Math.Min(Loudness / loudness, 0.95f / loudest), same);
        return same;
    }

    public void Dispose() => _extractor.Dispose();
}
