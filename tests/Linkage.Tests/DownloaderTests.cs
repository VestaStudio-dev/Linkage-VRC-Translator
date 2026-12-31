using System.Net;
using System.Security.Cryptography;

namespace VrcTranslator.Tests;

public sealed class DownloaderTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("vrct-").FullName;
    private readonly byte[] _file = Enumerable.Range(0, 300_000).Select(i => (byte)(i * 7)).ToArray();

    [Fact]
    public async Task Moves_on_from_sites_that_fail_and_continues_where_the_last_one_stopped()
    {
        var log = new List<string>();
        await FetchAsync(request =>
        {
            var from = (int)(request.Headers.Range?.Ranges.First().From ?? 0);
            log.Add($"{request.RequestUri!.Host} {from}");
            return request.RequestUri.Host switch
            {
                "blocked" => throw new HttpRequestException("unreachable"),
                "breaks" => Send(new BreakingStream(_file[..100_000]), length: _file.Length),
                _ => Send(new MemoryStream(_file[from..]), HttpStatusCode.PartialContent),
            };
        }, "https://blocked/f", "https://breaks/f", "https://works/f");

        Assert.Equal(["blocked 0", "breaks 0", "works 100000"], log);
        Assert.Equal(_file, File.ReadAllBytes(Target));
    }

    [Fact]
    public async Task Starts_over_when_a_site_cannot_continue()
    {
        File.WriteAllBytes(Target + ".part", _file[..1000]);
        await FetchAsync(_ => Send(new MemoryStream(_file)), "https://works/f");
        Assert.Equal(_file, File.ReadAllBytes(Target));
    }

    /// <summary>Hotels and schools answer every request with their own sign-in page.</summary>
    [Fact]
    public async Task A_web_page_never_replaces_what_is_already_there()
    {
        File.WriteAllBytes(Target + ".part", _file[..200_000]);
        var from = new List<long?>();
        await FetchAsync(request =>
        {
            from.Add(request.Headers.Range?.Ranges.First().From);
            return request.RequestUri!.Host == "hotel"
                ? new HttpResponseMessage { Content = new StringContent("<html>Please sign in", null, "text/html") }
                : Send(new MemoryStream(_file[200_000..]), HttpStatusCode.PartialContent);
        }, "https://hotel/f", "https://works/f");
        Assert.Equal([200_000, 200_000], from);
        Assert.Equal(_file, File.ReadAllBytes(Target));
    }

    [Fact]
    public async Task Leaves_a_site_that_stops_sending()
    {
        await FetchAsync(request => request.RequestUri!.Host == "stuck"
            ? Send(new StuckStream(), length: _file.Length)
            : Send(new MemoryStream(_file)), "https://stuck/f", "https://works/f");
        Assert.Equal(_file, File.ReadAllBytes(Target));
    }

    [Fact]
    public async Task Never_keeps_a_file_with_the_wrong_content()
    {
        var error = await Assert.ThrowsAsync<UserFacingException>(() =>
            FetchAsync(_ => Send(new MemoryStream(new byte[300_000])), "https://wrong/f"));
        Assert.Contains("wrong", error.Message);
        Assert.Empty(Directory.GetFiles(_folder));
    }

    /// <summary>A disk must not fill up because a site never stops sending.</summary>
    [Fact]
    public async Task Leaves_a_site_that_sends_more_than_the_file_has()
    {
        await FetchAsync(request => request.RequestUri!.Host == "endless"
            ? Send(new EndlessStream())
            : Send(new MemoryStream(_file)), "https://endless/f", "https://works/f");
        Assert.Equal(_file, File.ReadAllBytes(Target));
        Assert.Single(Directory.GetFiles(_folder));
    }

    /// <summary>The connection of a home breaks off all the time. That says nothing against the site.</summary>
    [Fact]
    public async Task Asks_a_site_again_that_broke_off_after_a_good_part()
    {
        var file = Enumerable.Range(0, 2_500_000).Select(i => (byte)(i * 7)).ToArray();
        var log = new List<string>();
        using var downloader = new Downloader(new FakeSite(request =>
        {
            var from = (int)(request.Headers.Range?.Ranges.First().From ?? 0);
            log.Add($"{request.RequestUri!.Host} {from}");
            return Send(new BreakingStream(file[from..Math.Min(file.Length, from + 1_200_000)], isWhole: from == 2_400_000),
                from > 0 ? HttpStatusCode.PartialContent : HttpStatusCode.OK, file.Length - from);
        })) { Pause = TimeSpan.Zero };
        await downloader.FetchAsync(["https://good/f", "https://other/f"], Target, Convert.ToHexString(SHA256.HashData(file)).ToLowerInvariant(), null, default, file.Length);
        Assert.Equal(["good 0", "good 1200000", "good 2400000"], log);
        Assert.Equal(file, File.ReadAllBytes(Target));
    }

    /// <summary>A game booster that is switched off can leave its proxy in Windows' settings, and nothing answers there.</summary>
    [Fact]
    public async Task Goes_around_a_proxy_that_does_not_answer()
    {
        var sites = new List<string>();
        using var downloader = new Downloader(
            new FakeSite(_ => throw new HttpRequestException(HttpRequestError.ConnectionError)),
            new FakeSite(_ => Send(new MemoryStream(_file))), isProxied: _ => true) { OnSite = sites.Add };
        await downloader.FetchAsync(["https://one/f", "https://two/f"], Target, Convert.ToHexString(SHA256.HashData(_file)).ToLowerInvariant(), null, default, _file.Length);
        Assert.Equal(["one", "two", "one"], sites);
        Assert.Equal(_file, File.ReadAllBytes(Target));
    }

    [Fact]
    public async Task Says_for_each_site_what_was_wrong()
    {
        var error = await Assert.ThrowsAsync<UserFacingException>(() => FetchAsync(request => request.RequestUri!.Host switch
        {
            "gone" => new HttpResponseMessage(HttpStatusCode.NotFound),
            "stuck" => Send(new StuckStream(), length: _file.Length),
            "late" => throw new TaskCanceledException("", new TimeoutException()),
            _ => throw new HttpRequestException(HttpRequestError.NameResolutionError),
        }, "https://gone/f", "https://stuck/f", "https://late/f", "https://unknown/f"));
        Assert.Equal(["下载没有成功。开着加速器或代理的话，先关掉再试一次。", "gone: HTTP 404", "stuck: 没有回应", "late: 连不上", "unknown: 连不上"], error.Message.Split('\n'));
    }

    private string Target => Path.Combine(_folder, "file.bin");

    private async Task FetchAsync(Func<HttpRequestMessage, HttpResponseMessage> site, params string[] sources)
    {
        // Short only where a site has to be given up. On a busy computer, the others may need longer than that.
        var limit = TimeSpan.FromSeconds(sources.Contains("https://stuck/f") ? 0.3 : 5);
        using var downloader = new Downloader(new FakeSite(site)) { StallLimit = limit };
        await downloader.FetchAsync(sources, Target, Convert.ToHexString(SHA256.HashData(_file)).ToLowerInvariant(),
            null, CancellationToken.None, _file.Length).WaitAsync(TimeSpan.FromSeconds(10));
    }

    private static HttpResponseMessage Send(Stream content, HttpStatusCode status = HttpStatusCode.OK, long? length = null)
    {
        var body = new StreamContent(content);
        if (length != null) body.Headers.ContentLength = length;
        return new(status) { Content = body };
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private sealed class FakeSite(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel) =>
            Task.FromResult(respond(request));
    }

    private sealed class BreakingStream(byte[] start, bool isWhole = false) : MemoryStream(start)
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancel = default) =>
            await base.ReadAsync(buffer, cancel) is var read && (read > 0 || isWhole) ? read : throw new IOException("connection lost");
    }

    /// <summary>Does not say how long it is, or it would be refused right away.</summary>
    private sealed class EndlessStream : MemoryStream
    {
        public override bool CanSeek => false;
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancel = default) => ValueTask.FromResult(buffer.Length);
    }

    private sealed class StuckStream : MemoryStream
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancel = default)
        {
            await Task.Delay(Timeout.Infinite, cancel);
            return 0;
        }
    }
}
