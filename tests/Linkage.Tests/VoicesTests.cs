using System.Text;

namespace VrcTranslator.Tests;

public sealed class VoicesTests : IDisposable
{
    private const string Id = "(usr_01234567-89ab-cdef-0123-456789abcdef)";
    private readonly string _folder = Directory.CreateTempSubdirectory("vrc-log").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private void Write(string text, string file = "output_log_2026-12-30_05-21-40.txt", bool endsLine = true) =>
        File.AppendAllText(Path.Combine(_folder, file), text.ReplaceLineEndings("\n") + (endsLine ? "\n" : ""), new UTF8Encoding(false));

    private static string At(DateTime time, string what) => $"{time:yyyy.MM.dd HH:mm:ss} Debug      -  [Behaviour] {what}";

    [Fact]
    public void The_log_tells_who_is_there()
    {
        var now = new DateTime(2026, 12, 30, 5, 30, 0);
        var log = new GameLog(_folder);
        Assert.False(log.Read());
        Write($"""
            {At(now.AddMinutes(-9), "Joining wrld_1:2~region(jp)")}
            {At(now.AddMinutes(-9), $"OnPlayerJoined Me {Id}")}
            {At(now.AddMinutes(-9), "Initialized PlayerAPI \"Me\" is local")}
            {At(now.AddMinutes(-8), $"OnPlayerJoined 阿喵 (｡･ω･) {Id}")}
            {At(now.AddMinutes(-8), "OnPlayerJoinComplete 阿喵 (｡･ω･)")}
            {At(now.AddMinutes(-7), "OnPlayerJoined Old Friend (8JoV9XEdpo)")}
            {At(now.AddMinutes(-6), $"OnPlayerJoined Gone {Id}")}
            {At(now.AddMinutes(-5), "OnPlayerLeftRoom")}
            {At(now.AddMinutes(-5), $"OnPlayerLeft Gone {Id}")}
            {now:yyyy.MM.dd HH:mm:ss} Debug      -  OnPlayerJoined Somebody {Id}

            """);
        Assert.True(log.Read());
        Assert.Equal(["阿喵 (｡･ω･)", "Old Friend"], log.Players);
        Assert.Equal(2, log.Around(now).Count);

        // Only half of the line has been written so far.
        Write(At(now, "OnPlayerLeft Old Fri"), endsLine: false);
        log.Read();
        Assert.Equal(2, log.Players.Count);
        Write($"end {Id}");
        log.Read();
        Assert.Equal(["阿喵 (｡･ω･)"], log.Players);
        // What they said last may be recognized only now.
        Assert.Contains("Old Friend", log.Around(now.AddSeconds(10)));
        Assert.DoesNotContain("Old Friend", log.Around(now.AddMinutes(1)));

        Write(At(now.AddMinutes(1), "OnLeftRoom"));
        log.Read();
        Assert.Empty(log.Players);

        Write(At(now.AddMinutes(9), $"OnPlayerJoined New {Id}"), "output_log_2026-12-30_05-39-00.txt");
        log.Read();
        Assert.Equal(["New"], log.Players);
    }

    /// <summary>Somebody who makes a world starts the game a second time to try it out, and closes that one again.</summary>
    [Fact]
    public void The_log_of_the_game_that_is_listened_to_counts()
    {
        var started = new DateTime(2026, 12, 30, 5, 21, 49).AddMilliseconds(67);
        Write(At(started, $"OnPlayerJoined Friend {Id}"), "output_log_2026-12-30_05-21-54.txt");
        Write(At(started, $"OnPlayerJoined Tester {Id}"), "output_log_2026-12-30_06-43-19.txt");
        Write(At(started, $"OnPlayerJoined Old {Id}"), "output_log_2026-12-29_19-43-50.txt");
        void Written(string file, int minutes) => File.SetLastWriteTimeUtc(Path.Combine(_folder, file), DateTime.UtcNow.AddMinutes(-minutes));
        Written("output_log_2026-12-29_19-43-50.txt", 900);

        // Without knowing the game, the one that is still being written to.
        var log = new GameLog(_folder);
        Assert.False(log.KnowsRoom);
        Written("output_log_2026-12-30_06-43-19.txt", 290);
        log.Read();
        Assert.Equal(["Friend"], log.Players);
        Assert.True(log.KnowsRoom);

        // Even if both are open.
        Written("output_log_2026-12-30_05-21-54.txt", 1);
        Written("output_log_2026-12-30_06-43-19.txt", 0);
        log.Follow(started);
        log.Read();
        Assert.Equal(["Friend"], log.Players);
        log.Follow(new DateTime(2026, 12, 30, 6, 43, 19).AddMilliseconds(900));
        log.Read();
        Assert.Equal(["Tester"], log.Players);
        // No log was begun at that time.
        log.Follow(started.AddHours(-3));
        log.Read();
        Assert.Equal(["Tester"], log.Players);
    }

