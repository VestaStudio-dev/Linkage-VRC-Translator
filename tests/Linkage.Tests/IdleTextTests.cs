using System.Net;
using System.Net.Sockets;
using System.Text;

namespace VrcTranslator.Tests;

public class IdleTextTests
{
    [Fact]
    public void Shows_the_song() => Assert.Equal("♪ Song – Artist", ChatboxFrame.FillIdle("♪ {歌名}", "Song – Artist"));

    [Fact]
    public void Leaves_out_the_line_with_the_song_while_nothing_plays()
    {
        Assert.Equal("", ChatboxFrame.FillIdle("♪ {歌名}", ""));
        Assert.Equal("AFK", ChatboxFrame.FillIdle("♪ {歌名}\nAFK", ""));
    }

    [Fact]
    public void Shows_the_time() => Assert.Matches(@"^\d\d:\d\d$", ChatboxFrame.FillIdle("{时间}", ""));

    [Theory]
    [InlineData("", false)]
    [InlineData("{时间}", false)]
    [InlineData("♪ {歌名}", true)]
    [InlineData("♪ {song}", true)]
    [InlineData("♪ {曲名}\n{時刻}", true)]
    [InlineData("♪ {노래}", true)]
    [InlineData("正在听 {歌名} ♡ {心率}", true)]
    public void Recognizes_when_idle_text_shows_the_song(string idle, bool expected) =>
        Assert.Equal(expected, ChatboxFrame.ShowsSong(idle));

    [Theory]
    [InlineData("", true, "♪ {歌名}")]
    [InlineData("   ", true, "♪ {歌名}")]
    [InlineData("{时间}", true, "♪ {歌名}\n{时间}")]
    [InlineData("{time}", true, "♪ {歌名}\n{时间}")]
    [InlineData("♡ {心率}", true, "♪ {歌名}\n♡ {心率}")]
    [InlineData("♪ {歌名}", true, "♪ {歌名}")]
    [InlineData("正在听 {歌名}\nAFK", true, "正在听 {歌名}\nAFK")]
    [InlineData("♪ {歌名}", false, "")]
    [InlineData("♪ {song}", false, "")]
    [InlineData("♪ {歌名}\n{时间}", false, "{时间}")]
    [InlineData("AFK\n♪ {歌名}\n{时间}", false, "AFK\n{时间}")]
    [InlineData("♪ {歌名}\n正在听：{歌名}\nAFK", false, "AFK")]
    [InlineData("♪ {歌名} ♡ {心率}", false, "")]
    [InlineData("♪ {歌名}\r\n{时间}", false, "{时间}")]
    [InlineData("AFK", false, "AFK")]
    public void Music_switch_updates_idle_text(string before, bool show, string expected) =>
        Assert.Equal(expected, ChatboxFrame.WithSong(before, show));

    [Fact]
    public void Stays_within_what_the_chatbox_can_show() =>
        Assert.True(ChatboxFrame.FillIdle("{歌名}", new string('歌', 500)).Length <= Chatbox.MaxLength);

    [Fact]
    public async Task Is_sent_only_while_nothing_else_happens()
    {
        using var game = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        var port = ((IPEndPoint)game.Client.LocalEndPoint!).Port;
        using var chatbox = new Chatbox(new ChatboxConfig { Port = port, MinIntervalMs = 10, Frame = ChatboxFrame.Translation })
        {
            IdleInterval = TimeSpan.FromMilliseconds(80), Idle = () => "idle",
        };
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var running = chatbox.RunAsync(stop.Token);

        Assert.Contains("idle", await NextAsync());

        // While somebody is talking, it must not cover what they said before.
        chatbox.SetTyping(true);
        while (!(await NextAsync()).Contains("typing")) { }
        await Task.Delay(300);
        Assert.Equal(0, game.Available);

        chatbox.SetTyping(false);
        chatbox.Show("hello", "");
        while (!(await NextAsync()).Contains("hello")) { }
        Assert.Contains("idle", await NextAsync());

        chatbox.Complete();
        await running;

        async Task<string> NextAsync() => Encoding.UTF8.GetString((await game.ReceiveAsync(stop.Token)).Buffer);
    }
}
