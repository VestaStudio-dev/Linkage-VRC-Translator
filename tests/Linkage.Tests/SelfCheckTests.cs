using System.Net;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace VrcTranslator.Tests;

/// <summary>Tests <see cref="SelfCheck"/> against a pretend translation service on 127.0.0.1 and validates the agent guide.</summary>
public sealed partial class SelfCheckTests : IDisposable
{
    private const string SecretKey = "sk-test-secret-key-987654321";

    private readonly HttpListener _service = new();
    private readonly UdpClient _vrchat = new(new IPEndPoint(IPAddress.Loopback, 0));
    private readonly DirectoryInfo _models = Directory.CreateTempSubdirectory("vrct-check-");
    private readonly int _port;
    private readonly List<string> _requests = [];
    private Func<HttpListenerContext, (int Status, string Body)> _reply =
        _ => (200, "data: {\"choices\":[{\"delta\":{\"content\":\"Your avatar is so cute!\"}}]}\ndata: [DONE]\n");

    public SelfCheckTests()
    {
        using (var probe = new TcpListener(IPAddress.Loopback, 0))
        {
            probe.Start();
            _port = ((IPEndPoint)probe.LocalEndpoint).Port;
        }
        _service.Prefixes.Add($"http://127.0.0.1:{_port}/");
        _service.Start();
        _ = ServeAsync();
    }

    [Fact]
    public async Task Everything_fine_reports_all_checks_and_ready()
    {
        var config = ReadyConfig();
        config.Translation.ApiKey = SecretKey;

        var results = await SelfCheck.RunAsync(config, WithMicrophone);

        Assert.Equal(["settings", "speechModel", "microphone", "service", "key", "translation", "vrchat", "headset"],
            results.Select(r => r.Id));
        Assert.Equal(0, SelfCheck.ExitCode(results));
        Assert.Equal(SelfCheck.Ok, ById(results, "settings").State);
        Assert.Equal(SelfCheck.Ok, ById(results, "speechModel").State);
        Assert.Equal(SelfCheck.Ok, ById(results, "microphone").State);
        Assert.Contains("Test Microphone", ById(results, "microphone").Message);
        Assert.Equal(SelfCheck.Ok, ById(results, "service").State);
        Assert.Equal(SelfCheck.Ok, ById(results, "key").State);
        Assert.Equal(SelfCheck.Ok, ById(results, "translation").State);
        // A model on this PC is loaded with a first sentence, and only the second one is timed.
        Assert.Equal(2, _requests.Count);
        var sentMessages = JsonDocument.Parse(_requests.Last()).RootElement.GetProperty("messages");
        Assert.Equal(Languages.Sample(config.From), sentMessages[sentMessages.GetArrayLength() - 1].GetProperty("content").GetString());
        Assert.Equal(SelfCheck.Ok, ById(results, "vrchat").State);
        Assert.Equal(SelfCheck.Skipped, ById(results, "headset").State);

        var report = SelfCheck.ToJson(results);
        Assert.DoesNotContain(SecretKey, report);
        Assert.DoesNotContain("127.0.0.1", report);
    }

    [Fact]
    public async Task A_key_put_where_the_name_of_a_variable_belongs_is_not_repeated()
    {
        var config = ReadyConfig();
        config.Translation.BaseUrl = Service.Cloud.BaseUrl;
        config.Translation.ApiKeyEnv = SecretKey;
        var results = await SelfCheck.RunAsync(config, WithMicrophone);
        Assert.Equal(SelfCheck.Missing, ById(results, "key").State);
        Assert.Contains("apiKeyEnv", ById(results, "key").Fix);
        Assert.DoesNotContain(SecretKey, SelfCheck.ToJson(results));
    }

