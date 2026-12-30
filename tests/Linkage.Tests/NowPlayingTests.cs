namespace VrcTranslator.Tests;

public class NowPlayingTests
{
    [Theory]
    // NetEase Cloud Music: song - artist
    [InlineData("cloudmusic", "Do Return  ( 骑士归来之时 ) - GuTs", "Do Return ( 骑士归来之时 ) – GuTs")]
    [InlineData("cloudmusic", "Theme - Piano Ver. - GuTs", "Theme - Piano Ver. – GuTs")]
    [InlineData("cloudmusic", "夜に駆ける (From THE FIRST TAKE) - YOASOBI", "夜に駆ける (From THE FIRST TAKE) – YOASOBI")]
    [InlineData("cloudmusic", "晴天 - 周杰伦", "晴天 – 周杰伦")]
    [InlineData("cloudmusic", "Shape of You (Lyrics) - Ed Sheeran", "Shape of You (Lyrics) – Ed Sheeran")]
    // QQ Music: song - artist, sometimes with its own name at the end
    [InlineData("QQMusic", "稻香 (Live) - 周杰伦", "稻香 (Live) – 周杰伦")]
    [InlineData("QQMusic", "稻香 - Live - 周杰伦 - QQ音乐", "稻香 - Live – 周杰伦")]
    [InlineData("QQMusic", "Lemon - 米津玄師 - QQ 音乐", "Lemon – 米津玄師")]
    // KuGou: artist - song - 酷狗音乐
    [InlineData("KuGou", "周杰伦 - 晴天 - 酷狗音乐", "晴天 – 周杰伦")]
    [InlineData("KuGou", "YOASOBI - アイドル - TV Size - 酷狗音乐", "アイドル - TV Size – YOASOBI")]
    [InlineData("KuGou", "米津玄師 - KICK BACK (Live) - 酷狗音乐", "KICK BACK (Live) – 米津玄師")]
    // KuWo: song-artist-酷我音乐
    [InlineData("kwmusic", "晴天-周杰伦-酷我音乐", "晴天 – 周杰伦")]
    [InlineData("kwmusic", "夜に駆ける (THE FIRST TAKE)-YOASOBI-酷我音乐", "夜に駆ける (THE FIRST TAKE) – YOASOBI")]
    [InlineData("kwmusic", "Theme - Acoustic-GuTs-酷我音乐", "Theme - Acoustic – GuTs")]
    // foobar2000: artist - song [foobar2000]
    [InlineData("foobar2000", "YOASOBI - 夜に駆ける   [foobar2000]", "夜に駆ける – YOASOBI")]
    [InlineData("foobar2000", "RADWIMPS - [君の名は。 #04] 前前前世 (movie ver.)   [foobar2000]", "[君の名は。 #04] 前前前世 (movie ver.) – RADWIMPS")]
    [InlineData("foobar2000", "Aimer - 残響散歌 - Instrumental - foobar2000", "残響散歌 - Instrumental – Aimer")]
    [InlineData("foobar2000", "Moonlight Sonata   [foobar2000]", "Moonlight Sonata")]
    // AIMP: artist - song
    [InlineData("AIMP", "米津玄師 - Lemon", "Lemon – 米津玄師")]
    [InlineData("AIMP", "周杰伦 - 告白气球 - Live - AIMP", "告白气球 - Live – 周杰伦")]
    [InlineData("AIMP", "GuTs - Do Return  ( 骑士归来之时 )", "Do Return ( 骑士归来之时 ) – GuTs")]
    public void Reads_song_and_artist_from_window_titles(string process, string title, string expected) =>
        Assert.Equal(expected, NowPlaying.FromTitle(process, title));

