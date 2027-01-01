using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace VrcTranslator;

/// <summary>
/// Prepares a prompt the player can paste into any chat AI so it can recommend settings and troubleshoot
/// problems without ever seeing a key, IP address, file path, user name, or anything the player said.
/// </summary>
public static partial class AiHelp
{
    private const int MaxProblemLength = 300;
    private static readonly Lazy<IReadOnlyList<Regex>> FailedTranslationPatterns = new(() => LoadPatterns("Couldn't translate “{0}”: {1}"));
    private static readonly Lazy<IReadOnlyList<Regex>> BlockedWordPatterns = new(() => LoadPatterns("This sentence has your blocked word “{0}” in it, so it wasn't sent."));

    /// <summary>Returns the text the player copies and pastes into their own chat AI.</summary>
    /// <param name="undecided">Whether the player has not chosen a translation service yet.</param>
    /// <param name="trying">The service the player is getting a key for right now.</param>
    public static string Question(AppConfig config, Hardware hardware, string? problem = null, bool undecided = false, Service? trying = null) =>
        LoadTemplate()
            .Replace("{{language}}", InterfaceLanguage())
            .Replace("{{pasteButton}}", T("粘贴 AI 的回答"))
            .Replace("{{applyButton}}", T("就这样设置"))
            .Replace("{{tryButton}}", T("发到 VRChat 看看"))
            .Replace("{{originalSwitch}}", T("原文也显示"))
            .Replace("{{situation}}", DescribeSituation(config, hardware, problem, undecided, trying))
            .Replace("{{services}}", DescribeServices())
            .Replace("{{fields}}", DescribeFields());

