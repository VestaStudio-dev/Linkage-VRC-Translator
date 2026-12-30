using System.Net;
using System.Text.Json.Nodes;

namespace VrcTranslator.Tests;

public class StreamPageTests
{
    private const string Address = "http://localhost:9293/";

    /// <summary>The page stays open in OBS while the translator is closed and opened again.</summary>
    [Fact]
    public async Task Lines_after_a_restart_are_new_to_a_page_that_is_still_open()
    {
        var before = await NewestAsync();
        Assert.True(await NewestAsync() > before);

        static async Task<long> NewestAsync()
        {
            var page = new StreamPage(Address);
            using var stop = new CancellationTokenSource();
            var running = page.RunAsync(stop.Token);
            page.Add(new StreamLine(true, null, "Hello", "你好", "#FFFFFF"));
            using var browser = new HttpClient();

            // What a page never asks must not end the service for it.
            Assert.Equal(HttpStatusCode.MethodNotAllowed, (await browser.PostAsync(Address + "lines", new StringContent("x"))).StatusCode);
            using (var head = new HttpRequestMessage(HttpMethod.Head, Address)) (await browser.SendAsync(head)).Dispose();
            Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync(Address + "other")).StatusCode);

            var lines = JsonNode.Parse(await browser.GetStringAsync(Address + "lines"))!.AsArray();
            var html = await browser.GetStringAsync(Address);
            Assert.DoesNotContain("new Map", html);
            Assert.Contains("line.id <= last", html);
            stop.Cancel();
            await running.WaitAsync(TimeSpan.FromSeconds(5));
            return (long)lines.Single()!["id"]!;
        }
    }
}