    [Fact]
    public async Task Missing_key_for_cloud_service_marks_key_missing_and_skips_translation()
    {
        var config = ReadyConfig();
        config.Translation.BaseUrl = Service.Cloud.BaseUrl;
        config.Translation.Model = Service.Cloud.DefaultModel;
        config.Translation.ApiKey = "";
        config.Translation.ApiKeyEnv = "";

        var results = await SelfCheck.RunAsync(config, WithMicrophone);

        Assert.Equal(1, SelfCheck.ExitCode(results));
        Assert.Equal(SelfCheck.Ok, ById(results, "service").State);
        Assert.Equal(SelfCheck.Missing, ById(results, "key").State);
        Assert.Equal(SelfCheck.Skipped, ById(results, "translation").State);
        Assert.Empty(_requests);
    }

    [Fact]
    public async Task Open_service_skips_key_and_tries_translation_without_one()
    {
        var config = ReadyConfig();
        config.Translation.SwitchTo(Service.Open.BaseUrl, Service.Open.DefaultModel);
        var called = 0;

        var results = await SelfCheck.RunAsync(config, WithMicrophone, settingsProblem: null,
            createTranslator: (cfg, _) => new ChatTranslator(cfg, new FixedAnswer(() =>
            {
                called++;
                return (HttpStatusCode.OK, "data: {\"choices\":[{\"delta\":{\"content\":\"Your avatar is so cute!\"}}]}\ndata: [DONE]\n");
            })));

        Assert.Equal(0, SelfCheck.ExitCode(results));
        Assert.Equal(SelfCheck.Ok, ById(results, "service").State);
        Assert.Contains(Service.Open.DefaultModel, ById(results, "service").Message);
        Assert.Equal(SelfCheck.Skipped, ById(results, "key").State);
        Assert.Contains("API key", ById(results, "key").Message);
        Assert.Equal(SelfCheck.Ok, ById(results, "translation").State);
        Assert.Equal(1, called);
    }

    [Fact]
    public async Task Key_refused_by_service_marks_key_missing_and_never_leaks_the_key()
    {
        var config = ReadyConfig();
        config.Translation.ApiKey = SecretKey;
        _reply = _ => (401, $"{{\"error\":{{\"message\":\"invalid api key {SecretKey} from 127.0.0.1\"}}}}");

        var results = await SelfCheck.RunAsync(config, WithMicrophone);

        Assert.Equal(1, SelfCheck.ExitCode(results));
        Assert.Equal(SelfCheck.Ok, ById(results, "service").State);
        Assert.Equal(SelfCheck.Missing, ById(results, "key").State);
        Assert.Equal(SelfCheck.Skipped, ById(results, "translation").State);

        var report = SelfCheck.ToJson(results);
        Assert.DoesNotContain(SecretKey, report);
        Assert.DoesNotContain("127.0.0.1", report);
    }

    [Fact]
    public async Task Key_and_ip_are_never_in_the_report_even_when_echoed_by_a_server_error()
    {
        var config = ReadyConfig();
        config.Translation.ApiKey = SecretKey;
        _reply = _ => (500, $"{{\"error\":{{\"message\":\"failed for {SecretKey} at 127.0.0.1\"}}}}");

        var results = await SelfCheck.RunAsync(config, WithMicrophone);

        Assert.Equal(1, SelfCheck.ExitCode(results));
        Assert.Equal(SelfCheck.Missing, ById(results, "translation").State);
        var report = SelfCheck.ToJson(results);
        Assert.DoesNotContain(SecretKey, report);
        Assert.DoesNotContain("127.0.0.1", report);
    }

    [Fact]
    public async Task Service_not_there_marks_service_missing_without_leaking_ip()
    {
        _service.Close();
        var config = ReadyConfig();
        config.Translation.ApiKey = SecretKey;

        var results = await SelfCheck.RunAsync(config, WithMicrophone);

        Assert.Equal(1, SelfCheck.ExitCode(results));
        Assert.Equal(SelfCheck.Missing, ById(results, "service").State);
        Assert.Equal(SelfCheck.Skipped, ById(results, "translation").State);
        var report = SelfCheck.ToJson(results);
        Assert.DoesNotContain(SecretKey, report);
        Assert.DoesNotContain("127.0.0.1", report);
    }

