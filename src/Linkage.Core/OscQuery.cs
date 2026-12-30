using System.Text.Json;

namespace VrcTranslator;

/// <summary>Finds VRChat's local OSCQuery server and reads values from it over HTTP.</summary>
internal sealed class OscQuery : IDisposable
{
    private readonly HttpClient _http = new(new SocketsHttpHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(2) };

    /// <summary>Asks all <paramref name="ports"/> at once and returns the first that belongs to VRChat, or null.</summary>
    public async Task<int?> FindPortAsync(IEnumerable<int> ports, CancellationToken cancel)
    {
        // All at once, because a port that is there for something else may never answer.
        var asked = ports.Select(async port => await IsVrchatAsync(port, cancel) ? port : (int?)null).ToList();
        while (asked.Count > 0)
        {
            var answered = await Task.WhenAny(asked);
            if (await answered is { } port) return port;
            asked.Remove(answered);
        }
        return null;
    }

    /// <summary>Reads the first entry of <c>VALUE</c> at <paramref name="path"/>, or null when the game has none right now.</summary>
    public async Task<JsonElement?> ReadValueAsync(int port, string path, CancellationToken cancel)
    {
        using var response = await _http.GetAsync($"http://127.0.0.1:{port}{path}", cancel);
        if (!response.IsSuccessStatusCode) return null;

        using var node = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancel));
        return node.RootElement.TryGetProperty("VALUE", out var values) &&
            values.ValueKind == JsonValueKind.Array && values.GetArrayLength() > 0
            ? values[0].Clone() : null;
    }

    public static bool IsConnectionProblem(Exception e, CancellationToken cancel) =>
        !cancel.IsCancellationRequested && e is HttpRequestException or IOException or OperationCanceledException or JsonException or InvalidOperationException;

    private async Task<bool> IsVrchatAsync(int port, CancellationToken cancel)
    {
        try
        {
            using var info = JsonDocument.Parse(await _http.GetStringAsync($"http://127.0.0.1:{port}/?HOST_INFO", cancel));
            return info.RootElement.TryGetProperty("NAME", out var name) &&
                name.GetString()?.StartsWith("VRChat-Client", StringComparison.Ordinal) == true;
        }
        catch (Exception e) when (IsConnectionProblem(e, cancel))
        {
            // Some other port of the game.
            return false;
        }
    }

    public void Dispose() => _http.Dispose();
}
