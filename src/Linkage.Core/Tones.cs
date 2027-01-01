namespace VrcTranslator;

/// <summary>A way of speaking the player can choose, acted out by the translation.</summary>
/// <param name="Style">What the model is told; empty leaves the tone as spoken.</param>
/// <param name="Examples">The same three sentences for every tone. Small models follow examples, not adjectives.</param>
/// <param name="Emoji">
/// Text faces and symbols that suit the tone, for decorating the chatbox. Without East Asian letters and symbols: see
/// <see cref="ChatboxFrame.KeepFacesWhole"/>.
/// </param>
public sealed record Tone(string Id, string Name, string Style, string[] Examples, string[] Emoji)
{
    private static readonly string[] Plain = ["What's your name?", "I don't want to go.", "I'm eating."];

    /// <summary>The style for models that were trained on Chinese instructions.</summary>
    public string InChinese { get; init; } = "";

    public static readonly Tone Natural = new("natural", "原本语气", "", [], []);

    public static readonly IReadOnlyList<Tone> All =
    [
        Natural,
        new("cute", "可爱", "cute and sweet: soft, playful and a little shy",
            ["Umm, what's your name~?", "Nooo, I don't wanna go~", "I'm having a little snack, hehe~"],
            ["(>ω<)", "(•ω•)", "♡", "(≧ω≦)"]) { InChinese = "可爱、俏皮、爱撒娇" },
        new("flirty", "撩人", "flirty: teasing, smooth and confident, never crude or explicit",
            ["So, what do I call you, gorgeous?", "Mm, I'd rather stay right here, babe.", "Just having a bite, wish you were here."],
            ["♡", "(¬‿¬)", "~♡", "(•ω<)"]) { InChinese = "撩人、暧昧、爱逗人" },
        new("happy", "开心", "thrilled and full of energy",
            ["Hey hey! What's your name?!", "No way, I'm not going!", "Yay, I'm eating!"],
            ["\\(^o^)/", "☆", "(≧▽≦)", "♪"]) { InChinese = "特别开心、有活力" },
        new("angry", "生气", "annoyed and out of patience, without slurs or threats",
            ["Okay, what IS your name?", "Ugh, I'm not going. Period.", "I'm EATING, okay?"],
            ["(`Д´)", "(¬_¬)", "(`ε´)"]) { InChinese = "生气、不耐烦" },
        new("sad", "沮丧", "down and tired, trailing off",
            ["So... what's your name?", "I just... don't wanna go...", "I'm eating, I guess..."],
            ["(´•ω•`)", "(T_T)", "(;_;)"]) { InChinese = "沮丧、没精神" },
    ];

    public static Tone Find(string id) => All.FirstOrDefault(tone => tone.Id == id) ?? Natural;

    /// <summary>Whether the chosen translation service can act out tones.</summary>
    public static bool Supported(AppConfig config) => Service.Find(config.Translation.BaseUrl) != Service.BuiltIn;

    /// <summary>The tone in effect. With the built-in model or without translating, tones have no effect while the player's choice stays saved.</summary>
    public static Tone InUse(AppConfig config) => Supported(config) && !config.OnlySubtitles ? Find(config.Tone) : Natural;

    public string PickEmoji() => Emoji.Length == 0 ? "" : Emoji[Random.Shared.Next(Emoji.Length)];

    /// <summary>
    /// For the large Index-Translate. It only does so a little: a "~" or an exclamation mark here, a softer ending there.
    /// </summary>
    public string InstructionsInChinese => Style.Length == 0 ? "" : $"译文的语气要让人一听就觉得说话的人{InChinese}，但是意思不变，问句还是问句。语气的例子：" +
        string.Join('；', Plain.Zip(Examples, (plain, toned) => $"{plain} -> {toned}"));

    /// <summary>Without the examples, which are most of it.</summary>
    public string ShortInstructions => Style.Length == 0 ? "" : $"\n- The speaker wants to sound {Style}. Choose words that sound that way, without changing the meaning.";

    public string Instructions => Style.Length == 0 ? "" : $"""


        The speaker wants to sound {Style}. Translate the meaning first, then choose words that sound that way. Who does what, and whether it is a question, must not change. The same sentences in plain English and in this tone:
        {string.Join('\n', Plain.Zip(Examples, (plain, toned) => $"- {plain} => {toned}"))}
        """;
}
