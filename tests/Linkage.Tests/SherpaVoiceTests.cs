namespace VrcTranslator.Tests;

/// <summary>Uses the real speech library with <see cref="ToyVoices"/>.</summary>
public sealed class SherpaVoiceTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("vrct-voices-").FullName;
    private ModelFiles Models => new(_folder);

    [Fact]
    public void Every_language_that_is_offered_is_one_that_the_library_accepts()
    {
        var voice = ToyVoices.Supertonic(_folder);
        foreach (var language in voice.Model.Languages)
        {
            using var engine = new SherpaVoice(voice, language, Models);
            Assert.Equal(ToyVoices.SampleRate, engine.SampleRate);
            Assert.True(Speak(engine, "Hello.").Sum(part => part.Length) > 0, language);
        }
    }

    [Fact]
    public void Speed_and_speaker_reach_the_library()
    {
        int Length(int speaker, float speed)
        {
            using var engine = new SherpaVoice(ToyVoices.Supertonic(_folder, speaker), "en", Models);
            return Speak(engine, "Hello there.", speed).Sum(part => part.Length);
        }
        var normal = Length(0, 1);
        Assert.InRange(Length(0, 2), normal * 0.45, normal * 0.55);
        // The toy takes 0.1 seconds more for each number of the speaker.
        Assert.InRange(Length(9, 1) - normal, 0.9 * ToyVoices.SampleRate * 0.95, 0.9 * ToyVoices.SampleRate * 1.05);
    }

    [Fact]
    public void Is_never_so_loud_that_it_distorts()
    {
        // The toy makes noise that is far too loud.
        using var engine = new SherpaVoice(ToyVoices.Supertonic(_folder), "en", Models);
        Assert.InRange(Speak(engine, "Hello there.").SelectMany(part => part).Max(MathF.Abs), 0.9f, 0.951f);
    }

    [Fact]
    public void Text_without_anything_to_say_is_silent()
    {
        using var english = new SherpaVoice(ToyVoices.Supertonic(_folder), "en", Models);
        Assert.Empty(Speak(english, " "));
    }

    [Fact]
    public void An_error_while_playing_comes_out_unchanged()
    {
        using var engine = new SherpaVoice(ToyVoices.Supertonic(_folder), "en", Models);
        Assert.Throws<InvalidTimeZoneException>(() => engine.Speak("Hello.", 1, _ => throw new InvalidTimeZoneException()));
        Assert.NotEmpty(Speak(engine, "Hello."));
    }

    [Fact]
    public void A_damaged_file_never_reaches_the_library_which_would_end_the_program()
    {
        var voice = ToyVoices.Supertonic(_folder);
        var damaged = Models.Find(voice.Model.Package.Files.First(file => file.Path.EndsWith("voice.bin")));
        using (var file = File.OpenWrite(damaged)) file.WriteByte(99);

        Assert.True(Models.Has(voice.Model.Package));
        Assert.Contains("重新下载", Assert.Throws<UserFacingException>(() => new SherpaVoice(voice, "en", Models)).Message);
        // So that the settings offer the download again.
        Assert.False(Models.Has(voice.Model.Package));
        Assert.Equal(6, Directory.GetFiles(Path.GetDirectoryName(damaged)!).Length);
    }

    private static List<float[]> Speak(IVoiceEngine engine, string text, float speed = 1)
    {
        var parts = new List<float[]>();
        engine.Speak(text, speed, part =>
        {
            parts.Add(part);
            return true;
        });
        return parts;
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);
}
