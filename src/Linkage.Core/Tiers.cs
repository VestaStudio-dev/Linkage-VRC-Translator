using System.Globalization;

namespace VrcTranslator;

/// <summary>The six ways to translate.</summary>
public enum TierKind { Tiny, Light, Standard, Free, Best, Open }

/// <summary>One row in the table of ways to translate.</summary>
/// <param name="Model">The local model for this row, or null for a cloud tier.</param>
/// <param name="Download">Size to download, "不用下载" for cloud tiers, or "—" when the languages are not supported.</param>
/// <param name="Dots">Translation quality out of <see cref="MaxDots"/>.</param>
/// <param name="Quality">What to expect, or why this row cannot be chosen for the current languages.</param>
/// <param name="Available">False when the model does not know the current languages.</param>
public sealed record Tier(
    TierKind Kind,
    LocalModel? Model,
    string Name,
    string Picture,
    string Download,
    int Dots,
    string Quality,
    string Speed,
    bool HasTone,
    bool NeedsKey,
    string Cost,
    bool Available,
    bool IsDownloaded,
    bool IsInUse,
    bool IsRecommended)
{
    public const int MaxDots = 5;

    /// <summary>Whether tones change only little. The honest word keeps those who came for them from being disappointed.</summary>
    public bool HasWeakTone => Kind == TierKind.Open;

    public string ToneText => HasWeakTone ? T("有一点") : HasTone ? T("有") : T("没有");
    public string KeyText => NeedsKey ? T("要") : T("不用");

    /// <summary>Text for screen readers describing <see cref="Dots"/>.</summary>
    public string DotsLabel => T($"准确度 {Dots} 分，满分 {MaxDots} 分");

    /// <summary>Self-contained labels for the narrow card layout, where there are no column heads.</summary>
    public IReadOnlyList<string> Facts => BuildFacts();

    private IReadOnlyList<string> BuildFacts()
    {
        var facts = new List<string>(5);
        if (Available) facts.Add(Download);
        facts.Add(Speed);
        facts.Add(NeedsKey ? T("需要 key") : T("不用 key"));
        facts.Add(Cost);
        facts.Add(HasWeakTone ? T("有一点语气") : HasTone ? T("有语气和梗") : T("没有语气"));
        return facts;
    }
}

/// <summary>Pure description of the six translation tiers for the current languages, region and downloaded files.</summary>
public static class Tiers
{
    /// <summary>The three local models in table order, best first.</summary>
    public static IReadOnlyList<LocalModel> LocalOrder { get; } = [LocalModel.Standard, LocalModel.Light, LocalModel.Tiny];

    private static readonly Lazy<IReadOnlyList<ModelFile>> TinyFiles = new(() =>
        new[] { "zh", "ja", "ko" }.SelectMany(language => FirefoxModels.Between(language, "en")!.Files).ToArray());

    public static IReadOnlyList<Tier> All(AppConfig config) =>
        All(config, Region.IsMainlandChina, model => model.IsReady(config));

    public static IReadOnlyList<Tier> All(AppConfig config, bool inMainlandChina, Func<LocalModel, bool> isDownloaded)
    {
        var active = InUse(config, isDownloaded);
        var recommended = Recommended(active);
        var bestCost = inMainlandChina ? T("充几块钱用很久") : T("充几美元用很久");

        return
        [
            // The one that asks for nothing first, then from best to worst: most people take one of the first.
            Cloud(TierKind.Open, T("免费在线"), "Art/happy.png", 4, T("翻得好。你说的话会发给 B 站来翻译"), T("免费"), needsKey: false),
            Cloud(TierKind.Best, T("最好的"), "Art/key.png", 5, T("翻得最好，不限次数"), bestCost),
            Cloud(TierKind.Free, T("免费 key"), "Art/cloud.png", 4, T("更懂语气和梗"), T("每天有免费额度")),
            Local(TierKind.Standard, LocalModel.Standard, 4, T("快")),
            Local(TierKind.Light, LocalModel.Light, 2, T("很快")),
            Local(TierKind.Tiny, LocalModel.Tiny, 1, T("最快")),
        ];

        Tier Local(TierKind kind, LocalModel model, int dots, string speed)
        {
            var package = model.Package(config);
            var runs = model != LocalModel.Tiny || FirefoxEngine.RunsHere;
            var available = package != null && runs;
            var downloaded = available && isDownloaded(model);
            return new Tier(
                kind, model, NameOf(model), "Art/parcel.png",
                available ? FormatSize(package!.Megabytes) : "—",
                dots, available ? QualityOf(model) : runs ? T("只会中、英、日、韩") : T("这台电脑的处理器跑不了"), speed,
                HasTone: false, NeedsKey: false, T("免费"),
                available, downloaded, IsInUse: active == kind, IsRecommended: recommended == kind);
        }

        Tier Cloud(TierKind kind, string name, string picture, int dots, string quality, string cost, bool needsKey = true) => new(
            kind, Model: null, name, picture, T("不用下载"), dots, quality, T("看网络"),
            HasTone: true, NeedsKey: needsKey, cost,
            Available: true, IsDownloaded: false, IsInUse: active == kind, IsRecommended: recommended == kind);
    }

