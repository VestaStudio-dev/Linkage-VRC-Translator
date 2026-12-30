using System.Text;
using System.Text.Json;

namespace VrcTranslator;

/// <summary>Finds and cleans the last setup JSON block inside a chat AI's reply.</summary>
internal static class SetupJson
{
    private static readonly JsonDocumentOptions ParseOptions = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>Returns the last balanced JSON object whose <paramref name="marker"/> property is version 1, or null.</summary>
    public static JsonDocument? ExtractLastBlock(string text, string marker)
    {
        // Every brace is tried once, however the text is made up, so a strange answer cannot freeze the window.
        for (var start = text.Length - 1; start >= 0; start--)
            if (text[start] is '{' or '｛' && StartsWithKey(text, start + 1) && NormalizeObject(text, start) is { } json &&
                json.Contains(marker, StringComparison.OrdinalIgnoreCase) && TryParseSetup(json, marker) is { } document) return document;
        return null;
    }

    private static JsonDocument? TryParseSetup(string json, string marker)
    {
        try
        {
            var document = JsonDocument.Parse(json, ParseOptions);
            if (document.RootElement.ValueKind == JsonValueKind.Object && HasVersionOne(document.RootElement, marker)) return document;
            document.Dispose();
        }
        catch (JsonException)
        {
            // Not valid JSON; keep looking for another candidate block.
        }
        return null;
    }

    private static bool HasVersionOne(JsonElement root, string marker)
    {
        foreach (var property in root.EnumerateObject())
        {
            if (!property.Name.Equals(marker, StringComparison.OrdinalIgnoreCase)) continue;
            return property.Value.ValueKind == JsonValueKind.Number && property.Value.TryGetInt32(out var version) && version == 1
                || property.Value.ValueKind == JsonValueKind.String && property.Value.GetString()?.Trim() == "1";
        }
        return false;
    }

    /// <summary>True when the first token after an opening brace is a quote, skipping whitespace and comments.</summary>
    private static bool StartsWithKey(string text, int index)
    {
        index = SkipTrivia(text, index);
        return index < text.Length && text[index] is '"' or '“' or '”' or '＂';
    }

    /// <summary>
    /// Reads one balanced JSON object starting at <paramref name="start"/>, converting smart quotes and
    /// full-width structural punctuation while leaving text inside strings intact. Null when it does not end.
    /// </summary>
    private static string? NormalizeObject(string text, int start)
    {
        var output = new StringBuilder();
        var depth = 0;
        for (var i = start; i < text.Length; i++)
        {
            var c = text[i];
            if (c == '/' && i + 1 < text.Length && text[i + 1] == '/')
            {
                i = text.IndexOf('\n', i + 2);
                if (i < 0) break;
                output.Append('\n');
                continue;
            }
            if (c == '/' && i + 1 < text.Length && text[i + 1] == '*')
            {
                var close = text.IndexOf("*/", i + 2, StringComparison.Ordinal);
                if (close < 0) break;
                i = close + 1;
                output.Append(' ');
                continue;
            }
            if (c is '"' or '“' or '”' or '＂')
            {
                if (!ReadString(text, ref i, output)) break;
                continue;
            }
            if (c is '{' or '｛')
            {
                depth++;
                output.Append('{');
            }
            else if (c is '}' or '｝')
            {
                depth--;
                output.Append('}');
                if (depth == 0) return output.ToString();
            }
            else if (c is '[' or '［') output.Append('[');
            else if (c is ']' or '］') output.Append(']');
            else if (c is ':' or '：') output.Append(':');
            else if (c is ',' or '，') output.Append(',');
            else if (c is >= '０' and <= '９') output.Append((char)(c - '０' + '0'));
            else if (c is '\u00A0' or '\u3000') output.Append(' ');
            else if (c is '\u200B' or '\uFEFF') { }
            else output.Append(c);
        }
        return null;
    }

    private static bool ReadString(string text, ref int index, StringBuilder output)
    {
        var smart = text[index] != '"';
        var nestedSmart = 0;
        output.Append('"');
        for (index++; index < text.Length; index++)
        {
            var c = text[index];
            if (c == '\\' && index + 1 < text.Length)
            {
                var escaped = text[++index];
                output.Append('\\').Append(escaped is '“' or '”' or '＂' ? '"' : escaped);
                continue;
            }
            if (!smart)
            {
                if (c == '"')
                {
                    output.Append('"');
                    return true;
                }
                if (c == '“') nestedSmart++;
                else if (c == '”')
                {
                    if (nestedSmart > 0) nestedSmart--;
                    else if (FollowedByDelimiter(text, index + 1))
                    {
                        output.Append('"');
                        return true;
                    }
                }
                output.Append(c);
            }
            else
            {
                if (c is '”' or '＂')
                {
                    if (c == '”' && nestedSmart > 0) nestedSmart--;
                    else
                    {
                        output.Append('"');
                        return true;
                    }
                }
                else if (c == '"')
                {
                    if (FollowedByDelimiter(text, index + 1))
                    {
                        output.Append('"');
                        return true;
                    }
                    output.Append("\\\"");
                    continue;
                }
                else if (c == '“')
                {
                    if (FollowedByDelimiter(text, index + 1))
                    {
                        output.Append('"');
                        return true;
                    }
                    nestedSmart++;
                }
                output.Append(c);
            }
        }
        return false;
    }

    private static bool FollowedByDelimiter(string text, int index)
    {
        while (index < text.Length && char.IsWhiteSpace(text[index])) index++;
        return index < text.Length && text[index] is ':' or ',' or '}' or ']' or '：' or '，' or '｝' or '］';
    }

    private static int SkipTrivia(string text, int index)
    {
        while (index < text.Length)
        {
            var c = text[index];
            if (char.IsWhiteSpace(c) || c is '\u00A0' or '\u3000' or '\u200B' or '\uFEFF') index++;
            else if (c == '/' && index + 1 < text.Length && text[index + 1] == '/')
            {
                index = text.IndexOf('\n', index + 2);
                if (index < 0) return text.Length;
            }
            else if (c == '/' && index + 1 < text.Length && text[index + 1] == '*')
            {
                var close = text.IndexOf("*/", index + 2, StringComparison.Ordinal);
                if (close < 0) return text.Length;
                index = close + 2;
            }
            else break;
        }
        return index;
    }
}
