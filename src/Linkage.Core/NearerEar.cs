namespace VrcTranslator;

/// <summary>
/// Makes one channel out of the two that the game plays. A voice from the side reaches the far ear later, softer and
/// duller. Adding both up blurs it and brings in the noise from the other side, so only the nearer ear is used.
/// </summary>
public sealed class NearerEar
{
    /// <summary>10 ms, over which it changes over without a click.</summary>
    private const int Step = IAudioSource.SampleRate / 100;
    /// <summary>How much of the loudness before is remembered after each step, about 0.15 seconds of it.</summary>
    private const float Remembered = 0.935f;

    private float _left, _right, _share = 0.5f;

    /// <param name="both">Left and right in turn.</param>
    public float[] Take(ReadOnlySpan<float> both)
    {
        var one = new float[both.Length / 2];
        for (var start = 0; start < one.Length; start += Step)
        {
            var length = Math.Min(Step, one.Length - start);
            float left = 0, right = 0;
            for (var i = start; i < start + length; i++) (left, right) = (left + both[2 * i] * both[2 * i], right + both[2 * i + 1] * both[2 * i + 1]);
            (_left, _right) = (_left * Remembered + left, _right * Remembered + right);
            var all = _left + _right;
            // In front both are the same, and from a difference of about one and a half decibels on only one counts.
            var wanted = all < 1e-9f ? _share : Math.Clamp((_left / all - 0.42f) / 0.16f, 0, 1);
            var change = (wanted - _share) / Step;
            for (var i = start; i < start + length; i++)
            {
                _share += change;
                one[i] = both[2 * i] * _share + both[2 * i + 1] * (1 - _share);
            }
        }
        return one;
    }
}