    [Theory]
    [InlineData("cloudmusic", "")]
    [InlineData("cloudmusic", "   ")]
    [InlineData("cloudmusic", "网易云音乐")]
    [InlineData("cloudmusic", "网易云音乐 3.1.45")]
    [InlineData("cloudmusic", "NetEase Cloud Music")]
    [InlineData("cloudmusic", "桌面歌词")]
    [InlineData("cloudmusic", "网易云音乐桌面歌词")]
    [InlineData("cloudmusic", "网易云音乐 - 桌面歌词")]
    [InlineData("cloudmusic", "网易云音乐 - 设置")]
    [InlineData("cloudmusic", "迷你播放器")]
    [InlineData("QQMusic", "QQ音乐")]
    [InlineData("QQMusic", "QQ 音乐")]
    [InlineData("QQMusic", "QQMusic")]
    [InlineData("QQMusic", "QQ音乐桌面歌词")]
    [InlineData("KuGou", "酷狗音乐")]
    [InlineData("KuGou", "酷狗音乐2024")]
    [InlineData("KuGou", "酷狗音乐 - 就是歌多")]
    [InlineData("KuGou", "桌面歌词 - 酷狗音乐")]
    [InlineData("kwmusic", "酷我音乐")]
    [InlineData("kwmusic", "酷我音乐 9.1.1")]
    [InlineData("kwmusic", "桌面歌词")]
    [InlineData("foobar2000", "foobar2000")]
    [InlineData("foobar2000", "foobar2000 v2.1.5")]
    [InlineData("foobar2000", "[foobar2000]")]
    [InlineData("foobar2000", "foobar2000 - Preferences")]
    [InlineData("AIMP", "AIMP")]
    [InlineData("AIMP", "AIMP v5.30, build 2542")]
    [InlineData("AIMP", "AIMP - Settings")]
    [InlineData("notepad", "Do Return - GuTs")]
    public void Ignores_program_names_and_helper_windows(string process, string title) =>
        Assert.Equal("", NowPlaying.FromTitle(process, title));

    [Fact]
    public void Media_controls_win_over_window_titles()
    {
        var lookedAtProcesses = false;
        var lookedAtAudio = false;
        var found = NowPlaying.Look(
            mediaControls: () => new PlayingSong("Idol – YOASOBI", "Spotify"),
            runningPrograms: () => { lookedAtProcesses = true; return [Running("cloudmusic", [10], ["晴天 - 周杰伦"])]; },
            allWindowTitles: _ => [],
            isPlaying: _ => { lookedAtAudio = true; return true; });

        Assert.Equal(new PlayingSong("Idol – YOASOBI", "Spotify"), found);
        Assert.False(lookedAtProcesses);
        Assert.False(lookedAtAudio);
    }

    [Fact]
    public void Paused_program_gives_nothing()
    {
        var found = NowPlaying.Look(
            mediaControls: () => null,
            runningPrograms: () => [Running("cloudmusic", [10, 11], ["Do Return  ( 骑士归来之时 ) - GuTs"])],
            allWindowTitles: _ => [],
            isPlaying: _ => false);

        Assert.Null(found);
    }

    [Fact]
    public void Skips_paused_program_and_takes_the_playing_one()
    {
        var found = NowPlaying.Look(
            mediaControls: () => null,
            runningPrograms: () =>
            [
                Running("cloudmusic", [10], ["晴天 - 周杰伦"]),
                Running("QQMusic", [20, 21], ["", "稻香 - 周杰伦"]),
            ],
            allWindowTitles: _ => [],
            isPlaying: ids => ids.Contains(20u));

        Assert.Equal(new PlayingSong("稻香 – 周杰伦", "QQ 音乐"), found);
    }

    [Fact]
    public void Falls_back_to_hidden_windows_when_minimized_to_tray()
    {
        var found = NowPlaying.Look(
            mediaControls: () => null,
            runningPrograms: () => [Running("cloudmusic", [42, 43], [])],
            allWindowTitles: _ => ["Default IME", "MSCTFIME UI", "桌面歌词", "Do Return  ( 骑士归来之时 ) - GuTs"],
            isPlaying: ids => ids.Contains(42u));

        Assert.Equal(new PlayingSong("Do Return ( 骑士归来之时 ) – GuTs", "网易云音乐"), found);
    }

