using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace VrcTranslator.Tests;

/// <summary>Runs a whole session with typed text, a pretend translation service, a pretend Pulsoid and a pretend VRChat.</summary>
public sealed class SessionAvatarTests : IDisposable
{
    private readonly UdpClient _vrchat = new(new IPEndPoint(IPAddress.Loopback, 0));
    private readonly HttpListener _service = new();
    private readonly ConcurrentQueue<string> _packets = [];
    private readonly AppConfig _config = new() { Tone = "happy" };
    private readonly Typed _typed = new();
    private readonly Observer _observer = new();
    private Func<string, (int Status, string Body)> _reply = _ => (200, Sse("Hello"));

    static SessionAvatarTests() => Unattended.Silent = true;

    public SessionAvatarTests()
    {
        int port;
        using (var probe = new TcpListener(IPAddress.Loopback, 0))
        {
            probe.Start();
            port = ((IPEndPoint)probe.LocalEndpoint).Port;
        }
        _service.Prefixes.Add($"http://127.0.0.1:{port}/");
        _service.Start();
        _ = TranslateAsync();
        _ = ListenAsync();
        _config.Translation.BaseUrl = $"http://127.0.0.1:{port}/v1";
        _config.Chatbox = new ChatboxConfig { Port = ((IPEndPoint)_vrchat.Client.LocalEndPoint!).Port, MinIntervalMs = 1, Frame = "{译文} ♡{心率}" };
    }

    [Fact]
    public async Task The_avatar_follows_a_sentence_and_is_neutral_afterwards()
    {
        using var pulsoid = new FakePulsoid();
        (_config.Avatar.Enabled, _config.HeartRate) = (true, pulsoid.Config);
        var running = new Session(_config, _observer, new SessionInput(Text: _typed)).RunAsync(CancellationToken.None);
        await pulsoid.SendAsync(85);
        await UntilAsync(() => _packets.Contains("HR 85"));

        _typed.Lines.Writer.TryWrite("你好");
        await UntilAsync(() => _packets.Contains("Hello ♡85"));
        _typed.Lines.Writer.Complete();
        await running.WaitAsync(TimeSpan.FromSeconds(10));
        await UntilAsync(() => Last("Translator_On") == "False" && Last("HR") == "0");

        Assert.Equal(["False", "True", "False"], All("Translator_Busy"));
        Assert.Equal(["True", "False"], All("Translator_On"));
        Assert.Equal(["3", "0"], All("Translator_Tone"));
        Assert.Equal(("0", "False", "False"), (Last("HRPercent"), Last("isHRActive"), Last("isHRBeat")));
        Assert.Empty(_observer.Problems);
    }

    [Fact]
    public async Task A_wrong_token_is_explained_and_translating_goes_on()
    {
        using var pulsoid = new FakePulsoid { Refusal = 401 };
        _config.HeartRate = pulsoid.Config;
        var running = new Session(_config, _observer, new SessionInput(Text: _typed)).RunAsync(CancellationToken.None);
        await UntilAsync(() => !_observer.Problems.IsEmpty);
        Assert.Contains("不认这个 token", _observer.Problems.Single());

        _typed.Lines.Writer.TryWrite("你好");
        await UntilAsync(() => _packets.Contains("Hello"));
        _typed.Lines.Writer.Complete();
        await running.WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task A_headset_gets_the_text_but_is_never_read_to()
    {
        using var headset = new UdpClient(new IPEndPoint(IPAddress.Parse("127.0.0.2"), 0));
        _config.Chatbox.Host = "127.0.0.2";
        _config.Chatbox.Port = ((IPEndPoint)headset.Client.LocalEndPoint!).Port;
        _config.Chatbox.Frame = "{译文}";
        // A device that does not exist would be reported as soon as anything is read aloud.
        _config.Voice = new VoiceConfig { Enabled = true, Volume = 0, Device = "no such device" };
        var running = new Session(_config, _observer, new SessionInput(Text: _typed)).RunAsync(CancellationToken.None);
        _typed.Lines.Writer.TryWrite("你好");

        byte[] packet;
        do packet = (await headset.ReceiveAsync().WaitAsync(TimeSpan.FromSeconds(10))).Buffer;
        while (OscReader.Read(packet).Item1 != "/chatbox/input");
        Assert.Equal(Chatbox.EncodeOsc("/chatbox/input", "Hello", true, false), packet);
        await Task.Delay(1500);
        _typed.Lines.Writer.Complete();
        await running.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Empty(_observer.Problems);
        Assert.Empty(_packets);
    }

    [Fact]
    public async Task Nothing_of_it_happens_while_it_is_off()
    {
        using var pulsoid = new FakePulsoid();
        pulsoid.Config.Enabled = false;
        _config.HeartRate = pulsoid.Config;
        _typed.Lines.Writer.TryWrite("你好");
        _typed.Lines.Writer.Complete();
        await new Session(_config, _observer, new SessionInput(Text: _typed)).RunAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));

