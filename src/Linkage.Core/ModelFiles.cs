using System.Security.Cryptography;

namespace VrcTranslator;

/// <summary>Models that are downloaded together, once, when they are first needed.</summary>
public sealed record ModelPackage(int Megabytes, params ModelFile[] Files);

/// <param name="Path">Where it is kept, inside the models folder.</param>
public sealed record ModelFile(string Path, long Size, string Sha256, string Repository, string? ModelScope = null, string? Elsewhere = null)
{
    /// <summary>What it is called in the repository.</summary>
    public string Name { get; init; } = Path[(Path.IndexOf('/') + 1)..];

    /// <summary>Whether its makers publish it at the other address, and not on Hugging Face.</summary>
    public bool IsOriginalElsewhere { get; init; }

    /// <summary>Hugging Face is blocked in mainland China, so the mirrors there go first for people who live there.</summary>
    public IReadOnlyList<string> Sources
    {
        get
        {
            string[] world = [$"https://huggingface.co/{Repository}/resolve/main/{Name}"];
            var china = new List<string> { $"https://hf-mirror.com/{Repository}/resolve/main/{Name}" };
            if (ModelScope != null) china.Insert(0, $"https://modelscope.cn/models/{ModelScope}/resolve/master/{Name}");
            if (Elsewhere != null) china.Add(Elsewhere);
            if (IsOriginalElsewhere) return Region.IsMainlandChina ? [.. china, .. world] : [Elsewhere!, .. world, china[0]];
            return Region.IsMainlandChina ? [.. china, .. world] : [.. world, .. china];
        }
    }
}

/// <summary>The models that run on this PC.</summary>
public sealed class ModelFiles(string directory)
{
    private const string SenseVoiceFolder = "sherpa-onnx-sense-voice-zh-en-ja-ko-yue-int8-2024-07-17";
    private const string SenseVoiceRepository = "csukuangfj/sherpa-onnx-sense-voice-zh-en-ja-ko-yue-2024-07-17";
    private const string SenseVoiceModelScope = "pengzhendong/sherpa-onnx-sense-voice-zh-en-ja-ko-yue";
    private const string QwenFolder = "sherpa-onnx-qwen3-asr-0.6B-int8-2026-03-25";
    private const string QwenRepository = "csukuangfj2/sherpa-onnx-qwen3-asr-0.6B-int8-2026-03-25";
    /// <summary>Somebody's copy with exactly the same files. Whatever comes from it is checked like everything else.</summary>
    private const string QwenModelScope = "jkman2023/sherpa-onnx-qwen3-asr-0.6B-int8-2026-03-25";
    private const string TranslationFolder = "index-translate-2b";
    private const string LightTranslationFolder = "lmt-60-0.6b";
    private const string SpeakerFile = "3dspeaker_speech_campplus_sv_zh_en_16k-common_advanced.onnx";

    /// <summary>SenseVoice: very fast, for the five languages in <see cref="Languages.Fast"/>.</summary>
    public static readonly ModelPackage Fast = new(240,
        new ModelFile(SenseVoiceFolder + "/model.int8.onnx", 239_233_841,
            "c71f0ce00bec95b07744e116345e33d8cbbe08cef896382cf907bf4b51a2cd51", SenseVoiceRepository, SenseVoiceModelScope));

    /// <summary>Qwen3-ASR: slower and larger, for every other language that can be spoken.</summary>
    public static readonly ModelPackage ManyLanguages = new(990,
        new(QwenFolder + "/tokenizer/merges.txt", 1_671_853, "8831e4f1a044471340f7c0a83d7bd71306a5b867e95fd870f74d0c5308a904d5", QwenRepository, QwenModelScope),
        new(QwenFolder + "/tokenizer/tokenizer_config.json", 12_487,
            "4942d005604266809309cabc9f4e9cb89ce855d59b14681fdc0e1cc62ea26c4c", QwenRepository, QwenModelScope),
        new(QwenFolder + "/tokenizer/vocab.json", 2_776_833,
            "ca10d7e9fb3ed18575dd1e277a2579c16d108e32f27439684afa0e10b1440910", QwenRepository, QwenModelScope),
        new(QwenFolder + "/conv_frontend.onnx", 44_148_281,
            "d22dc4423e0940e49884e903d2ea2f7e5567c14fc1aed97e4e26d6b8f208ef9e", QwenRepository, QwenModelScope),
        new(QwenFolder + "/encoder.int8.onnx", 182_491_662,
            "60748d3e6744a57c9c91e1b17424a6c2990567e8adceb0783940c03ed98fa9d9", QwenRepository, QwenModelScope),
        new(QwenFolder + "/decoder.int8.onnx", 755_914_231,
            "4f6885be5959ae26af3089d38ee7972c5fafbeeb1cf8d5e76eab6d8b61ca5771", QwenRepository, QwenModelScope));

