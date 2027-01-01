using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using NAudio.CoreAudioApi;

namespace VrcTranslator;

/// <summary>Result of checking one part of the setup.</summary>
public sealed record CheckResult(string Id, string State, string Message, string Fix);

/// <summary>
/// Checks whether settings, models, microphone, translation service and VRChat are ready to use,
/// without opening a window, recording audio, changing settings or revealing secrets.
/// </summary>
public static partial class SelfCheck
{
    public const string Ok = "ok", Missing = "missing", Warning = "warning", Skipped = "skipped";

    private static readonly JsonSerializerOptions ReportJson = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    /// <param name="microphones">Replaces <see cref="AudioDevices.Read"/> for tests.</param>
    /// <param name="settingsProblem">Message when the settings file itself could not be read.</param>
    public static Task<IReadOnlyList<CheckResult>> RunAsync(
        AppConfig config,
        Func<(IReadOnlyList<SoundDevice> Devices, string? Usual, string? Calls)>? microphones,
        string? settingsProblem = null,
        CancellationToken cancel = default) =>
        RunAsync(config, microphones, settingsProblem, createTranslator: null, cancel);

    internal static async Task<IReadOnlyList<CheckResult>> RunAsync(
        AppConfig config,
        Func<(IReadOnlyList<SoundDevice> Devices, string? Usual, string? Calls)>? microphones,
        string? settingsProblem,
        Func<AppConfig, HttpMessageHandler, ChatTranslator>? createTranslator,
        CancellationToken cancel = default)
    {
        var results = new List<CheckResult>(8) { CheckSettings(config, settingsProblem) };
        if (settingsProblem != null)
        {
            var wait = T("设置文件修好后再检查。");
            foreach (var id in new[] { "speechModel", "microphone", "service", "key", "translation", "vrchat", "headset" })
                results.Add(new CheckResult(id, Skipped, wait, ""));
            return Clean(results, config);
        }

        results.Add(CheckSpeechModel(config));
        results.Add(CheckMicrophone(config, microphones ?? (() => AudioDevices.Read(DataFlow.Capture)), microphones == null && AudioDevices.AreMicrophonesForbidden()));

        var (service, key, translation) = await CheckTranslationAsync(config, createTranslator, cancel);
        results.Add(service);
        results.Add(key);
        results.Add(translation);

        var (vrchat, headset) = await CheckGameAsync(config, cancel);
        results.Add(vrchat);
        results.Add(headset);

        return Clean(results, config);
    }

    public static int ExitCode(IReadOnlyList<CheckResult> results) =>
        results.Any(result => result.State == Missing) ? 1 : 0;

    public static string ToJson(IReadOnlyList<CheckResult> results) =>
        JsonSerializer.Serialize(new { Ready = ExitCode(results) == 0, Checks = results }, ReportJson);

    /// <summary>Writes the UTF-8 JSON report to <paramref name="path"/> and also to standard output when redirected.</summary>
    public static void WriteReport(string path, IReadOnlyList<CheckResult> results)
    {
        var json = ToJson(results);
        if (Path.GetDirectoryName(Path.GetFullPath(path)) is { Length: > 0 } folder)
            Directory.CreateDirectory(folder);
        File.WriteAllText(path, json + "\n", Utf8);
        if (Console.IsOutputRedirected)
        {
            using var output = new StreamWriter(Console.OpenStandardOutput(), Utf8, leaveOpen: true);
            output.WriteLine(json);
            output.Flush();
        }
    }

    private static CheckResult CheckSettings(AppConfig config, string? settingsProblem)
    {
        if (settingsProblem != null)
            return new("settings", Missing, settingsProblem, T("检查并修好 config.json，或者删掉它让程序重新生成默认设置。"));
        if (!Languages.Spoken.Contains(config.From))
            return new("settings", Missing,
                T($"语音识别还不支持 {config.From}，目前支持：{string.Join(", ", Languages.Spoken)}。"),
                T("在设置里把说的语言改成支持的语言。"));
        if (config.OnlySubtitles)
            return new("settings", Ok, T($"设置正常：只出字幕（{Languages.Name(config.From)}），不翻译。"), "");
        if (!Languages.Targets.Contains(config.To))
            return new("settings", Missing,
                T($"不支持翻译成 {config.To}。"),
                T("把翻译成的语言改成支持的语言。"));
        if (config.From == config.To)
            return new("settings", Missing,
                T("说的语言和翻译成的语言是一样的，请换一个。"),
                T("把说的语言和翻译成的语言改成不同的语言。"));
        return new("settings", Ok, T($"设置正常：{Languages.Name(config.From)} → {Languages.WrittenName(config.To)}。"), "");
    }

