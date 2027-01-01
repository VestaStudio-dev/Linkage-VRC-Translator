using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace VrcTranslator;

public sealed class AppConfig
{
    public string From { get; set; } = "zh";
    public string To { get; set; } = "en";

    /// <summary>
    /// Shows everything in the language it was said in and translates nothing, neither what the player says nor what
    /// others say. <see cref="To"/> is kept for later. Needs no translation service.
    /// </summary>
    public bool OnlySubtitles { get; set; }

    /// <summary>The language in which others read and hear what the player says.</summary>
    [JsonIgnore]
    public string Shown => OnlySubtitles ? Languages.WrittenForm(From) : To;

    /// <summary>What has to be set up before anything can be translated, or null when nothing is missing or nothing gets translated.</summary>
    public string? FindMissing() => OnlySubtitles ? null : Translation.FindMissing();

    /// <summary>More languages to translate into at the same time, for rooms where not everybody shares one.</summary>
    public List<string> AlsoTo { get; set; } = [];

    /// <summary>Also translates what other players say, for reading on this PC only.</summary>
    public bool ListenToOthers { get; set; }

    /// <summary>Shows the names of those who speak instead of numbers, as far as it is known who it is.</summary>
    public bool ShowNames { get; set; } = true;

    /// <summary>Id of a <see cref="VrcTranslator.Tone"/> that the translation should be spoken in.</summary>
    public string Tone { get; set; } = "natural";

    /// <summary>Empty picks automatically, <see cref="AudioDevices.WindowsDefault"/> uses Windows' default, anything else matches part of the name.</summary>
    public string Microphone { get; set; } = "";

    /// <summary>Ignores what is said while muted in VRChat. Turn off to "speak" through the chatbox while muted.</summary>
    public bool PauseWhenMuted { get; set; } = true;

    /// <summary>Helps the translator understand common internet slang and memes by meaning instead of literally.</summary>
    public bool Memes { get; set; } = true;

    public SpeechConfig Speech { get; set; } = new();
    public TranslationConfig Translation { get; set; } = new();
    public ChatboxConfig Chatbox { get; set; } = new();
    public VoiceConfig Voice { get; set; } = new();
    public ExtrasConfig Extras { get; set; } = new();
    public AvatarConfig Avatar { get; set; } = new();
    public HeartRateConfig HeartRate { get; set; } = new();
    public InterfaceConfig Interface { get; set; } = new();
    public SignsConfig Signs { get; set; } = new();
    public OverlayConfig Overlay { get; set; } = new();

    /// <summary>Terms whose VRChat meaning a general model would miss.</summary>
    public Dictionary<string, string> Glossary { get; set; } = new();

