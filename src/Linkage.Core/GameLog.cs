using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace VrcTranslator;

/// <summary>Knows who else is in the same world, from the log that VRChat writes on this PC. It is only ever read.</summary>
public sealed partial class GameLog(string? folder = null)
{
    /// <summary>What somebody said just before leaving may be recognized after they are gone.</summary>
    private static readonly TimeSpan StillAround = TimeSpan.FromSeconds(30);

    /// <summary>How long after its start the game may take to begin its log.</summary>
    private static readonly TimeSpan LongestStart = TimeSpan.FromMinutes(5);

    /// <summary>The game allows far shorter ones, but a world could write anything into the log.</summary>
    private const int LongestName = 60;

    private readonly string _folder = folder
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "LocalLow", "VRChat", "VRChat");
    private readonly object _lock = new();
    /// <summary>When everybody who was seen has left, or null for those who are there.</summary>
    private readonly Dictionary<string, DateTime?> _left = [];
    private DateTime? _started;
    private string? _file;
    private long _position;
    private string? _me;

    /// <summary>
    /// Tells when the game was started that is being listened to. It can be open twice, for example for trying out
    /// a world, and then each writes its own log. The one begun last may long be closed again.
    /// </summary>
    public void Follow(DateTime? started)
    {
        lock (_lock) _started = started;
    }

    /// <summary>Whether it is known who is there, even if that is only the player.</summary>
    public bool KnowsRoom
    {
        get
        {
            lock (_lock) return _left.Any(player => player.Value == null);
        }
    }

    /// <summary>The others who are there now.</summary>
    public IReadOnlyList<string> Players
    {
        get
        {
            lock (_lock) return _left.Where(player => player.Value == null && player.Key != _me).Select(player => player.Key).ToList();
        }
    }

    /// <summary>Everybody who may have said something a moment ago.</summary>
    public IReadOnlySet<string> Around(DateTime now)
    {
        lock (_lock)
            return _left.Where(player => (player.Value == null || player.Value > now - StillAround) && player.Key != _me).Select(player => player.Key).ToHashSet();
    }

    /// <summary>Reads what has been added since the last time.</summary>
    /// <returns>Whether there is a log at all.</returns>
    public bool Read()
    {
        lock (_lock)
        {
            var log = FindLog();
            if (log == null) return false;
            using var stream = new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (log != _file || stream.Length < _position)
            {
                (_file, _position, _me) = (log, 0, null);
                _left.Clear();
            }
            stream.Position = _position;
            ReadLines(stream);
            return true;
        }
    }

    /// <summary>The log of the game that is being listened to, or else the one written to last.</summary>
    private string? FindLog()
    {
        if (!Directory.Exists(_folder)) return null;
        // Their names tell when they were begun, so this is from old to new.
        var logs = Directory.GetFiles(_folder, "output_log_*.txt").Order(StringComparer.Ordinal).ToList();
        if (_started is { } started)
        {
            // The name has no fractions of a second.
            var own = logs.Find(log => Begun(log) is { } begun && begun > started.AddSeconds(-2) && begun < started + LongestStart);
            if (own != null) return own;
        }
        return logs.TakeLast(20).MaxBy(File.GetLastWriteTimeUtc);
    }

    private static DateTime? Begun(string log) =>
        DateTime.TryParseExact(Path.GetFileNameWithoutExtension(log), "'output_log_'yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var begun)
            ? begun : null;

    private void ReadLines(Stream stream)
    {
        var buffer = new byte[1 << 16];
        var length = 0;
        while (stream.Read(buffer, length, buffer.Length - length) is > 0 and var got)
        {
            length += got;
            var end = buffer.AsSpan(0, length).LastIndexOf((byte)'\n') + 1;
            // No name is in a line that fills all of it.
            if (end == 0 && length == buffer.Length) end = length;
            foreach (var line in buffer.AsSpan(0, end).Split((byte)'\n'))
                if (buffer.AsSpan(line).IndexOf("[Behaviour] "u8) >= 0) Understand(Encoding.UTF8.GetString(buffer.AsSpan(line)).TrimEnd());
            _position += end;
            length -= end;
            Buffer.BlockCopy(buffer, end, buffer, 0, length);
        }
    }

    private void Understand(string line)
    {
        var found = Event().Match(line);
        if (!found.Success) return;
        var time = DateTime.TryParseExact(found.Groups["time"].Value, "yyyy.MM.dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var written)
            ? written : DateTime.Now;
        var name = found.Groups["name"].Value;
        if (name.Length > LongestName) return;
        switch (found.Groups["what"].Value)
        {
            case "OnPlayerJoined":
                _left[name] = null;
                break;
            case "OnPlayerLeft":
                if (_left.TryGetValue(name, out var before) && before == null) _left[name] = time;
                break;
            case "OnLeftRoom":
                foreach (var player in _left.Where(player => player.Value == null).ToList()) _left[player.Key] = time;
                break;
            default:
                _me = name;
                break;
        }
    }

    /// <summary>The id behind the name has ten letters for the oldest accounts.</summary>
    [GeneratedRegex("""
        ^(?<time>[\d.]{10}\ [\d:]{8})\ .*?\[Behaviour\]\ (?:
            (?<what>OnPlayerJoined|OnPlayerLeft)\ (?<name>.+?)(?:\ \((?:usr_[0-9a-fA-F-]+|[0-9A-Za-z]{10})\))?
          | (?<what>OnLeftRoom)
          | (?<what>Initialized\ PlayerAPI)\ "(?<name>.+)"\ is\ local
        )$
        """, RegexOptions.IgnorePatternWhitespace | RegexOptions.ExplicitCapture)]
    private static partial Regex Event();
}
