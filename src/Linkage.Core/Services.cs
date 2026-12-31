using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace VrcTranslator;

/// <summary>One of the models of a service that are worth choosing between.</summary>
/// <param name="Name">What players call it.</param>
/// <param name="About">What sets it apart, in a few words.</param>
public sealed record ModelChoice(string Id, string Name, string About);

/// <summary>A translation service the settings can offer by name.</summary>
/// <param name="Note">What it costs and what it takes to get a key.</param>
/// <param name="GoodModels">Which of the service's models to suggest, best first, as patterns.</param>
/// <param name="WorksInChina">Whether mainland China can reach it without a proxy.</param>
public sealed record Service(string Name, string BaseUrl, string KeyPage, bool WorksInChina, string Note, params string[] GoodModels)
{
    /// <summary>
    /// The small model that this program runs by itself, on the processor. Nothing listens at the address: it only
    /// stands for the engine, which gets a free port each time it is started.
    /// </summary>
    public static readonly Service BuiltIn =
        new("这台电脑", "http://127.0.0.1/built-in", "", true, "", [.. LocalModel.All.Select(model => $"^{Regex.Escape(model.Name)}$")]) { DefaultModel = LocalModel.Standard.Name };

    /// <summary>For those who already use it, or want a larger model.</summary>
    public static readonly Service Ollama =
        new("本机（Ollama）", "http://127.0.0.1:11434/v1", "https://ollama.com/download", true, "", @"^qwen3\.5:4b", @"^qwen3\.5:9b", "^qwen", "^gemma");

    /// <summary>What a key of Volcano Ark and its twin abroad looks like. It does not tell which of the two it is for.</summary>
    private const string ArkKey = "^(ark-)?[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}(-[A-Za-z0-9]{1,16})?$";

    /// <summary>
    /// The large sister of the small model, which Bilibili lets everybody use without a key since October 2026. Nothing is
    /// said about limits, about what happens to the texts, or about how long it stays.
    /// </summary>
    public static readonly Service Open =
        new("B 站 Index", "https://index-translate.bilibili.com/v1", "https://index-translate.bilibili.com/", true,
            "B 站开放的免费翻译，不用 key，也不用注册。你说的话会变成文字发给 B 站的服务器。B 站没有说会不会保存，也没有说能免费用多久。",
            "^Index-Translate-35B", "^Index-Translate-9B", "^Index-Translate")
        {
            Tag = "免费，不用 key",
            IsOpen = true,
            DefaultModel = "Index-Translate-35B-A3B",
        };