    [Fact]
    public async Task No_speech_model_marks_speechModel_missing()
    {
        var config = ReadyConfig(createSpeechModel: false);

        var results = await SelfCheck.RunAsync(config, WithMicrophone);

        Assert.Equal(1, SelfCheck.ExitCode(results));
        Assert.Equal(SelfCheck.Missing, ById(results, "speechModel").State);
        Assert.Equal(SelfCheck.Ok, ById(results, "translation").State);
    }

    [Fact]
    public async Task No_microphone_marks_microphone_missing()
    {
        var config = ReadyConfig();

        var results = await SelfCheck.RunAsync(config, NoMicrophones);

        Assert.Equal(1, SelfCheck.ExitCode(results));
        Assert.Equal(SelfCheck.Missing, ById(results, "microphone").State);
    }

    [Fact]
    public async Task Microphone_check_follows_automatic_windows_default_and_named_settings()
    {
        var mixer = new SoundDevice("mixer", "Voicemeeter Out B1 (VB-Audio Voicemeeter VAIO)", "VB-Audio Voicemeeter VAIO");
        var real = new SoundDevice("mic", "麦克风 (fifine Microphone)", "fifine Microphone");
        (IReadOnlyList<SoundDevice>, string?, string?) Devices() => ([mixer, real], mixer.Id, null);

        var automatic = ReadyConfig();
        var autoResult = ById(await SelfCheck.RunAsync(automatic, Devices), "microphone");
        Assert.Equal(SelfCheck.Ok, autoResult.State);
        Assert.Contains("fifine Microphone", autoResult.Message);

        var windows = ReadyConfig();
        windows.Microphone = AudioDevices.WindowsDefault;
        var winResult = ById(await SelfCheck.RunAsync(windows, Devices), "microphone");
        Assert.Equal(SelfCheck.Ok, winResult.State);
        Assert.Contains("Voicemeeter", winResult.Message);

        var named = ReadyConfig();
        named.Microphone = "fifine";
        var namedResult = ById(await SelfCheck.RunAsync(named, Devices), "microphone");
        Assert.Equal(SelfCheck.Ok, namedResult.State);
        Assert.Contains("fifine Microphone", namedResult.Message);

        var missing = ReadyConfig();
        missing.Microphone = "No Such Mic";
        var missingResult = ById(await SelfCheck.RunAsync(missing, Devices), "microphone");
        Assert.Equal(SelfCheck.Missing, missingResult.State);
    }

    [Fact]
    public async Task Local_models_report_which_one_is_used_whether_files_exist_and_try_it()
    {
        // Missing files for Small -> service missing, mentions model name, skips translation.
        var missing = ReadyConfig();
        missing.Translation.SwitchTo(Service.BuiltIn.BaseUrl, LocalModel.Light.Name);
        var missingResults = await SelfCheck.RunAsync(missing, WithMicrophone);
        Assert.Equal(1, SelfCheck.ExitCode(missingResults));
        Assert.Equal(SelfCheck.Missing, ById(missingResults, "service").State);
        Assert.Contains(LocalModel.Light.Name, ById(missingResults, "service").Message);
        Assert.Equal(SelfCheck.Skipped, ById(missingResults, "translation").State);

        // Unsupported languages for Tiny -> service missing, mentions model name.
        var unsupported = ReadyConfig();
        unsupported.To = "fr";
        unsupported.Translation.SwitchTo(Service.BuiltIn.BaseUrl, LocalModel.Tiny.Name);
        var unsupportedResults = await SelfCheck.RunAsync(unsupported, WithMicrophone);
        Assert.Equal(1, SelfCheck.ExitCode(unsupportedResults));
        Assert.Equal(SelfCheck.Missing, ById(unsupportedResults, "service").State);
        Assert.Contains(LocalModel.Tiny.Name, ById(unsupportedResults, "service").Message);

        // Present files for Small -> service ok naming the model, tries it via the pretend server.
        CreateDummySpeechModel(missing.Speech.ModelDir, ModelFiles.LightTranslation);
        var smallResults = await SelfCheck.RunAsync(missing, WithMicrophone, settingsProblem: null,
            createTranslator: (cfg, probe) => new ChatTranslator(cfg, probe)
            {
                Engine = _ => Task.FromResult(new EngineAddress($"http://127.0.0.1:{_port}/v1", "test")),
            });
        Assert.Equal(0, SelfCheck.ExitCode(smallResults));
        Assert.Equal(SelfCheck.Ok, ById(smallResults, "service").State);
        Assert.Contains(LocalModel.Light.Name, ById(smallResults, "service").Message);
        Assert.Equal(SelfCheck.Ok, ById(smallResults, "translation").State);

        // Tiny zh -> zh-tw needs no files -> service ok and real translation succeeds.
        var tinyTw = ReadyConfig();
        tinyTw.To = "zh-tw";
        tinyTw.Translation.SwitchTo(Service.BuiltIn.BaseUrl, LocalModel.Tiny.Name);
        var tinyResults = await SelfCheck.RunAsync(tinyTw, WithMicrophone);
        Assert.Equal(0, SelfCheck.ExitCode(tinyResults));
        Assert.Equal(SelfCheck.Ok, ById(tinyResults, "service").State);
        Assert.Contains(LocalModel.Tiny.Name, ById(tinyResults, "service").Message);
        Assert.Equal(SelfCheck.Ok, ById(tinyResults, "translation").State);
    }