        await UntilAsync(() => _packets.LastOrDefault() == "/chatbox/typing ,F");
        Assert.Equal(["/chatbox/typing ,T", "/chatbox/typing ,F", "Hello"], _packets.Distinct().OrderByDescending(packet => packet[0] == '/').ThenByDescending(packet => packet));
        Assert.Empty(pulsoid.Requests);
    }

    [Fact]
    public async Task Blocked_words_keep_a_sentence_out_of_the_chatbox_and_clear_the_typing_dots()
    {
        _config.Chatbox.Frame = "{译文}";
        _config.BlockedWords = ["", "secret"];
        _reply = body => (200, Sse(LastMessage(body) == "秘密" ? "This has a SECRET word" : "Hello"));
        var running = new Session(_config, _observer, new SessionInput(Text: _typed)).RunAsync(CancellationToken.None);

        _typed.Lines.Writer.TryWrite("秘密");
        await UntilAsync(() => !_observer.Problems.IsEmpty && Typing().Length == 2);
        Assert.Equal(["/chatbox/typing ,T", "/chatbox/typing ,F"], Typing());
        Assert.Contains("secret", Assert.Single(_observer.Problems));
        Assert.Contains("This has a SECRET word", _observer.Translations.Select(result => result.Text));
        Assert.DoesNotContain(_packets, packet => !packet.StartsWith("/chatbox/typing "));

        Assert.All(_observer.Translations, result => Assert.True(result.IsHeldBack));

        // An empty blocked word must not hold back normal sentences.
        _typed.Lines.Writer.TryWrite("你好");
        await UntilAsync(() => _packets.Contains("Hello") && Typing().Length == 4);
        _typed.Lines.Writer.Complete();
        await running.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Single(_observer.Problems);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_blocked_word_in_the_original_counts_as_well(bool clean)
    {
        (_config.Chatbox.Frame, _config.Chatbox.Clean, _config.BlockedWords) = ("{译文} {原文}", clean, ["小明"]);
        var running = new Session(_config, _observer, new SessionInput(Text: _typed)).RunAsync(CancellationToken.None);
        _typed.Lines.Writer.TryWrite("我是小明");
        await UntilAsync(() => !_observer.Translations.IsEmpty && Typing().Length == 2);
        _typed.Lines.Writer.Complete();
        await running.WaitAsync(TimeSpan.FromSeconds(10));
        // Even when the game only gets the translation, subtitles for a stream and the history show both.
        Assert.True(Assert.Single(_observer.Translations).IsHeldBack);
        Assert.DoesNotContain(_packets, packet => packet.Contains("Hello") || packet.Contains("小明"));
    }

    [Fact]
    public async Task Typing_dots_turn_off_again_after_a_failed_translation()
    {
        _config.Chatbox.Frame = "{译文}";
        _reply = body => LastMessage(body) == "你好"
            ? (400, """{"error":{"message":"too bad"}}""")
            : (200, Sse("Hi"));
        var running = new Session(_config, _observer, new SessionInput(Text: _typed)).RunAsync(CancellationToken.None);

        _typed.Lines.Writer.TryWrite("你好");
        await UntilAsync(() => !_observer.Problems.IsEmpty && Typing().Length == 2);
        Assert.Equal(["/chatbox/typing ,T", "/chatbox/typing ,F"], Typing());
        Assert.Contains("too bad", Assert.Single(_observer.Problems));
        Assert.DoesNotContain(_packets, packet => !packet.StartsWith("/chatbox/typing "));

        _typed.Lines.Writer.Complete();
        await running.WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task Several_languages_all_go_to_the_chatbox()
    {
        _config.From = "zh";
        _config.To = "en";
        _config.AlsoTo = ["ja", "ko"];
        _config.Chatbox.Frame = "{译文}";
        _reply = body => (200, Sse(body.Contains("into Japanese") ? "こんにちは" : body.Contains("into Korean") ? "안녕하세요" : "Hello"));

        _typed.Lines.Writer.TryWrite("你好");
        _typed.Lines.Writer.Complete();
        await new Session(_config, _observer, new SessionInput(Text: _typed)).RunAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));

        await UntilAsync(() => _packets.Contains("Hello\nこんにちは\n안녕하세요"));
        Assert.Equal("Hello\nこんにちは\n안녕하세요", Assert.Single(_observer.Translations).Text);
        Assert.Empty(_observer.Problems);
    }

    [Fact]
    public async Task Built_in_model_sends_no_tone_emoji_or_avatar_tone_and_keeps_the_saved_choice()
    {
        var cloudUrl = _config.Translation.BaseUrl;
        _config.Avatar.Enabled = true;
        _config.Chatbox.Frame = "{译文} {表情}";
        var happyEmoji = Tone.Find("happy").Emoji;
        var running = new Session(_config, _observer, new SessionInput(Text: _typed)).RunAsync(CancellationToken.None);

        // With a non-built-in service, both the chatbox emoji and the avatar follow the chosen tone.
        _typed.Lines.Writer.TryWrite("一");
        await UntilAsync(() => Last("Translator_Tone") == "3" && _packets.Any(packet => happyEmoji.Any(emoji => packet == $"Hello {emoji}")));

        // With the built-in service, both act as Tone.Natural while _config.Tone keeps the saved choice.
        _config.Translation.BaseUrl = Service.BuiltIn.BaseUrl;
        await UntilAsync(() => Last("Translator_Tone") == "0");
        _typed.Lines.Writer.TryWrite("二");
        await UntilAsync(() => _packets.Contains("Hello"));
        Assert.Equal("happy", _config.Tone);

        // Switching back restores both.
        _config.Translation.BaseUrl = cloudUrl;
        await UntilAsync(() => Last("Translator_Tone") == "3");
        _typed.Lines.Writer.TryWrite("三");
        await UntilAsync(() => _packets.Count(packet => happyEmoji.Any(emoji => packet == $"Hello {emoji}")) >= 2);

        _typed.Lines.Writer.Complete();
        await running.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Empty(_observer.Problems);
    }

    /// <summary>Many people in VRChat never speak. They need neither a microphone nor the model that understands speech.</summary>
    [Fact]
    public async Task Typing_works_without_the_speech_model()
    {
        _config.Tone = "natural";
        _config.Speech.ModelDir = Path.Combine(Path.GetTempPath(), "nothing here");
        var session = new Session(_config, _observer, new SessionInput(OnlyTyped: true));
        using var stop = new CancellationTokenSource();
        var running = session.RunAsync(stop.Token);
        session.Say("你好");
        await UntilAsync(() => _packets.Contains("Hello"));
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Empty(_observer.Problems);
    }

    [Fact]
    public async Task Typed_text_and_pages_follow_clean_mode_live()
    {
        _config.Tone = "natural";
        _config.Chatbox.Frame = ChatboxFrame.Default;
        _config.Chatbox.PageHoldMs = 1;
        var longTranslation = new string('a', 150);
        _reply = body => (200, Sse(LastMessage(body) == "长句子" ? longTranslation : "Hello"));
        var session = new Session(_config, _observer, new SessionInput(Text: _typed));
        var running = session.RunAsync(CancellationToken.None);

        // Clean is on by default: typed text sends only the translation.
        _typed.Lines.Writer.TryWrite("你好");
        await UntilAsync(() => _packets.Contains("Hello"));
        Assert.DoesNotContain(_packets, packet => packet.Contains("你好"));

        // Typed text sent through Session.Say also leaves out the original.
        session.Say("打字");
        await UntilAsync(() => _packets.Count(packet => packet == "Hello") >= 2);
        Assert.DoesNotContain(_packets, packet => packet.Contains("打字"));

        // Pages of a long typed sentence also leave out the original.
        _typed.Lines.Writer.TryWrite("长句子");
        await UntilAsync(() => _packets.Contains(longTranslation[Chatbox.MaxLength..]));
        Assert.Contains(longTranslation[..Chatbox.MaxLength], _packets);
        Assert.DoesNotContain(_packets, packet => packet.Contains("长句子"));

        // Switching clean off takes effect on the next sentence without restarting the session.
        _config.Chatbox.Clean = false;
        _typed.Lines.Writer.TryWrite("再见");
        await UntilAsync(() => _packets.Contains("Hello\n再见"));

        _typed.Lines.Writer.Complete();
        await running.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Empty(_observer.Problems);
    }

    private string? Last(string parameter) => All(parameter).LastOrDefault();

    private string[] Typing() =>
        _packets.Where(packet => packet.StartsWith("/chatbox/typing ")).ToArray();

    private static string LastMessage(string body)
    {
        using var json = JsonDocument.Parse(body);
        var messages = json.RootElement.GetProperty("messages");
        return messages[messages.GetArrayLength() - 1].GetProperty("content").GetString() ?? "";
    }

    private static string Sse(string text) =>
        $"data: {{\"choices\":[{{\"delta\":{{\"content\":{JsonSerializer.Serialize(text)}}}}}]}}\ndata: [DONE]\n";

    private string[] All(string parameter) =>
        _packets.Where(packet => packet.StartsWith(parameter + " ")).Select(packet => packet[(parameter.Length + 1)..]).ToArray();

    private static async Task UntilAsync(Func<bool> condition)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (!condition()) await Task.Delay(10, limit.Token);
    }

    /// <summary>Writes down what the game receives: the text, "parameter value", or "address tags".</summary>
    private async Task ListenAsync()
    {
        try
        {
            while (true)
            {
                var packet = (await _vrchat.ReceiveAsync()).Buffer;
                var (address, tags, rest) = OscReader.Read(packet);
                _packets.Enqueue(address == "/chatbox/input" ? Encoding.UTF8.GetString(rest).TrimEnd('\0')
                    : address.StartsWith("/avatar/") ? $"{OscReader.Parameter(packet).Name} {OscReader.Parameter(packet).Value}"
                    : $"{address} {tags}");
            }
        }
        catch (Exception e) when (e is ObjectDisposedException or SocketException) { }
    }

    private async Task TranslateAsync()
    {
        try
        {
            while (true)
            {
                var context = await _service.GetContextAsync();
                using var reader = new StreamReader(context.Request.InputStream, Encoding.UTF8);
                var (status, body) = _reply(await reader.ReadToEndAsync());
                context.Response.StatusCode = status;
                context.Response.Close(Encoding.UTF8.GetBytes(body), willBlock: false);
            }
        }
        catch (Exception e) when (e is HttpListenerException or ObjectDisposedException) { }
    }

    public void Dispose()
    {
        _service.Close();
        _vrchat.Dispose();
    }

    private sealed class Typed : TextReader
    {
        public System.Threading.Channels.Channel<string> Lines { get; } = System.Threading.Channels.Channel.CreateUnbounded<string>();

        public override async ValueTask<string?> ReadLineAsync(CancellationToken cancel) =>
            await Lines.Reader.WaitToReadAsync(cancel) && Lines.Reader.TryRead(out var line) ? line : null;
    }

    private sealed class Observer : ISessionObserver
    {
        public ConcurrentQueue<string> Problems { get; } = [];
        public ConcurrentQueue<Translated> Translations { get; } = [];

        public bool WantsHearing => false;
        public void LoadingTranslator() { }
        public void Listening(string microphone) { }
        public void Level(float peak) { }
        public void Hearing(string text) { }
        public void Translated(Translated result) => Translations.Enqueue(result);
        public void VrchatReceiving(bool receiving) { }
        public void Muted(bool? muted) { }
        public void Problem(string message) => Problems.Enqueue(message);
    }
}
