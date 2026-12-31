using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace VrcTranslator;

/// <summary>A version that is newer than this one.</summary>
/// <param name="Size">Of its setup file, in bytes.</param>
public sealed record Update(Version Version, long Size, string Sha256)
{
    public string Name => Version.ToString(3);

    public int Megabytes => (int)Math.Round(Size / 1e6);

    public string Source => $"{Product.Home}/releases/download/v{Name}/Linkage-VRC-Translator-Setup.exe";
}

/// <summary>
/// Finds out about a newer version, and gets it once the player has said yes. The question goes to GitHub, which
/// sees the address of the PC as every website does. It carries nothing about the player or the program.
/// </summary>
public static partial class Updates
{
    /// <summary>A small file that lies beside every release, written when the setup file is packed.</summary>
    public const string Address = Product.Home + "/releases/latest/download/latest.json";

    /// <summary>Only the setup leaves this file behind. A folder that somebody has unpacked is theirs to look after.</summary>
    internal const string SetupRecord = "installed-files.txt";

    private const string FileStart = "Linkage-VRC-Translator-Setup-";

    /// <returns>What there is that is newer than <paramref name="current"/>, or null.</returns>
    /// <exception cref="UserFacingException">Nobody could be asked.</exception>
    public static async Task<Update?> FindAsync(Version current, CancellationToken cancel, HttpMessageHandler? site = null)
    {
        // A proxy that is left on while nothing answers there must not hide a new version.
        foreach (var direct in site != null ? [false] : new[] { false, true })
        {
            using var http = new HttpClient(site ?? Connections.Handler(direct), disposeHandler: site == null)
            {
                Timeout = TimeSpan.FromSeconds(15),
                MaxResponseContentBufferSize = 10_000,
            };
            try
            {
                return Read(await http.GetStringAsync(Address, cancel)) is { } update && update.Version > Plain(current) ? update : null;
            }
            catch (Exception e) when (!cancel.IsCancellationRequested && e is HttpRequestException or OperationCanceledException or JsonException)
            {
                cancel.ThrowIfCancellationRequested();
            }
        }
        throw new UserFacingException("没能连上 GitHub，过一会儿再试。");
    }

    /// <exception cref="JsonException">It is something else, such as the sign-in page of a public network.</exception>
    internal static Update Read(string text)
    {
        using var json = JsonDocument.Parse(text);
        if (json.RootElement is { ValueKind: JsonValueKind.Object } root &&
            root.TryGetProperty("version", out var name) && name.ValueKind == JsonValueKind.String && WholeVersion().IsMatch(name.GetString()!) &&
            root.TryGetProperty("size", out var length) && length.ValueKind == JsonValueKind.Number && length.TryGetInt64(out var size) && size > 0 &&
            root.TryGetProperty("sha256", out var hash) && hash.ValueKind == JsonValueKind.String && Hash().IsMatch(hash.GetString()!))
            return new Update(Version.Parse(name.GetString()!), size, hash.GetString()!.ToLowerInvariant());
        throw new JsonException();
    }

    /// <summary>Gets the setup file of a version, or only checks it when it is there from an earlier time.</summary>
    /// <returns>Where it is.</returns>
    public static async Task<string> FetchAsync(Update update, string folder, Action<long>? onProgress, CancellationToken cancel, HttpMessageHandler? site = null)
    {
        var file = Path.Combine(folder, $"{FileStart}{update.Name}.exe");
        if (File.Exists(file) && await Downloader.HashAsync(file, cancel) == update.Sha256) return file;
        using var downloader = new Downloader(site) { Advice = T("连 GitHub 不太顺，再试一次，或者改用浏览器下载。") };
        await downloader.FetchAsync([update.Source], file, update.Sha256, onProgress, cancel, update.Size);
        return file;
    }

    /// <summary>Removes setup files that have done their work. One for a newer version stays, so that a download that broke off can go on.</summary>
    public static void CleanUp(string folder, Version current)
    {
        try
        {
            if (!Directory.Exists(folder)) return;
            foreach (var file in Directory.GetFiles(folder, FileStart + "*"))
                if (VersionInName().Match(Path.GetFileName(file)) is { Success: true } name && Version.Parse(name.Groups[1].Value) <= Plain(current)) File.Delete(file);
            if (!Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The setup may be just closing. The next time will do.
        }
    }

    /// <summary>Whether the setup can replace the program in this folder.</summary>
    public static bool CanInstall(string programFolder) => File.Exists(Path.Combine(programFolder, SetupRecord));

    /// <summary>The setup waits until the program has ended, replaces it and opens it again.</summary>
    public static ProcessStartInfo Installation(string setup, string programFolder) => new(setup)
    {
        UseShellExecute = false,
        WorkingDirectory = Path.GetDirectoryName(Path.GetFullPath(setup))!,
        ArgumentList = { "/UPDATE", "/D=" + Path.TrimEndingDirectorySeparator(programFolder) },
    };

    /// <summary>Without the fourth number, which releases do not have.</summary>
    private static Version Plain(Version version) => new(version.Major, version.Minor, Math.Max(version.Build, 0));

    [GeneratedRegex(@"^[0-9]{1,5}\.[0-9]{1,5}\.[0-9]{1,5}\z")]
    private static partial Regex WholeVersion();

    [GeneratedRegex(@"^[0-9a-fA-F]{64}\z")]
    private static partial Regex Hash();

    [GeneratedRegex(@"-([0-9]{1,5}\.[0-9]{1,5}\.[0-9]{1,5})\.exe")]
    private static partial Regex VersionInName();
}