    [Fact]
    public async Task Only_subtitles_are_ready_without_anything_that_translates()
    {
        var config = ReadyConfig();
        config.Translation.ApiKey = "";
        (config.OnlySubtitles, config.To) = (true, config.From);

        var results = await SelfCheck.RunAsync(config, WithMicrophone);

        Assert.Equal(0, SelfCheck.ExitCode(results));
        Assert.Contains("只出字幕", ById(results, "settings").Message);
        Assert.All(["service", "key", "translation"], id => Assert.Equal(SelfCheck.Skipped, ById(results, id).State));
        Assert.Empty(_requests);
    }

    [Fact]
    public async Task Closed_vrchat_is_only_a_warning_and_still_ready()
    {
        var config = ReadyConfig();
        _vrchat.Dispose();

        var results = await SelfCheck.RunAsync(config, WithMicrophone);

        Assert.Equal(0, SelfCheck.ExitCode(results));
        Assert.Equal(SelfCheck.Warning, ById(results, "vrchat").State);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-an-ip")]
    [InlineData("127.0.0.2")]
    public async Task Headset_check_reports_invalid_address_without_leaking_any_ip(string host)
    {
        var config = ReadyConfig();
        config.Chatbox.Host = host;

        var results = await SelfCheck.RunAsync(config, WithMicrophone);

        Assert.Equal(1, SelfCheck.ExitCode(results));
        Assert.Equal(SelfCheck.Skipped, ById(results, "vrchat").State);
        Assert.Equal(SelfCheck.Missing, ById(results, "headset").State);
        var report = SelfCheck.ToJson(results);
        Assert.DoesNotMatch(@"\b\d{1,3}(?:\.\d{1,3}){3}\b", report);
    }

    [Fact]
    public void Every_json_example_in_the_agent_guide_loads_as_AppConfig_with_no_unknown_fields()
    {
        var guide = File.ReadAllText(GuidePath());
        var examples = JsonBlock().Matches(guide).Select(match => match.Groups[1].Value).ToList();
        Assert.True(examples.Count >= 2, "Expected at least a cloud example and a local Ollama example in the guide.");

        var strict = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        };

        foreach (var json in examples)
        {
            var parsed = JsonSerializer.Deserialize<AppConfig>(json, strict);
            Assert.NotNull(parsed);

            var file = Path.Combine(_models.FullName, $"{Guid.NewGuid():N}.json");
            File.WriteAllText(file, json);
            var loaded = AppConfig.Load(file);

            Assert.Contains(loaded.From, Languages.Spoken);
            Assert.Contains(loaded.To, Languages.Targets);
            Assert.NotEqual(loaded.From, loaded.To);
            Assert.True(TranslationConfig.IsAddress(loaded.Translation.BaseUrl));
            Assert.NotEmpty(loaded.Translation.Model);
        }
    }

