using System.Net;
using System.Net.Sockets;
using System.Text;

namespace VrcTranslator.Tests;

/// <summary>The song above what the player says, in the one box that VRChat has for both.</summary>
public class SongWhileTalkingTests
{
    private const string Song = "晴天 – 周杰伦";
    private const string Frame = "♪ {歌名}\n" + ChatboxFrame.Default;

    [Fact]
    public void Song_then_translation_then_what_was_said() =>
        Assert.Equal(["♪ 晴天 – 周杰伦\nHello ♡\n你好"], Layout("Hello", "你好", "♡"));

    [Fact]
    public void Without_the_original_the_song_stands_above_the_translation() =>
        Assert.Equal(["♪ 晴天 – 周杰伦\nHello"], Layout("Hello", "你好", clean: true));

    [Fact]
    public void Nothing_is_left_of_the_song_line_while_nothing_plays() =>
        Assert.Equal(["Hello\n你好"], Layout("Hello", "你好", song: ""));

    [Theory]
    [InlineData(ChatboxFrame.Default, "♪ {歌名}", "♪ {歌名}\n" + ChatboxFrame.Default)]
    // The player's own words for it, but not the other lines for quiet moments.
    [InlineData("♡ {译文}", "{时间}\n正在听 {歌名}\nAFK", "正在听 {歌名}\n♡ {译文}")]
    [InlineData("{译文}", "{时间}\r\n♪ {歌名}\r\n", "♪ {歌名}\n{译文}")]
    [InlineData("{译文}", "{时间}", "{译文}")]
    [InlineData("{译文}", "", "{译文}")]
    // A frame that already has a place for the song keeps it there.
    [InlineData("{译文}\n♪ {歌名}", "正在听 {歌名}", "{译文}\n♪ {歌名}")]
    public void Song_line_comes_from_the_text_for_quiet_moments(string frame, string idle, string expected) =>
        Assert.Equal(expected, ChatboxFrame.WithSongAbove(frame, idle));

    [Fact]
    public void Can_be_turned_off_and_is_on_from_the_start()
    {
        var config = new ChatboxConfig { Idle = "♪ {song}" };
        Assert.Equal(Frame, config.FrameWhileTalking);
        config.SongWhileTalking = false;
        Assert.Equal(ChatboxFrame.Default, config.FrameWhileTalking);
    }

    [Theory]
    [InlineData("夜に駆ける (From THE FIRST TAKE) – YOASOBI", "夜に駆ける (From THE FIRST TAKE)")]
    [InlineData("这是一个长得一行根本放不下的歌名真的很长 – 周杰伦", "这是一个长得一行根本放不下的…")]
    [InlineData("Bohemian Rhapsody – Queen", "Bohemian Rhapsody – Queen")]
    [InlineData("这是一个长得一行根本放不下的视频标题真的很长", "这是一个长得一行根本放不下的…")]
    public void Never_takes_more_than_one_line(string song, string shown)
    {
        var page = Assert.Single(Layout("Hello", "", song: song));
        Assert.Equal($"♪ {shown}\nHello", page);
        Assert.Equal(2, ChatboxFrame.CountLines(page));
    }

    [Fact]
    public void A_cut_name_never_ends_in_half_a_character()
    {
        var page = Assert.Single(Layout("Hello", "", song: string.Concat(Enumerable.Repeat("👩‍💻", 40))));
        var name = page.Split('\n')[0]["♪ ".Length..^1];
        Assert.Equal("", name.Replace("👩‍💻", ""));
    }

    [Fact]
    public void The_artist_goes_before_anything_that_was_said()
    {
        const string song = "Bohemian Rhapsody – Queen";
        // 144 characters with the title alone, more with the artist.
        var translation = new string('a', 90);
        var original = new string('b', Chatbox.MaxLength - 90 - 1 - "♪ Bohemian Rhapsody\n".Length);
        Assert.Equal([$"♪ Bohemian Rhapsody\n{translation}\n{original}"], Layout(translation, original, song: song));
        // One more, and the whole song makes room.
        Assert.Equal([$"{translation}\n{original}b"], Layout(translation, original + "b", song: song));
    }

    [Fact]
    public void The_original_goes_before_the_translation_and_the_song_may_come_back_then()
    {
        var translation = new string('a', 100);
        Assert.Equal([$"♪ {Song}\n{translation}"], Layout(translation, new string('b', 60)));
    }

