using System.Diagnostics;
using System.Threading.Channels;

namespace VrcTranslator;

/// <summary>Where a session's sentences come from. With neither value set it is the microphone.</summary>
/// <param name="OnlyTyped">Without a microphone: only what comes through <see cref="Session.Say"/>.</param>
public sealed record SessionInput(string? WavFile = null, TextReader? Text = null, bool OnlyTyped = false)
{
    public bool IsMicrophone => WavFile == null && Text == null && !OnlyTyped;
}

/// <summary>Connects microphone, recognition, translation and chatbox, and reports what happens.</summary>
public sealed class Session(AppConfig config, ISessionObserver observer, SessionInput input)
{
    private readonly object _statusLock = new();
    private bool _speaking;
    private int _translating;
    private bool _typing;
    private WarmModel? _model;
    private Chatbox? _chatbox;
    private VoiceOutput? _voice;
    /// <summary>What does not work with these settings, told once.</summary>
    private string? _limitation;
    private AvatarParameters? _avatar;
    private readonly CurrentSong _song = new(NowPlaying.Get);
    private readonly Channel<string> _typed = Channel.CreateUnbounded<string>();

    /// <summary>Translates and shows something that was typed instead of spoken. Works while muted as well.</summary>
    public void Say(string text) => _typed.Writer.TryWrite(text);

    /// <summary>Takes down what is shown above the player's head right now.</summary>
    public void Wipe() => _chatbox?.Clear();

    public async Task RunAsync(CancellationToken cancel)
    {
        var pause = TimeSpan.Zero;
        while (true)
        {
            var started = Stopwatch.GetTimestamp();
            try
            {
                await RunOnceAsync(cancel);
                return;
            }
            catch (Exception e) when (input.IsMicrophone && !cancel.IsCancellationRequested && e is not UserFacingException)
            {
                // In VR nobody is there to restart the program.
                observer.Problem(T($"出了意外错误，正在自动重启：{e.Message}"));
                // An error that comes back at once will go on doing so, and must not beep every two seconds for hours.
                pause = Stopwatch.GetElapsedTime(started) > TimeSpan.FromMinutes(1) || pause == TimeSpan.Zero
                    ? TimeSpan.FromSeconds(2) : TimeSpan.FromSeconds(Math.Min(120, pause.TotalSeconds * 2));
                Unattended.AlertSound();
                await Task.Delay(pause, cancel);
            }
        }
    }

