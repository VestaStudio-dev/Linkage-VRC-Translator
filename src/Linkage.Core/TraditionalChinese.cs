using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace VrcTranslator;

/// <summary>
/// Writes what was heard the way players in Taiwan, Hong Kong and Macau do. The speech models only know simplified
/// Chinese. Windows replaces the characters one by one; where one of them stands for several, the words here decide.
/// </summary>
public static partial class TraditionalChinese
{
    private const uint ToTraditional = 0x04000000;

    /// <summary>Applied in this order, before Windows does the rest.</summary>
    private static readonly (Regex Words, char Instead)[] Ambiguous =
    [
        (Hair(), '髮'), (Noodles(), '麵'), (Behind(), '後'), (Inside(), '裡'), (Dry(), '乾'), (Doing(), '幹'), (Loose(), '鬆'),
        (Each(), '隻'), (Week(), '週'), (Wander(), '遊'), (Fight(), '鬥'), (Rush(), '衝'), (Watch(), '錶'), (Make(), '製'), (Again(), '複'),
        (Beard(), '鬍'), (Related(), '係'), (Connected(), '繫'), (Calendar(), '曆'), (Typhoon(), '颱'), (Ugly(), '醜'), (GiveUp(), '捨'),
    ];

    /// <summary>These stand for one character only in what people say to each other.</summary>
    private static readonly Dictionary<char, char> Always = new()
    {
        ['么'] = '麼', ['云'] = '雲', ['于'] = '於', ['并'] = '並', ['咸'] = '鹹', ['着'] = '著', ['净'] = '淨', ['台'] = '台',
    };

    /// <param name="language">The language that was heard, or null when nobody knows.</param>
    /// <returns>The same text for everybody who does not read traditional Chinese.</returns>
    public static string ForReader(string text, string? language) =>
        Texts.Language == Texts.Traditional && (language ?? Languages.FromLetters(text)) is "zh" or "yue" ? From(text) : text;

    public static string From(string simplified)
    {
        foreach (var (words, instead) in Ambiguous) simplified = words.Replace(simplified, instead.ToString());
        var letters = simplified.ToCharArray();
        var result = new char[letters.Length];
        // The length never changes, because it goes character by character.
        if (letters.Length == 0 || LCMapStringEx("zh-CN", ToTraditional, letters, letters.Length, result, result.Length, 0, 0, 0) != letters.Length) return simplified;
        for (var i = 0; i < result.Length; i++)
            if (Always.TryGetValue(letters[i], out var always)) result[i] = always;
        return new string(result);
    }

    [GeneratedRegex("(?<=[头理长短染剪洗金银白黑假烫秀毛])发(?!生|现|展|出|布|给|来|去|送|了|火|光|烧|呆|疯|言|动|明|表|消|信|图|誓|财|型号)|发(?=型(?!号)|色|夹|带|际|廊)")]
    private static partial Regex Hair();

    [GeneratedRegex("面(?=条|包|粉|馆|食|团)|(?<=[吃泡拉煮炒拌凉汤下便碗])面(?!前|对|子|试|积|具|部|板|膜|貌|临|向)")]
    private static partial Regex Noodles();

    [GeneratedRegex("后(?=悔|来)|(?<![皇王影])后(?!羿)")]
    private static partial Regex Behind();

    [GeneratedRegex("(?<![公英千百十万])里(?!程|斯|约|长)")]
    private static partial Regex Inside();

    [GeneratedRegex("(?<=[饼晒烘吹擦口肉萄风晾])干|(?<=[发髮服])干(?=了)|干(?=杯|一杯|了一杯|净|燥|脆|货|洗|旱|枯|粮|巴巴|了这|了那)")]
    private static partial Regex Dry();

    [GeneratedRegex("干(?=嘛|吗|什|啥|活|掉|得|过|架|部|劲|翻|你|他|她|它|不|一|大|完)|(?<=[能才骨实苦蛮])干")]
    private static partial Regex Doing();

    [GeneratedRegex("(?<=[轻放宽蓬])松|松(?=了|口|开|弛|软|手|散|懈|饼)")]
    private static partial Regex Loose();

    [GeneratedRegex("(?<=[一二两三四五六七八九十几这那哪每百千半有])只(?!是|有|要|能|会|想|好|不|剩|在|用|为|求|得|可|怕|说|看|听|玩|差|需|限|顾|管|见|知|让|给)")]
    private static partial Regex Each();

    [GeneratedRegex("周(?=末|一|二|三|四|五|六|日|天|年|期|刊|报)|(?<=[上下这每本一两三四几])周")]
    private static partial Regex Week();

    [GeneratedRegex("游(?=戏|玩|客|乐|行|览|记|轮|艇)|(?<=[旅手网页端导郊出春])游")]
    private static partial Regex Wander();

    [GeneratedRegex("斗(?=争|地主|志|嘴|舞|士|牛|殴|气|鸡)|(?<=[战打格搏决奋单争])斗")]
    private static partial Regex Fight();

    [GeneratedRegex("冲(?!洗|水|泡|凉|澡|咖|茶|印|刷|走)")]
    private static partial Regex Rush();

    [GeneratedRegex("(?<=[手钟怀秒电水])表(?!示|达|演|现|情|明|面|格)")]
    private static partial Regex Watch();

    [GeneratedRegex("制(?=作|造|成|片|品|图|冷|药)|(?<=[自定复绘特录研])制(?!度|服|定|止|力)")]
    private static partial Regex Make();

    [GeneratedRegex("复(?=杂|制|製|习|数|印|合|刻|查|赛|读)|(?<=重)复")]
    private static partial Regex Again();

    [GeneratedRegex("胡(?=子|须|渣)")]
    private static partial Regex Beard();

    [GeneratedRegex("(?<=关)系")]
    private static partial Regex Related();

    [GeneratedRegex("(?<=联)系")]
    private static partial Regex Connected();

    [GeneratedRegex("(?<=[日月农阳阴年])历")]
    private static partial Regex Calendar();

    [GeneratedRegex("台(?=风)")]
    private static partial Regex Typhoon();

    [GeneratedRegex("(?<!小)丑")]
    private static partial Regex Ugly();

    [GeneratedRegex("舍(?=不得|得|弃)")]
    private static partial Regex GiveUp();

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int LCMapStringEx(string locale, uint flags, [In] char[] text, int length, [Out] char[] result, int room, nint version, nint reserved, nint sort);
}
