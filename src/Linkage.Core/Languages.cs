namespace VrcTranslator;

public static class Languages
{
    /// <summary>Stands for whatever language is heard.</summary>
    public const string Any = "auto";

    /// <summary>Spoken languages that the small, very fast speech model understands.</summary>
    public static readonly string[] Fast = ["zh", "yue", "en", "ja", "ko"];

    /// <summary>All languages that can be spoken; those that are not fast need a larger model.</summary>
    public static readonly string[] Spoken =
    [
        .. Fast, "es", "fr", "de", "pt", "ru", "it", "hi", "ar", "id", "vi", "th", "tr", "pl", "nl", "fa", "fil", "ms", "sv",
    ];

    /// <summary>
    /// Everything to choose from: the languages with the most speakers in the world and those common in VRChat,
    /// with the ones players of this program use most at the top.
    /// </summary>
    private static readonly (string Code, string English, string Chinese)[] All =
    [
        ("zh", "Simplified Chinese", "中文"),
        ("en", "English", "英语"),
        ("ja", "Japanese", "日语"),
        ("ko", "Korean", "韩语"),
        ("yue", "Cantonese", "粤语"),
        ("zh-tw", "Traditional Chinese (Taiwan)", "繁体中文"),
        ("es", "Spanish", "西班牙语"),
        ("fr", "French", "法语"),
        ("de", "German", "德语"),
        ("pt", "Portuguese", "葡萄牙语"),
        ("ru", "Russian", "俄语"),
        ("it", "Italian", "意大利语"),
        ("hi", "Hindi", "印地语"),
        ("ar", "Arabic", "阿拉伯语"),
        ("bn", "Bengali", "孟加拉语"),
        ("ur", "Urdu", "乌尔都语"),
        ("id", "Indonesian", "印尼语"),
        ("vi", "Vietnamese", "越南语"),
        ("th", "Thai", "泰语"),
        ("tr", "Turkish", "土耳其语"),
        ("pl", "Polish", "波兰语"),
        ("nl", "Dutch", "荷兰语"),
        ("fa", "Persian", "波斯语"),
        ("fil", "Filipino", "菲律宾语"),
        ("ms", "Malay", "马来语"),
        ("mr", "Marathi", "马拉地语"),
        ("te", "Telugu", "泰卢固语"),
        ("ta", "Tamil", "泰米尔语"),
        ("sw", "Swahili", "斯瓦希里语"),
        ("uk", "Ukrainian", "乌克兰语"),
        ("sv", "Swedish", "瑞典语"),
    ];

    private static readonly Dictionary<string, string> Names = All.ToDictionary(l => l.Code, l => l.English, StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, string> ChineseNames = All.ToDictionary(l => l.Code, l => l.Chinese, StringComparer.OrdinalIgnoreCase);

    /// <summary>Traditional Chinese is a way of writing; it is spoken like any other Mandarin.</summary>
    public static string SpokenForm(string language) => language == "zh-tw" ? "zh" : language;

    /// <param name="culture">Name of a language as Windows has it, such as "es-MX".</param>
    /// <returns>English for a language that the speech models do not know.</returns>
    public static string SpokenIn(string culture)
    {
        var parts = culture.Split('-');
        // Windows in Hong Kong and Macau is in Chinese, but people there speak Cantonese.
        if (parts[0] == "zh") return parts.Any(part => part is "HK" or "MO") ? "yue" : "zh";
        return Spoken.Contains(parts[0]) ? parts[0] : "en";
    }

    public static IEnumerable<string> Targets => All.Select(language => language.Code);

    /// <summary>What the player calls the language.</summary>
    public static string Name(string code) => T(ChineseNames.GetValueOrDefault(code, code));

    /// <summary>What it is called in Chinese, whatever the player reads.</summary>
    public static string ChineseName(string code) => code == "zh" ? "简体中文" : ChineseNames.GetValueOrDefault(code, code);

    public static bool IsKnown(string code) => Names.ContainsKey(code);

    /// <summary>The same for a language to translate into, as Chinese is written in two ways.</summary>
    public static string WrittenName(string code) => code == "zh" ? T("简体中文") : Name(code);

    /// <summary>How a player who speaks the language wants to read it.</summary>
    public static string WrittenForm(string spoken) => spoken == "zh" && Texts.Language == Texts.Traditional ? "zh-tw" : spoken;

    /// <summary>A typical VRChat sentence in each spoken language, for trying out a translation service.</summary>
    public static string Sample(string code) => code switch
    {
        "ja" => "そのアバターかわいい！どこで買ったの？",
        "ko" => "그 아바타 너무 귀엽다! 어디서 샀어?",
        "yue" => "你个模型好得意呀，喺边度买㗎？",
        "zh" => "你这个模型好可爱，哪里买的？",
        "zh-tw" => "你這個模型好可愛，哪裡買的？",
        "es" => "¡Qué lindo tu avatar! ¿Dónde lo conseguiste?",
        "fr" => "Ton avatar est trop mignon ! Tu l'as trouvé où ?",
        "de" => "Dein Avatar ist so süß! Wo hast du den her?",
        "pt" => "Seu avatar é muito fofo! Onde você conseguiu?",
        "ru" => "Какой милый аватар! Где ты его взял?",
        // Good enough for the rest: this only checks that the service answers, and how fast.
        _ => "Your avatar is so cute! Where did you get it?",
    };

    /// <summary>Models follow a language's name more reliably than its code; unknown values pass through.</summary>
    public static string EnglishName(string code) => Names.GetValueOrDefault(code, code);

    /// <summary>
    /// Tells Chinese, Japanese, Korean or Latin-script text from its letters alone, or null when the letters are
    /// none of those (or Latin when <paramref name="assumeEnglish"/> is false, because Latin can be many languages).
    /// </summary>
    public static string? FromLetters(string text, bool assumeEnglish = true)
    {
        var (hasKana, hasHangul, hasHan, hasLatin, hasOther) = (false, false, false, false, false);
        foreach (var c in text)
        {
            if (IsKana(c)) hasKana = true;
            else if (IsHangul(c)) hasHangul = true;
            else if (IsHan(c)) hasHan = true;
            else if (IsLatinLetter(c)) hasLatin = true;
            else if (char.IsLetter(c)) hasOther = true;
        }
        if (hasKana) return "ja";
        if (hasHangul) return "ko";
        if (hasHan) return "zh";
        return hasLatin && !hasOther && assumeEnglish ? "en" : null;
    }

    // Excludes U+30FB (middle dot) and U+30FC (prolonged sound mark) because Chinese also uses the middle dot in names.
    private static bool IsKana(char c) =>
        c is (>= '\u3041' and <= '\u309F') or (>= '\u30A1' and <= '\u30FA') or (>= '\u30FD' and <= '\u30FF') or (>= '\uFF66' and <= '\uFF9D');

    private static bool IsHangul(char c) =>
        c is (>= '가' and <= '힣') or (>= 'ㄱ' and <= 'ㅎ') or (>= 'ㅏ' and <= 'ㅣ') or (>= '\u1100' and <= '\u11FF');

    private static bool IsHan(char c) => c is (>= '\u3400' and <= '\u9FFF') or (>= '\uF900' and <= '\uFAFF');

    private static bool IsLatinLetter(char c) =>
        char.IsLetter(c) && c is < '\u0250' or (>= '\u1E00' and <= '\u1EFF') or (>= 'Ａ' and <= 'Ｚ') or (>= 'ａ' and <= 'ｚ');
}