    private async Task RunOnceAsync(CancellationToken outerCancel)
    {
        if (config.FindMissing() is { } missing) throw new UserFacingException(missing);

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(outerCancel);
        var cancel = stop.Token;
        lock (_statusLock) (_speaking, _translating, _typing) = (false, 0, false);

        using var translator = config.OnlySubtitles ? null : new ChatTranslator(config) { ReusesAnswers = true };
        using var chatbox = _chatbox = config.Chatbox.Enabled ? new Chatbox(config.Chatbox) : null;
        if (chatbox != null)
            chatbox.ReachableChanged += reachable =>
            {
                observer.VrchatReceiving(reachable);
                if (!reachable) Unattended.AlertSound();
            };
        using var avatar = _avatar = config.Avatar.Enabled ? new AvatarParameters(config.Chatbox) : null;
        var heartRate = config.HeartRate.Enabled ? new HeartRate(config.HeartRate) : null;
        if (chatbox != null && heartRate != null) chatbox.HeartRate = () => heartRate.Text;
        if (chatbox != null && config.Chatbox.Idle.Length > 0)
            chatbox.Idle = () => ChatboxFrame.FillIdle(config.Chatbox.Idle, config.Chatbox.Idle.Contains(ChatboxFrame.Song) ? _song.Ask() : "", heartRate?.Text ?? "");
        if (chatbox != null) chatbox.Song = () => _song.Last;
        LookForSong();
        // The microphone of a headset cannot hear this PC's voice.
        using var voice = _voice = config.Voice.Enabled && !config.Chatbox.OnHeadset ? new VoiceOutput(config.Voice, config.Shown, new ModelFiles(config.Speech.ModelDir), CannotSpeak, config.Microphone) : null;

        var alsoTo = translator == null ? [] : config.AlsoTo.Where(to => to != config.To && to != config.From).Distinct().ToList();
        var others = alsoTo.Select(to => new ChatTranslator(config, to: to) { ReusesAnswers = true }).ToList();
        using var disposeOthers = new Disposer(others);
        // Only the files for one direction are downloaded.
        var models = new ModelFiles(config.Speech.ModelDir);
        _limitation = LocalModel.InUse(config) == LocalModel.Tiny && alsoTo.Any(to => LocalModel.Tiny.Package(config.From, to) is not { } package || !models.Has(package))
            ? T("“超轻量”一次只能翻成一种语言。想同时发几种语言，换一种翻译方式。") : null;
        var worker = new TranslationWorker(translator == null ? new SameWords() : others.Count == 0 ? translator : new SeveralTranslator(translator, others))
        {
            GuessesPerSentence = () => UsagePlan.GuessesPerSentence(config.Translation),
        };
        worker.Completed += OnTranslated;
        worker.Failed += OnFailed;

        _model = translator is { IsLocal: true } ? new WarmModel(translator) : null;
        if (_model != null)
        {
            _model.ProblemChanged += problem =>
            {
                if (problem == null) return;
                observer.Problem(problem);
                Unattended.AlertSound();
            };
            observer.LoadingTranslator();
            await _model.LoadAsync(cancel);
        }
        // Without a microphone nothing else would tell that it is ready.
        if (input.OnlyTyped) observer.Listening("");
        var keepWarm = _model?.KeepAsync(cancel) ?? Task.CompletedTask;
        var translating = worker.RunAsync(cancel);
        var showing = chatbox?.RunAsync(cancel) ?? Task.CompletedTask;
        var beating = heartRate == null ? Task.CompletedTask : FollowHeartRateAsync(heartRate, cancel);
        var acting = avatar?.RunAsync(() => Tone.InUse(config).Id, heartRate, cancel) ?? Task.CompletedTask;

        var typing = TranslateTypedAsync(worker, cancel);
        var receiving = input.OnlyTyped ? Task.Delay(Timeout.Infinite, cancel)
            : input.Text != null ? ReadTextAsync(input.Text, worker, cancel) : ListenAsync(worker, cancel);

        try
        {
            await FirstOf(receiving, translating, showing, typing);

            // The input ended by itself (text or WAV mode): finish what is still in flight.
            worker.Complete();
            await translating;
            chatbox?.Complete();
            await showing;
        }
        finally
        {
            stop.Cancel();
            await Task.WhenAll(receiving, translating, showing, keepWarm, typing, beating, acting)
                .ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            chatbox?.SetTyping(false);
        }
    }

    private void CannotSpeak(string reason)
    {
        observer.Problem(reason);
        Unattended.AlertSound();
    }

    /// <summary>Waits for the input to end, but fails at once if a stage it depends on stops working.</summary>
    private static async Task FirstOf(Task main, params Task[] stages)
    {
        var running = stages.Where(stage => !stage.IsCompletedSuccessfully).Append(main).ToList();
        while (!main.IsCompleted)
        {
            var finished = await Task.WhenAny(running);
            await finished;
            running.Remove(finished);
        }
        await main;
    }

    /// <summary>The heart rate is only decoration, so whatever goes wrong with it must not stop the translation.</summary>
    private async Task FollowHeartRateAsync(HeartRate heartRate, CancellationToken cancel)
    {
        heartRate.Problem += observer.Problem;
        try
        {
            await heartRate.RunAsync(cancel);
        }
        catch (Exception e) when (!cancel.IsCancellationRequested)
        {
            observer.Problem(T($"心率用不了：{e.Message}"));
        }
    }