    // Read from the services' own pages on 2026-12-30. Names and conditions change every few months.
    private static readonly Service[] Known =
    [
        BuiltIn,
        Ollama,
        Open,
        new("智谱", "https://open.bigmodel.cn/api/paas/v4", "https://bigmodel.cn/usercenter/proj-mgmt/apikeys", true,
            "有免费的模型。未满 18 岁要家长同意。", "^glm-4-flash-250414$", @"^glm-4\.7-flash$", @"^glm-4.*flash")
        {
            Tag = "有免费模型",
            PaysInYuan = true,
            DefaultModel = "glm-4-flash-250414",
            SignIn = "手机号",
            CreateButton = "新建API Key",
            TopUpPage = "https://bigmodel.cn/finance/pay",
            KeyPattern = @"^[A-Za-z0-9]{24,64}\.[A-Za-z0-9_-]{12,64}$",
        },
        new("DeepSeek", "https://api.deepseek.com/v1", "https://platform.deepseek.com/api_keys", true,
            "按用量收费，要先充值，北京时间晚上和周末半价。未满 18 岁要家长同意。", "^deepseek-flash$", "flash")
        {
            Tag = "便宜，要先充值",
            NeedsMoney = true,
            DefaultModel = "deepseek-flash",
            SignIn = "手机号或邮箱",
            CreateButton = "创建 API key",
            TopUpPage = "https://platform.deepseek.com/top_up",
            KeyPattern = @"^sk-[A-Za-z0-9]{24,64}$",
        },
        new("豆包", "https://ark.cn-beijing.volces.com/api/v3", "https://ark.volcengine.com/region:cn-beijing/apiKey", true,
            "字节跳动的火山方舟。每个模型送 50 万 token 的免费额度，要实名认证。开通模型时打开“安心体验模式”，额度用完会自动停，不会扣钱。",
            @"^doubao-seed-2-1-lite-\d+$", @"^doubao-seed-.*-lite-\d+$", @"^doubao-seed-.*-mini-\d+$")
        {
            Tag = "送免费额度，要实名",
            PaysInYuan = true,
            GivesSomeFree = true,
            DefaultModel = "doubao-seed-2-1-lite-260915",
            // Prices against the first one, for the few hundred tokens that a sentence takes.
            Choices =
            [
                new("doubao-seed-2-1-lite-260915", "2.1 lite", "推荐。便宜，翻得也不错。"),
                new("doubao-seed-2-0-mini-260428", "2.0 mini", "最便宜，价格大约是 lite 的三分之一。"),
                new("doubao-seed-2-2-turbo-261215", "2.2 turbo", "最新的，价格大约是 lite 的 4 倍。"),
                new("doubao-seed-2-1-pro-260915", "2.1 pro", "豆包里最贵的，价格大约是 lite 的 8 倍。"),
            ],
            SignIn = "手机号",
            CreateButton = "创建 API Key",
            ActivatePage = "https://ark.volcengine.com/region:cn-beijing/openManagement",
            KeyPattern = ArkKey,
        },
        new("硅基流动", "https://api.siliconflow.cn/v1", "https://cloud.siliconflow.cn/account/ak", true,
            "有免费的模型。要满 18 岁，还要用支付宝刷脸实名认证。", @"^Qwen/Qwen3\.5-4B$", @"^Qwen/Qwen3")
        {
            Tag = "免费，要刷脸",
            PaysInYuan = true,
            DefaultModel = "Qwen/Qwen3.5-4B",
            SignIn = "手机号或邮箱",
            CreateButton = "新建 API 密钥",
            KeyPattern = @"^sk-[A-Za-z0-9_-]{20,}$",
            KeyNotice = "2026 年 12 月 9 日晚上 8 点以前领的旧 key，从 2027 年 1 月 1 日起都不能用了。",
        },
        new("通义千问", "https://dashscope.aliyuncs.com/compatible-mode/v1", "https://bailian.console.aliyun.com/cn-beijing/model/settings/api-key", true,
            "新用户有 90 天的免费额度，要实名认证。用完会自动扣费，不想花钱就在官网打开“用完即停”。", @"^qwen3\.8-flash$", @"^qwen3\.7-flash$", @"^qwen3.*flash")
        {
            Tag = "送 90 天额度，要实名",
            PaysInYuan = true,
            GivesSomeFree = true,
            DefaultModel = "qwen3.8-flash",
            Choices =
            [
                new("qwen3.8-flash", "3.8 flash", "推荐。最新的，有免费额度。"),
                new("qwen3.7-flash", "3.7 flash", "最便宜，但是没有免费额度。"),
            ],
            SignIn = "手机号或支付宝",
            CreateButton = "创建 API Key",
            // New ones begin with sk-ws since 2026.
            KeyPattern = @"^sk-(ws[A-Za-z0-9._-]{20,}|[A-Za-z0-9]{24,64})$",
        },
        new("OpenRouter", "https://openrouter.ai/api/v1", "https://openrouter.ai/settings/keys", false,
            "很便宜，充 5 美元能翻十几万句。也可以先免费试，每天大约 50 句。要满 18 岁。", "^google/gemma-4.*:free$", ":free$")
        {
            Tag = "便宜，有免费试用",
            DefaultModel = "google/gemma-4-26b-a4b-it:free",
            PaidModel = "deepseek/deepseek-v4.1-flash",
            PaidModels = [@"^deepseek/deepseek-v4\.1-flash$", @"^deepseek/.*flash$", @"^google/gemini-.*flash-lite$", @"^qwen/qwen3.*flash$", @"^google/gemma-4[^:]*$"],
            SignIn = "邮箱或 Google 账号",
            CreateButton = "Create",
            TopUpPage = "https://openrouter.ai/settings/credits",
            LimitPage = "https://openrouter.ai/settings/keys",
            KeyPattern = @"^sk-or-[A-Za-z0-9_-]{20,100}$",
        },
        new("Groq", "https://api.groq.com/openai/v1", "https://console.groq.com/keys", false,
            "要满 18 岁。免费的话每天大约能翻 100 句，每分钟最多 10 句。", "^openai/gpt-oss-20b$", @"^qwen/qwen3")
        {
            Tag = "每天免费 100 句",
            DefaultModel = "openai/gpt-oss-20b",
            SignIn = "邮箱或 Google 账号",
            CreateButton = "Create API Key",
            TopUpPage = "https://console.groq.com/settings/billing",
            KeyPattern = @"^gsk_[A-Za-z0-9_-]{20,100}$",
        },
        new("Gemini", "https://generativelanguage.googleapis.com/v1beta/openai", "https://aistudio.google.com/apikey", false,
            "Google 要求满 18 岁才能用。有免费额度，但免费时你说的话会被用来改进 Google 的产品。中国大陆和香港不能用。", "flash-lite$", "flash$")
        {
            Tag = "有免费额度",
            GivesSomeFree = true,
            CountsRequests = true,
            IsClosedToChina = true,
            DefaultModel = "gemini-3.5-flash-lite",
            Choices =
            [
                new("gemini-3.5-flash-lite", "3.5 Flash-Lite", "推荐。翻得更好。"),
                new("gemini-3.1-flash-lite", "3.1 Flash-Lite", "更便宜的上一代，Google 说用到 2027 年 5 月。"),
            ],
            LimitPage = "https://aistudio.google.com/spend",
            SignIn = "Google 账号",
            CreateButton = "Create API key",
            TopUpPage = "https://aistudio.google.com/billing",
            // New ones begin with AQ. since May 2026.
            KeyPattern = @"^(AQ\.[A-Za-z0-9_-]{20,}|AIza[A-Za-z0-9_-]{30,60})$",
        },
        new("OpenAI", "https://api.openai.com/v1", "https://platform.openai.com/api-keys", false,
            "ChatGPT 的公司。要先充值，最少 5 美元，和 ChatGPT 会员是分开的。未满 18 岁要家长同意。中国大陆和香港不能注册。",
            "^gpt-6-luna$", "^gpt-.*-luna$")
        {
            Tag = "ChatGPT，要先充值",
            DefaultModel = "gpt-6-luna",
            Choices =
            [
                new("gpt-6-luna", "GPT-6 Luna", "推荐。最快，也最便宜。"),
                new("gpt-6.1-terra", "GPT-6.1 Terra", "更聪明，价格大约是 Luna 的 10 倍。"),
                new("gpt-6.2-sol", "GPT-6.2 Sol", "更聪明，但会先想一想，慢一些。价格大约是 Luna 的 20 倍。"),
            ],
            NeedsMoney = true,
            IsClosedToChina = true,
            TakesTemperature = false,
            SignIn = "邮箱或 Google 账号",
            CreateButton = "Create new secret key",
            TopUpPage = "https://platform.openai.com/settings/organization/billing/overview",
            LimitPage = "https://platform.openai.com/settings/organization/limits",
            // The old kind has these letters in the middle, which tells it from the keys of others that begin with sk- as well.
            KeyPattern = @"^sk-((proj|svcacct|None)-[A-Za-z0-9_-]{20,250}|[A-Za-z0-9]{16,24}T3BlbkFJ[A-Za-z0-9]{16,24})$",
        },
        new("Claude", "https://api.anthropic.com/v1", "https://platform.claude.com/keys/api-keys", false,
            "Anthropic 的 Claude。要先充值，这里只能用 API key，不能用 Claude 会员登录。中国大陆和香港不能注册。",
            @"^claude-haiku-\d+(-\d+)?$", "^claude-haiku")
        {
            Tag = "Claude，要先充值",
            DefaultModel = "claude-haiku-5-5",
            Choices =
            [
                new("claude-haiku-5-5", "Haiku 5.5", "推荐。最快，也最便宜。"),
                new("claude-sonnet-5-6", "Sonnet 5.6", "更聪明，但会先想一想，慢一些。价格大约是 Haiku 的 20 倍。"),
                new("claude-opus-5-6", "Opus 5.6", "更聪明，但会先想一想，慢一些。价格大约是 Haiku 的 40 倍。"),
            ],
            NeedsMoney = true,
            IsClosedToChina = true,
            TakesTemperature = false,
            SignIn = "邮箱或 Google 账号",
            CreateButton = "Create key",
            TopUpPage = "https://platform.claude.com/settings/billing",
            KeyPattern = "^sk-ant-[A-Za-z0-9_-]{20,250}$",
        },
        new("豆包海外版", "https://ark.ap-southeast.bytepluses.com/api/v3", "https://ai.byteplus.com/ark/region:ap-southeast-1/apiKey", false,
            "字节跳动给海外用的豆包，网站叫 BytePlus。按用量收费，很便宜。日本、韩国、中国台湾和香港等很多地方可以用，美国不行。在中国大陆请用“豆包”。",
            @"^seed-2-0-lite-\d+$", @"seed-.*-lite-\d+$", @"seed-.*-(mini|turbo)-\d+$")
        {
            Tag = "BytePlus，美国不能用",
            DefaultModel = "seed-2-0-lite-260428",
            Choices =
            [
                new("seed-2-0-lite-260428", "2.0 lite", "推荐。便宜，翻得也不错。"),
                new("seed-2-0-mini-260428", "2.0 mini", "最便宜，价格大约是 lite 的三分之一。"),
                new("dola-seed-2-1-turbo-260628", "2.1 turbo", "最新的，价格大约是 lite 的 2 倍。"),
                new("seed-2-0-pro-260328", "2.0 pro", "2.0 里最聪明的，价格大约是 lite 的 2 倍。"),
            ],
            NeedsMoney = true,
            IsClosedToChina = true,
            SignIn = "邮箱",
            CreateButton = "Create API key",
            ActivatePage = "https://ai.byteplus.com/ark/region:ap-southeast-1/openManagement",
            KeyPattern = ArkKey,
        },
    ];