    /// <summary>A translation that contains one of these is not sent to the game.</summary>
    public List<string> BlockedWords { get; set; } = [];

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        // Whoever writes into the file by hand, or lets an AI do it, must not lose everything over a pair of quotes.
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        // Keep Chinese text readable in the file.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { IgnoreMissingParts } },
    };

    /// <summary>Keeps the default when a file says null where a value is needed.</summary>
    private static void IgnoreMissingParts(JsonTypeInfo type)
    {
        var nullability = new NullabilityInfoContext();
        foreach (var property in type.Properties)
        {
            if (property.Set is not { } set || property.AttributeProvider is not PropertyInfo info ||
                nullability.Create(info).WriteState == NullabilityState.Nullable) continue;
            property.Set = (target, value) =>
            {
                if (value != null) set(target, value);
            };
        }
    }

    public static AppConfig Load(string path)
    {
        var config = JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(path), JsonOptions)
            ?? throw new InvalidDataException($"{path} is empty.");
        config.Repair();
        return config;
    }

    /// <summary>
    /// The file is also edited by hand and by the player's AI. A number that makes no sense must not keep the
    /// translator from working.
    /// </summary>
    private void Repair()
    {
        AlsoTo.RemoveAll(string.IsNullOrWhiteSpace);
        BlockedWords.RemoveAll(string.IsNullOrWhiteSpace);
        foreach (var (word, _) in Glossary.Where(entry => entry.Value == null).ToList()) Glossary.Remove(word);
        foreach (var (address, _) in Translation.Saved.Where(entry => entry.Value == null).ToList()) Translation.Saved.Remove(address);

        Speech.MinSilence = Math.Clamp(Speech.MinSilence, 0.1f, 5);
        Speech.MaxSpeech = Math.Clamp(Speech.MaxSpeech, 2, 60);
        Speech.VadThreshold = Math.Clamp(Speech.VadThreshold, 0.05f, 0.95f);
        Speech.Threads = Math.Clamp(Speech.Threads, 1, Environment.ProcessorCount);
        Speech.PartialIntervalMs = Math.Max(Speech.PartialIntervalMs, 0);
        Translation.ContextTurns = Math.Clamp(Translation.ContextTurns, 0, 50);
        Translation.TimeoutSeconds = Math.Clamp(Translation.TimeoutSeconds, 2, 300);
        if (!Enum.IsDefined(Translation.Usage)) Translation.Usage = UsageMode.Normal;
        if (!double.IsFinite(Translation.DailyLimit) || Translation.DailyLimit < 0) Translation.DailyLimit = new TranslationConfig().DailyLimit;
        if (Chatbox.Port is < 1 or > 65535) Chatbox.Port = new ChatboxConfig().Port;
        Chatbox.MinIntervalMs = Math.Clamp(Chatbox.MinIntervalMs, 500, 60_000);
        Chatbox.PageHoldMs = Math.Clamp(Chatbox.PageHoldMs, 500, 60_000);
        if (!Enum.IsDefined(Overlay.Style)) Overlay.Style = OverlayStyle.Bubble;
        Overlay.Size = double.IsFinite(Overlay.Size) && Overlay.Size > 0
            ? Math.Clamp(Overlay.Size, OverlayLayout.MinSize, OverlayLayout.MaxSize)
            : OverlayLayout.MediumSize;
        Overlay.Width = double.IsFinite(Overlay.Width) && Overlay.Width is > 0 and <= 1
            ? Math.Clamp(Overlay.Width, OverlayLayout.MinWidthFraction, OverlayLayout.MaxWidthFraction)
            : OverlayLayout.DefaultWidth;
        Overlay.Left = double.IsFinite(Overlay.Left) && Overlay.Left is >= 0 and <= 1
            ? Math.Clamp(Overlay.Left, 0.0, Math.Max(0.0, 1.0 - Overlay.Width))
            : Math.Clamp(OverlayLayout.DefaultLeft, 0.0, Math.Max(0.0, 1.0 - Overlay.Width));
        Overlay.Top = double.IsFinite(Overlay.Top) && Overlay.Top is >= 0 and <= 1
            ? Overlay.Top
            : OverlayLayout.DefaultTop;
    }

    /// <summary>The settings a new user starts with, taken from config.example.json.</summary>
    public static AppConfig Default()
    {
        using var stream = typeof(AppConfig).Assembly.GetManifestResourceStream("default-config.json")!;
        return JsonSerializer.Deserialize<AppConfig>(stream, JsonOptions)!;
    }

    /// <summary>The same for somebody who reads the given language, as they most likely speak it too.</summary>
    /// <param name="spoken">Set when it is known better what they speak.</param>
    public static AppConfig DefaultFor(string interfaceLanguage, string? spoken = null)
    {
        var config = Default();
        if (interfaceLanguage is Texts.Chinese or Texts.Traditional)
        {
            if (spoken == "yue") config.From = spoken;
            return config;
        }
        config.From = spoken ?? interfaceLanguage;
        config.To = config.From == "en" ? "ja" : "en";
        // The words in it are Chinese ones.
        config.Glossary.Clear();
        return config;
    }

    public void Save(string path)
    {
        // Write next to the old file first, so a crash cannot leave a half-written one.
        var partial = path + ".part";
        try
        {
            File.WriteAllText(partial, JsonSerializer.Serialize(this, JsonOptions));
            File.Move(partial, path, overwrite: true);
        }
        catch
        {
            // There are keys in it, and nobody would think of deleting them there.
            File.Delete(partial);
            throw;
        }
    }
}

