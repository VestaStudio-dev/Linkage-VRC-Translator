using System.Collections.Concurrent;
using System.Diagnostics;
using NAudio.Wave.SampleProviders;

namespace VrcTranslator.Tests;

/// <summary>Everything around the voices, with voices and devices that make no sound.</summary>
public class ReadingAloudTests
{
    private const string TwoSentences = "Your avatar is so cute! Where did you get it?";
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(5);

    private readonly ConcurrentQueue<string> _log = new();
    private readonly List<string> _problems = [];

    // ---- Speaking with a natural voice ----

    [Fact]
    public void The_voice_is_loaded_with_the_first_text_and_only_once()
    {
        using var speaker = Natural(new FakeEngine(_log));
        Assert.Empty(_log);
        speaker.Say("😍");
        Assert.Empty(_log);
        speaker.Say("Hello there.");
        speaker.Say("Hello again.");
        Assert.Equal(["load", "speak Hello there.", "speak Hello again."], _log.Where(entry => entry == "load" || entry.StartsWith("speak")));
    }

    [Fact]
    public void The_voice_is_ready_before_anything_is_said()
    {
        using var voice = new VoiceOutput(() => Natural(new FakeEngine(_log)), Windows, _problems.Add);
        Assert.True(SpinWait.SpinUntil(() => _log.Contains("load"), Limit));
    }

    [Fact]
    public void A_long_text_can_be_heard_before_all_of_it_is_ready()
    {
        using var speaker = Natural(new FakeEngine(_log));
        speaker.Say(TwoSentences);
        Assert.Equal(["load", "speak Your avatar is so cute!", "play 10", "play 15", "speak Where did you get it?", "play 10", "finish"], _log);
    }

    [Fact]
    public void Speed_and_volume_follow_the_settings()
    {
        var engine = new FakeEngine(_log);
        var output = new FakeOutput(_log);
        using (var speaker = new NaturalSpeaker(new VoiceConfig { Speed = 10, Volume = 50 }, "en", () => engine, _ => output)) speaker.Say("Hello there.");
        Assert.Equal(MathF.Pow(3, 0.9f), engine.Speed, 3);
        Assert.All(output.Heard, sample => Assert.Equal(0.5f, sample));

        using (var speaker = Natural(engine)) speaker.Say("Hello there.");
        Assert.Equal(1, engine.Speed);
    }

    [Fact]
    public async Task Stops_at_once_while_playing()
    {
        var output = new FakeOutput(_log) { Endless = true };
        using var speaker = new NaturalSpeaker(new VoiceConfig(), "en", () => new FakeEngine(_log), _ => output);
        var saying = Task.Run(() => speaker.Say("Hello there."));
        Assert.True(SpinWait.SpinUntil(() => _log.Contains("finish"), Limit));
        speaker.Stop();
        await saying.WaitAsync(Limit);
        speaker.Say("Not any more.");
        Assert.DoesNotContain("speak Not any more.", _log);
    }

    [Fact]
    public async Task Stops_while_the_voice_is_still_working()
    {
        var engine = new FakeEngine(_log) { Busy = new ManualResetEventSlim() };
        using var speaker = Natural(engine);
        var saying = Task.Run(() => speaker.Say(TwoSentences));
        Assert.True(SpinWait.SpinUntil(() => _log.Contains("speak Your avatar is so cute!"), Limit));
        speaker.Stop();
        // What was already playing went silent although the voice cannot be interrupted.
        Assert.Contains("stop", _log);
        engine.Busy.Set();
        await saying.WaitAsync(Limit);
        Assert.DoesNotContain(_log, entry => entry.StartsWith("play") || entry.Contains("Where"));
    }

    // ---- Falling back ----