    /// <summary>
    /// How to stop a model from thinking first, which takes longer than a conversation can wait. It depends on
    /// the model, and others answer with an error when they are sent something they do not know.
    /// </summary>
    private static readonly (string Service, string Models, string Field, string Value)[] ThinkingSwitches =
    [
        ("B 站 Index", "^Index-Translate", "chat_template_kwargs", """{"enable_thinking":false}"""),
        ("DeepSeek", "^deepseek-(flash|v4)", "thinking", """{"type":"disabled"}"""),
        ("智谱", @"^glm-4\.[5-7]", "thinking", """{"type":"disabled"}"""),
        ("通义千问", @"^qwen3\.\d+-(flash|plus)", "enable_thinking", "false"),
        ("硅基流动", @"^(Pro/)?Qwen/Qwen3(\.5)?-\d+B$", "enable_thinking", "false"),
        ("OpenRouter", "^(google/gemma-4|deepseek/.*flash|qwen/qwen3)", "reasoning", """{"enabled":false}"""),
        ("Groq", "^qwen/qwen3", "reasoning_effort", "\"none\""),
        ("Groq", "^openai/gpt-oss", "reasoning_effort", "\"low\""),
        // The small ones hardly think unless they are asked to, and the newest of them does not say how to put that.
        ("Gemini", @"^gemini-2\.5-flash", "reasoning_effort", "\"none\""),
        ("Gemini", @"^gemini-(3\.1-flash-lite|3-flash)", "reasoning_effort", "\"minimal\""),
        ("Gemini", @"^gemini-(3\.[6-8]-flash|helium|4-hydrogen)", "reasoning_effort", "\"low\""),
        // An address of one's own there (ep-…) can stand for any model, and nearly all of them think.
        ("豆包", "^(doubao-seed-(2|character-26|evolving)|ep-|coze-|deepseek-v4)", "thinking", """{"type":"disabled"}"""),
        ("豆包海外版", "^((dola-)?seed-2|ep-|deepseek-v4)", "thinking", """{"type":"disabled"}"""),
        // The large ones refuse to stop.
        ("OpenAI", @"^gpt-(6|5\.[5-9]).*-(sol|astra)", "reasoning_effort", "\"low\""),
        ("OpenAI", @"^gpt-(6.*-(luna|terra)|5\.\d(-(mini|nano|luna|terra))?$)", "reasoning_effort", "\"none\""),
        ("Claude", "^claude-haiku-5", "thinking", """{"type":"disabled"}"""),
        ("Claude", "^claude-(sonnet|opus|fable)-5", "output_config", """{"effort":"low"}"""),
    ];