public sealed class SpeechConfig
{
    public string ModelDir { get; set; } = "models";

    /// <summary>Pause, in seconds, that ends a sentence. Lower is faster but cuts more sentences in half.</summary>
    public float MinSilence { get; set; } = 0.45f;

    /// <summary>After this many seconds a sentence is cut at the first short dip instead of a full pause.</summary>
    public float MaxSpeech { get; set; } = 12f;

    public float VadThreshold { get; set; } = 0.5f;
    public int Threads { get; set; } = 4;

    /// <summary>How often the unfinished sentence is re-recognized for live display; 0 turns it off.</summary>
    public int PartialIntervalMs { get; set; } = 500;

    /// <summary>Starts translating at the first short pause instead of waiting for <see cref="MinSilence"/>.</summary>
    public bool PrepareEarly { get; set; } = true;
}

public sealed class TranslationConfig
{
    /// <summary>Base URL of any OpenAI-compatible API, up to but not including /chat/completions.</summary>
    public string BaseUrl { get; set; } = Service.BuiltIn.BaseUrl;
    public string Model { get; set; } = LocalModel.Standard.Name;

    /// <summary>Name of the environment variable holding the API key. Preferred over <see cref="ApiKey"/>.</summary>
    public string ApiKeyEnv { get; set; } = "";
    public string ApiKey { get; set; } = "";

    /// <summary>What was last used with each service, by base URL, so switching between them loses nothing.</summary>
    public Dictionary<string, SavedService> Saved { get; set; } = new();

    /// <summary>Sent as reasoning_effort when set. "none" stops local thinking models from thinking first.</summary>
    public string? ReasoningEffort { get; set; } = "none";

    public double Temperature { get; set; } = 0.3;

    /// <summary>Earlier sentences to send along. For an online service, <see cref="Usage"/> may allow fewer.</summary>
    public int ContextTurns { get; set; } = 6;
    public double ContextMinutes { get; set; } = 5;
    public int TimeoutSeconds { get; set; } = 10;

    /// <summary>How much to send along with each sentence to an online service, see <see cref="UsagePlan"/>.</summary>
    [JsonConverter(typeof(UsageModeConverter))]
    public UsageMode Usage { get; set; } = UsageMode.Normal;

    private sealed class UsageModeConverter() : FallbackEnumConverter<UsageMode>(UsageMode.Normal);

    /// <summary>About how many dollars a day online translating may cost before it stops; 0 for no limit.</summary>
    public double DailyLimit { get; set; } = 0.3;

    /// <summary>Whether the service runs on this PC.</summary>
    [JsonIgnore]
    public bool IsLocal =>
        Uri.TryCreate(BaseUrl, UriKind.Absolute, out var address) && address.Scheme is "http" or "https" && address.IsLoopback;

    /// <summary>
    /// Whether a key would travel where others can read it. On this PC and in the home network an address without
    /// encryption is common and stays allowed.
    /// </summary>
    [JsonIgnore]
    public bool ExposesKey => IsOpenToOthers(BaseUrl) && ResolveApiKey().Length > 0;

    public static string ExposedKey => T("这个地址是 http 开头，没有加密，key 在路上会被别人看到，所以没有发出去。换成 https 开头的地址。");

    /// <summary>Whether the address has no encryption and leads out to the internet.</summary>
    public static bool IsOpenToOthers(string text)
    {
        if (!Uri.TryCreate(text, UriKind.Absolute, out var address) || address.Scheme is not ("http" or "ws") || address.IsLoopback) return false;
        if (!IPAddress.TryParse(address.DnsSafeHost, out var ip)) return true;
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (ip.AddressFamily == AddressFamily.InterNetworkV6) return !(ip.IsIPv6LinkLocal || ip.IsIPv6UniqueLocal);
        return ip.GetAddressBytes() is not ([10, ..] or [192, 168, ..] or [169, 254, ..] or [172, >= 16 and <= 31, ..]);
    }

