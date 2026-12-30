namespace VrcTranslator.Tests;

public sealed class SilenceAlarmTests
{
    private static readonly float[] Second = new float[IAudioSource.SampleRate];

    [Fact]
    public void Goes_off_once_after_unbroken_silence()
    {
        var alarm = new SilenceAlarm(TimeSpan.FromSeconds(3));
        Assert.Equal([false, false, true, false, false], Enumerable.Range(0, 5).Select(_ => alarm.IsDue(Second)));
    }

    [Fact]
    public void Any_sound_starts_the_wait_again()
    {
        var alarm = new SilenceAlarm(TimeSpan.FromSeconds(2));
        Assert.False(alarm.IsDue(Second));
        Assert.False(alarm.IsDue([0f, 0.0001f, 0f]));
        Assert.False(alarm.IsDue(Second));
        Assert.True(alarm.IsDue(Second));
    }
}