    /// <summary>3D-Speaker CAM++: tells voices apart.</summary>
    public static readonly ModelPackage Speakers = new(28,
        new ModelFile(SpeakerFile, 28_281_165,
            "53cab20ba8f2eb2f6e2d89ecc18e88ef3222169b61b4419cbc13666744a4574b", "csukuangfj/speaker-embedding-models",
            // The misspelling is part of the address.
            Elsewhere: "https://github.com/k2-fsa/sherpa-onnx/releases/download/speaker-recongition-models/" + SpeakerFile));

    /// <summary>
    /// PaddleOCR's small models for signs in the game: the first finds lines, the second reads them, the third knows Korean.
    /// </summary>
    public static readonly ModelPackage Signs = new(45,
        Sign("find.onnx", "PP-OCRv6_small_det_onnx", 9_880_512, "d73e0058b7a8086bbd57f3d10b8bcd4ff95363f67e06e2762b5e814fe9c9410e"),
        Sign("read.onnx", "PP-OCRv6_small_rec_onnx", 21_159_378, "5435fd747c9e0efe15a96d0b378d5bd157e9492ed8fd80edf08f30d02fa24634"),
        Sign("read-ko.onnx", "korean_PP-OCRv5_mobile_rec_onnx", 13_418_787, "92f0b7785e64fc9090106a241cf4c1eb97472824558272751b88a2a4476d3a08"));

    private static ModelFile Sign(string file, string repository, long size, string sha256) =>
        new("signs/" + file, size, sha256, "PaddlePaddle/" + repository, "PaddlePaddle/" + repository) { Name = "inference.onnx" };

    /// <summary>Index-Translate-2B: translates on the processor, for those who want no cloud service.</summary>
    public static readonly ModelPackage Translation = new(1310,
        new ModelFile(TranslationFolder + "/Index-Translate-2B.Q4_K_M.gguf", 1_312_164_352,
            "044b313d29342bd3b2c77cbb64023ca0d209bd9b3247763f9d162767ef2d746a", "IndexTeam/Index-Translate-2B-GGUF", "IndexTeam/Index-Translate-2B-GGUF"));

    /// <summary>LMT-60-0.6B: less than half as large, and makes more mistakes.</summary>
    public static readonly ModelPackage LightTranslation = new(485,
        new ModelFile(LightTranslationFolder + "/LMT-60-0.6B.Q4_K_M.gguf", 484_220_000,
            "743c6cdc13294b5c470ec0e89e79d64f96ef0cab94ce1285c78da4dc0f56be5c", "mradermacher/LMT-60-0.6B-GGUF"));

    /// <summary>What is needed to understand somebody who speaks the language.</summary>
    public static ModelPackage For(string language)
    {
        var spoken = Languages.SpokenForm(language);
        return Languages.Spoken.Contains(spoken) && !Languages.Fast.Contains(spoken) ? ManyLanguages : Fast;
    }

    public string SenseVoice => At(SenseVoiceFolder + "/model.int8.onnx");
    public string Speaker => At(SpeakerFile);
    public string Translator => At(Translation.Files[0].Path);
    public string Qwen(string file) => At($"{QwenFolder}/{file}");

    /// <summary>Finds where speech starts and ends.</summary>
    public string VoiceActivity => Own("silero_vad.onnx", "silero_vad.onnx");

    /// <summary>What SenseVoice writes with. It comes with the program, so that only one file has to be downloaded.</summary>
    public string SenseVoiceTokens => Own("sensevoice-tokens.txt", SenseVoiceFolder + "/tokens.txt");

