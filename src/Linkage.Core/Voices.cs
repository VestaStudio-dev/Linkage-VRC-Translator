using System.Numerics.Tensors;

namespace VrcTranslator;

/// <summary>Somebody's voice.</summary>
public sealed class Voice(int number, string? name = null)
{
    /// <summary>Counts from 1 in the order they are first heard.</summary>
    public int Number => number;

    /// <summary>Null as long as it is not known who it is.</summary>
    public string? Name { get; internal set; } = name;
}

/// <summary>Who said one sentence, as far as is known by now. What is said later can correct it.</summary>
public sealed class Speaker
{
    private readonly Voices? _voices;

    public Speaker(Voice? voice = null) => Voice = voice;

    internal Speaker(Voices voices) => _voices = voices;

    /// <summary>Null while it is unclear who it was.</summary>
    public Voice? Voice { get; internal set; }

    /// <summary>What the player says is always right.</summary>
    /// <param name="name">Null for going back to the number.</param>
    public void Choose(string? name) => _voices?.Choose(this, name);
}

/// <summary>
/// Tells apart who said what, by fingerprints of the voices. After each sentence all of them are grouped anew, so
/// what was unclear at first is put right by what follows; measured on real voices in noisy rooms, that leaves less
/// than half of the mistakes of deciding once. It takes a few milliseconds.
/// <para>
/// The game tells who is there but not who is speaking, so a name is only given when nobody else can have been it.
/// For all others the player chooses.
/// </para>
/// </summary>
public sealed class Voices
{
    /// <summary>Shorter pieces do not say enough about a voice to call it a new person.</summary>
    private const float EnoughSeconds = 1.2f;
    /// <summary>More than that does not make a fingerprint any clearer.</summary>
    private const float MostSeconds = 4;
    /// <summary>More are joined to the ones of the same voice, which keeps it fast however long they talk.</summary>
    private const int MostPieces = 120;

    /// <summary>
    /// How alike the pieces of two groups are on average if they are the same person, where 1 is identical. Lower
    /// mixes people up, higher gives one person several numbers.
    /// </summary>
    public float SamePerson { get; init; } = 0.39f;

    /// <summary>Raised after an earlier sentence turned out to be somebody else's, or a voice got another name.</summary>
    public event Action? Changed;

    /// <summary>One sentence, or several old ones of the same voice.</summary>
    private sealed class Piece
    {
        /// <summary>All fingerprints, each as long as its sentence.</summary>
        public required float[] Sum;
        public required float Seconds;
        public required List<Speaker> Speakers;
        /// <summary>Whether nobody has looked yet who was there.</summary>
        public bool IsNew = true;
        /// <summary>Everybody who was there every time, or null when that is not known.</summary>
        public HashSet<string>? Around;
        /// <summary>Whether the player has decided about the name, which may also be none.</summary>
        public bool IsChosen;
        public string? Chosen;
        public Voice? Voice => Speakers[0].Voice;
    }

    private readonly object _lock = new();
    private readonly List<Piece> _pieces = [];
    private int _numbers;

    /// <param name="seconds">How long the sentence is.</param>
    public Speaker Add(float[] fingerprint, float seconds)
    {
        var speaker = new Speaker(this);
        var length = TensorPrimitives.Norm(fingerprint);
        // Silence is nobody.
        if (length == 0 || !float.IsFinite(length)) return speaker;
        bool changed;
        lock (_lock)
        {
            var weight = Math.Min(seconds, MostSeconds);
            var sum = new float[fingerprint.Length];
            TensorPrimitives.Multiply(fingerprint, weight / length, sum);
            _pieces.Add(new Piece { Sum = sum, Seconds = weight, Speakers = [speaker] });
            changed = Group(speaker);
            if (_pieces.Count > MostPieces) JoinOldest();
        }
        if (changed) Changed?.Invoke();
        return speaker;
    }

    /// <summary>For a sentence with music in it: only counts when it is a voice that was already heard talking.</summary>
    /// <returns>Null for everybody else, who is most likely singing.</returns>
    public Speaker? AddIfKnown(float[] fingerprint, float seconds)
    {
        var length = TensorPrimitives.Norm(fingerprint);
        if (length == 0 || !float.IsFinite(length)) return null;
        lock (_lock)
        {
            var isKnown = _pieces.Where(piece => piece.Voice != null).GroupBy(piece => piece.Voice).Any(voice =>
                voice.Sum(piece => TensorPrimitives.Dot(piece.Sum, fingerprint)) / (length * voice.Sum(piece => piece.Seconds)) >= SamePerson);
            if (!isKnown) return null;
        }
        return Add(fingerprint, seconds);
    }

    internal void Choose(Speaker speaker, string? name)
    {
        lock (_lock)
        {
            if (_pieces.Find(piece => piece.Speakers.Contains(speaker)) is not { } chosen) return;
            foreach (var piece in _pieces.Where(piece => piece.Voice == chosen.Voice)) (piece.IsChosen, piece.Chosen) = (false, null);
            (chosen.IsChosen, chosen.Chosen) = (true, name);
            Group(null);
        }
        Changed?.Invoke();
    }

    /// <summary>Whether anybody has spoken since the last <see cref="Compare"/>.</summary>
    public bool AnyHeard
    {
        get
        {
            lock (_lock) return _pieces.Any(piece => piece.IsNew);
        }
    }

