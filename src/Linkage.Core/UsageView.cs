using System.Globalization;

namespace VrcTranslator;

/// <summary>Today's use in the way that players see it.</summary>
/// <param name="Part">How full the bar is, from 0 to 1, or null when there is nothing to compare with.</param>
/// <param name="Text">Short enough for the main page.</param>
/// <param name="IsOver">Whether translating has stopped because of the limit.</param>
public sealed record UsageView(double? Part, string Text, bool IsOver)
{
    /// <summary>From here on it should catch the eye.</summary>
    public const double Close = 0.8;

    public bool IsClose => Part >= Close;

    /// <summary>What a day may cost, in dollars and in yuan. Round numbers in both, so not exactly the same.</summary>
    public static IReadOnlyList<(double Dollars, double Yuan)> Limits { get; } = [(0.15, 1), (0.3, 2), (0.75, 5), (1.5, 10), (3, 20), (0, 0)];

    public static UsageView? Of(TranslationConfig config, UsageMeter? meter) => Of(config, config.Model, meter);

    /// <summary>Null while this PC translates by itself, as there is nothing to count.</summary>
    public static UsageView? Of(TranslationConfig config, string model, UsageMeter? meter)
    {
        if (meter == null || config.IsLocal || model.Length == 0) return null;
        var (service, today) = (Service.Find(config.BaseUrl), meter.Today);
        var count = today.Models.GetValueOrDefault($"{service?.Name ?? "-"}/{model}");
        var free = service?.FreePerDay(model) ?? 0;
        if (free > 0 && count <= free) return new UsageView(count / (double)free, T($"今天 {count} / {free} 次，免费"), false);
        if (Prices.Of(service, model) is not { IsFree: false } price)
            return new UsageView(null, service == null ? T($"今天翻了 {count} 次") : T($"今天翻了 {count} 次，免费"), false);

        var inYuan = price.InYuan;
        var (spent, limit) = (today.Money(inYuan), LimitIn(config.DailyLimit, inYuan) * (1 + today.Extra));
        if (limit <= 0) return new UsageView(null, T($"今天约 {Money(spent, inYuan)}"), false);
        return new UsageView(Math.Min(spent / limit, 1), T($"今天约 {Money(spent, inYuan)} / {Money(limit, inYuan)}"), spent >= limit);
    }

    /// <summary>
    /// Whether what is left for today should be kept for what the player says. Listening to a busy room would use it
    /// all up, and then nobody would understand the player either.
    /// </summary>
    public static bool IsKeptForPlayer(TranslationConfig config, string model, UsageMeter? meter)
    {
        if (meter == null || config.IsLocal || model.Length == 0) return false;
        var (service, today) = (Service.Find(config.BaseUrl), meter.Today);
        var (count, free) = (today.Models.GetValueOrDefault($"{service?.Name ?? "-"}/{model}"), service?.FreePerDay(model) ?? 0);
        if (Prices.Of(service, model) is not { IsFree: false } price)
            // Whoever has paid something there may use far more, and then nothing ends at that number.
            return count >= free * Close && count < free;
        if (count < free) return false;
        var limit = LimitIn(config.DailyLimit, price.InYuan) * (1 + today.Extra);
        return limit > 0 && today.Money(price.InYuan) >= limit * Close;
    }

    /// <param name="dollars">From <see cref="TranslationConfig.DailyLimit"/>; 0 for no limit.</param>
    public static double LimitIn(double dollars, bool inYuan)
    {
        if (!inYuan || dollars <= 0) return Math.Max(dollars, 0);
        foreach (var limit in Limits)
            if (Math.Abs(limit.Dollars - dollars) < 0.001) return limit.Yuan;
        return dollars * Prices.YuanPerDollar;
    }

    /// <summary>Whether what the player uses now is paid for in yuan.</summary>
    public static bool InYuan(TranslationConfig config) => Prices.Of(config.BaseUrl, config.Model) is { IsFree: false } price ? price.InYuan : Region.IsMainlandChina;

    public static string Money(double amount, bool inYuan)
    {
        var sign = inYuan ? "¥" : "$";
        if (amount is > 0 and < 0.01) return $"< {sign}0.01";
        return sign + amount.ToString(amount == Math.Floor(amount) && amount > 0 ? "0" : "0.00", CultureInfo.InvariantCulture);
    }
}
