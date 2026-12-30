using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace VrcTranslator;

/// <summary>What is playing right now and which program it comes from.</summary>
/// <param name="Song">Such as "Song – Artist".</param>
/// <param name="Program">Readable name of the program, such as "网易云音乐" or "Spotify", or empty when unknown.</param>
public sealed record PlayingSong(string Song, string Program);

/// <summary>A music program whose current song is read from its window title when Windows has no media session.</summary>
/// <param name="Process">Process name without ".exe".</param>
/// <param name="Name">Name shown to the player in the settings.</param>
/// <param name="OwnNames">Name(s) the program puts at the end of its window title or shows alone when idle.</param>
/// <param name="ArtistFirst">Whether the title puts the artist before the song, such as "Artist - Song".</param>
/// <param name="TightSeparator">Whether the program joins parts with "-" without spaces around it.</param>
public sealed record MusicProgram(string Process, string Name, string[] OwnNames, bool ArtistFirst = false, bool TightSeparator = false);

/// <summary>
/// The song playing on this PC right now. Asks Windows' media controls directly (the official .NET classes would
/// double the size of the program), and falls back to the window title of known music programs that do not report
/// to Windows, confirming via their audio session that they are not paused.
/// </summary>
public static partial class NowPlaying
{
    private const string ManagerClass = "Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager";
    private static readonly Guid ManagerStatics = new("2050c4ee-11a0-57de-aed7-c97c70338245");
    private const int Playing = 4;
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(2);

    // Positions of the functions in Windows.Media.winmd. The first six belong to every Windows Runtime object.
    private const int RequestManager = 6, CurrentSession = 6, Sessions = 7;
    private const int SourceApp = 6, MediaProperties = 7, PlaybackInfo = 9, PlaybackStatus = 7;
    private const int Title = 6, Artist = 9;

    public static readonly IReadOnlyList<MusicProgram> Programs =
    [
        new("cloudmusic", "网易云音乐", ["网易云音乐", "NetEase Cloud Music"]),
        new("QQMusic", "QQ 音乐", ["QQ 音乐", "QQMusic"]),
        new("KuGou", "酷狗音乐", ["酷狗音乐", "KuGou"], ArtistFirst: true),
        new("kwmusic", "酷我音乐", ["酷我音乐", "kwmusic"], TightSeparator: true),
        new("foobar2000", "foobar2000", ["[foobar2000]", "foobar2000"], ArtistFirst: true),
        new("AIMP", "AIMP", ["AIMP"], ArtistFirst: true),
    ];

    private static readonly (string Match, string Name)[] MediaApps =
    [
        ("spotify", "Spotify"),
        ("msedge", "Edge"),
        ("microsoftedge", "Edge"),
        ("chrome", "Chrome"),
        ("firefox", "Firefox"),
        // Firefox's default taskbar AUMIDs on Windows (64-bit and 32-bit).
        ("308046b0af4a39cb", "Firefox"),
        ("e7cf176e110c211b", "Firefox"),
        ("brave", "Brave"),
        ("vivaldi", "Vivaldi"),
        ("opera", "Opera"),
        ("applemusic", "Apple Music"),
        ("zunemusic", "Media Player"),
        ("itunes", "iTunes"),
        ("vlc", "VLC"),
        ("musicbee", "MusicBee"),
        ("potplayer", "PotPlayer"),
        ("tidal", "TIDAL"),
        ("deezer", "Deezer"),
        ("yesplaymusic", "YesPlayMusic"),
        ("lx-music", "LX Music"),
        ("lxmusic", "LX Music"),
        ("youtube-music", "YouTube Music"),
        ("youtubemusic", "YouTube Music"),
    ];

    /// <returns>Such as "Song – Artist", or an empty string when nothing is playing.</returns>
    public static string Get() => Look()?.Song ?? "";

    /// <summary>What is playing right now and which program it comes from, or null when nothing is playing.</summary>
    public static PlayingSong? Look() => Look(ReadMediaControls, ReadRunningPrograms, WindowTitlesOf, AudioDevices.IsPlayingSound);

    /// <summary>Turns a music program's window title into "Song – Artist", or empty when it does not name a song.</summary>
    public static string FromTitle(MusicProgram program, string title)
    {
        var clean = Clean(title);
        if (clean.Length == 0 || HelperWindow().IsMatch(clean)) return "";
        clean = StripOwnName(program, clean);
        if (clean.Length == 0 || HelperWindow().IsMatch(clean)) return "";

        var (index, length) = FindSeparator(clean, program.ArtistFirst, program.TightSeparator);
        if (index < 0) return clean;

        var (left, right) = (clean[..index].Trim(), clean[(index + length)..].Trim());
        if (IsOwn(program, left) || IsOwn(program, right)) return "";
        var (song, artist) = program.ArtistFirst ? (right, left) : (left, right);
        return Format(song, artist);
    }

    public static string FromTitle(string process, string title) =>
        FindProgram(process) is { } program ? FromTitle(program, title) : "";

