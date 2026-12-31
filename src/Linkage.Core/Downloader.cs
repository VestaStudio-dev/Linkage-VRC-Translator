using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;

namespace VrcTranslator;

/// <summary>
/// Downloads a file that several sites offer. Which of them work depends on the country, so it moves on
/// to the next one when a site is unreachable, stops responding or is very slow, and continues where it was.
/// </summary>
/// <param name="direct">Goes around the proxy that Windows is set to. Some are left on while nothing answers there.</param>
public sealed class Downloader(HttpMessageHandler? handler = null, HttpMessageHandler? direct = null, Func<Uri, bool>? isProxied = null) : IDisposable
{
    /// <summary>A site that breaks off after at least this much is asked again before the next one is.</summary>
    private const long WorthStaying = 1_000_000;

    private readonly HttpClient _http = new(handler ?? NewHandler(direct: false)) { Timeout = Timeout.InfiniteTimeSpan };
    private readonly HttpClient _direct = new(direct ?? NewHandler(direct: true)) { Timeout = Timeout.InfiniteTimeSpan };
    private readonly Func<Uri, bool> _isProxied = isProxied ?? (handler != null ? _ => false : site => new CurrentProxy().GetProxy(site) != null);

    /// <summary>Called with the name of the site that is asked now.</summary>
    public Action<string>? OnSite { get; init; }

    /// <summary>A site that sends nothing for this long is given up.</summary>
    public TimeSpan StallLimit { get; init; } = TimeSpan.FromSeconds(15);

