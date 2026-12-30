using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace VrcTranslator;

/// <summary>A key recognised from copied text, and another service when the prefix clearly belongs to it instead.</summary>
public sealed record KeyMatch(string Key, Service? OtherService = null);

/// <summary>
/// Recognises API keys in copied text without keeping anything else, and cleans keys entered by hand.
/// </summary>
public static class KeyShape
{
    private const int MinManualLength = 10, MaxManualLength = 300, MaxInputLength = 500;

    /// <summary>Prefixes that belong to one service alone, so the guide can offer to switch.</summary>
    private static readonly (string Prefix, Service Service)[] Distinct =
    [
        ("sk-or-", At("openrouter.ai")),
        ("gsk_", At("api.groq.com")),
        ("AIza", At("generativelanguage.googleapis.com")),
        ("AQ.", At("generativelanguage.googleapis.com")),
        ("sk-ws", At("dashscope.aliyuncs.com")),
        ("sk-proj-", At("api.openai.com")),
        ("sk-svcacct-", At("api.openai.com")),
        ("sk-ant-", At("api.anthropic.com")),
        // Without a prefix, but nobody else has a dot in the middle.
        ("", At("open.bigmodel.cn")),
    ];

    /// <summary>What can manage a whole account, or signs in to a subscription. None of it belongs in a translator.</summary>
    private static readonly string[] Foreign = ["sk-admin-", "sk-ant-admin", "sk-ant-oat", "sk-ant-ort", "sk-ant-sid"];

    private static readonly ConcurrentDictionary<string, Regex> Patterns = new();

    /// <summary>
    /// Looks for a key matching <paramref name="service"/>, or another service with a distinct prefix, in text
    /// from the clipboard. Returns null for anything else so unrelated text is ignored.
    /// </summary>
    public static KeyMatch? Read(string? text, Service service)
    {
        var candidate = Extract(text);
        if (candidate.Length == 0 || IsForeign(candidate)) return null;

        foreach (var (prefix, other) in Distinct)
            if (other != service && candidate.StartsWith(prefix, StringComparison.Ordinal) && Matches(candidate, other.KeyPattern))
                return new KeyMatch(candidate, other);

        return service.NeedsKey && Matches(candidate, service.KeyPattern) ? new KeyMatch(candidate) : null;
    }

    /// <summary>
    /// Accepts a key typed or pasted by hand even if its shape is unknown, as long as it is 10 to 300 characters
    /// without spaces or Chinese characters.
    /// </summary>
    public static string? ReadManual(string? text)
    {
        var candidate = Extract(text);
        return candidate.Length is >= MinManualLength and <= MaxManualLength && candidate.All(c => c is > ' ' and <= '~')
            && !candidate.Contains("://", StringComparison.Ordinal) && !IsForeign(candidate)
            ? candidate : null;
    }

    /// <summary>Whether a key that does not fit <paramref name="service"/> would fit another one, although it does not show which.</summary>
    public static bool FitsAnother(string key, Service service) =>
        Service.All.Any(other => other != service && other.NeedsKey && Matches(key, other.KeyPattern));

    /// <summary>Whether a copied text is this key and nothing else that may still be needed.</summary>
    public static bool IsJust(string key, string? text) => Extract(text) == key;

    /// <summary>Whether a key most likely belongs to another service than <paramref name="service"/>.</summary>
    public static bool IsOfAnother(string key, Service service) =>
        Read(key, service) is { } match ? match.OtherService != null
            : IsForeign(key) || FitsAnother(key, service) ||
              Distinct.Any(sign => sign.Prefix.Length > 0 && sign.Service != service && key.StartsWith(sign.Prefix, StringComparison.Ordinal));

    private static bool IsForeign(string candidate) => Foreign.Any(prefix => candidate.StartsWith(prefix, StringComparison.Ordinal));

    /// <summary>Trims whitespace and unwraps a KEY=… line or surrounding quotes from a single line of text.</summary>
    private static string Extract(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var span = text.AsSpan().Trim();
        // Guard before running any regex, so huge clipboard text is rejected at once.
        if (span.Length is 0 or > MaxInputLength || span.ContainsAny('\r', '\n')) return "";

        var value = span.ToString();
        if (value.IndexOf('=') is > 0 and var equals)
        {
            var left = StripShellPrefix(value[..equals].Trim());
            var right = value[(equals + 1)..].Trim();
            if (IsVariableName(left) && right.Length >= MinManualLength && !right.StartsWith('='))
                value = right.TrimEnd(';').TrimEnd();
        }

        if (value.Length >= 2 && (value[0], value[^1]) is ('"', '"') or ('\'', '\'') or ('`', '`') or ('“', '”') or ('‘', '’'))
            value = value[1..^1].Trim();

        return value;
    }

    private static string StripShellPrefix(string text)
    {
        if (text.StartsWith("export ", StringComparison.OrdinalIgnoreCase)) return text[7..].TrimStart();
        if (text.StartsWith("set ", StringComparison.OrdinalIgnoreCase)) return text[4..].TrimStart();
        if (text.StartsWith("$env:", StringComparison.OrdinalIgnoreCase)) return text[5..].TrimStart();
        return text;
    }

    private static bool IsVariableName(string text) =>
        text.Length > 0 && (char.IsAsciiLetter(text[0]) || text[0] == '_') &&
        text.All(c => char.IsAsciiLetterOrDigit(c) || c == '_');

    private static bool Matches(string candidate, string pattern) =>
        pattern.Length > 0 && Patterns.GetOrAdd(pattern,
            static p => new Regex(p, RegexOptions.NonBacktracking | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(50)))
            .IsMatch(candidate);

    private static Service At(string site) => Service.All.First(service => new Uri(service.BaseUrl).Host == site);
}
