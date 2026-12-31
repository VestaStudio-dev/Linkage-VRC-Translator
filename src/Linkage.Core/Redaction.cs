using System.Text.RegularExpressions;

namespace VrcTranslator;

/// <summary>Takes keys, addresses, paths and the name of the Windows account out of a text that others will read.</summary>
public static partial class Redaction
{
    public static string Apply(string text, AppConfig config)
    {
        foreach (var secret in Secrets(config)) text = text.Replace(secret, "[redacted]", StringComparison.Ordinal);
        if (Service.Find(config.Translation.BaseUrl) == null && config.Translation.BaseUrl.Length >= 4)
            text = HideAddress(text, config.Translation.BaseUrl);
        if (config.Chatbox.Host.Length >= 4) text = text.Replace(config.Chatbox.Host, "[ip]", StringComparison.OrdinalIgnoreCase);
        if (config.Chatbox.LastHeadset.Length >= 4) text = text.Replace(config.Chatbox.LastHeadset, "[ip]", StringComparison.OrdinalIgnoreCase);
        if (config.HeartRate.Address.Length >= 4) text = HideAddress(text, config.HeartRate.Address);
        if (config.Speech.ModelDir.IndexOfAny(['\\', '/', ':']) >= 0)
            text = text.Replace(config.Speech.ModelDir, "[path]", StringComparison.OrdinalIgnoreCase);
        // The name of the account may have spaces and signs in it that would end a path for the patterns below.
        if (Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) is { Length: > 0 } profile)
            text = text.Replace(profile, @"C:\user", StringComparison.OrdinalIgnoreCase);

        text = HideKeys(text);
        text = DrivePath().Replace(text, "[path]");
        text = UncPath().Replace(text, "[path]");
        text = HomePath().Replace(text, "[path]");
        text = Ipv4().Replace(text, "[ip]");
        text = Ipv6().Replace(text, "[ip]");

        // Two Latin letters could be part of anything, two Chinese ones are a whole name.
        if (Environment.UserName is { Length: >= 2 } user && (user.Length > 2 || user.Any(c => c > '~')))
            text = Regex.Replace(text, $@"(?<![A-Za-z0-9_]){Regex.Escape(user)}(?![A-Za-z0-9_])", "[user]", RegexOptions.IgnoreCase);
        return text;
    }

    /// <summary>Also where only the name of the server is mentioned, as in most messages about a failed connection.</summary>
    private static string HideAddress(string text, string address)
    {
        text = text.Replace(address, "[address]", StringComparison.OrdinalIgnoreCase);
        return Uri.TryCreate(address, UriKind.Absolute, out var parts) && parts is { IsLoopback: false, Host.Length: >= 4 }
            ? text.Replace(parts.Host, "[address]", StringComparison.OrdinalIgnoreCase)
            : text;
    }

    /// <summary>Takes out everything that looks like a key, whoever it belongs to.</summary>
    public static string HideKeys(string text) =>
        KeyLike().Replace(BearerToken().Replace(text, "Bearer [redacted]"), "[redacted]");

    public static bool HasSecret(string text, AppConfig config) =>
        Ipv4().IsMatch(text) || KeyLike().IsMatch(text) || Secrets(config).Any(secret => text.Contains(secret, StringComparison.Ordinal));

    private static IEnumerable<string> Secrets(AppConfig config)
    {
        var values = new List<string>();
        Add(config.Translation.ApiKey);
        Add(config.Translation.ResolveApiKey());
        // Some people put the key itself where the name of a variable belongs.
        if (config.Translation.ApiKeyEnv.Length >= 4) Add(config.Translation.ApiKeyEnv);
        foreach (var saved in config.Translation.Saved.Values) Add(saved.ApiKey);
        Add(config.HeartRate.Pulsoid.ApiKey);
        return values.Distinct(StringComparer.Ordinal).OrderByDescending(value => value.Length);

        void Add(string? value)
        {
            if (!string.IsNullOrWhiteSpace(value)) values.Add(value.Trim());
        }
    }

    [GeneratedRegex(@"\bBearer\s+\S+", RegexOptions.IgnoreCase)]
    private static partial Regex BearerToken();

    // A Chinese word may stand right before the key. Services put stars in the middle of one.
    [GeneratedRegex(@"(?<![A-Za-z0-9_-])(?:(?:sk-|gsk_|AIza|AQ\.)[A-Za-z0-9._*-]{8,}|[A-Za-z0-9]{24,}\.[A-Za-z0-9_-]{12,}|(?:ark-)?[0-9a-f]{8}(?:-[0-9a-f*]{4}){3}-[0-9a-f*]{12}(?:-[A-Za-z0-9]+)?)")]
    private static partial Regex KeyLike();

    // Folders may have spaces in their names. The last part ends at a space, because a sentence may follow.
    [GeneratedRegex(@"[A-Za-z]:\\(?:[^\\""'<>|:*?\uFF0C\u3002\uFF1A\uFF1B]+\\)*[^\s\\""'<>|:*?,\uFF0C\u3002\uFF1A\uFF1B]*")]
    private static partial Regex DrivePath();

    [GeneratedRegex(@"\\\\(?:[^\\""'<>|:*?\uFF0C\u3002\uFF1A\uFF1B]+\\)*[^\s\\""'<>|:*?,\uFF0C\u3002\uFF1A\uFF1B]+")]
    private static partial Regex UncPath();

    [GeneratedRegex(@"/(?:Users|home)/[^\s""'<>|,\uFF0C\u3002\uFF1B;]+")]
    private static partial Regex HomePath();

    [GeneratedRegex(@"\b\d{1,3}(?:\.\d{1,3}){3}(?::\d+)?\b")]
    private static partial Regex Ipv4();

    // At least three colons or two in a row, so that a time of day stays.
    [GeneratedRegex(@"(?<![\w:])(?=[0-9A-Fa-f:]*::|(?:[0-9A-Fa-f]*:){3})[0-9A-Fa-f]{1,4}:[0-9A-Fa-f:]+")]
    private static partial Regex Ipv6();
}