    private static CheckResult CheckSpeechModel(AppConfig config)
    {
        var models = new ModelFiles(config.Speech.ModelDir);
        var package = ModelFiles.For(config.From);
        var language = Languages.Name(config.From);
        return models.Has(package)
            ? new("speechModel", Ok, T($"语音识别模型已准备好（{language}）。"), "")
            : new("speechModel", Missing,
                T($"还没有听懂{language}的语音识别模型（大约 {package.Megabytes} MB）。"),
                T("打开翻译器，点“下载语音模型”。"));
    }

    internal static CheckResult CheckMicrophone(
        AppConfig config, Func<(IReadOnlyList<SoundDevice> Devices, string? Usual, string? Calls)> list, bool isForbidden)
    {
        IReadOnlyList<SoundDevice> microphones;
        string? usual, calls;
        try
        {
            (microphones, usual, calls) = list();
        }
        catch (Exception e) when (e is COMException or InvalidOperationException)
        {
            return new("microphone", Missing, T("没法读取麦克风列表。"), T("接好麦克风，并在 Windows 声音设置里确认它已启用。"));
        }

        if (microphones.Count == 0)
            return new("microphone", Missing, T("Windows 里没有可用的麦克风"), T("接好麦克风，并在 Windows 声音设置里确认它已启用。"));
        if (isForbidden)
            return new("microphone", Missing, MicrophoneSource.Forbidden().Message, T("打开那里的“让桌面应用访问你的麦克风”。"));
        if (config.Microphone.Length == 0)
        {
            var picked = AudioDevices.PickMicrophone(microphones, usual, calls)!;
            return new("microphone", Ok, T($"会自动使用麦克风（{picked.Name}）。"), "");
        }
        if (config.Microphone == AudioDevices.WindowsDefault)
        {
            var foundDefault = microphones.FirstOrDefault(m => m.Id == usual);
            return foundDefault != null
                ? new("microphone", Ok, T($"会使用 Windows 默认麦克风（{foundDefault.Name}）。"), "")
                : new("microphone", Missing, T("Windows 里没有可用的麦克风"), T("接好麦克风，并在 Windows 声音设置里确认它已启用。"));
        }

        var found = microphones.FirstOrDefault(m => m.Name.Contains(config.Microphone, StringComparison.OrdinalIgnoreCase));
        return found != null
            ? new("microphone", Ok, T($"找到麦克风：{found.Name}。"), "")
            : new("microphone", Missing,
                T($"找不到名字包含“{config.Microphone}”的麦克风"),
                T("把麦克风接好，或者在“设置”里换一个麦克风（留空会自动选）。"));
    }