    public static MusicProgram? FindProgram(string process) =>
        Programs.FirstOrDefault(program => program.Process.Equals(process, StringComparison.OrdinalIgnoreCase));

    internal sealed record RunningProgram(MusicProgram Program, IReadOnlyList<uint> ProcessIds, IReadOnlyList<string> MainTitles);

    internal static PlayingSong? Look(
        Func<PlayingSong?> mediaControls,
        Func<IReadOnlyList<RunningProgram>> runningPrograms,
        Func<HashSet<uint>, IReadOnlyList<string>> allWindowTitles,
        Func<IReadOnlyCollection<uint>, bool> isPlaying)
    {
        try
        {
            if (TryRead(mediaControls) is { Song.Length: > 0 } fromMedia) return fromMedia;
            foreach (var running in runningPrograms())
            {
                var song = PickTitle(running.Program, running.MainTitles, () => allWindowTitles([.. running.ProcessIds]));
                if (song.Length == 0) continue;
                if (isPlaying(running.ProcessIds)) return new PlayingSong(song, T(running.Program.Name));
            }
            return null;
        }
        catch (Exception)
        {
            // The music program closed in the middle or is not ready, or this Windows is too old. Error numbers turn
            // into many kinds of exceptions, and the song is only decoration.
            return null;
        }
    }

