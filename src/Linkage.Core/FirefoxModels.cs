namespace VrcTranslator;

/// <summary>
/// The small models with which Firefox translates web pages, one for each direction. They are fast and light, but
/// were made for articles and not for chatting. Everything that is not English goes through English.
/// </summary>
public static class FirefoxModels
{
    public const string Folder = "firefox-translations";

    /// <summary>As Mozilla publishes them, looked up on 2026-12-30.</summary>
    private static readonly Dictionary<string, ModelFile[]> Directions = new()
    {
        ["zh-en"] =
        [
            Part("zhen/lex.50.50.zhen.s2t.bin", 9_220_016, "cdcad3592dc2bc4676c34c4d37203f7649ee989195cf083cbb60f1ea011f976b", "645c720c-6920-470d-9bb7-3f9a6b0a9cae.bin"),
            Part("zhen/model.zhen.intgemm.alphas.bin", 59_504_955, "3535442962ec8f4a553cc19b206befcac689ee9cddaea44fa91e21527fc30ac2", "052699bf-6f88-4c74-bb14-e49a943b4f59.bin"),
            Part("zhen/vocab.zhen.spm", 1_359_697, "dff594318ab7d8b7b60b844ab98ebe6b932ae8045fab15235404c787715965b3", "88a4925d-ff4a-4c76-8813-95e2ac600b14.spm"),
        ],
        ["en-zh"] =
        [
            Part("enzh/lex.50.50.enzh.s2t.bin", 6_506_248, "4a5e5827788060f1d718a8132b69440929387514a045796e9b77f935db68c055", "da8fccc0-31df-4665-9703-96d36606e019.bin"),
            Part("enzh/model.enzh.intgemm.alphas.bin", 43_849_787, "4e5accc141373565ddc8fa1565bceaa8d0c3482a82cab8131c719ebcc6c2157c", "a7ff7d5e-e67e-406c-a34b-a7edea35b10e.bin"),
            Part("enzh/srcvocab.enzh.spm", 806_952, "bd9b65504acc6d9726dd281f7defc2adb7c2c22d0688fe2f84697de25197c8c5", "ea98c52c-58dc-45d5-af23-38f2b029d020.spm"),
            Part("enzh/trgvocab.enzh.spm", 772_004, "aded6993c36e440284d11cec3f6b8aef9c0e43188a772d80be342a713adf223d", "bddbda68-d4d2-4317-a0a1-119caa47525e.spm"),
        ],
        ["ja-en"] =
        [
            Part("jaen/lex.50.50.jaen.s2t.bin", 9_346_816, "8f858a72fcbaa476c582577b04d6f5f89d645d2335b0b4a794c2706d4b1f75ff", "3531750e-147d-444f-b75f-dd077904aaa8.bin"),
            Part("jaen/model.jaen.intgemm.alphas.bin", 59_504_955, "a9bf800679bba570520e1161d7b4fbfcb957add32ca35812134add85689752ad", "48d2ba29-c156-44b6-be26-d7ae1192a01b.bin"),
            Part("jaen/vocab.jaen.spm", 1_443_222, "5cb217758bae05877bb3f0c2f612e4e7c1e4cb03c10db11f4a47098d7ae62919", "ca178452-791a-489e-ba83-b90b9bfe6665.spm"),
        ],
        ["en-ja"] =
        [
            Part("enja/lex.50.50.enja.s2t.bin", 4_128_360, "edfb7eb47b98a2689b804ab3614c31b24f1257aa54b1154da3d85e1ae8152d9f", "87258444-8fac-4d3c-a175-9275e9d10ffa.bin"),
            Part("enja/model.enja.intgemm.alphas.bin", 43_849_787, "59ae659f9bb63e4f81f474fe3c03d3f4499434b5f9e779fab7c12a45f31fd562", "4e19636e-4644-4072-8a05-9ef695d4a3ae.bin"),
            Part("enja/srcvocab.enja.spm", 796_275, "970c98d174fc01e0339fbabbf45af36a4be3f26f819ec1a5ea1189f71e091889", "cdea5422-fe0d-4941-a653-ca090423e8f8.spm"),
            Part("enja/trgvocab.enja.spm", 827_144, "3b3d9f8f3a034d98d0a476f1794fa79c01e4e98a967ceb6777a66ba2d03ec1e1", "5c1a663f-5736-4100-b681-c6737fe79cb5.spm"),
        ],
        ["ko-en"] =
        [
            Part("koen/lex.50.50.koen.s2t.bin", 8_617_080, "471cd980c4ba08c240246f9361f64eb5d627848a135b5731d665f9efaa1e26ae", "9256bedc-fb5d-4a9c-8a20-476fc246a7cb.bin"),
            Part("koen/model.koen.intgemm.alphas.bin", 59_504_955, "1c902d6f7a8d7e3efe6ff4f7d4960a369957bca4ce2ce4a6e8572c231d525090", "df186f1f-866e-4a67-af59-6470c3677938.bin"),
            Part("koen/vocab.koen.spm", 1_410_063, "1c72b740ab793cdc3a8f16913dd6b4e806c77421077dd2d85edeb7be38418598", "b82773e2-0043-4160-86de-310155d111fb.spm"),
        ],
        ["en-ko"] =
        [
            Part("enko/lex.50.50.enko.s2t.bin", 6_676_356, "7734265822ce315c72334ad538e698ab3900ab8e8f04bd43768d0aecad6b6df7", "f8a94a6b-264c-4c06-8016-2b57364fbd90.bin"),
            Part("enko/model.enko.intgemm.alphas.bin", 59_504_955, "1c310a79b61b8824b2eb26b045db043d92722f3e66ea06998f7c89f48da9f6bc", "4041be52-9e75-41f1-9d4f-04801f112553.bin"),
            Part("enko/vocab.enko.spm", 1_406_926, "709bf0e425345e0e92ce41ed84348a1296a2107c92bdb6624404450ffecbd1f9", "2143a895-2f68-4f00-8ebc-40c9563f304d.spm"),
        ],
    };

