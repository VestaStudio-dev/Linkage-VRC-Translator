namespace VrcTranslator;

/// <summary>A translation model for those who want no cloud service, small enough for the processor.</summary>
/// <param name="Name">What the settings call it.</param>
/// <param name="MemoryGb">How much memory it takes while translating.</param>
public sealed record LocalModel(string Name, double MemoryGb)
{
    /// <summary>Firefox' own, inside this program. Good enough to get the gist.</summary>
    public static readonly LocalModel Tiny = new("firefox-translations", 0.6);

    /// <summary>LMT-60, in the engine.</summary>
    public static readonly LocalModel Light = new("lmt-60-0.6b", 1.2);

    /// <summary>Index-Translate, in the engine. The best of them, and the usual one.</summary>
    public static readonly LocalModel Standard = new("index-translate-2b", 1.4);

    /// <summary>Best first.</summary>
    public static IReadOnlyList<LocalModel> All { get; } = [Standard, Light, Tiny];

    public static LocalModel? Find(string name) => All.FirstOrDefault(model => model.Name == name);

    /// <summary>The one these settings use, if they use one at all.</summary>
    public static LocalModel? InUse(AppConfig config) =>
        Service.Find(config.Translation.BaseUrl) == Service.BuiltIn ? Find(config.Translation.Model) : null;

    /// <summary>What to download for the two languages, or null when the model does not know one of them.</summary>
    public ModelPackage? Package(string from, string to) =>
        this == Tiny ? FirefoxModels.Between(from, to) : this == Light ? ModelFiles.LightTranslation : ModelFiles.Translation;

    public ModelPackage? Package(AppConfig config) => Package(config.From, config.To);

    /// <summary>Whether it could translate right now.</summary>
    public bool IsReady(AppConfig config) => Package(config) is { } package && new ModelFiles(config.Speech.ModelDir).Has(package);
}
