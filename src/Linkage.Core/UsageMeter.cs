using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace VrcTranslator;

/// <summary>What was used on one day. Only numbers and names of models, never what was said.</summary>
public sealed class UsageDay
{
    public double Dollars { get; set; }
    public double Yuan { get; set; }
    public long Tokens { get; set; }

    /// <summary>How often a service was asked.</summary>
    public int Requests { get; set; }

    /// <summary>How many of <see cref="Requests"/> were for what other players said.</summary>
    public int ForOthers { get; set; }

    /// <summary>How often the player allowed the daily limit once more.</summary>
    public int Extra { get; set; }

    /// <summary>Requests by service and model, as free offers are counted that way.</summary>
    public Dictionary<string, int> Models { get; set; } = new();

    /// <summary>Everything in one currency.</summary>
    public double Money(bool inYuan) => inYuan ? Yuan + Dollars * Prices.YuanPerDollar : Dollars + Yuan / Prices.YuanPerDollar;
}

/// <summary>
/// Counts what online services were asked today and about what it costs, so that nobody is surprised by a bill. It is
/// kept in a small file next to the settings.
/// </summary>
/// <param name="path">Where to keep it, or null to forget it at the end.</param>
public sealed class UsageMeter(string? path = null) : IDisposable
{
    private const int DaysKept = 31;
    private static readonly TimeSpan SaveAfter = TimeSpan.FromSeconds(5);
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true };

    private readonly object _lock = new();
    private readonly SortedDictionary<string, UsageDay> _days = Read(path);
    private Timer? _saving;

    /// <summary>The one of this program, set when it starts. Without it nothing is counted.</summary>
    public static UsageMeter? Shared { get; set; }

    /// <summary>Raised after every request, on any thread.</summary>
    public event Action? Changed;

    public Func<DateTime> Now { get; init; } = () => DateTime.Now;

    /// <summary>What was used today.</summary>
    public UsageDay Today
    {
        get
        {
            lock (_lock) return Copy(_days.GetValueOrDefault(Key(Now())));
        }
    }

    /// <summary>What was used in the last 30 days, today included.</summary>
    public UsageDay Month
    {
        get
        {
            var first = Key(Now().AddDays(-29));
            lock (_lock)
            {
                var sum = new UsageDay();
                foreach (var (_, day) in _days.Where(day => string.CompareOrdinal(day.Key, first) >= 0))
                {
                    sum.Dollars += day.Dollars;
                    sum.Yuan += day.Yuan;
                    sum.Tokens += day.Tokens;
                    sum.Requests += day.Requests;
                    sum.ForOthers += day.ForOthers;
                }
                return sum;
            }
        }
    }

    public int RequestsToday(Service? service, string model) => Today.Models.GetValueOrDefault(Name(service, model));

    /// <param name="cost">What the service says that it took, or null to work it out from the price.</param>
    public void Add(Service? service, string model, double input, double output, double? cost = null, bool forOthers = false)
    {
        var price = Prices.Now(service, model, Now().ToUniversalTime());
        lock (_lock)
        {
            var key = Key(Now());
            if (!_days.TryGetValue(key, out var day)) _days[key] = day = new UsageDay();
            foreach (var old in _days.Keys.Take(_days.Count - DaysKept).ToList()) _days.Remove(old);

            var name = Name(service, model);
            var count = day.Models[name] = day.Models.GetValueOrDefault(name) + 1;
            day.Requests++;
            if (forOthers) day.ForOthers++;
            day.Tokens += (long)Math.Round(input + output);
            // Whoever gets further than the free requests of a day is paying for them.
            if (price is { } known && count > (service?.FreePerDay(model) ?? 0))
            {
                var money = cost ?? known.Of(input, output);
                if (known.InYuan && cost == null) day.Yuan += money;
                else day.Dollars += money;
            }
            if (path != null) _saving ??= new Timer(_ => Save(), null, SaveAfter, Timeout.InfiniteTimeSpan);
        }
        Changed?.Invoke();
    }

    /// <summary>Allows the daily limit once more, for today only.</summary>
    public void AllowMore()
    {
        lock (_lock)
        {
            var key = Key(Now());
            if (!_days.TryGetValue(key, out var day)) _days[key] = day = new UsageDay();
            day.Extra++;
        }
        Save();
        Changed?.Invoke();
    }

    /// <summary>Whether today's limit keeps this model from being asked again. What costs nothing always goes on.</summary>
    public bool IsOver(TranslationConfig config, string model) => UsageView.Of(config, model, this) is { IsOver: true };

    public void Save()
    {
        lock (_lock)
        {
            _saving?.Dispose();
            _saving = null;
            if (path == null) return;
            try
            {
                var partial = path + ".part";
                File.WriteAllText(partial, JsonSerializer.Serialize(_days, JsonOptions));
                File.Move(partial, path, overwrite: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // It still counts until the program ends, and the next request tries again.
            }
        }
    }

    public void Dispose() => Save();

    private static string Key(DateTime time) => time.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Name(Service? service, string model) => $"{service?.Name ?? "-"}/{model}";

    private static UsageDay Copy(UsageDay? day) => day == null ? new UsageDay() : new UsageDay
    {
        Dollars = day.Dollars, Yuan = day.Yuan, Tokens = day.Tokens, Requests = day.Requests, ForOthers = day.ForOthers, Extra = day.Extra,
        Models = new Dictionary<string, int>(day.Models),
    };

    private static SortedDictionary<string, UsageDay> Read(string? path)
    {
        var days = new SortedDictionary<string, UsageDay>(StringComparer.Ordinal);
        if (path == null) return days;
        try
        {
            if (!File.Exists(path)) return days;
            foreach (var (key, day) in JsonSerializer.Deserialize<Dictionary<string, UsageDay?>>(File.ReadAllText(path), JsonOptions) ?? [])
                if (day is { Dollars: >= 0, Yuan: >= 0 })
                {
                    day.Models ??= new();
                    days[key] = day;
                }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            // Counting starts again, which is better than a program that does not.
        }
        return days;
    }
}

