using System.Text;
using NAudio.CoreAudioApi;
using VrcTranslator;
using VrcTranslator.Cli;

const string Usage = """
    命令行版，用于测试和对比效果。

    用法：VrcTranslator.Cli [选项]

      （不带选项）      听麦克风，翻译后发到 VRChat 聊天框
      --setup           下载所选语言需要的语音模型（只需一次）
      --check [文件]    检查配置、模型、麦克风、翻译服务和电脑硬件；给文件名时写入 JSON 报告
      --list-mics       列出麦克风，并标出自动选中的那一个
      --text            手动输入文字来翻译，不用麦克风
      --wav <文件>      用录音文件代替麦克风，方便对比测试
      --no-chatbox      只在窗口里显示，不发到 VRChat
      --config <文件>   指定配置文件（默认 config.json）
      --from / --to     临时改语言，例如 --from zh --to ja
      --subtitles       不翻译，说什么就显示什么
    """;

Unattended.Enable();
Unattended.StayAwake(true);
Console.OutputEncoding = Encoding.UTF8;
if (!Console.IsInputRedirected) Console.InputEncoding = Encoding.Unicode;

using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    stop.Cancel();
};

try
{
    var options = Options.Parse(args);
    if (options.Has("--help"))
    {
        Console.WriteLine(Usage);
        return 0;
    }

    if (options.Has("--check")) return await RunCheckAsync(options, stop.Token);

    var config = LoadConfig(options);
    if (options.Has("--list-mics"))
    {
        var (devices, usual, calls) = AudioDevices.Read(DataFlow.Capture);
        var picked = AudioDevices.PickMicrophone(devices, usual, calls);
        foreach (var device in devices)
            Console.WriteLine(device.Id == picked?.Id ? $"* {device.Name}（自动）" : $"  {device.Name}");
    }
    else if (options.Has("--setup"))
    {
        var shown = -1;
        await new ModelFiles(config.Speech.ModelDir).DownloadAsync(ModelFiles.For(config.From), new Progress<double>(done =>
        {
            if ((int)(done * 100) > shown) Console.Write($"\r正在下载语音模型（{ModelFiles.For(config.From).Megabytes} MB）：{shown = (int)(done * 100)}%");
        }), stop.Token);
        Console.WriteLine();
        Console.WriteLine("语音模型准备好了。");
    }
    else
    {
        using var typed = Console.IsInputRedirected
            ? new StreamReader(Console.OpenStandardInput(), Encoding.UTF8)
            : Console.In;
        var input = new SessionInput(options.Value("--wav"), options.Has("--text") ? typed : null);
        if (input.Text == null && !new ModelFiles(config.Speech.ModelDir).Has(ModelFiles.For(config.From)))
            throw new UserFacingException("还没有语音识别模型，请先用 --setup 下载。");
        // Counted beside the settings, so that the limit of a day holds here too.
        using var meter = new UsageMeter("usage.json");
        UsageMeter.Shared = meter;
        await new Session(config, new ConsoleObserver(config), input).RunAsync(stop.Token);
    }
    return 0;
}
catch (OperationCanceledException) when (stop.IsCancellationRequested)
{
    return 0;
}
catch (UserFacingException e)
{
    Console.Error.WriteLine(e.Message);
    return 1;
}

static async Task<int> RunCheckAsync(Options options, CancellationToken cancel)
{
    var reportPath = options.Value("--check");
    try
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(TimeSpan.FromSeconds(60));
        Texts.Use("");
        var (config, problem) = TryLoadConfig(options);
        Texts.Use(config.Interface.Language);
        var results = await SelfCheck.RunAsync(config, microphones: null, problem, limit.Token);
        if (!string.IsNullOrEmpty(reportPath))
        {
            SelfCheck.WriteReport(reportPath, results);
        }
        else
        {
            ShowHardware(config);
            Console.WriteLine();
            foreach (var result in results)
            {
                Console.WriteLine($"[{result.State}] {result.Id}: {result.Message}");
                if (result.Fix.Length > 0) Console.WriteLine($"    -> {result.Fix}");
            }
        }
        return SelfCheck.ExitCode(results);
    }
    catch (OperationCanceledException) when (cancel.IsCancellationRequested)
    {
        return 0;
    }
    catch (Exception e) when (!string.IsNullOrEmpty(reportPath))
    {
        Console.Error.WriteLine(e.Message);
        return 2;
    }
}