    /// <param name="players">Everybody who was there since the last time, or null when that is not known.</param>
    public void Compare(IReadOnlySet<string>? players)
    {
        bool changed;
        lock (_lock)
        {
            foreach (var piece in _pieces.Where(piece => piece.IsNew))
                (piece.IsNew, piece.Around) = (false, players == null ? null : [.. players]);
            changed = GiveNames();
        }
        if (changed) Changed?.Invoke();
    }

    /// <param name="newest">Whose voice is of course not known before.</param>
    /// <returns>Whether anything else than that has changed.</returns>
    private bool Group(Speaker? newest)
    {
        var groups = FindGroups();
        var before = _pieces.SelectMany(piece => piece.Speakers).Select(speaker => (Speaker: speaker, speaker.Voice)).ToList();
        // The voice stays with whoever has said the most with it, and those who said the most come first.
        var taken = new HashSet<Voice>();
        foreach (var group in groups.OrderByDescending(group => group.Any(piece => piece.IsChosen)).ThenByDescending(group => group.Sum(piece => piece.Seconds)))
        {
            var voice = group.Where(piece => piece.Voice != null && !taken.Contains(piece.Voice))
                .GroupBy(piece => piece.Voice!).OrderByDescending(same => same.Any(piece => piece.IsChosen)).ThenByDescending(same => same.Sum(piece => piece.Seconds))
                .FirstOrDefault()?.Key;
            if (voice == null && group.Sum(piece => piece.Seconds) >= EnoughSeconds) voice = new Voice(++_numbers);
            if (voice != null) taken.Add(voice);
            foreach (var speaker in group.SelectMany(piece => piece.Speakers)) speaker.Voice = voice;
        }
        return GiveNames() | before.Any(was => was.Speaker != newest && was.Speaker.Voice != was.Voice);
    }

    /// <summary>Joins the two most alike groups again and again, until all that are left are different people.</summary>
    private List<List<Piece>> FindGroups()
    {
        var count = _pieces.Count;
        var groups = _pieces.Select(piece => (List<Piece>?)[piece]).ToArray();
        var seconds = _pieces.Select(piece => piece.Seconds).ToArray();
        var alike = new float[count, count];
        for (var i = 0; i < count; i++)
            for (var j = 0; j < i; j++)
                alike[i, j] = alike[j, i] = Compare(_pieces[i], _pieces[j]);

        while (true)
        {
            var (first, second, most) = (-1, -1, SamePerson);
            for (var i = 0; i < count; i++)
            {
                if (groups[i] == null) continue;
                for (var j = 0; j < i; j++)
                    if (groups[j] != null && alike[i, j] >= most) (first, second, most) = (j, i, alike[i, j]);
            }
            if (first < 0) return groups.OfType<List<Piece>>().ToList();

            groups[first]!.AddRange(groups[second]!);
            groups[second] = null;
            for (var k = 0; k < count; k++)
                if (k != first && groups[k] != null)
                    alike[first, k] = alike[k, first] =
                        (alike[first, k] * seconds[first] + alike[second, k] * seconds[second]) / (seconds[first] + seconds[second]);
            seconds[first] += seconds[second];
        }
    }

    /// <summary>What the player has chosen outweighs everything, also after it has been averaged with others.</summary>
    private static float Compare(Piece a, Piece b) =>
        a.Chosen != null && b.Chosen != null ? a.Chosen == b.Chosen ? 1e6f : -1e6f
        : TensorPrimitives.Dot(a.Sum, b.Sum) / (a.Seconds * b.Seconds);

    private bool GiveNames()
    {
        var voices = _pieces.Where(piece => piece.Voice != null).GroupBy(piece => piece.Voice!).ToList();
        var before = voices.Select(voice => voice.Key.Name).ToList();
        var taken = voices.SelectMany(voice => voice).Select(piece => piece.Chosen).OfType<string>().ToHashSet();
        // Whoever has a name keeps it when somebody else could have the same one.
        foreach (var voice in voices.OrderBy(voice => voice.Key.Name == null).ThenBy(voice => voice.Key.Number))
        {
            if (voice.FirstOrDefault(piece => piece.IsChosen) is { } chosen)
            {
                voice.Key.Name = chosen.Chosen;
                continue;
            }
            HashSet<string>? possible = null;
            foreach (var around in voice.Select(piece => piece.Around).OfType<HashSet<string>>())
                if (possible == null) possible = [.. around];
                else possible.IntersectWith(around);
            // Nobody is left for a voice from a video, for example.
            voice.Key.Name = possible?.Count == 1 && taken.Add(possible.First()) ? possible.First() : null;
        }
        return !voices.Select(voice => voice.Key.Name).SequenceEqual(before);
    }

    private void JoinOldest()
    {
        for (var i = 0; i < _pieces.Count; i++)
        {
            var old = _pieces[i];
            var next = _pieces.FindIndex(i + 1, piece => piece.Voice == old.Voice && !piece.IsNew);
            if (next < 0 || old.IsNew || old.Voice == null) continue;
            var other = _pieces[next];
            TensorPrimitives.Add(old.Sum, other.Sum, old.Sum);
            old.Seconds += other.Seconds;
            old.Speakers.AddRange(other.Speakers);
            if (old.Around == null || other.Around == null) old.Around ??= other.Around;
            else old.Around.IntersectWith(other.Around);
            if (other.IsChosen) (old.IsChosen, old.Chosen) = (true, other.Chosen);
            _pieces.RemoveAt(next);
            return;
        }
        // All of them are different, so whoever spoke longest ago is forgotten.
        _pieces.RemoveAt(0);
    }
}
