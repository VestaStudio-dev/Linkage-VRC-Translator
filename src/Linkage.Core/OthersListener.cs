using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;

namespace VrcTranslator;

/// <summary>Something another player said.</summary>
/// <param name="Speaker">Who it was, or null when nobody can tell.</param>
/// <param name="Translation">Null when it was already in the player's own language or still being translated.</param>
/// <param name="Id">Stable number tying live updates to the finished line.</param>
public sealed record Overheard(Speaker? Speaker, string Text, string? Translation, long Id = 0);

/// <summary>
/// Recognizes what other players say, from the sound of VRChat alone, and translates it into the player's
/// language, unless they only want subtitles. It is only shown on this PC and never sent to the game.
/// </summary>
public sealed class OthersListener(AppConfig config)
{
    private static readonly TimeSpan LookAgain = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan LookForNames = TimeSpan.FromSeconds(2);
    /// <summary>In seconds. Subtitles that come much later than the words are of no use in a conversation.</summary>
    private const float LongestPart = 7;
    private readonly object _telling = new();
    private string? _status = "";
    private long _nextId;

    /// <summary>Gives the process to listen to, if there is one. Replaced when it is tried out without the game.</summary>
    public Func<int?> FindGame { get; init; } = FindVrchat;

    /// <summary>Raised while a sentence is still being translated, with the same <see cref="Overheard.Id"/> as the finished line.</summary>
    public event Action<Overheard>? Updating;

    public event Action<Overheard>? Heard;

    /// <summary>Raised when it turned out who said something earlier.</summary>
    public event Action? SpeakersChanged;

    /// <summary>Tells who is there.</summary>
    public GameLog Log { get; init; } = new();

    /// <summary>Tells the player what is missing, or null when it is working.</summary>
    public event Action<string?>? StatusChanged;

    public async Task RunAsync(CancellationToken cancel)
    {
        if (!ProcessAudioSource.WorksHere)
        {
            Tell(T("“听别人说话”要 Windows 10 2004 或更新的版本。先更新 Windows。"));
            return;
        }
        while (true)
        {
            try
            {
                if (FindGame() is { } game)
                {
                    Log.Follow(StartOf(game));
                    await ListenAsync(new ProcessAudioSource(game), cancel);
                }
                else Tell(T("等 VRChat 打开后，就开始听别人说话。"));
            }
            catch (Exception e) when (!cancel.IsCancellationRequested)
            {
                Tell(T($"暂时听不到别人说话，会自动重试：{e.Message}"));
            }
            await Task.Delay(LookAgain, cancel);
        }
    }