    /// <summary>Preferred order outside mainland China; services from China follow, and this PC stays last.</summary>
    private static readonly string[] AbroadOrder = ["OpenRouter", "DeepSeek", "Gemini", "Groq", "OpenAI", "Claude", "豆包海外版"];

    /// <summary>Services that suit this place first.</summary>
    public static IReadOnlyList<Service> All { get; } = ForRegion(Region.IsMainlandChina);

    /// <summary>Services ordered for players inside or outside mainland China. The one without a key comes first, this PC last.</summary>
    public static IReadOnlyList<Service> ForRegion(bool inMainlandChina) =>
        Known.OrderBy(service => service == Ollama ? 100 : service == BuiltIn ? 99 : service == Open ? -1
            : inMainlandChina ? (service.WorksInChina ? 0 : 1)
            : Array.IndexOf(AbroadOrder, service.Name) is >= 0 and var rank ? rank : AbroadOrder.Length).ToArray();

    /// <summary>The first one that asks for a key.</summary>
    public static Service Cloud => All.First(service => service.NeedsKey);

    /// <summary>Costs nothing, for whoever does not want to pay.</summary>
    public static Service Free => FreeFor(Region.IsMainlandChina);

    /// <summary>Costs very little and has no limit for a day.</summary>
    public static Service Best => BestFor(Region.IsMainlandChina);