    private static PlayingSong? TryRead(Func<PlayingSong?> read)
    {
        try
        {
            return read();
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static string PickTitle(MusicProgram program, IReadOnlyList<string> mainTitles, Func<IReadOnlyList<string>> fallbackTitles)
    {
        var fallback = "";
        foreach (var raw in mainTitles)
        {
            var song = FromTitle(program, raw);
            if (song.Length == 0) continue;
            if (song.Contains(" – ")) return song;
            if (fallback.Length == 0) fallback = song;
        }

        // Minimized to the tray: MainWindowTitle is empty, so check all top-level windows, including hidden ones.
        // Require the separator so hidden helper windows such as "Default IME" are skipped.
        foreach (var raw in fallbackTitles())
        {
            var clean = Clean(raw);
            if (!LooksLikeSongWindow(program, clean)) continue;
            var song = FromTitle(program, clean);
            if (song.Contains(" – ")) return song;
        }
        return fallback;
    }

    private static bool LooksLikeSongWindow(MusicProgram program, string clean)
    {
        if (program.TightSeparator)
            // Hidden helper windows can contain "-" (such as "CEF-Helper"), so require a spaced dash or the program's own suffix.
            return clean.Contains(" - ") || ExpandedOwnNames(program).Any(name => TrimSuffix(clean, name, tight: true) != null);
        return clean.Contains(" - ") || clean.Contains(" – ");
    }

    private static PlayingSong? ReadMediaControls()
    {
        using var factory = RawObject.Class(ManagerClass, ManagerStatics);
        using var requesting = factory.Get(RequestManager);
        using var manager = requesting.Await(Limit);
        if (manager.IsNull) return null;

        using var current = manager.Get(CurrentSession);
        if (ReadSession(current) is { } playing) return playing;

        using var sessions = manager.Get(Sessions);
        if (sessions.IsNull) return null;
        foreach (var session in sessions.Items())
            using (session)
                if (ReadSession(session) is { } other) return other;
        return null;
    }

    private static PlayingSong? ReadSession(RawObject session)
    {
        if (session.IsNull) return null;
        try
        {
            using var playback = session.Get(PlaybackInfo);
            if (playback.IsNull || playback.GetValue<int>(PlaybackStatus) != Playing) return null;
            using var reading = session.Get(MediaProperties);
            using var info = reading.Await(Limit);
            if (info.IsNull) return null;
            var song = Format(info.GetText(Title), info.GetText(Artist));
            if (song.Length == 0) return null;
            var app = "";
            try { app = FromAppId(session.GetText(SourceApp)); }
            catch (Exception) { }
            return new PlayingSong(song, app);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static IReadOnlyList<RunningProgram> ReadRunningPrograms()
    {
        var byName = Programs.ToDictionary(program => program.Process,
            program => (Program: program, Ids: new List<uint>(), Titles: new List<string>()), StringComparer.OrdinalIgnoreCase);

        foreach (var process in Process.GetProcesses())
            using (process)
            {
                if (!byName.TryGetValue(process.ProcessName, out var entry)) continue;
                entry.Ids.Add((uint)process.Id);
                try
                {
                    if (process.MainWindowTitle is { Length: > 0 } title) entry.Titles.Add(title);
                }
                catch (Exception)
                {
                    // The process exited between listing and reading its title.
                }
            }

        return Programs.Select(program => byName[program.Process]).Where(entry => entry.Ids.Count > 0)
            .Select(entry => new RunningProgram(entry.Program, entry.Ids, entry.Titles)).ToList();
    }

    private static IReadOnlyList<string> WindowTitlesOf(HashSet<uint> processes)
    {
        var titles = new List<string>();
        EnumWindows((window, _) =>
        {
            GetWindowThreadProcessId(window, out var pid);
            if (!processes.Contains(pid)) return true;
            var length = GetWindowTextLength(window);
            if (length <= 0) return true;
            var buffer = new char[Math.Min(length, 512) + 1];
            var copied = GetWindowText(window, buffer, buffer.Length);
            if (copied > 0) titles.Add(new string(buffer, 0, copied));
            return true;
        }, IntPtr.Zero);
        return titles;
    }

    /// <summary>Turns Windows' SourceAppUserModelId into a short name for the player, or empty when it is only an ID.</summary>
    internal static string FromAppId(string appId)
    {
        appId = appId.Trim();
        if (appId.Length == 0) return "";
        foreach (var program in Programs)
            if (appId.Contains(program.Process, StringComparison.OrdinalIgnoreCase)) return T(program.Name);
        foreach (var (match, name) in MediaApps)
            if (appId.Contains(match, StringComparison.OrdinalIgnoreCase)) return name;

        var slash = appId.LastIndexOfAny(['\\', '/']);
        if (slash >= 0) appId = appId[(slash + 1)..];
        var bang = appId.IndexOf('!');
        if (bang >= 0)
        {
            var after = appId[(bang + 1)..];
            if (after.Length > 0 && !after.Equals("App", StringComparison.OrdinalIgnoreCase) && !after.Equals("Application", StringComparison.OrdinalIgnoreCase))
                appId = after;
            else
            {
                var before = appId[..bang];
                var underscore = before.IndexOf('_');
                if (underscore > 0) before = before[..underscore];
                var dot = before.LastIndexOf('.');
                appId = dot >= 0 ? before[(dot + 1)..] : before;
            }
        }
        if (appId.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) appId = appId[..^4];
        appId = appId.Trim();
        if (appId.Length == 0 || appId.Contains('{') || HexId().IsMatch(appId) || appId.Length > 30 && appId.Contains('.')) return "";
        return appId;
    }

    private static string Format(string song, string artist) =>
        string.Join(" – ", new[] { Clean(song), Clean(artist) }.Where(part => part.Length > 0));

    private static string Clean(string text) => Spaces().Replace(text, " ").Trim();

    private static string StripOwnName(MusicProgram program, string title)
    {
        if (IsOwn(program, title)) return "";
        foreach (var name in ExpandedOwnNames(program))
        {
            if (TrimSuffix(title, name, program.TightSeparator) is not { } stripped) continue;
            return IsOwn(program, stripped) ? "" : stripped;
        }
        return title;
    }

    private static IEnumerable<string> ExpandedOwnNames(MusicProgram program)
    {
        foreach (var own in program.OwnNames)
        {
            yield return own;
            var compact = own.Replace(" ", "");
            if (compact != own) yield return compact;
        }
    }

    private static bool IsOwn(MusicProgram program, string text)
    {
        foreach (var name in ExpandedOwnNames(program))
        {
            if (!text.StartsWith(name, StringComparison.OrdinalIgnoreCase)) continue;
            var rest = text[name.Length..].Trim();
            if (rest.Length == 0 || VersionTail().IsMatch(rest)) return true;
        }
        return false;
    }

    private static string? TrimSuffix(string title, string name, bool tight)
    {
        if (!title.EndsWith(name, StringComparison.OrdinalIgnoreCase)) return null;
        var before = title[..^name.Length];
        if (before.Length == 0) return "";
        if (name.StartsWith('[') && name.EndsWith(']'))
            return char.IsWhiteSpace(before[^1]) ? before.TrimEnd() : null;

        var trimmed = before.TrimEnd();
        if (trimmed.Length == 0 || trimmed[^1] is not ('-' or '–' or '—')) return null;
        var withoutDash = trimmed[..^1];
        if (!tight && withoutDash.Length > 0 && !char.IsWhiteSpace(withoutDash[^1])) return null;
        return withoutDash.TrimEnd();
    }

    private static (int Index, int Length) FindSeparator(string title, bool artistFirst, bool tight)
    {
        if (tight)
        {
            var i = artistFirst ? title.IndexOf('-') : title.LastIndexOf('-');
            if (i >= 0) return (i, 1);
        }
        foreach (var separator in new[] { " - ", " – " })
        {
            var i = artistFirst ? title.IndexOf(separator, StringComparison.Ordinal) : title.LastIndexOf(separator, StringComparison.Ordinal);
            if (i >= 0) return (i, separator.Length);
        }
        return (-1, 0);
    }

    private delegate bool EnumWindowsProc(IntPtr window, IntPtr extra);

    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr extra);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextLength(IntPtr window);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr window, [Out] char[] text, int maxCount);

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"桌面歌词|迷你模式|迷你播放器|desktop\s*lyrics|mini\s*player", RegexOptions.IgnoreCase)]
    private static partial Regex HelperWindow();

    [GeneratedRegex(@"^(?:v?\d+(?:\.\d+)*)(?:\s*,?\s*build\s*\d+)?(?:\s*[\[\(][^\]\)]+[\]\)])?$", RegexOptions.IgnoreCase)]
    private static partial Regex VersionTail();

    [GeneratedRegex(@"^[0-9A-Fa-f]{8,}$")]
    private static partial Regex HexId();
}