    private static ModelFile Part(string path, long size, string sha256, string id) =>
        new($"{Folder}/{path}", size, sha256, "seungduk/bergamot-translation-models",
            Elsewhere: "https://firefox-settings-attachments.cdn.mozilla.net/main-workspace/translations-models/" + id)
        {
            // The copy on Hugging Face has the same folders, and unlike Mozilla's server a mirror in mainland China.
            Name = "main-workspace/translations-models/" + id,
            IsOriginalElsewhere = true,
        };

    /// <summary>The steps from one language to the other, such as "ja-en" and "en-zh", or null when there is no way.</summary>
    /// <param name="from">Must be known; text in whatever language has to be looked at first.</param>
    public static IReadOnlyList<string>? Way(string from, string to)
    {
        (from, to) = (Base(from), Base(to));
        if (from == to) return [];
        string[] steps = from == "en" || to == "en" ? [$"{from}-{to}"] : [$"{from}-en", $"en-{to}"];
        return steps.All(Directions.ContainsKey) ? steps : null;
    }

    /// <summary>Whether these models know the language at all.</summary>
    public static bool Supports(string language) => Way(language, "en") != null;

    /// <summary>Whether the language uses the Chinese models (Simplified, Traditional or Cantonese).</summary>
    public static bool IsChinese(string language) => Base(language) == "zh";

    /// <summary>Chinese is written in two ways, but there is only one model for it.</summary>
    private static string Base(string language) => language.ToLowerInvariant() is "zh-tw" or "yue" ? "zh" : language.ToLowerInvariant();

    /// <summary>The files for one direction step, such as "zh-en", or null when there is no such step.</summary>
    public static ModelPackage? Step(string direction) =>
        Directions.TryGetValue(direction, out var files)
            ? new ModelPackage((int)Math.Ceiling(files.Sum(file => file.Size) / 1e6), files)
            : null;

    /// <summary>The configuration file Bergamot expects next to the model files of one direction.</summary>
    public static string Config(string direction)
    {
        var files = Directions[direction].Select(file => Path.GetFileName(file.Path)).ToArray();
        var model = files.Single(name => name.StartsWith("model.", StringComparison.Ordinal));
        var lex = files.Single(name => name.StartsWith("lex.", StringComparison.Ordinal));
        var sourceVocab = files.FirstOrDefault(name => name.StartsWith("srcvocab.", StringComparison.Ordinal))
            ?? files.Single(name => name.StartsWith("vocab.", StringComparison.Ordinal));
        var targetVocab = files.FirstOrDefault(name => name.StartsWith("trgvocab.", StringComparison.Ordinal))
            ?? sourceVocab;
        return $"""
            relative-paths: true
            models:
            - {model}
            vocabs:
            - {sourceVocab}
            - {targetVocab}
            shortlist:
            - {lex}
            - false
            beam-size: 1
            normalize: 1.0
            word-penalty: 0
            max-length-break: 128
            mini-batch-words: 1024
            workspace: 128
            max-length-factor: 2.0
            skip-cost: true
            cpu-threads: 0
            quiet: true
            quiet-translation: true
            gemm-precision: int8shiftAlphaAll
            """.ReplaceLineEndings("\n") + "\n";
    }

    /// <summary>Everything for talking and listening between two languages, or null when they do not know one of them.</summary>
    public static ModelPackage? Between(string one, string other)
    {
        if (Way(one, other) is not { } there || Way(other, one) is not { } back) return null;
        var files = there.Concat(back).Distinct().SelectMany(step => Directions[step]).ToArray();
        return new ModelPackage((int)Math.Ceiling(files.Sum(file => file.Size) / 1e6), files);
    }
}