    /// <summary>Works until the source ends.</summary>
    public async Task ListenAsync(IAudioSource source, CancellationToken cancel)
    {
        var models = new ModelFiles(config.Speech.ModelDir);
        var package = Usable(config, models) ?? throw new UserFacingException("语音模型不完整，需要重新下载。");
        using var translator = config.OnlySubtitles ? null : new ChatTranslator(ConfigForOthers()) { UseMemes = () => config.Memes, ReusesAnswers = true, IsForOthers = true };
        var model = translator is { IsLocal: true } ? new WarmModel(translator) : null;
        if (model != null)
        {
            model.ProblemChanged += Tell;
            Tell(T("正在加载翻译模型，第一次可能要几十秒…"));
            await model.LoadAsync(cancel);
        }
        // Loading the models takes a second, which a switch that was only touched should not cost.
        cancel.ThrowIfCancellationRequested();
        var speech = new SpeechConfig
        {
            MinSilence = config.Speech.MinSilence, MaxSpeech = Math.Min(config.Speech.MaxSpeech, LongestPart), VadThreshold = config.Speech.VadThreshold,
            // The game and the player's own voice come first.
            Threads = Math.Max(1, config.Speech.Threads / 2), PartialIntervalMs = 0, PrepareEarly = config.Speech.PrepareEarly,
        };
        using var speakers = models.Verify(ModelFiles.Speakers) ? new SpeakerIdentifier(models.Speaker) : null;
        if (speakers != null) speakers.Voices.Changed += () => SpeakersChanged?.Invoke();
        cancel.ThrowIfCancellationRequested();
        using var recognizer = new SpeechRecognizer(speech, Languages.Any, package, models, speakers);
        var ids = new ConcurrentDictionary<Utterance, long>(ReferenceEqualityComparer.Instance);
        // Most of what is said around the player is in their own language or music, which is only known at the end of
        // a sentence. Asking an online service ahead of time would pay for all of that.
        var worker = new TranslationWorker(translator == null ? new SameWords() : translator) { GuessesPerSentence = () => translator is { IsLocal: true } ? int.MaxValue : 0 };
        worker.Translating += (utterance, soFar) =>
        {
            if (ids.TryGetValue(utterance, out var id))
                Updating?.Invoke(new Overheard(utterance.Speaker, utterance.Text, soFar, id));
        };
        worker.Completed += result =>
        {
            Tell(null);
            ids.TryRemove(result.Source, out var id);
            // Not every model tells which language it heard, so this may have been the player's own.
            var same = Letters(result.Text) == Letters(result.Source.Text);
            Heard?.Invoke(new Overheard(result.Source.Speaker, result.Source.Text, same ? null : result.Text, id));
        };
        worker.Failed += (sentence, reason) =>
        {
            Tell(reason);
            model?.CheckNow();
            ids.TryRemove(sentence, out var id);
            Heard?.Invoke(new Overheard(sentence.Speaker, sentence.Text, null, id));
        };

        recognizer.SpeechStarted += worker.GetReady;
        recognizer.Paused += worker.Prepare;
        recognizer.Resumed += worker.Discard;
        recognizer.Recognized += sentence =>
        {
            // World music often sounds like a stray syllable, and songs are not meant for anybody. In a world with
            // music, those who were heard talking go on being understood.
            if (sentence is { IsMusic: true, Speaker: null } || sentence.Text.Count(char.IsLetterOrDigit) < 2) return;
            var id = Interlocked.Increment(ref _nextId);
            if (translator == null) Heard?.Invoke(new Overheard(sentence.Speaker, TraditionalChinese.ForReader(sentence.Text, sentence.Language), null, id));
            else if (sentence.Language == config.From) Heard?.Invoke(new Overheard(sentence.Speaker, sentence.Text, null, id));
            else
            {
                ids[sentence] = id;
                Updating?.Invoke(new Overheard(sentence.Speaker, sentence.Text, null, id));
                worker.Add(sentence);
            }
        };

        Tell(null);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        var recognizing = recognizer.RunAsync(stop.Token);
        var translating = worker.RunAsync(stop.Token);
        var keepingWarm = model?.KeepAsync(stop.Token) ?? Task.CompletedTask;
        var naming = speakers == null ? Task.CompletedTask : NameAsync(speakers.Voices, stop.Token);
        var listening = source.RunAsync(recognizer.AddAudio, stop.Token);
        try
        {
            await await Task.WhenAny(listening, recognizing, translating);
            recognizer.Complete();
            await recognizing;
            worker.Complete();
            await translating;
        }
        finally
        {
            // Never free the native recognizer while its worker may still be using it.
            recognizer.Complete();
            stop.Cancel();
            await Task.WhenAll(listening, recognizing, translating, keepingWarm, naming).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    /// <summary>Only looks when somebody has spoken.</summary>
    private async Task NameAsync(Voices voices, CancellationToken cancel)
    {
        while (true)
        {
            await Task.Delay(LookForNames, cancel).ConfigureAwait(false);
            if (!voices.AnyHeard) continue;
            IReadOnlySet<string>? players = null;
            try
            {
                if (config.ShowNames && Log.Read()) players = Log.Around(DateTime.Now);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // The numbers will do.
            }
            voices.Compare(players);
        }
    }

    private void Tell(string? status)
    {
        // The sentences and the model report at the same time, and the last word must be the same for everybody.
        lock (_telling)
        {
            if (status == _status) return;
            _status = status;
            StatusChanged?.Invoke(status);
        }
    }

    /// <summary>The language that the player talks to others in, as they most likely speak it too.</summary>
    public static string LanguageOfOthers(AppConfig config) => config.OnlySubtitles ? config.From : config.To;

    /// <summary>The speech model for that language.</summary>
    public static ModelPackage Needed(AppConfig config) => ModelFiles.For(LanguageOfOthers(config));

    /// <summary>The best of the speech models that are there, or null without any.</summary>
    public static ModelPackage? Usable(AppConfig config, ModelFiles models) =>
        new[] { Needed(config), ModelFiles.Fast, ModelFiles.ManyLanguages }.FirstOrDefault(models.Has);

    private static string Letters(string text) => string.Concat(text.Where(char.IsLetterOrDigit)).ToLowerInvariant();

    internal AppConfig ConfigForOthers()
    {
        var reversed = new Dictionary<string, string>();
        foreach (var (term, meaning) in config.Glossary) reversed.TryAdd(meaning, term);
        return new AppConfig
        {
            From = "whatever language it is in",
            To = Languages.WrittenForm(config.From),
            Memes = config.Memes,
            Translation = config.Translation,
            Speech = config.Speech,
            Glossary = reversed,
        };
    }

    private static DateTime? StartOf(int program)
    {
        try
        {
            using var process = Process.GetProcessById(program);
            return process.StartTime;
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or ArgumentException)
        {
            // Closed again, or Windows does not tell.
            return null;
        }
    }

    private static int? FindVrchat()
    {
        var found = Process.GetProcessesByName("VRChat");
        try
        {
            return found.FirstOrDefault()?.Id;
        }
        finally
        {
            foreach (var process in found) process.Dispose();
        }
    }
}