/// <summary>Follows one request, and writes down what it took when it is over, however it ends.</summary>
internal sealed class UsageBill(UsageMeter? meter, Service? service, string model, JsonObject body, bool forOthers) : IDisposable
{
    private readonly System.Text.StringBuilder _answer = new();
    private double? _input, _output, _cost;

    /// <summary>Set once the service has accepted the request. Those that it turns down cost nothing.</summary>
    public bool Counts { get; set; }

    public void Hear(string piece) => _answer.Append(piece);

    /// <summary>Looks for the numbers in one part of a streamed answer. Every kind of service puts them elsewhere.</summary>
    public void Read(JsonObject part)
    {
        var usage = part["usage"] as JsonObject ?? (part["message"] as JsonObject)?["usage"] as JsonObject ?? (part["x_groq"] as JsonObject)?["usage"] as JsonObject;
        if (usage == null) return;
        _input = Number(usage, "prompt_tokens") ?? Number(usage, "input_tokens") ?? _input;
        _output = Number(usage, "completion_tokens") ?? Number(usage, "output_tokens") ?? _output;
        // OpenRouter knows best, as the price depends on who has answered there.
        if (service?.Name == "OpenRouter") _cost = Number(usage, "cost") ?? _cost;
    }

    private static double? Number(JsonObject usage, string name) =>
        usage[name] is JsonValue value && value.TryGetValue<double>(out var number) && number >= 0 ? number : null;

    public void Dispose()
    {
        if (!Counts) return;
        Counts = false;
        // An answer that was cut short comes without numbers, but it is paid for all the same.
        meter?.Add(service, model, _input ?? EstimateQuestion(), _output ?? Estimate(_answer.ToString()), _cost, forOthers);
    }

    private double EstimateQuestion()
    {
        var sum = body["system"] is JsonValue system ? Estimate((string?)system ?? "") : 0;
        foreach (var message in body["messages"] as JsonArray ?? [])
            sum += 4 + Estimate((string?)message?["content"] ?? "");
        return sum;
    }

    /// <summary>About how many tokens a text is: one for each Chinese, Japanese or Korean character, and one for four letters.</summary>
    internal static double Estimate(string text)
    {
        var wide = text.Count(c => c >= 0x2E80);
        return wide + (text.Length - wide) / 4.0;
    }
}