    /// <summary>What still has to be entered before anything can be translated, or null when everything is there.</summary>
    public string? FindMissing()
    {
        if (!IsAddress(BaseUrl)) return T("翻译服务的接口地址不对，在“设置”里检查一下。");
        var service = Service.Find(BaseUrl);
        if (service is { NeedsKey: true } && ResolveApiKey().Length == 0)
            return T($"还没有填 {T(service.Name)} 的 API key：在“设置”里贴进去，再点“试翻一句”。");
        if (ExposesKey) return ExposedKey;
        if (Model.Length > 0) return null;
        return service?.IsLocal == true
            ? T("还没选用什么来翻译：在“设置”里选一个云端服务，或者下载本机的模型。")
            : T("还没有选翻译模型：在“设置”里选一个，再点“试翻一句”。");
    }

    public static bool IsAddress(string text) =>
        Uri.TryCreate(text, UriKind.Absolute, out var address) && address.Scheme is "http" or "https" &&
        // A name and password in the address would be shown in messages.
        address.UserInfo.Length == 0;

    /// <summary>Turns what somebody pasted into a base URL.</summary>
    public static string CleanAddress(string text)
    {
        text = text.Trim().TrimEnd('/');
        const string call = "/chat/completions";
        if (text.EndsWith(call, StringComparison.OrdinalIgnoreCase)) text = text[..^call.Length];
        if (text.Length == 0 || text.Contains("://")) return text;
        var isNearby = text.StartsWith("localhost", StringComparison.OrdinalIgnoreCase) || char.IsAsciiDigit(text[0]);
        return (isNearby ? "http://" : "https://") + text;
    }

    /// <summary>Gets or creates what is remembered for <paramref name="baseUrl"/>.</summary>
    public SavedService SavedFor(string baseUrl)
    {
        if (!Saved.TryGetValue(baseUrl, out var saved)) Saved[baseUrl] = saved = new SavedService();
        return saved;
    }

    /// <summary>Moves a key written in the file by hand into Windows' encrypted storage under its own service.</summary>
    public void ProtectPlainKey()
    {
        if (ApiKey.Trim() is { Length: > 0 } key && BaseUrl.Length > 0) SavedFor(BaseUrl).ApiKey = key;
        ApiKey = "";
    }

    /// <summary>
    /// Switches to another service while keeping the old service's key and model under its own address,
    /// so a key is never sent to a different host.
    /// </summary>
    /// <param name="model">Model to use with the new service, or null to restore the one last used with it.</param>
    public void SwitchTo(string baseUrl, string? model = null)
    {
        ProtectPlainKey();
        if (BaseUrl.Length > 0 && Model.Length > 0) SavedFor(BaseUrl).Model = Model;

        BaseUrl = baseUrl;
        // A key from the environment belongs to the old service and must not be sent to another one.
        ApiKeyEnv = "";
        // Only Ollama is known to understand this for every model.
        ReasoningEffort = Service.Find(baseUrl) == Service.Ollama ? "none" : null;
        Model = model ?? Saved.GetValueOrDefault(baseUrl)?.Model ?? "";
        if (baseUrl.Length > 0 && Model.Length > 0) SavedFor(baseUrl).Model = Model;
    }

    /// <summary>A copy that later changes to the settings do not reach.</summary>
    public TranslationConfig Copy()
    {
        var copy = (TranslationConfig)MemberwiseClone();
        copy.Saved = Saved.ToDictionary(entry => entry.Key, entry => new SavedService
        {
            Model = entry.Value.Model,
            AutoFreeModel = entry.Value.AutoFreeModel,
            ProtectedKey = entry.Value.ProtectedKey,
        });
        return copy;
    }