    [Fact]
    public void A_long_log_is_read_in_pieces()
    {
        var now = new DateTime(2026, 12, 30, 5, 30, 0);
        var text = new StringBuilder();
        for (var i = 0; i < 3000; i++) text.Append(At(now, $"OnPlayerJoined 玩家{i} {Id}")).Append('\n').Append('x', i % 97).Append('\n');
        text.Append('y', 200_000).Append('\n').Append(At(now, $"OnPlayerJoined Last {Id}"));
        Write(text.ToString());
        var log = new GameLog(_folder);
        Assert.True(log.Read());
        Assert.Equal(3001, log.Players.Count);
        Assert.Equal("Last", log.Players[^1]);
    }

    private static Speaker Hear(Voices voices, float[] sound, params string[] players)
    {
        var speaker = voices.Add(sound, 2);
        Assert.True(voices.AnyHeard);
        voices.Compare(players.ToHashSet());
        Assert.False(voices.AnyHeard);
        return speaker;
    }

    [Fact]
    public void A_voice_gets_a_name_once_nobody_else_can_have_been_it()
    {
        var voices = new Voices();
        var first = Hear(voices, [1, 0], "A", "B", "C");
        Assert.Null(first.Voice!.Name);
        Hear(voices, [1, 0], "A", "B");
        Assert.Null(first.Voice.Name);
        // All that was said by it before has the name now, too.
        Assert.Equal("A", Hear(voices, [1, 0], "A", "D").Voice!.Name);
        Assert.Equal("A", first.Voice.Name);
        // It stays when more people come.
        Assert.Equal("A", Hear(voices, [1, 0], "A", "B", "C").Voice!.Name);
    }

    [Fact]
    public void Two_voices_never_get_the_same_name_by_themselves()
    {
        var voices = new Voices();
        Assert.Equal("A", Hear(voices, [1, 0], "A").Voice!.Name);
        Assert.Null(Hear(voices, [0, 1], "A").Voice!.Name);
        Assert.Equal("A", Hear(voices, [1, 0], "A").Voice!.Name);
    }

    [Fact]
    public void A_name_is_taken_back_when_the_voice_goes_on_without_that_player()
    {
        var voices = new Voices();
        Assert.Equal("A", Hear(voices, [1, 0], "A").Voice!.Name);
        Assert.Null(Hear(voices, [1, 0], "B").Voice!.Name);
        Assert.Null(Hear(voices, [1, 0], "B").Voice!.Name);
    }

    [Fact]
    public void With_music_only_voices_that_were_heard_before_count()
    {
        var voices = new Voices();
        Assert.Null(voices.AddIfKnown([1, 0], 2));
        var talking = voices.Add([1, 0], 2);
        Assert.Same(talking.Voice, voices.AddIfKnown([0.9f, 0.3f], 2)!.Voice);
        Assert.Null(voices.AddIfKnown([0, 1], 2));
        Assert.Null(voices.AddIfKnown([0, 0], 2));
        // The singer has not become somebody by that.
        Assert.Equal(2, voices.Add([0, 1], 2).Voice!.Number);
    }

    [Fact]
    public void What_was_heard_while_nobody_looked_proves_nothing()
    {
        var voices = new Voices();
        var early = voices.Add([1, 0], 2);
        voices.Compare(null);
        Assert.False(voices.AnyHeard);
        voices.Compare(new HashSet<string> { "A" });
        Assert.Null(early.Voice!.Name);
    }

    [Fact]
    public void What_the_player_chose_stays()
    {
        var voices = new Voices();
        var changes = 0;
        voices.Changed += () => changes++;
        var first = Hear(voices, [1, 0], "A");
        Assert.Equal(1, changes);
        first.Choose("B");
        Assert.Equal(2, changes);
        Assert.Equal("B", Hear(voices, [1, 0], "A").Voice!.Name);
        // Chosen again on another sentence of the same voice.
        var later = Hear(voices, [1, 0], "A");
        later.Choose("C");
        Assert.Equal("C", first.Voice!.Name);
        later.Choose(null);
        Assert.Null(Hear(voices, [1, 0], "A").Voice!.Name);
    }

    [Fact]
    public void Two_numbers_with_the_same_name_become_one_and_different_names_are_never_joined()
    {
        var voices = new Voices();
        var (high, low) = (voices.Add([1, 0], 2), voices.Add([0, 1], 2));
        Assert.NotSame(high.Voice, low.Voice);
        high.Choose("A");
        low.Choose("A");
        Assert.Same(high.Voice, low.Voice);

        voices = new Voices();
        var (one, two) = (voices.Add([1, 0, 0], 2), voices.Add([0, 1, 0], 2));
        one.Choose("A");
        two.Choose("B");
        // As much like the one as like the other.
        for (var i = 0; i < 5; i++) voices.Add([1, 1, 0], 2);
        Assert.Equal(("A", "B"), (one.Voice!.Name, two.Voice!.Name));
    }

