using System.Net.Http.Headers;
using System.Text.Json.Nodes;

namespace VrcTranslator;

/// <summary>
/// What is different when talking to Anthropic. It also answers requests in the style of OpenAI, but only for
/// trying things out, and there its models cannot be kept from thinking first.
/// </summary>
internal static class ClaudeApi
{
    private const string Version = "2026-10-21";

    /// <summary>Has to be given. Far more than any translation needs, even after some thinking.</summary>
    private const int MostTokens = 4096;

    public static bool IsAt(string baseUrl) =>
        Uri.TryCreate(baseUrl, UriKind.Absolute, out var address) && address.Host.Equals("api.anthropic.com", StringComparison.OrdinalIgnoreCase);

    public static void SignIn(HttpRequestHeaders headers, string key)
    {
        headers.Add("anthropic-version", Version);
        if (key.Length > 0) headers.Add("x-api-key", key);
    }

    /// <summary>The instructions stand beside the conversation, not at its beginning.</summary>
    public static JsonObject Request(string model, string instructions, JsonArray messages, int? maxTokens) => new()
    {
        ["model"] = model,
        ["system"] = instructions,
        ["messages"] = messages,
        ["max_tokens"] = maxTokens ?? MostTokens,
        ["stream"] = true,
    };

    /// <summary>The next words in one part of a streamed answer, or null for the parts around them.</summary>
    public static string? Read(JsonObject part) =>
        part["delta"] is JsonObject delta && (string?)delta["type"] == "text_delta" ? (string?)delta["text"] : null;

    public static bool IsRefusal(JsonObject part) => part["delta"] is JsonObject delta && (string?)delta["stop_reason"] == "refusal";
}