static (AppConfig Config, string? Problem) TryLoadConfig(Options options)
{
    var path = options.Value("--config") ?? "config.json";
    if (options.Has("--config") && !File.Exists(path))
        return (AppConfig.Default(), $"找不到配置文件 {path}。");
    AppConfig config;
    string? problem = null;
    if (!File.Exists(path)) config = AppConfig.Default();
    else
    {
        try
        {
            config = AppConfig.Load(path);
        }
        catch (Exception e) when (e is System.Text.Json.JsonException or InvalidDataException)
        {
            config = AppConfig.Default();
            problem = Texts.T("设置文件 config.json 格式有错，没法读取。");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            config = AppConfig.Default();
            problem = Texts.T("设置文件 config.json 打不开，可能正被别的程序占用。");
        }
    }
    config.From = options.Value("--from") ?? config.From;
    config.To = options.Value("--to") ?? config.To;
    if (options.Has("--to")) config.OnlySubtitles = false;
    if (options.Has("--subtitles")) config.OnlySubtitles = true;
    if (options.Has("--no-chatbox")) config.Chatbox.Enabled = false;
    return (config, problem);
}

static AppConfig LoadConfig(Options options)
{
    var path = options.Value("--config") ?? "config.json";
    if (options.Has("--config") && !File.Exists(path)) throw new UserFacingException($"找不到配置文件 {path}。");
    var config = File.Exists(path) ? AppConfig.Load(path) : AppConfig.Default();
    config.From = options.Value("--from") ?? config.From;
    config.To = options.Value("--to") ?? config.To;
    if (options.Has("--to")) config.OnlySubtitles = false;
    if (options.Has("--subtitles")) config.OnlySubtitles = true;
    if (options.Has("--no-chatbox")) config.Chatbox.Enabled = false;
    return config;
}

static void ShowHardware(AppConfig config)
{
    var hardware = Hardware.Detect();
    var local = LocalModel.InUse(config);
    Console.WriteLine($"显卡：{hardware.Gpu}（{hardware.GpuMemoryGb:0} GB 显存）");
    Console.WriteLine($"内存：{hardware.MemoryGb:0} GB，CPU 线程：{hardware.Threads}");
    Console.WriteLine("语音识别：在本机用 CPU 运行，不占显存。");
    Console.WriteLine(local == LocalModel.Tiny
        ? "翻译：使用超轻量本机模型，只用 CPU，不占显卡。"
        : hardware.HasRoomForModel(config.Chatbox.OnHeadset)
            ? "翻译：这台电脑带得动自带的小模型，不占显卡。"
            : "翻译：这台电脑可能带不动较大的本机模型，推荐云端服务，或者试试超轻量模型。");
}

internal sealed class Options
{
    private static readonly string[] Flags = ["--help", "--setup", "--list-mics", "--text", "--no-chatbox", "--subtitles"];
    private static readonly string[] Values = ["--wav", "--config", "--from", "--to"];
    private readonly Dictionary<string, string> _given = new();

    public static Options Parse(string[] args)
    {
        var options = new Options();
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] == "--check")
                options._given["--check"] = i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal) ? args[++i] : "";
            else if (Flags.Contains(args[i])) options._given[args[i]] = "";
            else if (Values.Contains(args[i]) && i + 1 < args.Length) options._given[args[i]] = args[++i];
            else throw new UserFacingException($"不认识的选项 {args[i]}，用 --help 查看用法。");
        }
        return options;
    }

    public bool Has(string name) => _given.ContainsKey(name);
    public string? Value(string name) => _given.GetValueOrDefault(name);
}
