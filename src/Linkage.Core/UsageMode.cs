namespace VrcTranslator;

/// <summary>How much an online service may be used for each sentence.</summary>
public enum UsageMode { Save, Normal, Best }

/// <summary>What the modes send along with a sentence, and what players read about them.</summary>
/// <param name="Turns">Earlier sentences at most, which tell who and what is being talked about.</param>
/// <param name="AllWords">Whether every word of the glossary goes along, or only the player's own and those in the sentence.</param>
/// <param name="IsFull">Whether the instructions come in full, with examples for the tone, or only what matters most. In blind comparisons the short ones came out slightly clumsier.</param>
/// <param name="AsksEarly">Whether a sentence is translated at a short pause, in case it is already over.</param>
/// <param name="Tokens">What a sentence takes on average: what is sent, with some of it sent twice, and the answer.</param>
public sealed record UsagePlan(UsageMode Mode, string Name, string About, int Turns, bool AllWords, bool IsFull, bool AsksEarly, (int Input, int Output) Tokens)
{
    public static IReadOnlyList<UsagePlan> All { get; } =
    [
        new(UsageMode.Save, "省着用", "最省。每句只带上一句话，偶尔会认错“他”是谁。", 1, false, false, false, (260, 22)),
        new(UsageMode.Normal, "刚刚好", "推荐。带上前面三句话，翻得准，也不多花。", 3, false, true, true, (460, 26)),
        new(UsageMode.Best, "效果最好", "带上更多前面的话和整本词典，反应也最快。大约多花一倍。", int.MaxValue, true, true, true, (850, 32)),
    ];

    public static UsagePlan Of(UsageMode mode) => All.First(plan => plan.Mode == mode);

    /// <summary>Where nothing has to be paid and no key is counted, there is nothing to save either.</summary>
    public static UsagePlan Of(TranslationConfig config) => Of(HasModes(config) ? config.Usage : UsageMode.Normal);

    /// <summary>Whether it makes a difference to the player which one is chosen.</summary>
    public static bool HasModes(TranslationConfig config) => !config.IsLocal && Service.Find(config.BaseUrl) is not { IsOpen: true };

    /// <summary>
    /// How often a sentence may be translated ahead of time, when a short pause looks like its end. Those who go on
    /// talking have used that request for nothing.
    /// </summary>
    public static int GuessesPerSentence(TranslationConfig config)
    {
        if (config.IsLocal) return int.MaxValue;
        if (!Of(config).AsksEarly) return 0;
        // With only so many requests a day, each one is worth more than the quarter of a second that this saves.
        var isCounted = Service.Find(config.BaseUrl) is { } service && (service.CountsRequests || service.FreePerDay(config.Model) > 0);
        return isCounted && config.Usage != UsageMode.Best ? 0 : 1;
    }
}