    public string ResolveApiKey()
    {
        var fromEnv = ApiKeyEnv.Length > 0 ? Environment.GetEnvironmentVariable(ApiKeyEnv) : null;
        if (!string.IsNullOrWhiteSpace(fromEnv)) return fromEnv;
        // Only somebody who edits the file puts one there, so it is newer than what is remembered.
        return ApiKey.Length > 0 ? ApiKey : Saved.GetValueOrDefault(BaseUrl)?.ApiKey ?? "";
    }
}

public sealed class SavedService
{
    private string? _autoFreeModel;

    public string Model { get; set; } = "";

    /// <summary>Model picked automatically as a free fallback, so a paid model may replace it once the account has credit.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? AutoFreeModel
    {
        get => Model.Length > 0 && Model == _autoFreeModel ? _autoFreeModel : null;
        set => _autoFreeModel = string.IsNullOrEmpty(value) ? null : value;
    }

    /// <summary>Whether <see cref="Model"/> was only picked automatically as a free fallback.</summary>
    [JsonIgnore]
    public bool IsAutoFree => AutoFreeModel != null;

    /// <summary>The API key, encrypted by Windows so that only this user on this PC can read it.</summary>
    public string ProtectedKey { get; set; } = "";

    [JsonIgnore]
    public string ApiKey
    {
        get
        {
            if (ProtectedKey.Length == 0) return "";
            try
            {
                return Encoding.UTF8.GetString(
                    ProtectedData.Unprotect(Convert.FromBase64String(ProtectedKey), null, DataProtectionScope.CurrentUser));
            }
            catch (Exception e) when (e is CryptographicException or FormatException)
            {
                // Copied from another PC or user. The key has to be entered again.
                return "";
            }
        }
        set => ProtectedKey = value.Length == 0 ? "" : Convert.ToBase64String(
            ProtectedData.Protect(Encoding.UTF8.GetBytes(value), null, DataProtectionScope.CurrentUser));
    }
}

public sealed class ChatboxConfig
{
    private string _frame = ChatboxFrame.Default, _idle = "";

    public bool Enabled { get; set; } = true;

    /// <summary>Where VRChat runs: this PC, or the address of a standalone headset, see <see cref="Headset"/>.</summary>
    public string Host { get; set; } = ThisPc;

    /// <summary>The headset that was used last, remembered while playing on this PC.</summary>
    public string LastHeadset { get; set; } = "";

    public int Port { get; set; } = 9000;

    public const string ThisPc = "127.0.0.1";
    private static readonly IPAddress PretendHeadset = new([127, 0, 0, 2]);

    /// <summary>Whether the game runs somewhere else, so that this PC can neither hear nor see it nor ask it anything.</summary>
    [JsonIgnore]
    public bool OnHeadset => Host is not (ThisPc or "localhost");

    [JsonIgnore]
    public IPEndPoint Target
    {
        get
        {
            if (!OnHeadset) return new IPEndPoint(IPAddress.Loopback, Port);
            var address = Headset.ReadAddress(Host);
            // 127.0.0.2 stands in for a headset in the tests.
            if (address != null && address.Equals(PretendHeadset)) return new IPEndPoint(address, Port);
            if (Headset.FindProblem(Host) is { } problem) throw new UserFacingException(problem);
            return new IPEndPoint(address!, Port);
        }
    }

    /// <summary>Leaves out the original sentence from the chatbox even when the frame keeps {原文}.</summary>
    public bool Clean { get; set; } = true;

    /// <summary>Puts what the player said beside the translation, also with a frame of their own that has no place for it.</summary>
    public void ShowOriginal(bool show)
    {
        Clean = !show;
        if (show) Frame = ChatboxFrame.WithOriginal(Frame);
    }

    /// <summary>Decoration around the text; see <see cref="ChatboxFrame"/> for the placeholders.</summary>
    public string Frame { get => _frame; set => _frame = Placeholders.ToStored(value); }

