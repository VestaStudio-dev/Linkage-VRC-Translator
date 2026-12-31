using System.Net;
using System.Text;
using System.Text.Json;

namespace VrcTranslator;

/// <param name="Color">Background as #RRGGBB.</param>
public sealed record StreamLine(bool Mine, string? Speaker, string Main, string Sub, string Color);

/// <summary>A small web page, only for this PC, that streaming programs such as OBS can show as subtitles.</summary>
public sealed class StreamPage(string address = StreamPage.Address)
{
    public const string Address = "http://localhost:8791/";
    private const int Kept = 6;

    private readonly object _lock = new();
    private readonly List<(long Id, StreamLine Line)> _lines = [];
    // Goes on counting after a restart, because an open page skips the numbers it has already shown.
    private long _last = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    public void Add(StreamLine line)
    {
        lock (_lock)
        {
            _lines.Add((++_last, line));
            if (_lines.Count > Kept) _lines.RemoveAt(0);
        }
    }

    public async Task RunAsync(CancellationToken cancel)
    {
        // Requests that name any other host are refused, so web pages from outside cannot read along.
        using var listener = new HttpListener { Prefixes = { address } };
        listener.Start();
        using var stop = cancel.Register(listener.Stop);
        while (!cancel.IsCancellationRequested)
        {
            HttpListenerContext request;
            try
            {
                request = await listener.GetContextAsync();
            }
            catch (Exception) when (cancel.IsCancellationRequested)
            {
                return;
            }
            try
            {
                // Windows listens on every network for it, and another PC only has to pretend that it asked for "localhost".
                if (request.Request.IsLocal) await AnswerAsync(request);
                else request.Response.Abort();
            }
            catch (Exception)
            {
                // Such as a page that was closed before the answer arrived. The next request must still work.
            }
        }
    }

    private async Task AnswerAsync(HttpListenerContext context)
    {
        var (type, body) = context.Request.Url?.AbsolutePath switch
        {
            "/" => ("text/html; charset=utf-8", Page),
            "/lines" => ("application/json; charset=utf-8", LinesAsJson()),
            _ => ("text/plain", ""),
        };
        using var response = context.Response;
        if (context.Request.HttpMethod != "GET")
        {
            response.StatusCode = 405;
            return;
        }
        if (body.Length == 0) response.StatusCode = 404;
        response.ContentType = type;
        response.Headers["Cache-Control"] = "no-store";
        await response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes(body));
    }

    private string LinesAsJson()
    {
        lock (_lock)
            return JsonSerializer.Serialize(_lines.Select(l => new { id = l.Id, mine = l.Line.Mine, speaker = l.Line.Speaker, main = l.Line.Main, sub = l.Line.Sub, color = l.Line.Color }));
    }

    private static string Page => $$"""
        <!doctype html>
        <html lang="zh-CN">
        <meta charset="utf-8">
        <title>{{Product.Name}}</title>
        <style>
          body { margin: 0; padding: 16px; height: 100vh; box-sizing: border-box; display: flex; flex-direction: column; justify-content: flex-end;
                 overflow: hidden; background: transparent; color: #25143A; font: 700 28px/1.35 "Microsoft YaHei UI", "Yu Gothic UI", "Malgun Gothic", sans-serif; }
          .line { max-width: 80%; margin-top: 10px; padding: 10px 20px; border: 3px solid #25143A; border-radius: 22px; align-self: flex-start;
                  overflow-wrap: anywhere; white-space: pre-line; transition: opacity .6s; }
          .mine { align-self: flex-end; }
          .sub { font-size: .62em; font-weight: 400; }
          .old { opacity: 0; }
        </style>
        <body>
        <script>
          let last = 0;
          async function update() {
            try {
              for (const line of await (await fetch('/lines')).json()) {
                if (line.id <= last) continue;
                last = line.id;
                const box = document.createElement('div');
                box.className = 'line' + (line.mine ? ' mine' : '');
                box.style.background = line.color;
                box.append((line.speaker ? line.speaker + '  ' : '') + line.main);
                if (line.sub) {
                  const sub = document.createElement('div');
                  sub.className = 'sub';
                  sub.textContent = line.sub;
                  box.append(sub);
                }
                document.body.append(box);
                setTimeout(() => box.classList.add('old'), 12000);
                setTimeout(() => box.remove(), 12700);
              }
            } catch { /* The translator is closed; keep trying. */ }
            setTimeout(update, 300);
          }
          update();
        </script>
        """;
}