    public static Service FreeFor(bool inMainlandChina) => Known.First(service => service.Name == (inMainlandChina ? "智谱" : "Groq"));

    public static Service BestFor(bool inMainlandChina) => Known.First(service => service.Name == (inMainlandChina ? "DeepSeek" : "OpenRouter"));

    public static Service? Find(string baseUrl) => Known.FirstOrDefault(service => service.BaseUrl == baseUrl);

    /// <summary>Whether it translates best with some money in the account, rather than being used for free.</summary>
    public bool IsPaid => NeedsMoney || PaidModels.Count > 0;

    public bool IsLocal => this == BuiltIn || this == Ollama;

    /// <summary>Whether everybody may use it online without a key or an account.</summary>
    public bool IsOpen { get; init; }

    public bool NeedsKey => !IsLocal && !IsOpen;

    /// <summary>Models that do something else than chatting, or are made for programmers.</summary>
    private static readonly Regex OtherPurpose = new("embed|rerank|coder|math|guard|ocr|asr|tts|image|audio|realtime|transcribe|codex", RegexOptions.IgnoreCase);

    /// <summary>Not a date or a size, which can stand there without a generation. Some write 2.1 as 2-1.</summary>
    private static readonly Regex FirstNumber = new(@"(?<![\d.])\d{1,2}(\.\d{1,2}|-\d(?!\d))?(?![\d.]|b\b)", RegexOptions.IgnoreCase);

    /// <summary>Short hint shown next to the name in the key guide.</summary>
    public string Tag { get; init; } = "";

    /// <summary>Used when the service does not tell which models it has.</summary>
    public string DefaultModel { get; init; } = "";

    /// <summary>Cheap models to suggest first when the account has bought credits, best first, as patterns.</summary>
    public IReadOnlyList<string> PaidModels { get; init; } = [];

    /// <summary>The models to choose between by a click, the recommended one first. Empty where one is clearly the right one.</summary>
    public IReadOnlyList<ModelChoice> Choices { get; init; } = [];

    /// <summary>Whether its models let a request say how freely they may write. Newer ones answer with an error.</summary>
    public bool TakesTemperature { get; init; } = true;

    /// <summary>Where each model has to be switched on before a key may use it, or empty when that is not needed.</summary>
    public string ActivatePage { get; init; } = "";

    /// <summary>Whether it only translates for accounts with money in them.</summary>
    public bool NeedsMoney { get; init; }

    /// <summary>The model that most people pay for.</summary>
    public string PaidModel { get => field.Length > 0 ? field : DefaultModel; init; } = "";

    /// <summary>Whether its prices are in yuan instead of dollars.</summary>
    public bool PaysInYuan { get; init; }

    /// <summary>Whether it gives away some use, which this program cannot tell from what is paid for.</summary>
    public bool GivesSomeFree { get; init; }