    /// <summary>Shown while nobody has said anything for a moment, with its own placeholders; empty shows nothing.</summary>
    public string Idle { get => _idle; set => _idle = Placeholders.ToStored(value); }

    /// <summary>Keeps the song of <see cref="Idle"/> above what the player says, instead of taking it down for every sentence.</summary>
    public bool SongWhileTalking { get; set; } = true;

    /// <summary>The frame together with the song, where the player wants both.</summary>
    [JsonIgnore]
    public string FrameWhileTalking => SongWhileTalking ? ChatboxFrame.WithSongAbove(Frame, Idle) : Frame;

    /// <summary>Shortest gap between two chatbox updates; VRChat drops messages sent too quickly.</summary>
    public int MinIntervalMs { get; set; } = 1500;

    /// <summary>How long each page of a long translation stays up before the next one.</summary>
    public int PageHoldMs { get; set; } = 3500;
}

/// <summary>Reading translations aloud, see <see cref="VoiceOutput"/>.</summary>
public sealed class VoiceConfig
{
    public bool Enabled { get; set; }

    /// <summary>Sound device to play into: empty picks a virtual cable automatically, <see cref="AudioDevices.WindowsDefault"/> uses Windows' default, anything else is a device name.</summary>
    public string Device { get; set; } = "";

    /// <summary>Name of the voice; empty uses the first one that speaks the language.</summary>
    public string Name { get; set; } = "";

    /// <summary>From -10, slow, to 10, fast.</summary>
    public int Speed { get; set; } = 1;

    /// <summary>From 0 to 100.</summary>
    public int Volume { get; set; } = 100;
}

/// <summary>How the window presents itself.</summary>
public sealed class InterfaceConfig
{
    /// <summary>One of <see cref="Texts.Choices"/>; empty follows Windows.</summary>
    public string Language { get; set; } = "";

    /// <summary>Asks GitHub for a newer version, see <see cref="Updates"/>. Nothing is downloaded before the player says so.</summary>
    public bool LookForUpdates { get; set; } = true;

    /// <summary>The version whose card on the main page was closed; the next one is shown again.</summary>
    public string SkippedVersion { get; set; } = "";
}

public sealed class ExtrasConfig
{
    /// <summary>Where subtitles hang in VR.</summary>
    [JsonConverter(typeof(VrPlaceConverter))]
    public VrPlace VrSubtitles { get; set; }

    private sealed class VrPlaceConverter() : FallbackEnumConverter<VrPlace>(VrPlace.Off);

    /// <summary>Keeps the window above others.</summary>
    public bool OnTop { get; set; }

    /// <summary>Starts and stops translating from anywhere, such as "Ctrl+Alt+T"; empty for none.</summary>
    public string Hotkey { get; set; } = "";

    /// <summary>Writes everything that was said into text files, see <see cref="ChatLog"/>.</summary>
    public bool KeepHistory { get; set; }

    /// <summary>Offers <see cref="VrcTranslator.StreamPage"/> to streaming programs.</summary>
    public bool StreamPage { get; set; }
}

/// <summary>Telling the player's avatar what the translator is doing, see <see cref="AvatarParameters"/>.</summary>
public sealed class AvatarConfig
{
    public bool Enabled { get; set; }
}

public sealed class HeartRateConfig
{
    public bool Enabled { get; set; }

    /// <summary>Holds the player's Pulsoid token, encrypted like the API keys.</summary>
    public SavedService Pulsoid { get; set; } = new();

    /// <summary>A server that answers like Pulsoid; empty for Pulsoid itself, see <see cref="VrcTranslator.HeartRate"/>.</summary>
    public string Address { get; set; } = "";
}

/// <summary>Translating signs and menus in the game, see <see cref="SignReader"/>.</summary>
public sealed class SignsConfig
{
    /// <summary>Reads what is in front of the player, from anywhere, such as "Ctrl+Alt+R"; empty for none.</summary>
    public string Hotkey { get; set; } = "";
}