    private static async Task<(CheckResult Service, CheckResult Key, CheckResult Translation)> CheckTranslationAsync(
        AppConfig config, Func<AppConfig, HttpMessageHandler, ChatTranslator>? createTranslator, CancellationToken cancel)
    {
        if (config.OnlySubtitles)
        {
            var unused = T("只出字幕，不用翻译。");
            return (new("service", Skipped, unused, ""), new("key", Skipped, unused, ""), new("translation", Skipped, unused, ""));
        }
        var translation = config.Translation;
        var validAddress = TranslationConfig.IsAddress(translation.BaseUrl);
        var known = validAddress ? Service.Find(translation.BaseUrl) : null;
        var isLocal = translation.IsLocal;

        CheckResult service;
        if (!validAddress)
        {
            service = new("service", Missing,
                T("翻译服务的接口地址不对，在“设置”里检查一下。"),
                T("把 translation.baseUrl 改成完整的接口地址，写到 /v1 为止。"));
        }
        else if (string.IsNullOrWhiteSpace(translation.Model))
        {
            service = known?.IsLocal == true
                ? new("service", Missing,
                    T("还没选用什么来翻译：在“设置”里选一个云端服务，或者下载本机的模型。"),
                    T("在“设置”里选一个云端服务，或者下载这台电脑上用的翻译模型。"))
                : new("service", Missing,
                    T("还没有选翻译模型：在“设置”里选一个，再点“试翻一句”。"),
                    T("在“设置”里选一个模型，或者在 translation.model 里填上模型名。"));
        }
        else if (known == Service.BuiltIn)
        {
            var local = LocalModel.Find(translation.Model) ?? LocalModel.Standard;
            if (local.Package(config.From, config.To) is not { } package)
            {
                service = new("service", Missing,
                    T($"本机翻译模型 {local.Name} 不支持 {Languages.Name(config.From)} → {Languages.WrittenName(config.To)}。"),
                    T("在“设置”的“翻译”里换一档模型，或者换一种语言。"));
            }
            else if (!new ModelFiles(config.Speech.ModelDir).Has(package))
            {
                service = new("service", Missing,
                    T($"本机翻译模型 {local.Name} 还没有下载（大约 {FormatSize(package.Megabytes)}）。"),
                    T("打开翻译器，在“设置”的“翻译”里点一下下载。"));
            }
            else
            {
                service = new("service", Ok,
                    T($"翻译服务已选好：{T(known.Name)}（{local.Name}），模型文件已准备好。"), "");
            }
        }
        else
        {
            var name = known != null ? T(known.Name) : isLocal ? T("本机自定义服务") : T("自定义服务");
            service = new("service", Ok, T($"翻译服务已选好：{name}（{translation.Model}）。"), "");
        }

        var resolvedKey = translation.ResolveApiKey();
        CheckResult key;
        if (!validAddress)
        {
            key = new("key", Skipped, T("接口地址还没填对，跳过检查 API key。"), "");
        }
        else if (known is { IsOpen: true })
        {
            key = new("key", Skipped, T("这个服务不用 API key。"), "");
        }
        else if (resolvedKey.Length > 0)
        {
            if (resolvedKey.Any(c => c is <= ' ' or > '~'))
                key = new("key", Missing,
                    T("API key 里混进了空格或者中文，重新复制一次再贴进来。"),
                    T("让玩家在官网新建一个 key，贴到“设置”→“翻译”→“服务、key 和模型”里，或者检查 apiKeyEnv 指向的环境变量。"));
            else
                key = new("key", Ok,
                    translation.ApiKeyEnv.Length > 0 && !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(translation.ApiKeyEnv))
                        ? T("已从 apiKeyEnv 指向的环境变量读取到 API key。")
                        : T("已配置 API key。"),
                    "");
        }
        else if (known is { NeedsKey: true })
        {
            key = new("key", Missing, translation.FindMissing()!,
                translation.ApiKeyEnv.Length > 0
                    ? T("apiKeyEnv 要填环境变量的名字，不是 key 本身，而那个变量现在是空的。让玩家设置它，或在“设置”→“翻译”→“服务、key 和模型”里贴入 key。")
                    : T("让玩家在“设置”→“翻译”→“服务、key 和模型”里贴入 key，或者把 apiKeyEnv 指向已有环境变量。"));
        }
        else if (isLocal)
        {
            key = new("key", Skipped, T("本机服务不需要 API key。"), "");
        }
        else
        {
            key = new("key", Skipped, T("没有填 API key，该自定义服务可能不需要。"), "");
        }

        if (service.State == Missing || key.State == Missing)
            return (service, key, new("translation", Skipped, T("先解决上面的翻译服务或 API key 问题，再试翻。"), ""));