    /// <summary>
    /// A file small enough to be part of the program, which puts it next to the other models because the speech
    /// library only reads files.
    /// </summary>
    private string Own(string name, string place)
    {
        var path = At(place);
        using var stream = typeof(ModelFiles).Assembly.GetManifestResourceStream(name)!;
        var content = new byte[stream.Length];
        stream.ReadExactly(content);
        // The player's own voice and the others' may start listening at the same time.
        lock (Checked)
        {
            // A damaged one would not cause any error, it just never hears anything.
            try
            {
                if (File.Exists(path) && File.ReadAllBytes(path).AsSpan().SequenceEqual(content)) return path;
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                // Another copy of the program may be reading it at this moment, so it must never be half written.
                File.WriteAllBytes(path + ".part", content);
                File.Move(path + ".part", path, overwrite: true);
                return path;
            }
            catch (Exception e) when (Downloader.LocalProblem(e) is { } problem)
            {
                throw new UserFacingException(problem);
            }
        }
    }

    public bool Has(ModelPackage package) => package.Files.All(Has);

    private bool Has(ModelFile file) => new FileInfo(At(file.Path)) is { Exists: true } found && found.Length == file.Size;

    /// <summary>How many megabytes of <paramref name="package"/> are not on disk yet.</summary>
    public int MissingMegabytes(ModelPackage package)
    {
        var missing = package.Files.Where(file => !Has(file)).ToArray();
        if (missing.Length == 0) return 0;
        return missing.Length == package.Files.Length ? package.Megabytes : (int)Math.Ceiling(missing.Sum(file => file.Size) / 1e6);
    }

    /// <summary>Whether at least one complete file of <paramref name="model"/> is on disk.</summary>
    public bool HasAny(LocalModel model) => Tiers.AllFilesOf(model).Any(Has);

    /// <summary>Total bytes currently on disk for <paramref name="model"/>, including any partial downloads.</summary>
    public long BytesOnDisk(LocalModel model)
    {
        var total = 0L;
        foreach (var file in Tiers.AllFilesOf(model))
        {
            var path = At(file.Path);
            if (new FileInfo(path) is { Exists: true } full) total += full.Length;
            if (new FileInfo(path + ".part") is { Exists: true } partial) total += partial.Length;
        }
        return total;
    }

    public int MegabytesOnDisk(LocalModel model) => (int)Math.Ceiling(BytesOnDisk(model) / 1e6);

    /// <summary>Removes every file of <paramref name="model"/> (including all language pairs of the tiny one) and empty folders left behind.</summary>
    public void Delete(LocalModel model)
    {
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        var folders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in Tiers.AllFilesOf(model))
        {
            var path = Path.GetFullPath(At(file.Path));
            DeleteFile(path);
            DeleteFile(path + ".part");
            lock (Checked) Checked.Remove(path);
            if (Path.GetDirectoryName(path) is { } folder) folders.Add(folder);
        }
        // Written by this program beside the files of the smallest model.
        if (model == LocalModel.Tiny)
            foreach (var folder in folders) DeleteFile(Path.Combine(folder, "config.yml"));
        // Remove empty subfolders deepest-first, without touching the models folder itself.
        foreach (var start in folders.OrderByDescending(folder => folder.Length))
        {
            for (var current = start; current.Length > root.Length && current.StartsWith(root, StringComparison.OrdinalIgnoreCase);
                 current = Path.GetDirectoryName(current) ?? "")
            {
                if (!Directory.Exists(current) || Directory.EnumerateFileSystemEntries(current).Any()) break;
                Directory.Delete(current);
            }
        }

