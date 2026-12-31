using System.Globalization;
using System.Text.RegularExpressions;

namespace VrcTranslator;

/// <summary>What a service asks for a million tokens.</summary>
/// <param name="InYuan">Whether it is in yuan instead of dollars.</param>
/// <param name="Thinks">Whether the model thinks for a moment before it answers, which has to be paid for as well.</param>
/// <param name="IsGuess">Whether nobody has looked it up, so that a rather high one stands in for it.</param>
public readonly record struct Price(double Input, double Output, bool InYuan = false, bool IsGuess = false, bool Thinks = false)
{
    public bool IsFree => Input == 0 && Output == 0;

    public double Of(double input, double output) => (input * Input + output * Output) / 1_000_000;

    /// <summary>About how many sentences one dollar or one yuan pays for, with two digits that mean something.</summary>
    public int SentencesPerUnit(UsageMode mode)
    {
        var (input, output) = UsagePlan.Of(mode).Tokens;
        const int thoughts = 150;
        var exact = 1 / Of(input, output + (Thinks ? thoughts : 0));
        var step = Math.Pow(10, Math.Floor(Math.Log10(exact)) - 1);
        return (int)(Math.Floor(exact / step) * step);
    }

    /// <summary>Tells players what a price means for them, such as "$1 大约翻 20,000 句。".</summary>
    public string InWords(UsageMode mode) => IsFree ? T("免费。")
        : T($"{(InYuan ? "¥1" : "$1")} 大约翻 {SentencesPerUnit(mode).ToString("N0", CultureInfo.InvariantCulture)} 句。");
}

/// <summary>What the models cost, read from the services' own pages on 2026-12-30.</summary>
public static class Prices
{
    /// <summary>Between the two currencies. Only roughly right, like everything that is worked out here.</summary>
    public const double YuanPerDollar = 7;

    private static readonly Price GuessInDollars = new(1, 5, IsGuess: true), GuessInYuan = new(6, 30, InYuan: true, IsGuess: true);

    private static readonly (string Service, string Models, Price Price)[] Known =
    [
        ("B 站 Index", ".", new(0, 0)),
        ("智谱", @"^glm-(4-flash|4\.7-flash$|4\.5-flash|z1-flash)", new(0, 0, true)),
        ("硅基流动", @"^(Qwen/Qwen3(\.5)?-(4|8)B|THUDM/GLM-Z1-9B-0414|tencent/Hunyuan-MT-7B)$", new(0, 0, true)),
        ("DeepSeek", "flash", new(0.3, 1.2)),
        ("豆包", "^doubao-seed-2-1-lite", new(0.8, 2.7, true)),
        ("豆包", "^doubao-seed-2-0-mini", new(0.2, 2, true)),
        ("豆包", "^doubao-seed-2-2-turbo", new(3, 15, true)),
        ("豆包", "^doubao-seed-2-1-pro", new(6, 30, true)),
        ("通义千问", @"^qwen3\.8-flash", new(0.8, 2.7, true)),
        ("通义千问", @"^qwen3\.7-flash", new(0.2, 0.8, true)),
        ("OpenRouter", ":free$", new(0, 0)),
        ("OpenRouter", @"^deepseek/deepseek-v4\.1-flash", new(0.05, 0.24)),
        ("OpenRouter", "^google/gemma-4-26b", new(0.0455, 0.221)),
        ("OpenRouter", @"^google/gemini-3\.5-flash-lite", new(0.3, 2.5)),
        ("Groq", "^openai/gpt-oss-20b", new(0.17, 0.36)),
        ("Groq", "^openai/gpt-oss-120b", new(0.33, 0.71)),
        ("Groq", "^qwen/qwen3", new(0.8, 4)),
        ("Gemini", @"^gemini-3\.5-flash-lite", new(0.3, 2.5)),
        ("Gemini", @"^gemini-3\.1-flash-lite", new(0.25, 1.5)),
        ("Gemini", @"^gemini-2\.5-flash-lite", new(0.1, 0.4)),
        ("Gemini", "^gemini-3-flash", new(0.5, 3)),
        ("Gemini", @"^gemini-(3\.[678]-flash|helium|4-hydrogen)", new(1.5, 7.5)),
        ("OpenAI", @"^gpt-6-luna", new(0.1, 0.5)),
        ("OpenAI", @"^gpt-6\.1-terra", new(1, 5)),
        ("OpenAI", @"^gpt-6\.2-sol", new(2, 10, Thinks: true)),
        ("Claude", "^claude-haiku-5-5", new(0.1, 0.5)),
        ("Claude", "^claude-sonnet-5", new(2, 10, Thinks: true)),
        ("Claude", "^claude-opus-5", new(4, 20, Thinks: true)),
        ("豆包海外版", "^seed-2-0-lite", new(0.25, 2)),
        ("豆包海外版", "^seed-2-0-mini", new(0.1, 0.4)),
        ("豆包海外版", "^dola-seed-2-1-turbo", new(0.5, 2.5)),
        ("豆包海外版", "^seed-2-0-pro", new(0.5, 3)),
    ];

    /// <summary>
    /// The price of a model, or null when there is none to speak of: on this PC and in the home network, and for a
    /// service that the player has added, as nothing is known about what it asks for.
    /// </summary>
    public static Price? Of(string baseUrl, string model) => Of(Service.Find(baseUrl), model);

    /// <summary>What a request costs right now, as DeepSeek asks for half as much while few people work.</summary>
    public static Price? Now(Service? service, string model, DateTime utc) =>
        Of(service, model) is { } price && service?.Name == "DeepSeek" && !IsWorkingTime(utc.AddHours(8))
            ? price with { Input = price.Input / 2, Output = price.Output / 2 }
            : Of(service, model);

    /// <param name="time">In Beijing. Public holidays there are not known here, and count as working days.</param>
    private static bool IsWorkingTime(DateTime time) =>
        time is { DayOfWeek: not (DayOfWeek.Saturday or DayOfWeek.Sunday), Hour: (>= 9 and < 12) or (>= 14 and < 18) };

    public static Price? Of(Service? service, string model)
    {
        if (service is null or { IsLocal: true }) return null;
        foreach (var (name, models, price) in Known)
            if (name == service.Name && Regex.IsMatch(model, models, RegexOptions.IgnoreCase))
                // The site for China asks for yuan.
                return name == "DeepSeek" && Region.IsMainlandChina ? new Price(2, 8, InYuan: true) : price;
        return service.PaysInYuan ? GuessInYuan : GuessInDollars;
    }
}