    [Theory]
    [InlineData('a')]
    [InlineData('あ')]
    [InlineData('아')]
    public void The_song_never_costs_another_page_and_never_a_word(char letter)
    {
        for (var length = 1; length <= 400; length++)
        {
            var text = new string(letter, length);
            var without = Layout(text, "", song: "");
            var with = Layout(text, "");
            Assert.Equal(without.Count, with.Count);
            Assert.Equal(text, string.Concat(with.Select(page => page.Replace($"♪ {Song}\n", "").Replace("♪ 晴天\n", ""))));
            Assert.All(with, page => Assert.True(page.Length <= Chatbox.MaxLength && ChatboxFrame.CountLines(page) <= ChatboxFrame.MaxLines));
        }
    }

    [Fact]
    public void A_short_last_page_leaves_room_for_the_song_on_every_page()
    {
        var pages = Layout(new string('あ', 200), "");
        Assert.Equal(2, pages.Count);
        Assert.All(pages, page => Assert.StartsWith($"♪ {Song}\n", page));
    }

    [Fact]
    public void Comes_back_on_the_page_that_has_room()
    {
        // With the song on both it would take three.
        Assert.Equal([new string('あ', 135), $"♪ {Song}\n{new string('い', 115)}"], Layout(new string('あ', 135) + new string('い', 115), ""));
    }

    [Theory]
    [InlineData("{译文} ♪{歌名}", "Hello ♪晴天 – 周杰伦", "Hello")]
    [InlineData("{译文}（{歌名}）", "Hello（晴天 – 周杰伦）", "Hello")]
    [InlineData("{译文}\n♪ {歌名} ♡ {心率}", "Hello\n♪ 晴天 – 周杰伦 ♡ 85", "Hello")]
    public void A_frame_can_have_its_own_place_for_the_song(string frame, string playing, string quiet)
    {
        Assert.Equal([playing], ChatboxFrame.Layout(frame, "Hello", "", "", Chatbox.MaxLength, "85", song: Song));
        Assert.Equal([quiet], ChatboxFrame.Layout(frame, "Hello", "", "", Chatbox.MaxLength, "85"));
    }

    [Fact]
    public void Three_languages_at_once_still_fit_under_the_song() =>
        Assert.Equal(["♪ 晴天 – 周杰伦\nHello\nこんにちは\n안녕\n你好"], Layout("Hello\nこんにちは\n안녕", "你好"));

    [Fact]
    public async Task Stays_up_for_every_sentence_and_follows_the_song()
    {
        using var game = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        var config = new ChatboxConfig { Port = ((IPEndPoint)game.Client.LocalEndPoint!).Port, MinIntervalMs = 10, Idle = "♪ {歌名}", Clean = false };
        var song = Song;
        using var chatbox = new Chatbox(config) { Song = () => song };
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var running = chatbox.RunAsync(stop.Token);

        chatbox.Show("Hello", "你好");
        Assert.Contains($"♪ {Song}\nHello\n你好", await NextAsync());
        song = "稻香 – 周杰伦";
        chatbox.Show("Bye", "再见");
        Assert.Contains("♪ 稻香 – 周杰伦\nBye\n再见", await NextAsync());
        song = "";
        chatbox.Show("Hi", "嗨");
        Assert.DoesNotContain("♪", await NextAsync());

        // Changed in the settings while translating.
        (song, config.SongWhileTalking) = (Song, false);
        chatbox.Show("Hey", "嘿");
        Assert.DoesNotContain("♪", await NextAsync());

        chatbox.Complete();
        await running;

        async Task<string> NextAsync() => Encoding.UTF8.GetString((await game.ReceiveAsync(stop.Token)).Buffer);
    }

    [Fact]
    public async Task A_slow_music_player_holds_no_sentence_up()
    {
        using var answer = new ManualResetEventSlim();
        var asked = 0;
        var song = new CurrentSong(() =>
        {
            Interlocked.Increment(ref asked);
            answer.Wait(TimeSpan.FromSeconds(10));
            return Song;
        });

        song.Refresh();
        song.Refresh();
        Assert.Equal("", song.Last);
        answer.Set();
        await UntilAsync(() => song.Last.Length > 0);
        Assert.Equal(Song, song.Last);
        Assert.Equal(1, asked);

        // The next sentence asks again.
        await UntilAsync(() =>
        {
            song.Refresh();
            return asked >= 2;
        });

        static async Task UntilAsync(Func<bool> done)
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            while (!done()) await Task.Delay(5, limit.Token);
        }
    }

    private static IReadOnlyList<string> Layout(string translation, string original, string emoji = "", bool clean = false, string song = Song) =>
        ChatboxFrame.Layout(Frame, translation, original, emoji, Chatbox.MaxLength, clean: clean, song: song);
}
