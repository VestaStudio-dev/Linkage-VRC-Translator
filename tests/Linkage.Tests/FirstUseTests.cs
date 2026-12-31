using System.Security.Cryptography;

namespace VrcTranslator.Tests;

public class FirstUseTests
{
    [Fact]
    public void The_suggested_cloud_service_needs_no_download_and_can_be_reached_from_here()
    {
        Assert.False(Service.Cloud.IsLocal);
        Assert.True(Service.Cloud.NeedsKey);
        Assert.Equal(Region.IsMainlandChina, Service.Cloud.WorksInChina);
    }

    [Fact]
    public void Free_and_best_services_match_each_region()
    {
        Assert.Equal("智谱", Service.FreeFor(inMainlandChina: true).Name);
        Assert.Equal("Groq", Service.FreeFor(inMainlandChina: false).Name);
        Assert.Equal("DeepSeek", Service.BestFor(inMainlandChina: true).Name);
        Assert.Equal("OpenRouter", Service.BestFor(inMainlandChina: false).Name);

        Assert.Equal(Service.FreeFor(Region.IsMainlandChina), Service.Free);
        Assert.Equal(Service.BestFor(Region.IsMainlandChina), Service.Best);
        Assert.True(Service.Free.NeedsKey);
        Assert.True(Service.Best.NeedsKey);
    }

    [Fact]
    public void A_cloud_service_needs_a_key_and_a_model_before_it_can_translate()
    {
        var translation = new TranslationConfig { BaseUrl = Service.Cloud.BaseUrl, Model = "some-model" };
        Assert.NotNull(translation.FindMissing());

        translation.Saved[translation.BaseUrl] = new SavedService { ApiKey = "test" };
        Assert.Null(translation.FindMissing());

        translation.Model = "";
        Assert.NotNull(translation.FindMissing());
    }

    [Fact]
    public void Translating_on_this_PC_needs_no_key()
    {
        Assert.Null(new TranslationConfig { BaseUrl = Service.BuiltIn.BaseUrl, Model = LocalModel.Standard.Name }.FindMissing());
        Assert.Null(new TranslationConfig { BaseUrl = Service.Ollama.BaseUrl, Model = "some-model" }.FindMissing());
        // Such as another program on this PC that offers the same interface.
        Assert.Null(new TranslationConfig { BaseUrl = "http://127.0.0.1:1234/v1", Model = "some-model" }.FindMissing());
    }

    [Theory]
    [InlineData(16, 8, true)]
    [InlineData(11, 8, true)]
    [InlineData(8, 8, false)]
    [InlineData(16, 4, false)]
    public void Checks_whether_this_PC_has_room_for_the_built_in_model(double memoryGb, int threads, bool room) =>
        Assert.Equal(room, new Hardware("", 0, memoryGb, threads).HasRoomForModel(onHeadset: false));

    [Fact]
    public void Open_service_is_first_and_local_services_are_the_last_choices_in_the_list()
    {
        Assert.Equal(Service.Open, Service.All[0]);
        Assert.Equal(Service.BuiltIn, Service.All[^2]);
        Assert.Equal(Service.Ollama, Service.All[^1]);
    }

    [Fact]
    public void The_model_that_finds_speech_comes_with_the_program()
    {
        var folder = Directory.CreateTempSubdirectory("测试 한국어 ");
        try
        {
            var models = new ModelFiles(Path.Combine(folder.FullName, "models"));
            var size = new FileInfo(models.VoiceActivity).Length;
            Assert.True(size > 500_000);

            // A copy that was cut off, as when the disk was full, is replaced.
            var good = File.ReadAllBytes(models.VoiceActivity);
            File.WriteAllText(models.VoiceActivity, "broken");
            Assert.Equal(good, File.ReadAllBytes(models.VoiceActivity));

            // So is one of the right size whose content was lost, as after a power cut.
            File.WriteAllBytes(models.VoiceActivity, new byte[good.Length]);
            Assert.Equal(good, File.ReadAllBytes(models.VoiceActivity));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public void Only_one_file_has_to_be_downloaded_to_understand_speech()
    {
        var folder = Directory.CreateTempSubdirectory("vrct-");
        try
        {
            var models = new ModelFiles(Path.Combine(folder.FullName, "models"));
            Assert.Equal(models.SenseVoice, models.Find(models.NextMissing(ModelFiles.Fast)!));
            Assert.Equal(ModelFiles.ManyLanguages.Files[0], models.NextMissing(ModelFiles.ManyLanguages));
            // What it writes with comes with the program. The library ends everything when that is wrong.
            Assert.Equal("f449eb28dc567533d7fa59be34e2abca8784f771850c78a47fb731a31429a1dc",
                Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(models.SenseVoiceTokens))).ToLowerInvariant());
            Assert.Equal(Path.GetDirectoryName(models.SenseVoice), Path.GetDirectoryName(models.SenseVoiceTokens));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task Takes_a_file_that_a_browser_has_fetched_but_only_the_right_one()
    {
        var folder = Directory.CreateTempSubdirectory("下载 ");
        try
        {
            var content = Enumerable.Range(0, 5000).Select(i => (byte)i).ToArray();
            var file = new ModelFile("a/b.bin", content.Length, Convert.ToHexString(SHA256.HashData(content)).ToLowerInvariant(), "nobody/nothing");
            var (package, models) = (new ModelPackage(1, file), new ModelFiles(Path.Combine(folder.FullName, "models")));
            Assert.Null(ModelFiles.FindDownloaded(file, folder.FullName));
            Assert.Null(ModelFiles.FindDownloaded(file, Path.Combine(folder.FullName, "nowhere")));

            // Still loading, then something else of the same size, then the right one under the name for a second download.
            var fetched = Path.Combine(folder.FullName, "b (1).bin");
            File.WriteAllBytes(fetched, content[..100]);
            Assert.Null(ModelFiles.FindDownloaded(file, folder.FullName));
            Assert.False(await models.TakeAsync(file, fetched, default));
            File.WriteAllBytes(fetched, new byte[content.Length]);
            Assert.Equal(fetched, ModelFiles.FindDownloaded(file, folder.FullName));
            Assert.Null(ModelFiles.FindDownloaded(file, folder.FullName, found => found.FullName == fetched));
            Assert.False(await models.TakeAsync(file, fetched, default));
            Assert.False(models.Has(package));
            Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(models.Find(file))!));

            File.WriteAllBytes(fetched, content);
            Assert.True(await models.TakeAsync(file, fetched, default));
            Assert.True(models.Has(package));
            Assert.True(models.Verify(package));
            Assert.Null(models.NextMissing(package));
            // It stays the player's.
            Assert.True(File.Exists(fetched));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public void A_damaged_model_counts_as_missing_and_is_removed()
    {
        var folder = Directory.CreateTempSubdirectory("vrct-");
        try
        {
            var content = new byte[1000];
            var package = new ModelPackage(1, new ModelFile("a/b.bin", content.Length, Convert.ToHexString(SHA256.HashData(content)), "nobody/nothing"));
            var models = new ModelFiles(folder.FullName);
            var path = models.Find(package.Files[0]);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            Assert.False(models.Has(package));

            File.WriteAllBytes(path, content);
            Assert.True(models.Has(package));
            Assert.True(models.Verify(package));

            File.WriteAllBytes(path, content[..500]);
            Assert.False(models.Has(package));

            content[7] = 1;
            File.WriteAllBytes(path, content);
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(1));
            Assert.False(models.Verify(package));
            Assert.False(File.Exists(path));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }
}