    private static string LoadTemplate()
    {
        using var stream = typeof(AiHelp).Assembly.GetManifestResourceStream("ai-help.md")!;
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    private static string ProgramVersion()
    {
        var entry = Assembly.GetEntryAssembly();
        var assembly = entry?.GetName().Name?.StartsWith("VrcTranslator", StringComparison.Ordinal) == true
            ? entry : typeof(AiHelp).Assembly;
        if (assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion is { Length: > 0 } info)
            return info.Split('+')[0];
        return assembly.GetName().Version?.ToString(3) ?? "unknown";
    }

    private static string InterfaceLanguage()
    {
        var code = Texts.Language;
        var native = Texts.Choices.FirstOrDefault(choice => choice.Code == code).Name ?? code;
        return $"{Languages.EnglishName(code)} ({native}, code `{code}`)";
    }

    private static string DescribeSituation(AppConfig config, Hardware hardware, string? problem, bool undecided, Service? trying)
    {
        var english = new Texts(Texts.English);
        var service = Service.Find(config.Translation.BaseUrl);
        var speechPackage = ModelFiles.For(config.From);
        var hasSpeechModel = new ModelFiles(config.Speech.ModelDir).Has(speechPackage);
        var alsoTo = config.AlsoTo.Where(code => Languages.Targets.Contains(code, StringComparer.OrdinalIgnoreCase)).ToList();

        var serviceName = trying != null ? $"{ServiceLabel(trying, english)} (the player is getting a key for it right now)"
            : undecided ? "not chosen yet"
            : service != null ? ServiceLabel(service, english) : "custom OpenAI-compatible service (address hidden)";
        var keySaved = trying != null || undecided ? "no"
            : service is { IsLocal: true } ? "no (local service, no key needed)"
            : service is { IsOpen: true } ? "no (this service needs no key)"
            : config.Translation.ResolveApiKey().Length > 0 ? "yes" : "no";
        var oscStatus = config.Chatbox.OnHeadset ? "unknown (standalone headset)"
            : Chatbox.IsReceiving(config.Chatbox.Port) ? "yes" : "no";
        var cleanedProblem = CleanProblem(problem, config);

        var lines = new List<string>
        {
            $"- Program version: {ProgramVersion()}",
            $"- Interface language: {InterfaceLanguage()}",
            $"- Spoken language (from): {DescribeLanguage(config.From)}",
            $"- Target language (to): {DescribeLanguage(config.To)}" + (alsoTo.Count > 0 ? $"; alsoTo: {string.Join(", ", alsoTo.Select(DescribeLanguage))}" : ""),
            $"- Only subtitles, nothing is translated (onlySubtitles): {(config.OnlySubtitles ? "true" : "false")}",
            $"- Translation service: {serviceName}",
            $"- Translation model: {(trying != null || undecided ? "the recommended one" : SafeModel(config.Translation.Model, config))}",
            $"- API key saved: {keySaved}",
            $"- This PC: {hardware.MemoryGb:0} GB memory, {hardware.Threads} processor threads — {LocalAdvice(hardware, config.Chatbox.OnHeadset)}",
            $"- Speech model installed: {(hasSpeechModel ? "yes" : $"no (needs {speechPackage.Megabytes} MB download)")}",
            $"- VRChat receiving OSC: {oscStatus}",
            $"- Standalone headset mode: {(config.Chatbox.OnHeadset ? "yes (address hidden)" : "no (this PC)")}",
            $"- Other settings: tone `{Tone.InUse(config).Id}`, listenToOthers `{(config.ListenToOthers ? "true" : "false")}`, pauseWhenMuted `{(config.PauseWhenMuted ? "true" : "false")}`, memes `{(config.Memes ? "true" : "false")}`, clean `{(config.Chatbox.Clean ? "true" : "false")}`, vrSubtitles `{config.Extras.VrSubtitles.ToString().ToLowerInvariant()}`, overlay `{(config.Overlay.Enabled ? "true" : "false")}` (style `{config.Overlay.Style.ToString().ToLowerInvariant()}`, size `{config.Overlay.Size:0.##}`)",
            $"- Last problem: {cleanedProblem ?? "none"}",
        };
        return string.Join('\n', lines);
    }

    private static string DescribeLanguage(string code) =>
        Languages.Targets.Contains(code, StringComparer.OrdinalIgnoreCase)
            ? $"{Languages.EnglishName(code)} (`{code.ToLowerInvariant()}`)"
            : "unknown";

    private static string LocalAdvice(Hardware hardware, bool onHeadset) => hardware.HasRoomForModel(onHeadset)
        ? "strong enough for the built-in local model; a cloud service translates better"
        : "probably too weak for the built-in local model; recommend a cloud service, or `\"local-tiny\"` if they cannot use one";

    private static string DescribeServices()
    {
        var english = new Texts(Texts.English);
        var lines = new StringBuilder();
        foreach (var service in Service.All)
        {
            var label = ServiceLabel(service, english);
            if (service == Service.BuiltIn)
            {
                lines.AppendLine($"- **{label}** — three built-in offline sizes (free, no account, no API key, downloaded in the settings, works in every country, processor only and never uses the graphics card, no tones):");
                lines.AppendLine($"  - `\"local\"` (`{LocalModel.Standard.Name}`): {ModelFiles.Translation.Megabytes / 1000.0:0.0} GB download, ~{LocalModel.Standard.MemoryGb:0.0} GB memory. Best of the three; good for everyday sentences, weaker than cloud services at slang.");
                lines.AppendLine($"  - `\"local-light\"` (`{LocalModel.Light.Name}`): {ModelFiles.LightTranslation.Megabytes} MB download, ~{LocalModel.Light.MemoryGb:0.0} GB memory. Smaller download, knows all languages here, makes more mistakes.");
                lines.AppendLine($"  - `\"local-tiny\"` (`{LocalModel.Tiny.Name}`): about 120–260 MB download depending on the languages, ~{LocalModel.Tiny.MemoryGb:0.0} GB memory. Only Chinese, English, Japanese and Korean; often wrong, only good enough for the gist, for weak PCs.");
            }
            else if (service == Service.Ollama)
                lines.AppendLine($"- **{label}** (use `\"ollama\"`): Only for players who already use Ollama. It translates on the graphics card, so VRChat may drop frames.");
            else if (service.IsOpen)
                lines.AppendLine($"- **{label}** (use `\"bilibili\"`): Cloud, free, **no API key, no account, no download** — the one to suggest first. {english.Find(service.Note).Trim()} Translates everyday sentences well; tones have only a small effect. Default model: `{service.DefaultModel}`.");
            else
            {
                var china = service.WorksInChina ? "works in mainland China without a proxy"
                    : service.IsClosedToChina ? "not offered in mainland China: never suggest it there, the account may be blocked"
                    : "needs a proxy/VPN in mainland China";
                var note = english.Find(service.Note).Trim();
                var model = service.DefaultModel.Length > 0 ? $" Default model: `{service.DefaultModel}`." : "";
                if (service.Choices.Count > 1)
                    model += $" Others: {string.Join(", ", service.Choices.Skip(1).Select(choice => $"`{choice.Id}` ({english.Find(choice.About).TrimEnd('.')})"))}.";
                if (service.ActivatePage.Length > 0) model += $" Each model has to be switched on once at {service.ActivatePage}.";
                lines.AppendLine($"- **{label}**: Cloud (API key required), {china}. {note}{model} To get a key: open {service.KeyPage}, sign in with {english.Find(service.SignIn)}, click “{english.Find(service.CreateButton)}”, copy the key.");
            }
        }
        return lines.ToString().TrimEnd();
    }

    private static string ServiceLabel(Service service, Texts english)
    {
        var name = english.Find(service.Name);
        return name == service.Name ? service.Name : $"{name} / {service.Name}";
    }

    private static string DescribeFields()
    {
        var english = new Texts(Texts.English);
        var services = string.Join(", ", Service.All.Select(service => $"`{service.Name}`"));
        var fast = string.Join(", ", Languages.Fast);
        var extraSpoken = string.Join(", ", Languages.Spoken.Except(Languages.Fast));
        var targets = string.Join(", ", Languages.Targets);
        var tones = string.Join(", ", Tone.All.Select(tone => $"`{tone.Id}` ({english.Find(tone.Name)})"));
        var vrPlaces = string.Join(", ", Enum.GetNames<VrPlace>().Select(name => $"`{name.ToLowerInvariant()}`"));
        var overlayStyles = string.Join(", ", Enum.GetNames<OverlayStyle>().Select(name => $"`{name.ToLowerInvariant()}`"));
        var uiLanguages = string.Join(", ", Texts.Choices.Select(choice => $"`{choice.Code}` ({choice.Name})"));

        var descriptions = new Dictionary<string, string>
        {
            ["vrc-translator"] = "always `1` (required to mark the setup block)",
            ["service"] = $"one of: {services} (common English spellings such as `bilibili`, `zhipu`, `glm`, `siliconflow`, `qwen`, `dashscope`, `ollama`, `local`, `local-light`, `local-tiny` also work)",
            ["model"] = "model ID string for the chosen service, or `\"\"` for the recommended one (best, unless the player asks for a certain model; leave the field out to keep the present model)",
            ["from"] = $"spoken language code; fast 240 MB model: {fast}; larger 990 MB model: {extraSpoken}",
            ["to"] = $"target language code, must not be the same as `from` unless `onlySubtitles` is `true`: {targets}",
            ["onlySubtitles"] = "`true` or `false` (show what the player and others say as it is, in the language it was said in, without translating; needs no service and no key, and `to`, `alsoTo` and `tone` have no effect; default `false`)",
            ["alsoTo"] = "list of up to 2 extra target language codes from `to` (or `[]` for none)",
            ["tone"] = $"one of: {tones}",
            ["listenToOthers"] = "`true` or `false` (translate what other VRChat players say on this PC)",
            ["pauseWhenMuted"] = "`true` or `false` (pause while muted in VRChat; `false` for mute players using the chatbox)",
            ["memes"] = "`true` or `false` (translate common internet slang and memes by meaning instead of literally; default `true`)",
            ["clean"] = "`true` or `false` (clean chatbox: show only the translation and leave out `{original}`; default `true`)",
            ["frame"] = "chatbox template, up to 300 characters, must contain `{translation}` (placeholders: `{translation}`, `{original}`, `{emoji}`, `{song}`, `{time}`, `{heartrate}`; `{original}` is only shown while `clean` is `false`)",
            ["idle"] = "shown in the chatbox while nobody is talking, up to 300 characters, or `\"\"` for nothing (placeholders: `{song}` — current song from Windows media controls, browsers, Spotify, NetEase Cloud Music, QQ Music, KuGou, KuWo, foobar2000, or AIMP — `{time}`, `{heartrate}`)",
            ["songWhileTalking"] = "`true` or `false` (while the player talks, keep the song of `idle` in a line above the translation; does nothing unless `idle` has `{song}`; default `true`)",
            ["vrSubtitles"] = $"SteamVR overlay subtitles, one of: {vrPlaces}",
            ["overlay"] = "`true` or `false` (show subtitles over the desktop VRChat window; default `true`, PC VRChat only)",
            ["overlayStyle"] = $"desktop subtitle style, one of: {overlayStyles}",
            ["overlaySize"] = "desktop subtitle letter size: `small`, `medium`, `large`, or a number from `0.6` to `2`",
            ["usage"] = "how much an online service is used for each sentence, one of: `save` (cheapest, one earlier sentence as context), `normal` (default, three), `best` (whole context and glossary, answers fastest, about twice the price)",
            ["dailyLimit"] = "most that online translating may cost a day in US dollars, one of: `0.15`, `0.3` (default), `0.75`, `1.5`, `3`; only the player can switch the limit off, in the window",
            ["headset"] = "IPv4 address of a standalone headset (Quest/PICO) on the same Wi-Fi, or `\"\"` for VRChat on this PC",
            ["glossary"] = "object of up to 30 short `\"term\": \"meaning\"` pairs added to the existing dictionary",
            ["interfaceLanguage"] = $"one of: {uiLanguages}, or `\"\"` to follow Windows",
        };
        return string.Join('\n', SetupCode.FieldNames.Select(name => $"- `{name}`: {descriptions[name]}"));
    }

    private static string SafeModel(string model, AppConfig config)
    {
        model = model.Trim();
        if (model.Length == 0) return "(none)";
        if (model.Length > 120 || model.Contains('\\') || model.Contains("://", StringComparison.Ordinal)
            || model.Any(char.IsControl) || Redaction.HasSecret(model, config))
            return "(custom)";
        return model;
    }

    /// <summary>Removes keys, IP addresses, paths, user names, and anything the player said from an error message.</summary>
    private static string? CleanProblem(string? problem, AppConfig config)
    {
        if (string.IsNullOrWhiteSpace(problem)) return null;
        // The window puts invisible joiners into Korean words.
        var text = Whitespace().Replace(problem.Replace("\u2060", ""), " ").Trim();

        // Drop the spoken sentence in "Couldn't translate “…”: reason" in any interface language.
        foreach (var pattern in FailedTranslationPatterns.Value)
            if (pattern.Match(text) is { Success: true } match)
            {
                text = match.Groups[2].Value.Trim();
                break;
            }
        if (BlockedWordPatterns.Value.Any(pattern => pattern.IsMatch(text)))
            return "A sentence contained a blocked word and was not sent.";

        text = Redaction.Apply(text, config);
        text = text.Trim();
        if (text.Length == 0) return null;
        return text.Length <= MaxProblemLength ? text : text[..MaxProblemLength] + "…";
    }

    /// <summary>Builds matching patterns for every language's version of a message in texts.json.</summary>
    private static List<Regex> LoadPatterns(string englishText)
    {
        var result = new List<Regex>();
        using var table = OpenTable();
        foreach (var entry in table.RootElement.EnumerateObject())
        {
            if (!entry.Value.TryGetProperty(Texts.English, out var english) || english.GetString() != englishText) continue;
            Add(entry.Name);
            foreach (var translation in entry.Value.EnumerateObject()) Add(translation.Value.GetString()!);
            break;
        }
        return result;

        void Add(string template)
        {
            var regex = Regex.Escape(template)
                .Replace(Regex.Escape("{0}"), "(.*)")
                .Replace(Regex.Escape("{1}"), "(.*)");
            result.Add(new Regex("^" + regex + "$", RegexOptions.Singleline));
        }
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