    [Fact]
    public async Task A_slow_voice_never_holds_up_whoever_wants_something_said()
    {
        var engine = new FakeEngine(_log) { Busy = new ManualResetEventSlim() };
        using var voice = new VoiceOutput(() => Natural(engine), Windows, _problems.Add);
        voice.Say("The first one.");
        Assert.True(SpinWait.SpinUntil(() => _log.Contains("speak The first one."), Limit));
        var time = Stopwatch.StartNew();
        for (var i = 1; i <= 5; i++) voice.Say($"Number {i}.");
        Assert.InRange(time.ElapsedMilliseconds, 0, 500);

        engine.Busy.Set();
        await voice.FinishAsync().WaitAsync(Limit);
        // Too much to catch up with: only the newest are read.
        Assert.Equal(["speak The first one.", "speak Number 4.", "speak Number 5."], _log.Where(entry => entry.StartsWith("speak")));
        Assert.Empty(_problems);
    }

    [Fact]
    public async Task A_voice_that_cannot_be_loaded_is_replaced_without_losing_the_text()
    {
        using var voice = new VoiceOutput(
            () => new NaturalSpeaker(new VoiceConfig(), "en", () => throw new UserFacingException("文件不完整。"), _ => new FakeOutput(_log)),
            Windows, _problems.Add);
        voice.Say("Hello.");
        voice.Say("Again.");
        await voice.FinishAsync().WaitAsync(Limit);
        Assert.Equal(["windows Hello.", "windows Again.", "windows gone"], _log);
        Assert.Equal(["自然的声音用不了：文件不完整。先用 Windows 的声音念。"], _problems);
    }