        using var probe = new ServiceProbe();
        try
        {
            using var translator = createTranslator != null
                ? createTranslator(config, probe)
                : new ChatTranslator(config, probe)
                {
                    LimitSeconds = isLocal ? Math.Max(translation.TimeoutSeconds, 45) : translation.TimeoutSeconds,
                };
            var sentence = Languages.Sample(config.From);
            // The first one also loads the model, which says nothing about how fast it is.
            if (isLocal) await translator.TranslateAsync(sentence, null, cancel);
            var time = Stopwatch.StartNew();
            await translator.TranslateAsync(sentence, null, cancel);
            var speed = time.Elapsed.TotalSeconds;
            var (slow, builtIn) = (speed > 1.5, Service.Find(translation.BaseUrl) == Service.BuiltIn);
            var summary = T($"用了 {speed:0.0} 秒。{(!slow ? T("速度可以。") : builtIn ? T("有点慢，用云端服务会快很多。") : T("有点慢，聊天时会跟不上，换个更小更快的模型试试。"))}");
            return (service, key, new("translation", slow ? Warning : Ok, summary,
                slow && !builtIn ? T("聊天时如果跟不上，可以换一个更小更快的模型。") : ""));
        }
        catch (UserFacingException) when (probe.Unreachable)
        {
            service = known == Service.Ollama
                ? new("service", Missing,
                    T("没找到 Ollama。打开它之后，再点“试翻一句”。"),
                    T("打开 Ollama，或者改用云端服务。"))
                : new("service", Missing,
                    T("连不上翻译服务。"),
                    T("确认翻译服务已运行、网络通畅，再检查接口地址；中国大陆访问海外服务需要代理。"));
            return (service, key, new("translation", Skipped, T("连不上翻译服务，跳过试翻。"), ""));
        }
        catch (UserFacingException e) when (e.KeyRejected)
        {
            key = new("key", Missing, e.Message,
                T("让玩家在官网新建一个 key，贴到“设置”→“翻译”→“服务、key 和模型”里，或者检查 apiKeyEnv 指向的环境变量。"));
            return (service, key, new("translation", Skipped, T("API key 未被接受，跳过试翻。"), ""));
        }
        catch (UserFacingException e)
        {
            return (service, key, new("translation", Missing, e.Message,
                T("检查模型名称、账户余额或网络后，再重新检查。")));
        }
    }

    private static async Task<(CheckResult Vrchat, CheckResult Headset)> CheckGameAsync(AppConfig config, CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        var chatbox = config.Chatbox;
        if (!chatbox.Enabled)
        {
            var disabled = T("没有开启 VRChat 聊天框。");
            return (new("vrchat", Skipped, disabled, ""), new("headset", Skipped, disabled, ""));
        }

        if (!chatbox.OnHeadset)
        {
            var vrchat = Chatbox.IsReceiving(chatbox.Port)
                ? new CheckResult("vrchat", Ok, T("VRChat 已连接"), "")
                : new CheckResult("vrchat", Warning,
                    T("没连上 VRChat：在圆盘菜单的 Options 里打开 OSC"),
                    T("打开 VRChat，并在圆盘菜单的 Options → OSC 里打开 Enabled。"));
            var headset = new CheckResult("headset", Skipped, T("当前设置为在这台电脑上运行 VRChat，不用检查一体机。"), "");
            return (vrchat, headset);
        }

        var pcSkipped = new CheckResult("vrchat", Skipped, T("当前设置为在一体机上运行 VRChat，由头显项检查。"), "");
        if (Headset.FindProblem(chatbox.Host) is { } problem)
        {
            // Headset.FindProblem includes an example IPv4 address for bad formats; keep IP-like strings out of the report.
            var message = Headset.Clean(chatbox.Host).Length > 0 && Headset.ReadAddress(chatbox.Host) == null
                ? T("头显的 IP 地址格式不对，应该是四个数字加点号。")
                : problem;
            return (pcSkipped, new("headset", Missing, message,
                T("在头显的 Wi-Fi 设置里查看它的 IP 地址，填到设置里（chatbox.host）。")));
        }

        var answer = await Headset.AskAsync(chatbox.Target);
        var headsetResult = answer switch
        {
            HeadsetAnswer.Fine => new CheckResult("headset", Ok, T("头显有回应。"), ""),
            HeadsetAnswer.Refused => new CheckResult("headset", Warning,
                T("找到头显了，但 VRChat 没在接收。先在头显里打开游戏，再在圆盘菜单的 Options 里打开 OSC。"),
                T("在头显里打开 VRChat，并在圆盘菜单的 Options → OSC 里打开 Enabled。")),
            _ => new CheckResult("headset", Warning,
                T("头显没有回应。"),
                T("确认头显已开机、和电脑连在同一个网络，并且 chatbox.host 填的是头显当前的 IP 地址。")),
        };
        return (pcSkipped, headsetResult);
    }

    private static string FormatSize(int megabytes) =>
        megabytes >= 1000 ? $"{megabytes / 1000.0:0.0} GB" : $"{megabytes} MB";

    /// <summary>Defense in depth: other programs and an AI will read this.</summary>
    private static IReadOnlyList<CheckResult> Clean(List<CheckResult> results, AppConfig config) =>
        results.Select(result => result with
        {
            Message = Redaction.Apply(result.Message, config),
            Fix = Redaction.Apply(result.Fix, config),
        }).ToList();

    /// <summary>Tells connection failures apart from HTTP errors without duplicating ChatTranslator's request code.</summary>
    private sealed class ServiceProbe() : DelegatingHandler(ChatTranslator.NewHandler())
    {
        public bool Unreachable { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            Unreachable = false;
            try
            {
                return await base.SendAsync(request, cancel);
            }
            catch (Exception e) when (e is HttpRequestException or IOException)
            {
                Unreachable = true;
                throw;
            }
        }
    }
}
