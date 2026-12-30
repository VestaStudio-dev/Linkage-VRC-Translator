namespace VrcTranslator;

/// <summary>A download with one or more voices in it, for one or more languages.</summary>
public sealed record VoiceModel(ModelPackage Package, IReadOnlyList<string> Languages);

/// <summary>A voice that sounds like a person. It runs on this PC, from a model that is downloaded separately.</summary>
/// <param name="Id">What the settings file remembers. It ends in F or M, for a woman's or a man's voice, and a number.</param>
/// <param name="Speaker">Number of the voice inside its model.</param>
public sealed record NaturalVoice(string Id, VoiceModel Model, int Speaker = 0)
{
    public string Name => Id[^2] == 'F' ? T($"自然女声 {Id[^1]}") : T($"自然男声 {Id[^1]}");

    public bool Speaks(string language) => Model.Languages.Contains(language);
}

public static class NaturalVoices
{
    private const string SupertonicFolder = "sherpa-onnx-supertonic-3-tts-int8-2026-05-11";
    private const string SupertonicRepository = "csukuangfj2/" + SupertonicFolder;
    private const string SupertonicModelScope = "bujidc/" + SupertonicFolder;

    /// <summary>
    /// Supertonic 3: one model for 31 languages, which reads letters directly. The usual small models for a single
    /// language need a dictionary of sounds, and stay silent at names and slang that are not in it.
    /// Chinese is not among them. MeloTTS speaks it, but its small version (61 MB) needs 1.7 seconds for one second
    /// of sound even on a Ryzen 9 9950X, and the full one (177 MB) takes 1.4 GB of memory, so Windows' voices read Chinese.
    /// </summary>
    public static readonly VoiceModel ManyLanguages = new(new(145,
            Supertonic("tts.json", 8_253, "42078d3aef1cd43ab43021f3c54f47d2d75ceb4e75f627f118890128b06a0d09"),
            Supertonic("unicode_indexer.bin", 262_144, "8402ca48e5189a8950138580b0fff64db6f072f24ac07cd54ba8b2fbb9883b30"),
            Supertonic("voice.bin", 517_168, "67d5209b0ee8ce6c74105ffbe12fe6a7628aea3b4ba2fcb308a4a67938a93ce8"),
            Supertonic("duration_predictor.int8.onnx", 3_700_147, "c3eb91414d5ff8a7a239b7fe9e34e7e2bf8a8140d8375ffb14718b1c639325db"),
            Supertonic("vocoder.int8.onnx", 25_991_073, "e923d60f53f95eb1ce235f1dc33ec56d9c057823c96fa6f8acf98f32b0da6152"),
            Supertonic("text_encoder.int8.onnx", 36_416_150, "c7befd5ea8c3119769e8a6c1486c4edc6a3bc8365c67621c881bbb774b9902ff"),
            Supertonic("vector_estimator.int8.onnx", 78_400_833, "20cd86fa5c6effedfda0e7cffe5b0569ca401c440a0c3a1d72bf39286c0db3fd")),
    [
        "en", "ja", "ko", "es", "fr", "de", "pt", "ru", "it", "hi", "ar", "id", "vi", "tr", "pl", "nl", "uk", "sv",
        "bg", "cs", "da", "el", "et", "fi", "hr", "hu", "lt", "lv", "ro", "sk", "sl",
    ]);

    /// <summary>In Supertonic's file the women's voices come first, F1 to F5, and then the men's, M1 to M5.</summary>
    public static readonly IReadOnlyList<NaturalVoice> All =
    [
        .. Enumerable.Range(1, 5).Select(i => new NaturalVoice($"supertonic-3:F{i}", ManyLanguages, i - 1)),
        .. Enumerable.Range(1, 5).Select(i => new NaturalVoice($"supertonic-3:M{i}", ManyLanguages, i + 4)),
    ];

    public static NaturalVoice? Find(string id) => All.FirstOrDefault(voice => voice.Id == id);

    /// <summary>What has to be downloaded to hear a natural voice in a language, or null when there is none.</summary>
    public static VoiceModel? ModelFor(string language) => All.FirstOrDefault(voice => voice.Speaks(language))?.Model;

    /// <summary>The natural voice to read with, or null to use one of Windows' own.</summary>
    /// <param name="name">What was chosen in the settings: the id of a natural voice, the name of one of Windows', or nothing.</param>
    public static NaturalVoice? Pick(string name, string language, ModelFiles models)
    {
        var chosen = Find(name);
        // Even when it is missing, so that the player hears about it.
        if (chosen?.Speaks(language) == true) return chosen;
        if (chosen == null && name.Length > 0) return null;
        return All.FirstOrDefault(voice => voice.Speaks(language) && models.Has(voice.Model.Package));
    }

    private static ModelFile Supertonic(string name, long size, string sha256) =>
        new($"{SupertonicFolder}/{name}", size, sha256, SupertonicRepository, SupertonicModelScope);
}