    /// <summary>
    /// Whether it allows only so many free requests a day. Each one is then worth more than the quarter of a second
    /// that asking ahead of time saves.
    /// </summary>
    public bool CountsRequests { get; init; }

    /// <summary>Whether it says how much an answer took when it is asked to. The others say so by themselves, or not at all.</summary>
    public bool TellsUsage => Name is "DeepSeek" or "通义千问" or "豆包" or "豆包海外版" or "Groq" or "Gemini" or "OpenAI" or "B 站 Index";

    /// <summary>Where the player can tell the service itself to stop at an amount, or empty when that is not known.</summary>
    public string LimitPage { get; init; } = "";

    /// <summary>How many requests a day cost nothing, or 0 when there is no such number.</summary>
    public int FreePerDay(string model) => Name switch
    {
        "Groq" => 100,
        "OpenRouter" when model.EndsWith(":free", StringComparison.Ordinal) => 50,
        _ => 0,
    };

    /// <summary>Whether it does not want players from mainland China at all, and may block the account of somebody who gets around that.</summary>
    public bool IsClosedToChina { get; init; }

    /// <summary>What the site asks for to sign in, such as a phone number.</summary>
    public string SignIn { get; init; } = "";

    /// <summary>Exact words on the site's button that makes a new key.</summary>
    public string CreateButton { get; init; } = "";

    /// <summary>Where to add money on the site, or empty when there is no such page.</summary>
    public string TopUpPage { get; init; } = "";

    /// <summary>Shape of an API key from this service, as a regular expression.</summary>
    public string KeyPattern { get; init; } = "";

    /// <summary>What to know about its keys when one is turned down, or empty when there is nothing special.</summary>
    public string KeyNotice { get; init; } = "";

    /// <summary>What to add to a request so that the model answers right away, or null when nothing is known to help.</summary>
    public (string Field, JsonNode Value)? StopThinking(string model)
    {
        foreach (var (service, models, field, value) in ThinkingSwitches)
            if (service == Name && Regex.IsMatch(model, models, RegexOptions.IgnoreCase)) return (field, JsonNode.Parse(value)!);
        return null;
    }

    /// <summary>What sets a model apart, for one of <see cref="Choices"/>.</summary>
    public ModelChoice? FindChoice(string model) => Choices.FirstOrDefault(choice => choice.Id == model);

    /// <summary>The best of the models on offer, or null when none is known to be good.</summary>
    /// <param name="paid">Whether the account has bought credits, so <see cref="PaidModels"/> may be suggested first.</param>
    public string? Suggest(IEnumerable<string> models, bool paid = false)
    {
        // The newest first. The old ones stay in the lists of services long after new accounts may not use them any more.
        var names = models.Where(name => !OtherPurpose.IsMatch(name)).OrderByDescending(Generation).ToList();
        var patterns = paid ? PaidModels.Concat(GoodModels) : GoodModels;
        return patterns.Select(pattern => names.Find(name => Regex.IsMatch(name, pattern, RegexOptions.IgnoreCase)))
            .FirstOrDefault(name => name != null);
    }

    /// <summary>The first number in a name, such as 3.5 in "gemini-3.5-flash-lite" and "qwen3.5:4b".</summary>
    private static double Generation(string model) =>
        FirstNumber.Match(model) is { Success: true } number ? double.Parse(number.Value.Replace('-', '.'), CultureInfo.InvariantCulture) : 0;

    /// <summary>
    /// Picks the model for this service from what it offers. A model saved on purpose stays; one picked
    /// automatically as a free fallback gives way to a paid model once the account has credit.
    /// </summary>
    public (string Model, bool IsAutoFree) ChooseModel(IEnumerable<string> models, string? saved, bool paid, bool wasAutoFree = false)
    {
        var list = models as IReadOnlyCollection<string> ?? models.ToList();
        if (saved is { Length: > 0 } && !(wasAutoFree && paid) && list.Contains(saved))
            return (saved, wasAutoFree && PaidModels.Count > 0 && !paid);

        if (paid && PaidModels.Count > 0 && Suggest(list, paid: true) is { } paidModel)
            return (paidModel, false);

        var model = list.Contains(DefaultModel) ? DefaultModel : Suggest(list) ?? (saved is { Length: > 0 } ? saved : DefaultModel);
        return (model, PaidModels.Count > 0 && !paid);
    }
}
