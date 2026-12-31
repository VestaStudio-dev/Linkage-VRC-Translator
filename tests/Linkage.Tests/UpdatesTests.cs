using System.Net;
using System.Security.Cryptography;
using System.Text;
using VrcTranslator.Setup;

namespace VrcTranslator.Tests;

public sealed class UpdatesTests : IDisposable
{
    private static readonly byte[] Setup = Enumerable.Range(0, 50_000).Select(i => (byte)(i * 7)).ToArray();
    private static readonly string Hash = Convert.ToHexString(SHA256.HashData(Setup));
    private static readonly Update Newer = new(new Version(0, 2, 0), Setup.Length, Hash.ToLowerInvariant());

    private readonly string _folder = Directory.CreateTempSubdirectory("vrct-").FullName;
    private readonly List<string> _asked = [];

    [Theory]
    [InlineData("0.1.3", "0.1.4", true)]
    [InlineData("0.1.3", "0.2.0", true)]
    [InlineData("0.1.9", "0.1.10", true)]
    [InlineData("0.1.3", "0.1.3", false)]
    [InlineData("0.1.3.0", "0.1.3", false)]
    [InlineData("0.2.0", "0.1.9", false)]
    public async Task Tells_only_about_a_newer_version(string own, string newest, bool isNewer)
    {
        var found = await Updates.FindAsync(Version.Parse(own), default, Site(_ => Text($$"""{ "version": "{{newest}}", "size": 5, "sha256": "{{Hash}}" }""")));
        Assert.Equal(isNewer ? newest : null, found?.Name);
        Assert.Equal([Updates.Address], _asked);
    }

    /// <summary>What is read here decides what is downloaded and started, so nothing else may pass.</summary>
    [Theory]
    [InlineData("<html>Please sign in</html>")]
    [InlineData("[]")]
    [InlineData("""{ "version": "9.9", "size": 5, "sha256": "HASH" }""")]
    [InlineData("""{ "version": "9.9.9/../../other", "size": 5, "sha256": "HASH" }""")]
    [InlineData("""{ "version": "9.9.9\n", "size": 5, "sha256": "HASH" }""")]
    [InlineData("""{ "version": "9.9.9", "size": 0, "sha256": "HASH" }""")]
    [InlineData("""{ "version": "9.9.9", "size": "5", "sha256": "HASH" }""")]
    [InlineData("""{ "version": "9.9.9", "size": 5, "sha256": "abc" }""")]
    [InlineData("""{ "version": "9.9.9", "size": 5 }""")]
    public async Task Takes_nothing_else_for_a_version(string answer)
    {
        await Assert.ThrowsAsync<UserFacingException>(() => Updates.FindAsync(new Version(0, 1, 3), default, Site(_ => Text(answer.Replace("HASH", Hash)))));
    }

    [Fact]
    public async Task Says_so_when_nobody_can_be_asked()
    {
        await Assert.ThrowsAsync<UserFacingException>(() => Updates.FindAsync(new Version(0, 1, 3), default, Site(_ => new(HttpStatusCode.NotFound))));
        await Assert.ThrowsAsync<UserFacingException>(() => Updates.FindAsync(new Version(0, 1, 3), default, Site(_ => throw new HttpRequestException())));
    }

    [Fact]
    public async Task Gets_the_setup_once()
    {
        var site = Site(_ => new(HttpStatusCode.OK) { Content = new ByteArrayContent(Setup) });
        var file = await Updates.FetchAsync(Newer, _folder, null, default, site);
        Assert.Equal(file, await Updates.FetchAsync(Newer, _folder, null, default, site));
        Assert.Equal(Setup, File.ReadAllBytes(file));
        Assert.Equal([$"{Product.Home}/releases/download/v0.2.0/Linkage-VRC-Translator-Setup.exe"], _asked);

        // Somebody has changed it since.
        File.WriteAllBytes(file, new byte[Setup.Length]);
        await Updates.FetchAsync(Newer, _folder, null, default, site);
        Assert.Equal(Setup, File.ReadAllBytes(file));
    }

    [Fact]
    public async Task Never_keeps_a_setup_with_other_content()
    {
        var site = Site(_ => new(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[Setup.Length]) });
        await Assert.ThrowsAsync<UserFacingException>(() => Updates.FetchAsync(Newer, _folder, null, default, site));
        Assert.Empty(Directory.GetFiles(_folder));
    }

    [Fact]
    public void Clears_away_what_has_been_installed()
    {
        var folder = Path.Combine(_folder, "update");
        Directory.CreateDirectory(folder);
        foreach (var name in new[] { "0.1.2.exe", "0.1.3.exe", "0.1.3.exe.part", "0.1.4.exe.part" }) File.WriteAllText(Path.Combine(folder, "Linkage-VRC-Translator-Setup-" + name), "");
        Updates.CleanUp(folder, new Version(0, 1, 3, 0));
        Assert.Equal(["Linkage-VRC-Translator-Setup-0.1.4.exe.part"], Directory.GetFiles(folder).Select(Path.GetFileName));
        Updates.CleanUp(folder, new Version(0, 1, 4, 0));
        Assert.False(Directory.Exists(folder));
        Updates.CleanUp(folder, new Version(0, 1, 4, 0));
    }

    [Fact]
    public void Only_replaces_what_the_setup_has_installed()
    {
        Assert.Equal(InstallPaths.InstalledFilesName, Updates.SetupRecord);
        Assert.False(Updates.CanInstall(_folder));
        File.WriteAllText(Path.Combine(_folder, Updates.SetupRecord), "");
        Assert.True(Updates.CanInstall(_folder));
    }

    [Theory]
    [InlineData(@"C:\Users\张三 ü\AppData\Local\Programs\Linkage VRC Translator\")]
    [InlineData(@"D:\games")]
    public void The_setup_understands_how_it_is_started(string folder)
    {
        var start = Updates.Installation(Path.Combine(_folder, "setup.exe"), folder);
        var parsed = SetupArgs.Parse([.. start.ArgumentList]);
        Assert.True(parsed.FromProgram);
        Assert.False(parsed.Silent);
        Assert.Equal(folder.TrimEnd('\\'), parsed.CustomDirectory);
    }

    [Fact]
    public void An_update_cleans_up_as_the_setup_does_by_itself()
    {
        Assert.Equal(InstallPaths.UnpackedDir, SetupArgs.Parse(["/UPDATE", "/D=" + InstallPaths.DefaultInstallDir]).UnpackedDir);
        Assert.Null(SetupArgs.Parse(["/UPDATE", @"/D=C:\trial"]).UnpackedDir);
    }

    /// <summary>A mistake there would go unnoticed: nobody would ever hear of a new version.</summary>
    [Fact]
    public void Understands_what_is_written_when_the_setup_is_packed()
    {
        var setup = Path.Combine(_folder, "setup.exe");
        File.WriteAllBytes(setup, Setup);
        Bundle.Announce(setup, "0.2.0");
        Assert.Equal(Newer, Updates.Read(File.ReadAllText(Path.Combine(_folder, Bundle.NewestName))));
        Assert.EndsWith("/" + Bundle.NewestName, Updates.Address);
    }

    private static HttpResponseMessage Text(string text) => new(HttpStatusCode.OK) { Content = new StringContent(text, Encoding.UTF8, "application/octet-stream") };

    private FakeSite Site(Func<HttpRequestMessage, HttpResponseMessage> respond) => new(request =>
    {
        _asked.Add(request.RequestUri!.ToString());
        return respond(request);
    });

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private sealed class FakeSite(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel) => Task.FromResult(respond(request));
    }
}