    /// <summary>Before a site that broke off is asked again.</summary>
    public TimeSpan Pause { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>A site slower than this many bytes per second is left for the next one, if there is one.</summary>
    public double SlowLimit { get; init; } = 150_000;

    /// <summary>What to do when no site has worked.</summary>
    public string Advice { get; init; } = T("下载没有成功。开着加速器或代理的话，先关掉再试一次。");

    /// <param name="onProgress">Called with the number of bytes that are there so far.</param>
    /// <param name="size">How long the file has to be, if that is known.</param>
    public async Task FetchAsync(
        IReadOnlyList<string> sources, string destination, string sha256, Action<long>? onProgress, CancellationToken cancel, long? size = null)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(destination))!);
        var partial = destination + ".part";
        var problems = new List<string>();

        // The later rounds are patient: slow is better than nothing.
        (bool Patient, bool Direct)[] rounds = _isProxied(new Uri(sources[0])) ? [(false, false), (true, true), (true, false)] : [(false, false), (true, false)];
        var attempts = new Queue<(string Source, bool Patient, bool Direct)>(
            rounds.SelectMany(round => sources.Select(source => (source, round.Patient, round.Direct))));
        var again = false;
        while (again || attempts.Count > 0)
        {
            var (source, patient, around) = attempts.Peek();
            var before = LengthOf(partial);
            again = false;
            try
            {
                OnSite?.Invoke(new Uri(source).Host);
                await ContinueAsync(around ? _direct : _http, source, partial, size, patient, onProgress, cancel);
                if (await HashAsync(partial, cancel) == sha256)
                {
                    File.Move(partial, destination, overwrite: true);
                    return;
                }
                File.Delete(partial);
                problems.Add(T($"{new Uri(source).Host} 的文件校验不对"));
                attempts.Dequeue();
            }
            catch (Exception e) when (LocalProblem(e) is not null)
            {
                // Another site would not help.
                throw new UserFacingException(LocalProblem(e)!);
            }
            catch (Exception e) when (!cancel.IsCancellationRequested &&
                                      e is HttpRequestException or IOException or OperationCanceledException)
            {
                again = e is not TooSlowException && LengthOf(partial) - before >= WorthStaying;
                if (again) await Task.Delay(Pause, cancel);
                else
                {
                    problems.Add($"{new Uri(source).Host}: {Explain(e)}");
                    attempts.Dequeue();
                }
            }
        }
        // What the last round found out says the most.
        var perSite = problems.GroupBy(problem => problem.Split(':')[0]).Select(site => site.Last());
        throw new UserFacingException(Advice + "\n" + string.Join('\n', perSite));
    }

    private static SocketsHttpHandler NewHandler(bool direct)
    {
        var handler = Connections.Handler(direct);
        handler.ConnectTimeout = TimeSpan.FromSeconds(12);
        return handler;
    }

    private static long LengthOf(string path) => new FileInfo(path) is { Exists: true } file ? file.Length : 0;

    private static string Explain(Exception e) => e switch
    {
        TooSlowException => T("太慢"),
        // This is how .NET reports that the time for connecting is over.
        OperationCanceledException { InnerException: TimeoutException } => T("连不上"),
        OperationCanceledException => T("没有回应"),
        HttpRequestException { StatusCode: { } status } => $"HTTP {(int)status}",
        HttpRequestException { HttpRequestError: not HttpRequestError.Unknown } => T("连不上"),
        HttpRequestException { InnerException: System.Net.Sockets.SocketException } => T("连不上"),
        _ => e.Message,
    };

    private sealed class TooSlowException : IOException;

    /// <summary>What to do when this PC, not the network, is the reason; otherwise null.</summary>
    internal static string? LocalProblem(Exception e) => (e, e.HResult & 0xFFFF) switch
    {
        (HttpRequestException or HttpIOException, _) => null,
        (IOException, 0x70 or 0x27) => T("磁盘满了，腾出一点空间再继续下载。"),
        (IOException, 0x20 or 0x21) or (UnauthorizedAccessException, _) => T("文件写不进去，可能正被别的程序占用。重启翻译器再试一次。"),
        _ => null,
    };

    private async Task ContinueAsync(
        HttpClient http, string source, string partial, long? size, bool patient, Action<long>? onProgress, CancellationToken cancel)
    {
        var limit = patient ? StallLimit * 2 : StallLimit;
        using var stalled = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        stalled.CancelAfter(limit);

        await using var file = new FileStream(partial, FileMode.OpenOrCreate, FileAccess.Write);
        using var request = new HttpRequestMessage(HttpMethod.Get, source);
        if (file.Length > 0) request.Headers.Range = new RangeHeaderValue(file.Length, null);
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, stalled.Token);
        // Everything is already there; only the check is missing.
        if (response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable) return;
        response.EnsureSuccessStatusCode();
        // Such as the sign-in page of a public network. It must not replace what is already there.
        if (response.StatusCode != HttpStatusCode.PartialContent && size != null &&
            (response.Content.Headers.ContentLength is { } length ? length != size : response.Content.Headers.ContentType?.MediaType == "text/html"))
            throw new IOException(T("给的不是要下载的文件"));
        // A site that ignores the range sends the file from the start.
        if (response.StatusCode != HttpStatusCode.PartialContent) file.SetLength(0);
        file.Seek(0, SeekOrigin.End);

        await using var input = await response.Content.ReadAsStreamAsync(stalled.Token);
        var buffer = new byte[1 << 17];
        var (since, received) = (Stopwatch.StartNew(), 0L);
        while (true)
        {
            stalled.CancelAfter(limit);
            var read = await input.ReadAsync(buffer, stalled.Token);
            if (read == 0) return;
            await file.WriteAsync(buffer.AsMemory(0, read), cancel);
            if (file.Length > size)
            {
                file.SetLength(0);
                throw new IOException(T("给的不是要下载的文件"));
            }
            received += read;
            onProgress?.Invoke(file.Length);

            if (since.Elapsed < StallLimit) continue;
            if (!patient && received / since.Elapsed.TotalSeconds < SlowLimit) throw new TooSlowException();
            (since, received) = (Stopwatch.StartNew(), 0);
        }
    }

    internal static async Task<string> HashAsync(string path, CancellationToken cancel)
    {
        await using var file = File.OpenRead(path);
        return Convert.ToHexString(await SHA256.HashDataAsync(file, cancel)).ToLowerInvariant();
    }

    public void Dispose()
    {
        _http.Dispose();
        _direct.Dispose();
    }
}