    private async Task ListenAsync(TranslationWorker worker, CancellationToken cancel)
    {
        if (!Languages.Spoken.Contains(config.From))
            throw new UserFacingException($"语音识别还不支持 {config.From}，目前支持：{string.Join(", ", Languages.Spoken)}。");
        var models = new ModelFiles(config.Speech.ModelDir);
        if (!models.Has(ModelFiles.For(config.From))) throw new UserFacingException("还没有下载语音识别模型。");

        using var recognizer = new SpeechRecognizer(config.Speech, config.From, ModelFiles.For(config.From), models);
        recognizer.SpeechStarted += () => UpdateStatus(() => _speaking = true);
        recognizer.SpeechStarted += worker.GetReady;
        recognizer.SpeechStarted += LookForSong;
        recognizer.NothingRecognized += () => UpdateStatus(() => _speaking = false);
        recognizer.FellBehind += () => observer.Problem(T("电脑太忙，识别跟不上，跳过了一段话。"));
        recognizer.WantsPartials = () => observer.WantsHearing;
        recognizer.PartialRecognized += text => observer.Hearing(AsRead(text));
        recognizer.Paused += worker.Prepare;
        recognizer.Resumed += worker.Discard;
        recognizer.Recognized += utterance =>
        {
            // Through loudspeakers the microphone hears what was read aloud, which would be translated and read again.
            if (_voice?.IsEcho(utterance) == true)
            {
                UpdateStatus(() => _speaking = false);
                worker.Discard();
                return;
            }
            UpdateStatus(() =>
            {
                _speaking = false;
                _translating++;
            });
            worker.Add(utterance with { Text = AsRead(utterance.Text) });
        };

        IAudioSource source;
        Action<float[]> onAudio = samples =>
        {
            observer.Level(Peak(samples));
            recognizer.AddAudio(samples);
        };
        using var mute = new MuteWatcher();
        using var stopWatching = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        var watchingMute = Task.CompletedTask;
        if (input.WavFile != null) source = new WavFileSource(input.WavFile);
        else
        {
            var microphone = new MicrophoneSource(config.Microphone);
            var wasThere = false;
            microphone.Connected += name =>
            {
                wasThere = true;
                observer.Listening(name);
            };
            microphone.Lost += reason =>
            {
                if (!wasThere)
                {
                    observer.Listening("");
                    observer.Problem(T($"现在用不了麦克风：{reason}。能用以后会自动开始，也可以先打字。"));
                    Unattended.AlertSound();
                    return;
                }
                observer.Problem(T($"麦克风断开：{reason}。恢复后会自动继续。"));
                Unattended.AlertSound();
                // Finish the interrupted sentence now, or it would be joined to whatever is said after reconnecting.
                // In small pieces like real sound, because the end is only looked for between them.
                for (var i = 0; i < (config.Speech.MinSilence + 0.5f) * 20; i++) recognizer.AddAudio(new float[IAudioSource.SampleRate / 20]);
            };
            microphone.Silent += () =>
            {
                observer.Problem(T("麦克风一分钟没有任何声音，可能被静音了，或者选错了麦克风。"));
                Unattended.AlertSound();
            };
            source = microphone;

            // A headset tells neither whether the player is muted nor whether the game is still open.
            if (!config.Chatbox.OnHeadset)
            {
                var gate = new MuteGate();
                var pass = onAudio;
                onAudio = samples =>
                {
                    foreach (var allowed in gate.Pass(samples, mute.IsGone || config.PauseWhenMuted && mute.IsMuted)) pass(allowed);
                };
                mute.Changed += observer.Muted;
                watchingMute = mute.RunAsync(stopWatching.Token);
            }
        }

        var recognizing = recognizer.RunAsync(cancel);
        using var stopSource = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        var hearing = source.RunAsync(onAudio, stopSource.Token);
        try
        {
            await FirstOf(hearing, recognizing, watchingMute);
        }
        finally
        {
            // Never free the native recognizer while its worker may still be using it.
            recognizer.Complete();
            stopWatching.Cancel();
            stopSource.Cancel();
            await Task.WhenAll(recognizing, watchingMute, hearing).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
        await recognizing;
    }

    /// <summary>A translator gets what was heard as it is. Without one, it is what everybody reads.</summary>
    private string AsRead(string heard) => config.OnlySubtitles ? TraditionalChinese.ForReader(heard, config.From) : heard;

    private static float Peak(float[] samples)
    {
        var peak = 0f;
        foreach (var sample in samples) peak = Math.Max(peak, Math.Abs(sample));
        return peak;
    }

    private async Task ReadTextAsync(TextReader lines, TranslationWorker worker, CancellationToken cancel)
    {
        while (await lines.ReadLineAsync(cancel) is { } line)
        {
            AddTyped(line, worker);
        }
    }

    private async Task TranslateTypedAsync(TranslationWorker worker, CancellationToken cancel)
    {
        await foreach (var text in _typed.Reader.ReadAllAsync(cancel)) AddTyped(text, worker);
    }

    private void AddTyped(string text, TranslationWorker worker)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        LookForSong();
        UpdateStatus(() => _translating++);
        worker.Add(new Utterance(text.Trim(), Stopwatch.GetTimestamp(), TimeSpan.Zero));
    }