    /// <summary>
    /// Whether the player has yet to choose what translates. The settings themselves tell, so it does not matter
    /// on which page the choice is made, and the question comes again when the program was closed before it.
    /// </summary>
    public static bool IsUndecided(AppConfig config) =>
        config.Translation is { Model.Length: 0 } now && Service.Find(now.BaseUrl) != null && now.ResolveApiKey().Length == 0 &&
        // Somebody who has used another service before is only on the way to a model.
        now.Saved.All(other => other.Value.ProtectedKey.Length == 0 && (other.Value.Model.Length == 0 || Service.Find(other.Key) is { NeedsKey: true }));

    /// <summary>Which tier is currently active and ready, or null when none of the six is.</summary>
    public static TierKind? InUse(AppConfig config, Func<LocalModel, bool> isDownloaded)
    {
        if (IsUndecided(config) || config.Translation.FindMissing() != null) return null;
        var service = Service.Find(config.Translation.BaseUrl);
        if (service == Service.BuiltIn)
        {
            var model = LocalModel.Find(config.Translation.Model);
            if (model == null || model.Package(config) == null || !isDownloaded(model)) return null;
            return KindOf(model);
        }
        if (service is not { IsLocal: false }) return null;
        return service.IsOpen ? TierKind.Open : service.IsPaid ? TierKind.Best : TierKind.Free;
    }

    /// <summary>
    /// Which tier to highlight as recommended, or null when the player is already online. Whoever is new gets going with
    /// one click: no key, no account and no download.
    /// </summary>
    public static TierKind? Recommended(TierKind? active) =>
        active is TierKind.Open or TierKind.Best or TierKind.Free ? null : TierKind.Open;

    public static TierKind KindOf(LocalModel model) =>
        model == LocalModel.Tiny ? TierKind.Tiny : model == LocalModel.Light ? TierKind.Light : TierKind.Standard;

    public static string NameOf(LocalModel model) =>
        model == LocalModel.Tiny ? T("超轻量") : model == LocalModel.Light ? T("轻量") : T("标准");

    // Measured with 89 sentences from VRChat, graded blindly: 41, 33 and 3 of them came out wrong.
    public static string QualityOf(LocalModel model) =>
        model == LocalModel.Tiny ? T("勉强懂个大意，将近一半会翻错")
        : model == LocalModel.Light ? T("能懂大意，大约三句错一句")
        : T("日常聊天大多翻得对");

    public static string FormatSize(int megabytes) => megabytes >= 1000
        ? string.Create(CultureInfo.InvariantCulture, $"{megabytes / 1000.0:0.0} GB")
        : string.Create(CultureInfo.InvariantCulture, $"{megabytes} MB");

    /// <summary>The language name(s) that <paramref name="model"/> does not know, or null when it knows both.</summary>
    public static string? UnsupportedLanguage(LocalModel model, string from, string to)
    {
        if (model.Package(from, to) != null) return null;
        var missing = new List<string>(2);
        if (FirefoxModels.Way(from, "en") == null) missing.Add(Languages.Name(from));
        if (to != from && FirefoxModels.Way(to, "en") == null) missing.Add(Languages.WrittenName(to));
        return missing.Count > 0 ? string.Join(T("、"), missing) : Languages.WrittenName(to);
    }

    public static string? UnsupportedLanguage(AppConfig config) =>
        LocalModel.InUse(config) is { } model ? UnsupportedLanguage(model, config.From, config.To) : null;

    /// <summary>Every model file that belongs to <paramref name="model"/>, across all language pairs for the tiny one.</summary>
    public static IReadOnlyList<ModelFile> AllFilesOf(LocalModel model) =>
        model == LocalModel.Tiny ? TinyFiles.Value : model == LocalModel.Light ? ModelFiles.LightTranslation.Files : ModelFiles.Translation.Files;
}
