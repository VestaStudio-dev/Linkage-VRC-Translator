using System.Runtime.InteropServices;

namespace VrcTranslator.Tests;

public class TiersTests
{
    [Fact]
    public void Lists_all_six_tiers_with_the_right_sizes_dots_and_facts_for_each_region()
    {
        var config = AppConfig.Default();
        config.Translation.Model = "";

        var china = Tiers.All(config, inMainlandChina: true, _ => false);
        Assert.Equal([TierKind.Open, TierKind.Best, TierKind.Free, TierKind.Standard, TierKind.Light, TierKind.Tiny], china.Select(t => t.Kind));
        Assert.Equal(["免费在线", "最好的", "免费 key", "标准", "轻量", "超轻量"], china.Select(t => t.Name));
        Assert.Equal([4, 5, 4, 4, 2, 1], china.Select(t => t.Dots));
        Assert.Equal(["不用下载", "不用下载", "不用下载", "1.3 GB", "485 MB", "123 MB"], china.Select(t => t.Download));
        Assert.Equal(["看网络", "看网络", "看网络", "快", "很快", "最快"], china.Select(t => t.Speed));
        Assert.Equal(["有一点", "有", "有", "没有", "没有", "没有"], china.Select(t => t.ToneText));
        Assert.Equal(["不用", "要", "要", "不用", "不用", "不用"], china.Select(t => t.KeyText));
        Assert.Equal(["免费", "充几块钱用很久", "每天有免费额度", "免费", "免费", "免费"], china.Select(t => t.Cost));
        Assert.Equal(["Art/happy.png", "Art/key.png", "Art/cloud.png", "Art/parcel.png", "Art/parcel.png", "Art/parcel.png"], china.Select(t => t.Picture));
        Assert.All(china, tier => Assert.True(tier.Available));
        Assert.All(china, tier => Assert.Contains(tier.Dots.ToString(), tier.DotsLabel));
        Assert.Equal(["不用下载", "看网络", "不用 key", "免费", "有一点语气"], china[0].Facts);
        Assert.Equal(["不用下载", "看网络", "需要 key", "每天有免费额度", "有语气和梗"], china[2].Facts);
        Assert.Equal(["485 MB", "很快", "不用 key", "免费", "没有语气"], china[4].Facts);

        var abroad = Tiers.All(config, inMainlandChina: false, _ => false);
        Assert.Equal("免费", abroad[0].Cost);
        Assert.Equal("充几美元用很久", abroad[1].Cost);
    }

    [Fact]
    public void Tiny_tier_size_follows_the_languages_and_disables_itself_when_unsupported()
    {
        var zhJa = AppConfig.Default();
        (zhJa.From, zhJa.To) = ("zh", "ja");
        var tinyZhJa = Tiers.All(zhJa, inMainlandChina: true, _ => false)[5];
        Assert.True(tinyZhJa.Available);
        Assert.Equal(Tiers.FormatSize(LocalModel.Tiny.Package("zh", "ja")!.Megabytes), tinyZhJa.Download);
        Assert.NotEqual("123 MB", tinyZhJa.Download);
        Assert.Null(Tiers.UnsupportedLanguage(LocalModel.Tiny, "zh", "ja"));
        Assert.Null(Tiers.UnsupportedLanguage(LocalModel.Tiny, "yue", "zh-tw"));

        var zhFr = AppConfig.Default();
        (zhFr.From, zhFr.To) = ("zh", "fr");
        zhFr.Translation.SwitchTo(Service.BuiltIn.BaseUrl, LocalModel.Tiny.Name);
        var rows = Tiers.All(zhFr, inMainlandChina: true, _ => true);
        Assert.False(rows[5].Available);
        Assert.False(rows[5].IsDownloaded);
        Assert.False(rows[5].IsInUse);
        Assert.Equal("只会中、英、日、韩", rows[5].Quality);
        Assert.Equal("—", rows[5].Download);
        Assert.DoesNotContain("—", rows[5].Facts);
        Assert.True(rows[4].Available);
        Assert.True(rows[3].Available);
        Assert.Equal("法语", Tiers.UnsupportedLanguage(zhFr));
        Assert.Equal("法语", Tiers.UnsupportedLanguage(LocalModel.Tiny, "fr", "en"));
        Assert.Equal("法语、德语", Tiers.UnsupportedLanguage(LocalModel.Tiny, "fr", "de"));
        Assert.Null(Tiers.UnsupportedLanguage(LocalModel.Light, "zh", "fr"));
        Assert.Null(Tiers.UnsupportedLanguage(LocalModel.Standard, "zh", "fr"));
    }