        static void DeleteFile(string path)
        {
            if (!File.Exists(path)) return;
            // The local engine may still be releasing its file handle right after being ended.
            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    File.Delete(path);
                    return;
                }
                catch (Exception e) when (attempt < 10 && e is IOException or UnauthorizedAccessException)
                {
                    Thread.Sleep(50);
                }
            }
        }
    }

    /// <summary>Files that were found to be intact, with the time they were last written.</summary>
    private static readonly Dictionary<string, DateTime> Checked = [];
    private static readonly SemaphoreSlim OneDownload = new(1, 1);

    /// <summary>Where a downloaded file is.</summary>
    public string Find(ModelFile file) => At(file.Path);

    /// <summary>
    /// Whether every file is there and exactly as published. Damaged ones are deleted, so that they can be
    /// downloaded again. Call this before loading, because the speech library ends the whole program when
    /// it meets a damaged one. It takes a moment, but only once while the program runs.
    /// </summary>
    public bool Verify(ModelPackage package)
    {
        var intact = true;
        foreach (var file in package.Files)
        {
            var path = Path.GetFullPath(At(file.Path));
            if (File.Exists(path))
            {
                var written = File.GetLastWriteTimeUtc(path);
                lock (Checked)
                    if (Checked.TryGetValue(path, out var seen) && seen == written) continue;
                using (var content = File.OpenRead(path))
                    if (content.Length == file.Size
                        && Convert.ToHexString(SHA256.HashData(content)).Equals(file.Sha256, StringComparison.OrdinalIgnoreCase))
                    {
                        lock (Checked) Checked[path] = written;
                        continue;
                    }
                File.Delete(path);
            }
            intact = false;
        }
        return intact;
    }

    /// <summary>
    /// The next file that is still missing, which a player can also fetch with a browser; null when all are there.
    /// </summary>
    public ModelFile? NextMissing(ModelPackage package) => package.Files.FirstOrDefault(file => !Has(file));

    /// <summary>A finished download of <paramref name="file"/> in <paramref name="folder"/>, whatever the browser called it.</summary>
    /// <param name="skip">Says which files were already looked at.</param>
    public static string? FindDownloaded(ModelFile file, string folder, Func<FileInfo, bool>? skip = null)
    {
        try
        {
            return new DirectoryInfo(folder).EnumerateFiles("*" + Path.GetExtension(file.Path)).FirstOrDefault(found => found.Length == file.Size && skip?.Invoke(found) != true)?.FullName;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>Copies what the player has fetched some other way, after checking that it is exactly the published file.</summary>
    /// <returns>Whether it was that file.</returns>
    public async Task<bool> TakeAsync(ModelFile file, string from, CancellationToken cancel)
    {
        var (path, copy) = (At(file.Path), At(file.Path) + ".copy");
        try
        {
            if (new FileInfo(from) is not { Exists: true } found || found.Length != file.Size) return false;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await using (var source = File.OpenRead(from))
            await using (var target = File.Create(copy)) await source.CopyToAsync(target, cancel);
            await using (var content = File.OpenRead(copy))
                if (!Convert.ToHexString(await SHA256.HashDataAsync(content, cancel)).Equals(file.Sha256, StringComparison.OrdinalIgnoreCase)) return false;
            File.Move(copy, path, overwrite: true);
            return true;
        }
        catch (Exception e) when (Downloader.LocalProblem(e) is { } problem)
        {
            throw new UserFacingException(problem);
        }
        finally
        {
            if (File.Exists(copy)) File.Delete(copy);
        }
    }

    /// <param name="progress">Receives how much is done, from 0 to 1.</param>
    /// <param name="onSite">Receives the name of the site that is asked now.</param>
    /// <param name="onWaiting">Called when another download has to finish first.</param>
    public async Task DownloadAsync(ModelPackage package, IProgress<double>? progress, CancellationToken cancel,
        IProgress<string>? onSite = null, Action? onWaiting = null)
    {
        // The same model can be asked for in two places. The second one then finds it finished.
        if (!OneDownload.Wait(0, cancel))
        {
            onWaiting?.Invoke();
            await OneDownload.WaitAsync(cancel);
        }
        try
        {
            using var downloader = new Downloader { OnSite = onSite == null ? null : onSite.Report };
            double total = package.Files.Sum(file => file.Size);
            long finished = 0;
            foreach (var file in package.Files)
            {
                if (!Has(file))
                    await downloader.FetchAsync(file.Sources, At(file.Path), file.Sha256,
                        done => progress?.Report((finished + done) / total), cancel, file.Size);
                finished += file.Size;
            }
        }
        finally
        {
            foreach (var file in package.Files) DropRest(file);
            OneDownload.Release();
        }
    }

    /// <summary>What was downloaded so far is of no use once the player has brought the whole file another way.</summary>
    private void DropRest(ModelFile file)
    {
        try
        {
            var part = At(file.Path) + ".part";
            if (File.Exists(part) && Has(file)) File.Delete(part);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // It only takes up room.
        }
    }

    private string At(string path) => Path.Combine(directory, path.Replace('/', Path.DirectorySeparatorChar));
}

public static class Region
{
    /// <summary>Goes by the clock, because many people in China use Windows in another language.</summary>
    public static bool IsMainlandChina => TimeZoneInfo.Local.Id == "China Standard Time";
}