    private AppConfig ReadyConfig(bool createSpeechModel = true)
    {
        var config = new AppConfig
        {
            From = "zh",
            To = "en",
            Speech = new SpeechConfig { ModelDir = _models.FullName },
            Translation = new TranslationConfig
            {
                BaseUrl = $"http://127.0.0.1:{_port}/v1",
                Model = "test-model",
                ReasoningEffort = null,
            },
            Chatbox = new ChatboxConfig
            {
                Enabled = true,
                Host = ChatboxConfig.ThisPc,
                Port = ((IPEndPoint)_vrchat.Client.LocalEndPoint!).Port,
            },
        };
        if (createSpeechModel) CreateDummySpeechModel(config.Speech.ModelDir, ModelFiles.For(config.From));
        return config;
    }

    private static void CreateDummySpeechModel(string directory, ModelPackage package)
    {
        var models = new ModelFiles(directory);
        foreach (var file in package.Files)
        {
            var path = models.Find(file);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var stream = File.Create(path);
            stream.SetLength(file.Size);
        }
    }

    private static (IReadOnlyList<SoundDevice> Devices, string? Usual, string? Calls) WithMicrophone() =>
        ([new SoundDevice("mic-1", "Test Microphone (USB Audio)", "USB Audio")], "mic-1", null);

    private static (IReadOnlyList<SoundDevice> Devices, string? Usual, string? Calls) NoMicrophones() => ([], null, null);

    private static CheckResult ById(IReadOnlyList<CheckResult> results, string id) =>
        results.Single(result => result.Id == id);

    private static string GuidePath([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "packaging", "给 AI 看的说明 (for AI agents).md"));

    private async Task ServeAsync()
    {
        try
        {
            while (true)
            {
                var context = await _service.GetContextAsync();
                using var reader = new StreamReader(context.Request.InputStream, Encoding.UTF8);
                _requests.Add(await reader.ReadToEndAsync());
                var (status, body) = _reply(context);
                context.Response.StatusCode = status;
                context.Response.Close(Encoding.UTF8.GetBytes(body), willBlock: false);
            }
        }
        catch (Exception e) when (e is HttpListenerException or ObjectDisposedException) { }
    }

    private sealed class FixedAnswer(Func<(HttpStatusCode Status, string Body)> reply) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            var (status, body) = reply();
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
        }
    }

    [GeneratedRegex(@"```json\s*\r?\n(.*?)\r?\n```", RegexOptions.Singleline)]
    private static partial Regex JsonBlock();

    public void Dispose()
    {
        _service.Close();
        _vrchat.Dispose();
        if (_models.Exists) _models.Delete(recursive: true);
    }
}

[Collection("Interface language")]
public sealed class SelfCheckLanguageTests : IDisposable
{
    public void Dispose() => Texts.Use(Texts.Chinese);

    [Fact]
    public async Task Reports_messages_in_the_window_language()
    {
        Texts.Use("en");
        var config = new AppConfig
        {
            From = "zh",
            To = "en",
            Speech = new SpeechConfig { ModelDir = Path.Combine(Path.GetTempPath(), "vrct-missing-" + Guid.NewGuid().ToString("N")) },
            Translation = new TranslationConfig { BaseUrl = Service.Cloud.BaseUrl, Model = Service.Cloud.DefaultModel },
            Chatbox = new ChatboxConfig { Enabled = false },
        };

        var results = await SelfCheck.RunAsync(config, () => ([], null, null));
        Assert.Contains("Settings look good", results.Single(r => r.Id == "settings").Message);
        Assert.Contains("speech model", results.Single(r => r.Id == "speechModel").Message);
        Assert.Contains("no microphone", results.Single(r => r.Id == "microphone").Message);
        Assert.Contains("API key", results.Single(r => r.Id == "key").Message);
    }
}
