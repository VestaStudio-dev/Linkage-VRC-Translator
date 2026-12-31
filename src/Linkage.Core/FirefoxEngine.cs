using System.Runtime.InteropServices;
using System.Runtime.Intrinsics.X86;
using System.Text;
using BergamotTranslatorSharp;

namespace VrcTranslator;

/// <summary>One loaded translation model, such as Chinese to English.</summary>
internal interface IFirefoxService : IDisposable
{
    string Translate(string text);
}

/// <summary>
/// Runs Firefox's small translation models right inside this program via Bergamot. Services are loaded on demand per
/// direction, shared across callers, used one sentence at a time off the UI thread, and freed a minute after the last
/// user leaves.
/// </summary>
public static class FirefoxEngine
{
    private static readonly FirefoxHost Host = new(OpenService);

    /// <summary>Keeps loaded models alive until what is returned here is disposed.</summary>
    public static IDisposable Use() => Host.Use();

    /// <summary>Frees all loaded translation models right away, as before their files are deleted.</summary>
    public static void End() => Host.End();

    /// <summary>Loads and verifies the models for <paramref name="from"/> → <paramref name="to"/> ahead of time.</summary>
    public static Task WarmUpAsync(string modelDir, string from, string to, CancellationToken cancel) =>
        Host.WarmUpAsync(modelDir, from, to, cancel);

    /// <summary>Translates one sentence on a background thread, one sentence at a time.</summary>
    public static Task<string> TranslateAsync(
        string modelDir, string text, string from, string to,
        IReadOnlyDictionary<string, string> glossary, bool isWritten, bool useMemes, CancellationToken cancel) =>
        Host.TranslateAsync(modelDir, text, from, to, glossary, isWritten, useMemes, cancel);

    /// <summary>Translates one sentence using <see cref="AppConfig"/> defaults for glossary and slang.</summary>
    public static Task<string> TranslateAsync(string modelDir, string text, string from, string to, CancellationToken cancel) =>
        Host.TranslateAsync(modelDir, text, from, to, EmptyGlossary, isWritten: false, useMemes: false, cancel);

    /// <summary>Converts Simplified or Traditional Chinese letters using Windows' own mapping.</summary>
    public static string ToSimplified(string text) => ChineseScript.ToSimplified(text);

    /// <summary>Converts Simplified Chinese letters to Traditional Chinese using Windows' own mapping.</summary>
    public static string ToTraditional(string text) => ChineseScript.ToTraditional(text);

    /// <summary>
    /// The library uses these instructions without looking whether the processor has them, and some small ones of the
    /// last years do not. The whole program would just be gone.
    /// </summary>
    public static bool RunsHere => Avx.IsSupported;

    internal static UserFacingException UnsupportedLanguage() =>
        new("这个超轻量的翻译模型只会中、英、日、韩。换一档，或者换个语言。");

    private static readonly IReadOnlyDictionary<string, string> EmptyGlossary = new Dictionary<string, string>();

    private static IFirefoxService OpenService(string configPath)
    {
        if (!RunsHere) throw new UserFacingException("这台电脑的处理器跑不了“超轻量”。换一种翻译方式。");
        try
        {
            return new BergamotService(new BlockingService(configPath));
        }
        catch (Exception e) when (e is not UserFacingException and not OperationCanceledException)
        {
            throw EngineProcess.Failed(e.Message);
        }
    }

    private sealed class BergamotService(BlockingService service) : IFirefoxService
    {
        public string Translate(string text) => service.Translate(text);
        public void Dispose() => service.Dispose();
    }
}