/// <summary>Subtitles shown over the desktop VRChat window, see <see cref="OverlayLayout"/>.</summary>
public sealed class OverlayConfig
{
    public bool Enabled { get; set; } = true;

    [JsonConverter(typeof(OverlayStyleConverter))]
    public OverlayStyle Style { get; set; } = OverlayStyle.Bubble;

    /// <summary>Letter size multiplier from 0.6 to 2.0 (1.0 is medium).</summary>
    [JsonConverter(typeof(OverlaySizeFactorConverter))]
    public double Size { get; set; } = OverlayLayout.MediumSize;

    /// <summary>Left edge of the subtitle box as a fraction of the game width.</summary>
    [JsonConverter(typeof(DefaultLeftConverter))]
    public double Left { get; set; } = OverlayLayout.DefaultLeft;

    /// <summary>Vertical placement from 0 (top) to 1 (bottom) inside the game window.</summary>
    [JsonConverter(typeof(DefaultTopConverter))]
    public double Top { get; set; } = OverlayLayout.DefaultTop;

    /// <summary>Width of the subtitle box as a fraction of the game width.</summary>
    [JsonConverter(typeof(DefaultWidthConverter))]
    public double Width { get; set; } = OverlayLayout.DefaultWidth;

    /// <summary>Also shows the original text smaller below the translation.</summary>
    public bool Original { get; set; }

    /// <summary>Also shows the translation of what the player said themselves.</summary>
    public bool Own { get; set; }

    private abstract class FallbackDoubleConverter(double fallback) : JsonConverter<double>
    {
        public override double Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.Number && reader.TryGetDouble(out var number) && double.IsFinite(number))
                return number;
            reader.Skip();
            return fallback;
        }

        public override void Write(Utf8JsonWriter writer, double value, JsonSerializerOptions options) =>
            writer.WriteNumberValue(double.IsFinite(value) ? Math.Round(value, 4) : fallback);
    }

    private sealed class OverlayStyleConverter() : FallbackEnumConverter<OverlayStyle>(OverlayStyle.Bubble);

    private sealed class OverlaySizeFactorConverter : JsonConverter<double>
    {
        public override double Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.Number && reader.TryGetDouble(out var number) && double.IsFinite(number))
                return number;
            if (reader.TokenType == JsonTokenType.String && OverlayLayout.TryParseSize(reader.GetString() ?? "", out var parsed))
                return parsed;
            reader.Skip();
            return OverlayLayout.MediumSize;
        }

        public override void Write(Utf8JsonWriter writer, double value, JsonSerializerOptions options) =>
            writer.WriteNumberValue(double.IsFinite(value) ? Math.Round(value, 2) : OverlayLayout.MediumSize);
    }

    private sealed class DefaultLeftConverter() : FallbackDoubleConverter(OverlayLayout.DefaultLeft);
    private sealed class DefaultTopConverter() : FallbackDoubleConverter(OverlayLayout.DefaultTop);
    private sealed class DefaultWidthConverter() : FallbackDoubleConverter(OverlayLayout.DefaultWidth);
}

/// <summary>
/// Takes the usual value for a word it does not know, such as one from a later version. Otherwise the whole file would
/// count as broken, and every setting would be lost.
/// </summary>
internal abstract class FallbackEnumConverter<T>(T fallback) : JsonConverter<T> where T : struct, Enum
{
    public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String)
        {
            var raw = string.Concat((reader.GetString() ?? "").Where(c => c is not ('-' or '_' or ' ')));
            if (Enum.TryParse<T>(raw, ignoreCase: true, out var parsed) && Enum.IsDefined(parsed)) return parsed;
            return fallback;
        }
        if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out var number))
        {
            var value = (T)Enum.ToObject(typeof(T), number);
            return Enum.IsDefined(value) ? value : fallback;
        }
        reader.Skip();
        return fallback;
    }

    public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) =>
        writer.WriteStringValue(Enum.IsDefined(value) ? value.ToString() : fallback.ToString());
}
