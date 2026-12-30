namespace VrcTranslator.Tests;

public sealed class NaturalVoicesTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("vrct-voices-").FullName;
    private ModelFiles Models => new(_folder);

    [Fact]
    public void The_size_that_players_see_is_the_size_they_download()
    {
        var model = NaturalVoices.ManyLanguages;
        Assert.Equal(model.Package.Megabytes, Math.Round(model.Package.Files.Sum(file => file.Size) / 1e6));
        Assert.All(model.Package.Files, file => Assert.Matches("^[0-9a-f]{64}$", file.Sha256));
    }

    [Fact]
    public void Every_file_is_also_on_sites_that_work_in_mainland_China() =>
        Assert.All(NaturalVoices.ManyLanguages.Package.Files, file =>
        {
            var name = file.Path[(file.Path.IndexOf('/') + 1)..];
            Assert.Contains(file.Sources, source => source.StartsWith("https://modelscope.cn/") && source.EndsWith("/" + name));
            Assert.Contains(file.Sources, source => source.StartsWith("https://hf-mirror.com/") && source.EndsWith("/" + name));
        });

    [Fact]
    public void Voices_have_their_own_ids_and_names_that_do_not_repeat_within_a_language()
    {
        Assert.Equal(NaturalVoices.All.Count, NaturalVoices.All.Select(voice => voice.Id).Distinct().Count());
        foreach (var language in Languages.Targets)
        {
            var names = NaturalVoices.All.Where(voice => voice.Speaks(language)).Select(voice => voice.Name).ToList();
            Assert.Equal(names.Count, names.Distinct().Count());
        }
    }

    [Theory]
    [InlineData("en", true)]
    [InlineData("ja", true)]
    [InlineData("ko", true)]
    [InlineData("zh", false)]
    [InlineData("th", false)]
    public void Tells_which_languages_have_a_natural_voice(string language, bool has) =>
        Assert.Equal(has, NaturalVoices.ModelFor(language) != null);

    [Fact]
    public void Without_a_download_Windows_speaks()
    {
        Assert.Null(NaturalVoices.Pick("", "en", Models));
        Assert.Null(NaturalVoices.Pick("Microsoft Zira Desktop", "en", Models));
    }

    [Fact]
    public void A_downloaded_voice_is_used_unless_one_of_Windows_was_chosen()
    {
        Pretend(NaturalVoices.ManyLanguages);
        Assert.Equal("supertonic-3:F1", NaturalVoices.Pick("", "en", Models)?.Id);
        Assert.Equal("supertonic-3:M3", NaturalVoices.Pick("supertonic-3:M3", "en", Models)?.Id);
        Assert.Null(NaturalVoices.Pick("Microsoft Zira Desktop", "en", Models));
        Assert.Null(NaturalVoices.Pick("", "th", Models));
    }

    [Fact]
    public void Windows_takes_over_for_a_language_that_the_chosen_voice_does_not_speak()
    {
        Pretend(NaturalVoices.ManyLanguages);
        Assert.Null(NaturalVoices.Pick("supertonic-3:M3", "zh", Models));
    }

    [Fact]
    public void A_chosen_voice_that_is_missing_is_still_picked_so_that_the_player_hears_about_it() =>
        Assert.Equal("supertonic-3:F2", NaturalVoices.Pick("supertonic-3:F2", "ja", Models)?.Id);

    /// <summary>Only whether the files are there matters here.</summary>
    private void Pretend(VoiceModel model)
    {
        foreach (var file in model.Package.Files)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Models.Find(file))!);
            using var content = File.Create(Models.Find(file));
            content.SetLength(file.Size);
        }
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);
}