    [Theory]
    [InlineData(null, TierKind.Open)]
    [InlineData(TierKind.Tiny, TierKind.Open)]
    [InlineData(TierKind.Light, TierKind.Open)]
    [InlineData(TierKind.Standard, TierKind.Open)]
    [InlineData(TierKind.Open, null)]
    [InlineData(TierKind.Free, null)]
    [InlineData(TierKind.Best, null)]
    public void Recommends_open_until_an_online_tier_is_in_use(TierKind? active, TierKind? expected) =>
        Assert.Equal(expected, Tiers.Recommended(active));

    [Fact]
    public void Tracks_active_tier_and_several_downloaded_local_models_at_once()
    {
        var config = AppConfig.Default();
        config.Translation.SwitchTo(Service.BuiltIn.BaseUrl, LocalModel.Light.Name);

        var rows = Tiers.All(config, inMainlandChina: true, model => model == LocalModel.Light || model == LocalModel.Standard);
        Assert.Equal(TierKind.Light, rows.Single(t => t.IsInUse).Kind);
        Assert.Equal([TierKind.Standard, TierKind.Light], rows.Where(t => t.IsDownloaded).Select(t => t.Kind));
        Assert.Equal(TierKind.Open, rows.Single(t => t.IsRecommended).Kind);

        // Selecting a local model whose files are missing leaves no tier active.
        config.Translation.SwitchTo(Service.BuiltIn.BaseUrl, LocalModel.Tiny.Name);
        Assert.Null(Tiers.InUse(config, model => model == LocalModel.Light));

        // The open service needs no key to be active.
        config.Translation.SwitchTo(Service.Open.BaseUrl, Service.Open.DefaultModel);
        Assert.Equal(TierKind.Open, Tiers.InUse(config, _ => false));

        // Other cloud services map to Free or Best only once they have a key.
        var freeService = Service.FreeFor(inMainlandChina: true);
        config.Translation.SwitchTo(freeService.BaseUrl, freeService.DefaultModel);
        Assert.Null(Tiers.InUse(config, _ => false));
        config.Translation.SavedFor(freeService.BaseUrl).ApiKey = "test-key";
        Assert.Equal(TierKind.Free, Tiers.InUse(config, _ => false));

        var bestService = Service.BestFor(inMainlandChina: false);
        config.Translation.SwitchTo(bestService.BaseUrl, bestService.DefaultModel);
        config.Translation.SavedFor(bestService.BaseUrl).ApiKey = "test-key";
        Assert.Equal(TierKind.Best, Tiers.InUse(config, _ => false));

        // Ollama is outside the six tiers.
        config.Translation.SwitchTo(Service.Ollama.BaseUrl, "qwen3.5:4b");
        Assert.Null(Tiers.InUse(config, _ => true));
    }

    [Theory]
    [InlineData("tiny", false, 4, 2, true)]
    [InlineData("tiny", false, 2, 2, false)]
    [InlineData("tiny", false, 8, 1, false)]
    [InlineData("small", false, 10, 6, true)]
    [InlineData("small", false, 8, 6, false)]
    [InlineData("small", false, 10, 4, false)]
    [InlineData("small", true, 6, 6, true)]
    [InlineData("small", true, 5, 6, false)]
    [InlineData("light", false, 11, 8, true)]
    [InlineData("light", false, 10, 8, false)]
    [InlineData("light", false, 16, 6, false)]
    [InlineData("light", true, 7, 8, true)]
    [InlineData("light", true, 6, 8, false)]
    public void Hardware_room_check_scales_with_the_chosen_local_model(string which, bool onHeadset, double memoryGb, int threads, bool expected)
    {
        var model = which switch
        {
            "tiny" => LocalModel.Tiny,
            "small" => LocalModel.Light,
            _ => LocalModel.Standard,
        };
        Assert.Equal(expected, new Hardware("", 0, memoryGb, threads).HasRoomForModel(onHeadset, model));
    }