/// <summary>
/// Testable core of <see cref="FirefoxEngine"/>: owns the service cache, file verification, config writing,
/// serialization lock and idle unload timer.
/// </summary>
internal sealed class FirefoxHost
{
    private static readonly TimeSpan DefaultLingerTime = TimeSpan.FromSeconds(60);
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);
    private static readonly object ConfigLock = new();

    // Each loaded model takes about 350 MB. Four are enough to talk with people in two other languages.
    private const int MostLoaded = 4;

    private readonly Func<string, IFirefoxService> _open;
    private readonly TimeSpan _lingerTime;
    private readonly bool _checkFiles;
    private readonly object _door = new();
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Timer _ending;
    // The one used last comes last.
    private readonly List<(string Dir, string Step, IFirefoxService Service)> _services = [];
    private int _users;

    public FirefoxHost(Func<string, IFirefoxService> open, TimeSpan? lingerTime = null, bool checkFiles = true)
    {
        _open = open;
        _lingerTime = lingerTime ?? DefaultLingerTime;
        _checkFiles = checkFiles;
        _ending = new(_ => EndIfUnused());
    }

    public IDisposable Use()
    {
        lock (_door)
        {
            _users++;
            _ending.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        }
        return new Usage(this);
    }

    public void End()
    {
        _gate.Wait();
        try
        {
            DisposeAll();
        }
        finally
        {
            _gate.Release();
        }
    }

    public Task WarmUpAsync(string modelDir, string from, string to, CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        if (!Languages.IsKnown(from))
        {
            if (!FirefoxModels.Supports(to)) throw FirefoxEngine.UnsupportedLanguage();
            return Task.CompletedTask;
        }
        var way = FirefoxModels.Way(from, to) ?? throw FirefoxEngine.UnsupportedLanguage();
        if (way.Count == 0) return Task.CompletedTask;
        return Task.Run(async () =>
        {
            await _gate.WaitAsync(cancel).ConfigureAwait(false);
            try
            {
                cancel.ThrowIfCancellationRequested();
                foreach (var step in way) GetOrLoad(modelDir, step);
            }
            finally
            {
                _gate.Release();
            }
        }, cancel);
    }

    public Task<string> TranslateAsync(
        string modelDir, string text, string from, string to,
        IReadOnlyDictionary<string, string> glossary, bool isWritten, bool useMemes, CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        var unknownSource = !Languages.IsKnown(from);
        string source;
        if (unknownSource)
        {
            if (!FirefoxModels.Supports(to)) throw FirefoxEngine.UnsupportedLanguage();
            if (Languages.FromLetters(text, assumeEnglish: true) is not { } detected) return Task.FromResult(text);
            source = detected;
        }
        else
        {
            source = from;
        }

        var way = FirefoxModels.Way(source, to) ?? throw FirefoxEngine.UnsupportedLanguage();
        if (way.Count == 0) return Task.FromResult(ConvertSameLanguage(text, source, to));

        // For overheard speech and signs, leave a sentence in a language without downloaded models as it is.
        if (unknownSource && _checkFiles && !HasSteps(modelDir, way)) return Task.FromResult(text);

        var prepared = text;
        // These models copy English words but stumble over Chinese, Japanese or Korean ones put into a sentence, so
        // known words only go in where the first step leads to English.
        if (way[0].EndsWith("-en", StringComparison.Ordinal))
        {
            prepared = SmallModel.ReplaceTerms(text, source, "en", glossary, isWritten, useMemes);
            if (FirefoxModels.IsChinese(source))
            {
                var simplified = ChineseScript.ToSimplified(prepared);
                if (simplified != prepared) prepared = SmallModel.ReplaceTerms(simplified, source, "en", glossary, isWritten, useMemes);
            }
        }

        return Task.Run(async () =>
        {
            await _gate.WaitAsync(cancel).ConfigureAwait(false);
            try
            {
                cancel.ThrowIfCancellationRequested();
                var translated = prepared;
                try
                {
                    // Two languages without a model of their own meet in English. Going there step by step lets
                    // every direction share the models that are already loaded.
                    foreach (var step in way) translated = GetOrLoad(modelDir, step).Translate(translated);
                }
                catch (Exception e) when (e is not UserFacingException and not OperationCanceledException)
                {
                    throw EngineProcess.Failed(e.Message);
                }
                translated = ChatTranslator.Clean(translated.Replace("\uFFFD", ""));
                if (translated.Length == 0) throw new UserFacingException("翻译服务返回了空结果。");
                return to.Equals("zh-tw", StringComparison.OrdinalIgnoreCase)
                    ? ChineseScript.ToTraditional(translated)
                    : translated;
            }
            finally
            {
                _gate.Release();
            }
        }, cancel);
    }

    private static string ConvertSameLanguage(string text, string source, string to)
    {
        if (to.Equals("zh-tw", StringComparison.OrdinalIgnoreCase)) return ChineseScript.ToTraditional(text);
        if (source.Equals("zh-tw", StringComparison.OrdinalIgnoreCase) && FirefoxModels.IsChinese(to))
            return ChineseScript.ToSimplified(text);
        return text;
    }

    private static bool HasSteps(string modelDir, IReadOnlyList<string> steps)
    {
        var models = new ModelFiles(modelDir);
        return steps.All(step => FirefoxModels.Step(step) is { } package && models.Has(package));
    }

    private IFirefoxService GetOrLoad(string modelDir, string step)
    {
        var dir = Path.GetFullPath(modelDir);
        var at = _services.FindIndex(loaded => loaded.Dir == dir && loaded.Step == step);
        if (at >= 0)
        {
            var found = _services[at];
            _services.RemoveAt(at);
            _services.Add(found);
            return found.Service;
        }

        var models = new ModelFiles(modelDir);
        var package = FirefoxModels.Step(step) ?? throw FirefoxEngine.UnsupportedLanguage();
        // A damaged model file crashes the native library, so verify its checksum before first load.
        if (_checkFiles && (!models.Has(package) || !models.Verify(package))) throw LocalEngine.NotDownloaded();
        var config = EnsureConfig(models, step, package);
        while (_services.Count >= MostLoaded)
        {
            _services[0].Service.Dispose();
            _services.RemoveAt(0);
        }
        var service = _open(config);
        _services.Add((dir, step, service));
        return service;
    }

    private static string EnsureConfig(ModelFiles models, string step, ModelPackage package)
    {
        var folder = Path.GetDirectoryName(Path.GetFullPath(models.Find(package.Files[0])))!;
        var path = Path.Combine(folder, "config.yml");
        var content = FirefoxModels.Config(step);
        lock (ConfigLock)
        {
            try
            {
                if (File.Exists(path) && File.ReadAllText(path, Utf8) == content) return path;
                Directory.CreateDirectory(folder);
                // Another copy of the program may read it at this moment, so never leave it half written.
                File.WriteAllText(path + ".part", content, Utf8);
                File.Move(path + ".part", path, overwrite: true);
                return path;
            }
            catch (Exception e) when (Downloader.LocalProblem(e) is { } problem)
            {
                throw new UserFacingException(problem);
            }
        }
    }

    private void EndIfUnused()
    {
        _gate.Wait();
        try
        {
            lock (_door)
                if (_users > 0) return;
            DisposeAll();
        }
        finally
        {
            _gate.Release();
        }
    }

    private void DisposeAll()
    {
        foreach (var loaded in _services) loaded.Service.Dispose();
        _services.Clear();
    }

    private sealed class Usage(FirefoxHost host) : IDisposable
    {
        private bool _over;

        public void Dispose()
        {
            lock (host._door)
            {
                if (_over) return;
                _over = true;
                if (--host._users == 0) host._ending.Change(host._lingerTime, Timeout.InfiniteTimeSpan);
            }
        }
    }
}

/// <summary>Simplified ↔ Traditional Chinese letter conversion using Windows' own <c>LCMapStringEx</c>.</summary>
internal static class ChineseScript
{
    private const uint Simplified = 0x02000000;  // LCMAP_SIMPLIFIED_CHINESE
    private const uint Traditional = 0x04000000; // LCMAP_TRADITIONAL_CHINESE

    public static string ToSimplified(string text) => Map("zh-CN", Simplified, text);
    public static string ToTraditional(string text) => Map("zh-TW", Traditional, text);

    private static string Map(string locale, uint flags, string text)
    {
        if (text.Length == 0) return text;
        var length = LCMapStringEx(locale, flags, text, text.Length, null, 0, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        if (length <= 0) return text;
        var buffer = new char[length];
        var written = LCMapStringEx(locale, flags, text, text.Length, buffer, length, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        return written > 0 ? new string(buffer, 0, written) : text;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int LCMapStringEx(
        string? locale, uint flags, string source, int sourceLength,
        char[]? destination, int destinationLength,
        IntPtr version, IntPtr reserved, IntPtr sortHandle);
}