    /// <summary>Somebody starts to talk, and by the time the translation is there the song is known.</summary>
    private void LookForSong()
    {
        if (_chatbox != null && config.Chatbox.FrameWhileTalking.Contains(ChatboxFrame.Song)) _song.Refresh();
    }

    /// <summary>Stops an idle model from being unloaded, and reloads it right away after a failure.</summary>
    private void OnTranslated(Translated result)
    {
        // Without a chosen tone, the emoji shows how the voice sounded, which plain text loses.
        var tone = Tone.InUse(config);
        if (tone == Tone.Natural && result.Source.Emotion != null) tone = Tone.Find(result.Source.Emotion);
        // The original is seen as well, in subtitles for a stream even when the game only gets the translation.
        var shown = result.Text + "\n" + result.Source.Text;
        var blocked = config.BlockedWords.Find(word => word.Length > 0 && shown.Contains(word, StringComparison.OrdinalIgnoreCase));
        if (blocked == null)
        {
            _chatbox?.Show(result.Text, result.Original, tone.PickEmoji());
            // Reading several languages one after another would take far too long.
            _voice?.Say(result.Text.Split('\n')[0]);
        }
        UpdateStatus(() => _translating--);
        observer.Translated(result with { IsHeldBack = blocked != null });
        if (blocked != null) observer.Problem(T($"这句里有你屏蔽的词“{blocked}”，没有发出去。"));
        // Only now, because what is shown at the start is gone as soon as the microphone is ready.
        else if (_limitation != null)
        {
            observer.Problem(_limitation);
            _limitation = null;
        }
    }

    private void OnFailed(Utterance source, string reason)
    {
        UpdateStatus(() => _translating--);
        observer.TranslationFailed(T($"没能翻译“{source.Text}”：{reason}"));
        Unattended.AlertSound();
        _model?.CheckNow();
    }

    private sealed class Disposer(IEnumerable<IDisposable> items) : IDisposable
    {
        public void Dispose() { foreach (var item in items) item.Dispose(); }
    }

    /// <summary>Shows the "typing" dots above the player from the first word until the translation is out.</summary>
    private void UpdateStatus(Action change)
    {
        lock (_statusLock)
        {
            change();
            var typing = _speaking || _translating > 0;
            if (typing == _typing) return;
            _typing = typing;
            _chatbox?.SetTyping(typing);
            _avatar?.SetBusy(typing);
        }
    }
}