    [Fact]
    public void Measures_missing_megabytes_and_deletes_each_local_model_cleanly()
    {
        var folder = Directory.CreateTempSubdirectory("vrct-tiers-");
        try
        {
            var models = new ModelFiles(folder.FullName);
            var zhEn = LocalModel.Tiny.Package("zh", "en")!;
            var zhJa = LocalModel.Tiny.Package("zh", "ja")!;
            Assert.Equal(zhEn.Megabytes, models.MissingMegabytes(zhEn));
            Assert.False(models.HasAny(LocalModel.Tiny));
            Assert.Equal(0, models.BytesOnDisk(LocalModel.Tiny));

            // Create fake files with the exact sizes expected by ModelFiles.Has.
            WritePackage(models, zhEn);
            WritePackage(models, ModelFiles.LightTranslation);
            WritePackage(models, ModelFiles.Translation);
            var keep = Path.Combine(folder.FullName, "keep.txt");
            File.WriteAllText(keep, "leave me alone");

            Assert.Equal(0, models.MissingMegabytes(zhEn));
            // zh->ja shares zh<->en, so only ja<->en is still missing.
            var remaining = models.MissingMegabytes(zhJa);
            Assert.InRange(remaining, 1, zhJa.Megabytes - 1);
            Assert.True(models.HasAny(LocalModel.Tiny));
            Assert.Equal(zhEn.Megabytes, models.MegabytesOnDisk(LocalModel.Tiny));
            Assert.Equal(ModelFiles.LightTranslation.Megabytes, models.MegabytesOnDisk(LocalModel.Light));

            // Add a second language pair and a partial file for Tiny: deleting Tiny removes all of them together.
            WritePackage(models, LocalModel.Tiny.Package("ja", "en")!);
            var part = models.Find(LocalModel.Tiny.Package("ko", "en")!.Files[0]) + ".part";
            Directory.CreateDirectory(Path.GetDirectoryName(part)!);
            File.WriteAllBytes(part, new byte[1024]);

            models.Delete(LocalModel.Tiny);
            Assert.False(models.HasAny(LocalModel.Tiny));
            Assert.Equal(0, models.BytesOnDisk(LocalModel.Tiny));
            Assert.False(File.Exists(part));
            Assert.False(Directory.Exists(Path.Combine(folder.FullName, FirefoxModels.Folder)));
            // Small, Light and unrelated files stay untouched.
            Assert.True(models.Has(ModelFiles.LightTranslation));
            Assert.True(models.Has(ModelFiles.Translation));
            Assert.True(File.Exists(keep));

            models.Delete(LocalModel.Light);
            Assert.False(models.HasAny(LocalModel.Light));
            Assert.True(models.Has(ModelFiles.Translation));

            models.Delete(LocalModel.Standard);
            Assert.False(models.HasAny(LocalModel.Standard));
            Assert.True(File.Exists(keep));
        }
        finally
        {
            folder.Delete(recursive: true);
        }

        static void WritePackage(ModelFiles models, ModelPackage package)
        {
            foreach (var file in package.Files)
            {
                var path = models.Find(file);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                using var stream = File.Create(path);
                // Sparse files report the full length without taking gigabytes on disk.
                DeviceIoControl(stream.SafeFileHandle.DangerousGetHandle(), 0x000900C4, IntPtr.Zero, 0, IntPtr.Zero, 0, out _, IntPtr.Zero);
                stream.SetLength(file.Size);
            }
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(IntPtr handle, uint code, IntPtr input, int inputSize, IntPtr output, int outputSize, out int returned, IntPtr overlapped);
}

[Collection("Interface language")]
public sealed class TiersLanguageTests : IDisposable
{
    public void Dispose() => Texts.Use(Texts.Chinese);

    [Theory]
    [InlineData("zh-tw")]
    [InlineData("en")]
    [InlineData("ja")]
    [InlineData("ko")]
    public void Translates_all_tier_rows_in_every_interface_language(string language)
    {
        Texts.Use(language);
        var config = AppConfig.Default();
        var rows = Tiers.All(config, inMainlandChina: false, _ => false);
        Assert.Equal(6, rows.Count);
        Assert.All(rows, tier =>
        {
            Assert.False(string.IsNullOrWhiteSpace(tier.Name));
            Assert.False(string.IsNullOrWhiteSpace(tier.Download));
            Assert.False(string.IsNullOrWhiteSpace(tier.Quality));
            Assert.False(string.IsNullOrWhiteSpace(tier.Speed));
            Assert.False(string.IsNullOrWhiteSpace(tier.Cost));
            Assert.False(string.IsNullOrWhiteSpace(tier.DotsLabel));
            Assert.NotEmpty(tier.Facts);
        });
        if (language == "en")
        {
            Assert.Equal(["Free online", "Best", "Free key", "Standard", "Light", "Ultra light"], rows.Select(t => t.Name));
            Assert.Equal("A few dollars go a long way", rows[1].Cost);
        }
    }
}