    [Fact]
    public void People_keep_their_number_however_loud_or_slightly_different_they_sound()
    {
        var voices = new Voices();
        Assert.Equal(1, voices.Add([1, 0, 0], 2).Voice!.Number);
        Assert.Equal(2, voices.Add([0, 1, 0], 2).Voice!.Number);
        Assert.Equal(1, voices.Add([9, 2, 1], 2).Voice!.Number);
        Assert.Equal(2, voices.Add([0.1f, 0.9f, 0.2f], 0.5f).Voice!.Number);
        Assert.Equal(3, voices.Add([0, 0, 5], 2).Voice!.Number);
    }

    [Fact]
    public void A_short_sound_is_only_a_new_person_when_it_is_heard_again()
    {
        var voices = new Voices();
        var first = voices.Add([1, 0], 0.7f);
        Assert.Null(first.Voice);
        Assert.Equal(1, voices.Add([0, 1], 2).Voice!.Number);
        Assert.Equal(2, voices.Add([1, 0], 0.7f).Voice!.Number);
        Assert.Equal(2, first.Voice!.Number);
    }

    [Fact]
    public void Silence_is_nobody()
    {
        var voices = new Voices();
        Assert.Null(voices.Add([0, 0], 3).Voice);
        Assert.False(voices.AnyHeard);
    }

    /// <summary>Two sentences that do not sound alike, until more is heard of the same person.</summary>
    [Fact]
    public void What_comes_later_puts_right_who_said_something_before()
    {
        var voices = new Voices();
        var changes = 0;
        voices.Changed += () => changes++;
        var (first, second) = (voices.Add([1, 0], 2), voices.Add([0.3f, 1], 2));
        Assert.NotSame(first.Voice, second.Voice);
        Assert.Equal(0, changes);
        for (var i = 0; i < 4; i++) voices.Add([1, 0.8f], 4);
        Assert.Same(first.Voice, second.Voice);
        Assert.Equal(1, first.Voice!.Number);
        Assert.True(changes > 0);
    }

    [Fact]
    public void It_stays_fast_and_right_however_long_they_talk()
    {
        var voices = new Voices();
        var random = new Random(1);
        var said = new List<(int Person, Speaker Speaker)>();
        for (var i = 0; i < 700; i++)
        {
            var person = random.Next(5);
            var sound = Enumerable.Range(0, 32).Select(k => (k / 6 == person ? 1f : 0) + (float)random.NextDouble() * 0.6f - 0.3f).ToArray();
            said.Add((person, voices.Add(sound, 1 + i % 4)));
            if (i % 3 == 0) voices.Compare(null);
        }
        Assert.All(said.GroupBy(one => one.Person), person => Assert.Single(person.Select(one => one.Speaker.Voice).Distinct()));
        Assert.Equal(5, said.Select(one => one.Speaker.Voice).Distinct().Count());
    }

    [Fact]
    public void The_nearer_ear_is_used_and_somebody_in_front_is_heard_with_both()
    {
        static float[] Both(float left, float right) =>
            Enumerable.Range(0, 16000).SelectMany(i => new[] { left * MathF.Sin(i * 0.1f), right * MathF.Sin(i * 0.1f) }).ToArray();

        foreach (var (left, right, one) in new[] { (0.5f, 0.1f, 0.5f), (0.1f, 0.5f, 0.5f), (0.4f, 0.4f, 0.4f), (0f, 0f, 0f) })
        {
            var ear = new NearerEar();
            var heard = Both(left, right).Chunk(642).SelectMany(part => ear.Take(part)).ToArray();
            Assert.Equal(16000, heard.Length);
            Assert.Equal(one, heard[8000..].Max(), 0.01f);
        }
    }

    [Fact]
    public void Everybody_is_made_equally_loud()
    {
        var wave = Enumerable.Range(0, 1000).Select(i => MathF.Sin(i * 0.3f)).ToArray();
        var quiet = SpeakerIdentifier.SameLoudness([.. wave.Select(v => v * 0.001f)]);
        var loud = SpeakerIdentifier.SameLoudness([.. wave.Select(v => v * 0.9f)]);
        Assert.Equal(quiet[7], loud[7], 0.001f);
        Assert.Equal(0.113f, loud.Max(), 0.005f);
        Assert.True(SpeakerIdentifier.SameLoudness([1, .. new float[5000]]).Max() < 1);
        Assert.Empty(SpeakerIdentifier.SameLoudness([]));
    }
}