    [Fact]
    public async Task A_missing_download_is_reported_before_anything_is_said()
    {
        var folder = Directory.CreateTempSubdirectory("vrct-voices-");
        try
        {
            // Nothing is said, so nothing can be heard.
            using var voice = new VoiceOutput(new VoiceConfig { Name = "supertonic-3:F1" }, "en", new ModelFiles(folder.FullName), _problems.Add);
            await voice.FinishAsync().WaitAsync(Limit);
            Assert.Contains("还没有下载", Assert.Single(_problems));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task When_neither_can_speak_the_player_learns_both_reasons_once()
    {
        using var voice = new VoiceOutput(() => throw new UserFacingException("还没有下载。"),
            () => throw new UserFacingException("Windows 里还没有日语的声音。"), _problems.Add);
        voice.Say("こんにちは");
        await voice.FinishAsync().WaitAsync(Limit);
        voice.Say("too late");
        Assert.Equal(["自然的声音用不了：还没有下载。Windows 里还没有日语的声音。"], _problems);
    }

    [Fact]
    public async Task A_natural_voice_gets_another_chance_when_Windows_cannot_speak_either()
    {
        var tries = 0;
        using var voice = new VoiceOutput(
            () => ++tries < 3 ? throw new UserFacingException("内存不够。") : new NaturalSpeaker(new VoiceConfig(), "ja", () => new FakeEngine(_log), _ => new FakeOutput(_log)),
            () => throw new UserFacingException("Windows 里还没有日语的声音。"), _problems.Add) { TryAgainAfter = TimeSpan.Zero };
        voice.Say("いち");
        voice.Say("に");
        await voice.FinishAsync().WaitAsync(Limit);
        Assert.Equal(["speak に"], _log.Where(entry => entry.StartsWith("speak")));
        Assert.Equal(["自然的声音用不了：内存不够。Windows 里还没有日语的声音。"], _problems);
    }

    [Fact]
    public async Task It_also_gets_one_when_the_voice_of_Windows_fails_while_speaking()
    {
        var tries = 0;
        using var voice = new VoiceOutput(
            () => ++tries < 2 ? throw new UserFacingException("内存不够。") : new NaturalSpeaker(new VoiceConfig(), "ja", () => new FakeEngine(_log), _ => new FakeOutput(_log)),
            () => new FakeWindows(_log) { Failure = new InvalidOperationException("broken") }, _problems.Add) { TryAgainAfter = TimeSpan.Zero };
        voice.Say("いち");
        voice.Say("に");
        await voice.FinishAsync().WaitAsync(Limit);
        Assert.Equal(["speak に"], _log.Where(entry => entry.StartsWith("speak")));
        Assert.Contains("windows gone", _log);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Only_what_comes_out_of_a_loudspeaker_can_come_back(bool isHeardHere)
    {
        using var voice = new VoiceOutput(null, Windows, _problems.Add, () => isHeardHere);
        voice.Say("Hello everyone.");
        await voice.FinishAsync().WaitAsync(Limit);
        Assert.Equal(isHeardHere, voice.IsEcho(new Utterance("hello everyone", Stopwatch.GetTimestamp(), default)));
        Assert.False(voice.IsEcho(new Utterance("something else", Stopwatch.GetTimestamp(), default)));
    }

    [Fact]
    public async Task A_missing_device_is_reported_once_and_never_replaced_by_the_speakers()
    {
        const string reason = "找不到用来念译文的声音设备“CABLE Input”。";
        using var voice = new VoiceOutput(
            () => new NaturalSpeaker(new VoiceConfig(), "en", () => new FakeEngine(_log), _ => throw new UserFacingException(reason)),
            () => throw new UserFacingException(reason), _problems.Add);
        voice.Say("Hello.");
        await voice.FinishAsync().WaitAsync(Limit);
        Assert.Equal([reason], _problems);
        Assert.Contains("unload", _log);
    }

    [Fact]
    public async Task Speaks_again_once_the_device_is_back()
    {
        var missing = true;
        using var voice = new VoiceOutput(null, () => missing ? throw new UserFacingException("找不到声音设备。") : Windows(), _problems.Add);
        voice.Say("Lost.");
        Assert.True(SpinWait.SpinUntil(() => _problems.Count > 0, Limit));
        await Task.Delay(100);
        missing = false;
        voice.Say("Heard.");
        await voice.FinishAsync().WaitAsync(Limit);
        Assert.Contains("windows Heard.", _log);
        Assert.Equal(["找不到声音设备。"], _problems);
    }

    [Fact]
    public void Switching_off_frees_the_voice_and_drops_what_was_waiting()
    {
        var engine = new FakeEngine(_log);
        var voice = new VoiceOutput(() => new NaturalSpeaker(new VoiceConfig(), "en", () => engine, _ => new FakeOutput(_log) { Endless = true }),
            Windows, _problems.Add);
        voice.Say("The first one.");
        voice.Say("The second one.");
        Assert.True(SpinWait.SpinUntil(() => _log.Contains("finish"), Limit));
        var time = Stopwatch.StartNew();
        voice.Dispose();
        Assert.InRange(time.ElapsedMilliseconds, 0, 1000);
        Assert.Equal("unload", _log.Last());
        Assert.DoesNotContain("speak The second one.", _log);
        Assert.Empty(_problems);
    }

    [Fact]
    public async Task Switching_off_while_making_a_speaker_never_loads_or_speaks()
    {
        var making = new ManualResetEventSlim();
        var release = new ManualResetEventSlim();
        var voice = new VoiceOutput(() =>
        {
            making.Set();
            release.Wait();
            return Natural(new FakeEngine(_log));
        }, Windows, _problems.Add);
        voice.Say("Too late.");
        Assert.True(making.Wait(Limit));

        var started = new ManualResetEventSlim();
        var disposing = Task.Run(() =>
        {
            started.Set();
            voice.Dispose();
        });
        Assert.True(started.Wait(Limit));
        await Task.Delay(50);

        var time = Stopwatch.StartNew();
        release.Set();
        await disposing.WaitAsync(Limit);
        Assert.InRange(time.ElapsedMilliseconds, 0, 1000);
        Assert.Empty(_log);
        Assert.Empty(_problems);
    }

    [Fact]
    public async Task Switching_off_stops_and_disposes_a_speaker_that_was_just_made()
    {
        var making = new ManualResetEventSlim();
        var release = new ManualResetEventSlim();
        var voice = new VoiceOutput(null, () =>
        {
            making.Set();
            release.Wait();
            return Windows();
        }, _problems.Add);
        voice.Say("Too late.");
        Assert.True(making.Wait(Limit));

        var started = new ManualResetEventSlim();
        var disposing = Task.Run(() =>
        {
            started.Set();
            voice.Dispose();
        });
        Assert.True(started.Wait(Limit));
        await Task.Delay(50);

        var time = Stopwatch.StartNew();
        release.Set();
        await disposing.WaitAsync(Limit);
        Assert.InRange(time.ElapsedMilliseconds, 0, 1000);
        Assert.Equal(["windows stop", "windows gone"], _log);
        Assert.Empty(_problems);
    }

    [Fact]
    public async Task Switching_off_while_loading_never_speaks_and_frees_the_voice()
    {
        var loading = new ManualResetEventSlim();
        var release = new ManualResetEventSlim();
        var voice = new VoiceOutput(() => new NaturalSpeaker(new VoiceConfig(), "en", () =>
        {
            loading.Set();
            release.Wait();
            return new FakeEngine(_log);
        }, _ => new FakeOutput(_log) { Endless = true }), Windows, _problems.Add);
        voice.Say("Too late.");
        Assert.True(loading.Wait(Limit));

        var started = new ManualResetEventSlim();
        var disposing = Task.Run(() =>
        {
            started.Set();
            voice.Dispose();
        });
        Assert.True(started.Wait(Limit));
        await Task.Delay(50);

        var time = Stopwatch.StartNew();
        release.Set();
        await disposing.WaitAsync(Limit);
        Assert.InRange(time.ElapsedMilliseconds, 0, 1000);
        Assert.Equal(["unload"], _log);
        Assert.Empty(_problems);
    }

    [Fact]
    public async Task Natural_voice_recovers_after_a_missing_device()
    {
        var missing = true;
        var attempts = 0;
        using var voice = new VoiceOutput(() => new NaturalSpeaker(new VoiceConfig(), "en", () =>
        {
            _log.Enqueue("load");
            return new FakeEngine(_log);
        }, _ =>
        {
            Interlocked.Increment(ref attempts);
            return missing ? throw new UserFacingException("找不到声音设备。") : new FakeOutput(_log);
        }), Windows, _problems.Add);

        voice.Say("Lost.");
        Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref attempts) == 1 && _problems.Count == 1, Limit));
        voice.Say("Still lost.");
        Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref attempts) == 2, Limit));
        missing = false;
        voice.Say("Heard.");
        await voice.FinishAsync().WaitAsync(Limit);

        Assert.Contains("speak Heard.", _log);
        Assert.DoesNotContain(_log, entry => entry.StartsWith("windows"));
        Assert.Single(_log, entry => entry == "load");
        Assert.Equal(["找不到声音设备。"], _problems);
    }

    [Fact]
    public async Task Natural_voice_recovers_after_a_device_fails_while_playing()
    {
        var step = 0;
        using var voice = new VoiceOutput(() => new NaturalSpeaker(new VoiceConfig(), "en", () =>
        {
            _log.Enqueue("load");
            return new FakeEngine(_log);
        }, _ => Interlocked.Increment(ref step) switch
        {
            1 => new FakeOutput(_log) { FailOnFinish = new InvalidOperationException("Device reset") },
            2 => new FakeOutput(_log) { FailOnAdd = new InvalidOperationException("Device reset") },
            _ => new FakeOutput(_log),
        }), Windows, _problems.Add);

        voice.Say("First.");
        Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref step) == 1 && _problems.Count == 1, Limit));
        voice.Say("Second.");
        Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref step) == 2, Limit));
        voice.Say("Third.");
        await voice.FinishAsync().WaitAsync(Limit);

        Assert.Contains("speak Third.", _log);
        Assert.DoesNotContain(_log, entry => entry.StartsWith("windows"));
        Assert.Single(_log, entry => entry == "load");
        Assert.Equal(["Device reset"], _problems);
    }

    [Fact]
    public async Task A_natural_voice_that_fails_while_speaking_is_replaced_by_Windows()
    {
        var engine = new FakeEngine(_log) { Failure = new InvalidOperationException("引擎出错了。") };
        using var voice = new VoiceOutput(() => Natural(engine), Windows, _problems.Add);
        voice.Say("Hello.");
        voice.Say("Again.");
        await voice.FinishAsync().WaitAsync(Limit);

        Assert.Equal(["load", "speak Hello.", "unload", "windows Hello.", "windows Again.", "windows gone"], _log);
        Assert.Equal(["自然的声音用不了：引擎出错了。先用 Windows 的声音念。"], _problems);
    }

    // ---- On the way to the device ----

    [Fact]
    public void Sound_arrives_in_order_with_silence_while_nothing_is_ready()
    {
        var queue = new SoundQueue(ToyVoices.SampleRate);
        var buffer = new float[4];
        Assert.Equal(4, queue.Read(buffer, 0, 4));
        Assert.Equal([0, 0, 0, 0], buffer);

        queue.Add([1, 2, 3]);
        queue.Add([]);
        queue.Add([4, 5, 6]);
        Assert.Equal(4, queue.Read(buffer, 0, 4));
        Assert.Equal([1, 2, 3, 4], buffer);
        Assert.Equal(4, queue.Read(buffer, 0, 4));
        Assert.Equal([5, 6, 0, 0], buffer);

        queue.Add([7]);
        queue.Complete();
        Assert.Equal(1, queue.Read(buffer, 1, 3));
        Assert.Equal([5, 7, 0, 0], buffer);
        Assert.Equal(0, queue.Read(buffer, 0, 4));
    }

    [Fact]
    public void Sound_survives_the_way_that_NAudio_reads_it()
    {
        var queue = new SoundQueue(ToyVoices.SampleRate);
        queue.Add([0.25f, -0.5f]);
        var bytes = Enumerable.Repeat((byte)77, 16).ToArray();
        Assert.Equal(16, new SampleToWaveProvider(queue).Read(bytes, 0, 16));
        Assert.Equal([0.25f, -0.5f, 0, 0], Enumerable.Range(0, 4).Select(i => BitConverter.ToSingle(bytes, i * 4)));
    }

    [Fact]
    public void A_stopped_queue_gives_nothing_even_when_sound_is_waiting()
    {
        var queue = new SoundQueue(ToyVoices.SampleRate);
        queue.Add(new float[100]);
        queue.Stop();
        Assert.Equal(0, queue.Read(new float[4], 0, 4));
    }

    private NaturalSpeaker Natural(FakeEngine engine) => new(new VoiceConfig(), "en", () =>
    {
        _log.Enqueue("load");
        return engine;
    }, rate =>
    {
        Assert.Equal(engine.SampleRate, rate);
        return new FakeOutput(_log);
    });

    private ISpeaker Windows() => new FakeWindows(_log);

    private sealed class FakeEngine(ConcurrentQueue<string> log) : IVoiceEngine
    {
        public int SampleRate => 100;
        public float Speed { get; private set; }

        /// <summary>Works on every text until this is set, like the real one, which cannot be interrupted then.</summary>
        public ManualResetEventSlim? Busy { get; init; }

        public Exception? Failure { get; init; }

        public void Speak(string text, float speed, Func<float[], bool> onAudio)
        {
            Speed = speed;
            log.Enqueue("speak " + text);
            Busy?.Wait();
            if (Failure != null) throw Failure;
            onAudio(Enumerable.Repeat(1f, 10).ToArray());
        }

        public void Dispose() => log.Enqueue("unload");
    }

    private sealed class FakeOutput(ConcurrentQueue<string> log) : ISoundOutput
    {
        private readonly ManualResetEventSlim _stopped = new();
        public List<float> Heard { get; } = [];
        public bool Endless { get; init; }
        public Exception? FailOnAdd { get; init; }
        public Exception? FailOnFinish { get; init; }

        public void Add(float[] samples)
        {
            if (FailOnAdd != null) throw FailOnAdd;
            Heard.AddRange(samples);
            log.Enqueue($"play {samples.Length}");
        }

        public void Finish()
        {
            log.Enqueue("finish");
            if (Endless) _stopped.Wait();
            if (FailOnFinish != null) throw FailOnFinish;
        }

        public void Stop()
        {
            log.Enqueue("stop");
            _stopped.Set();
        }

        public void Dispose() { }
    }

    private sealed class FakeWindows(ConcurrentQueue<string> log) : ISpeaker
    {
        public Exception? Failure { get; init; }

        public void Say(string text)
        {
            if (Failure != null) throw Failure;
            log.Enqueue("windows " + text);
        }

        public void Stop() => log.Enqueue("windows stop");
        public void Dispose() => log.Enqueue("windows gone");
    }
}