    [Fact]
    public void Hidden_window_fallback_ignores_titles_without_separator_and_does_not_check_audio()
    {
        var checkedAudio = false;
        var found = NowPlaying.Look(
            mediaControls: () => null,
            runningPrograms: () => [Running("cloudmusic", [42], [])],
            allWindowTitles: _ => ["Default IME", "MSCTFIME UI", "OrpheusBrowserHost", "网易云音乐"],
            isPlaying: _ => { checkedAudio = true; return true; });

        Assert.Null(found);
        Assert.False(checkedAudio);
    }

    [Fact]
    public void Kuwo_hidden_window_fallback_ignores_hyphenated_helper_windows()
    {
        var found = NowPlaying.Look(
            mediaControls: () => null,
            runningPrograms: () => [Running("kwmusic", [55], [])],
            allWindowTitles: _ => ["CEF-Helper", "晴天-周杰伦-酷我音乐"],
            isPlaying: _ => true);

        Assert.Equal(new PlayingSong("晴天 – 周杰伦", "酷我音乐"), found);
    }

    [Fact]
    public void Does_not_enumerate_hidden_windows_when_main_title_has_a_song()
    {
        var enumerated = false;
        var found = NowPlaying.Look(
            mediaControls: () => null,
            runningPrograms: () => [Running("KuGou", [7], ["周杰伦 - 晴天 - 酷狗音乐"])],
            allWindowTitles: _ => { enumerated = true; return []; },
            isPlaying: _ => true);

        Assert.Equal(new PlayingSong("晴天 – 周杰伦", "酷狗音乐"), found);
        Assert.False(enumerated);
    }

    [Fact]
    public void Falls_back_to_window_titles_when_media_controls_throw()
    {
        var found = NowPlaying.Look(
            mediaControls: () => throw new InvalidOperationException("too old"),
            runningPrograms: () => [Running("cloudmusic", [10], ["Do Return  ( 骑士归来之时 ) - GuTs"])],
            allWindowTitles: _ => [],
            isPlaying: _ => true);

        Assert.Equal(new PlayingSong("Do Return ( 骑士归来之时 ) – GuTs", "网易云音乐"), found);
    }

    [Fact]
    public void Never_throws_when_a_source_fails()
    {
        var found = NowPlaying.Look(
            mediaControls: () => null,
            runningPrograms: () => throw new InvalidOperationException("boom"),
            allWindowTitles: _ => [],
            isPlaying: _ => false);

        Assert.Null(found);
    }

    [Theory]
    [InlineData("Spotify.exe", "Spotify")]
    [InlineData("SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify", "Spotify")]
    [InlineData("msedge.exe", "Edge")]
    [InlineData("chrome.exe", "Chrome")]
    [InlineData("308046B0AF4A39CB", "Firefox")]
    [InlineData("AppleInc.AppleMusicWin_nzyj5cx40ttqa!App", "Apple Music")]
    [InlineData("cloudmusic.exe", "网易云音乐")]
    [InlineData("ABCDEF0123456789", "")]
    [InlineData("", "")]
    public void Tidies_Windows_media_app_names(string appId, string expected) =>
        Assert.Equal(expected, NowPlaying.FromAppId(appId));

    private static NowPlaying.RunningProgram Running(string process, uint[] ids, string[] titles) =>
        new(NowPlaying.FindProgram(process)!, ids, titles);
}

[Collection("Interface language")]
public sealed class NowPlayingLanguageTests : IDisposable
{
    public void Dispose() => Texts.Use(Texts.Chinese);

    [Fact]
    public void Translates_program_name_to_interface_language()
    {
        Texts.Use("en");
        var found = NowPlaying.Look(
            mediaControls: () => null,
            runningPrograms: () => [new(NowPlaying.FindProgram("cloudmusic")!, [1], ["Do Return - GuTs"])],
            allWindowTitles: _ => [],
            isPlaying: _ => true);

        Assert.Equal(new PlayingSong("Do Return – GuTs", "NetEase Cloud Music"), found);
    }
}
