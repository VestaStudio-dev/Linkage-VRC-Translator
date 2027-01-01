using System.Globalization;
using System.Text;
using System.Text.Json;

namespace VrcTranslator;

/// <summary>One setting a <see cref="SetupCode"/> will change, described in words for the player.</summary>
public sealed record SetupChange(string Name, string Before, string After);

/// <summary>
/// Settings suggested by a chat AI, read from a short JSON block. Addresses, keys, paths, and anything
/// outside the allowed fields are refused so outside text cannot redirect speech or steal secrets.
/// </summary>
public sealed record SetupCode(IReadOnlyList<SetupChange> Changes, IReadOnlyList<string> Ignored, Service? NeedsKey, Service? Chosen = null)
{
    public const int MaxInputLength = 20_000;
    private const int MaxTemplateLength = 300;
    private const int MaxModelLength = 120;
    private const int MaxAlsoTo = 2;
    // All of them are shown before they are used, so there must not be more than somebody reads.
    private const int MaxGlossaryEntries = 30;
    private const int MaxGlossaryTextLength = 80;
    private const string Marker = "vrc-translator";

    internal static readonly string[] FieldNames =
    [
        Marker, "service", "model", "from", "to", "onlySubtitles", "alsoTo", "tone",
        "listenToOthers", "pauseWhenMuted", "memes", "clean", "frame", "idle", "songWhileTalking", "vrSubtitles",
        "overlay", "overlayStyle", "overlaySize",
        "usage", "dailyLimit", "headset", "glossary", "interfaceLanguage",
    ];

    private static readonly Lazy<Dictionary<string, (Service Service, string? Model)>> ServiceAliases = new(BuildServiceAliases);

    private Action<AppConfig> _apply = _ => { };

    /// <summary>Applies all accepted changes to <paramref name="config"/>, leaving refused fields untouched.</summary>
    public void Apply(AppConfig config) => _apply(config);

    /// <summary>Reads the last valid setup block from <paramref name="text"/> against <paramref name="now"/>.</summary>
    /// <param name="undecided">Whether the player has not chosen a translation service yet, and the one in the settings is only a default.</param>
    public static SetupCode Read(string text, AppConfig now, bool undecided = false)
    {
        if (string.IsNullOrWhiteSpace(text))
            throw new UserFacingException("里面没有找到设置代码，请把 AI 最后给你的那一小段完整复制过来。");
        if (text.Length > MaxInputLength)
            throw new UserFacingException("粘贴的内容太长了，只复制 AI 给你的那一小段设置就好。");

        using var document = SetupJson.ExtractLastBlock(text, Marker)
            ?? throw new UserFacingException("里面没有找到设置代码，请把 AI 最后给你的那一小段完整复制过来。");

        return new Reader(document.RootElement, now, undecided).Build();
    }

    private sealed class Reader(JsonElement root, AppConfig now, bool undecided)
    {
        private readonly Dictionary<string, JsonElement> _fields = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<(string Name, JsonElement Value)> _unknown = [];
        private readonly List<SetupChange> _changes = [];
        private readonly List<string> _ignored = [];
        private readonly List<Action<AppConfig>> _actions = [];
        private Service? _needsKey, _chosen;

        public SetupCode Build()
        {
            var known = new HashSet<string>(FieldNames, StringComparer.OrdinalIgnoreCase);
            foreach (var property in root.EnumerateObject())
            {
                if (known.Contains(property.Name)) _fields[property.Name] = property.Value;
                else _unknown.Add((property.Name, property.Value));
            }

            ReadInterfaceLanguage();
            ReadServiceAndModel();
            var onlySubtitles = ReadBool("onlySubtitles", T("只出字幕"), now.OnlySubtitles, (config, value) => config.OnlySubtitles = value);
            var (changes, actions) = (_changes.Count, _actions.Count);
            var from = ReadFrom();
            var targetTo = ReadTo();
            if (!onlySubtitles && from == targetTo && (from, targetTo) != (now.From, now.To))
            {
                _changes.RemoveRange(changes, _changes.Count - changes);
                _actions.RemoveRange(actions, _actions.Count - actions);
                targetTo = now.To;
                Ignore(T("说的语言和翻译成的语言是一样的，请换一个。"));
            }
            ReadAlsoTo(targetTo);
            ReadTone();
            ReadBool("listenToOthers", T("听别人说话"), now.ListenToOthers, (config, value) => config.ListenToOthers = value);
            ReadBool("pauseWhenMuted", T("在 VRChat 里静音时，也暂停翻译"), now.PauseWhenMuted, (config, value) => config.PauseWhenMuted = value);
            ReadBool("memes", T("懂网络热梗"), now.Memes, (config, value) => config.Memes = value);
            ReadFrame(ReadClean());
            ReadIdle();
            ReadBool("songWhileTalking", T("我说话的时候，歌名也留着"), now.Chatbox.SongWhileTalking, (config, value) => config.Chatbox.SongWhileTalking = value);
            ReadVrSubtitles();
            ReadBool("overlay", T("浮窗字幕"), now.Overlay.Enabled, (config, value) => config.Overlay.Enabled = value);
            ReadOverlayStyle();
            ReadOverlaySize();
            ReadUsage();
            ReadDailyLimit();
            ReadHeadset();
            ReadGlossary();
            foreach (var (name, value) in _unknown) RefuseField(name, value, Ignore);

            return new SetupCode(_changes, _ignored, _needsKey, _chosen)
            {
                _apply = config => { foreach (var action in _actions) action(config); },
            };
        }

        private void Ignore(string message)
        {
            if (!_ignored.Contains(message)) _ignored.Add(message);
        }

        private void Add(string name, string before, string after, Action<AppConfig> apply)
        {
            _changes.Add(new SetupChange(name, before, after));
            _actions.Add(apply);
        }

        private void ReadInterfaceLanguage()
        {
            if (!_fields.TryGetValue("interfaceLanguage", out var field)) return;
            if (field.ValueKind != JsonValueKind.String)
            {
                Ignore(T($"忽略了格式不对的设置：{T("界面语言")}"));
                return;
            }
            var raw = field.GetString()!.Trim();
            var chosen = raw.Length == 0 ? "" : Texts.Choices.FirstOrDefault(c => c.Code.Equals(raw, StringComparison.OrdinalIgnoreCase)).Code;
            if (chosen == null) Ignore(T($"不认识界面语言：{Short(raw)}"));
            else if (chosen != now.Interface.Language)
                Add(T("界面语言"), UiLanguageName(now.Interface.Language), UiLanguageName(chosen), config => config.Interface.Language = chosen);
        }

        private void ReadServiceAndModel()
        {
            var current = Service.Find(now.Translation.BaseUrl);
            Service? chosen = null;
            string? impliedModel = null;
            if (_fields.TryGetValue("service", out var serviceField))
            {
                if (serviceField.ValueKind != JsonValueKind.String)
                    Ignore(T($"忽略了格式不对的设置：{T("翻译服务")}"));
                else if (FindService(serviceField.GetString()!) is { } matched)
                {
                    (chosen, impliedModel) = (_chosen = matched.Service, matched.Model);
                    if (chosen.NeedsKey && !HasSavedKey(now, chosen)) _needsKey = chosen;
                    if (undecided || chosen.BaseUrl != now.Translation.BaseUrl)
                        _changes.Add(new SetupChange(T("翻译服务"), undecided ? T("未选") : current != null ? T(current.Name) : T("其他（OpenAI 兼容接口）"), T(chosen.Name)));
                }
                else Ignore(T("只能通过这种方式选择列表里的翻译服务，不能设置自定义地址。"));
            }

            string? explicitModel = null;
            var recommended = false;
            if (_fields.TryGetValue("model", out var modelField))
            {
                if (modelField.ValueKind != JsonValueKind.String)
                    Ignore(T($"忽略了格式不对的设置：{T("模型")}"));
                else
                {
                    var raw = modelField.GetString()!.Trim();
                    if (raw.Length > 0 && !IsValidModel(raw)) Ignore(T("模型名字格式不对，已经跳过。"));
                    else if (raw.Length > 0) explicitModel = raw;
                    else recommended = true;
                }
            }

            if (chosen != null && chosen.BaseUrl != now.Translation.BaseUrl)
            {
                var previous = now.Translation.Saved.GetValueOrDefault(chosen.BaseUrl);
                var chosenModel = explicitModel ?? impliedModel;
                var nextModel = chosenModel
                    ?? (recommended && chosen.DefaultModel.Length > 0 ? chosen.DefaultModel
                    : previous?.Model is { Length: > 0 } saved ? saved : chosen.DefaultModel);
                var autoFree = explicitModel == null && chosen.PaidModels.Count > 0 && nextModel == chosen.DefaultModel
                    && (recommended || previous?.Model is not { Length: > 0 } || previous.IsAutoFree);
                _actions.Add(config =>
                {
                    config.Translation.SwitchTo(chosen.BaseUrl, nextModel);
                    if (autoFree) config.Translation.SavedFor(chosen.BaseUrl).AutoFreeModel = nextModel;
                    else if (chosenModel != null) config.Translation.SavedFor(chosen.BaseUrl).AutoFreeModel = null;
                });
                if (chosenModel != null && chosenModel != now.Translation.Model)
                    _changes.Add(new SetupChange(T("模型"), ModelLabel(now.Translation.Model), chosenModel));
                return;
            }

            var target = chosen ?? current;
            var model = explicitModel
                ?? impliedModel
                ?? (recommended && target is { DefaultModel.Length: > 0 } ? target.DefaultModel : null);
            if (model == null || model == now.Translation.Model) return;
            var pickedAutoFree = explicitModel == null && impliedModel == null && target is { PaidModels.Count: > 0 };
            Add(T("模型"), ModelLabel(now.Translation.Model), model, config =>
            {
                config.Translation.Model = model;
                if (config.Translation.BaseUrl.Length > 0)
                {
                    var saved = config.Translation.SavedFor(config.Translation.BaseUrl);
                    saved.Model = model;
                    saved.AutoFreeModel = pickedAutoFree ? model : null;
                }
            });
        }

        private string ReadFrom()
        {
            if (!_fields.TryGetValue("from", out var field)) return now.From;
            if (field.ValueKind != JsonValueKind.String)
            {
                Ignore(T($"忽略了格式不对的设置：{T("我说的语言")}"));
                return now.From;
            }
            var raw = field.GetString()!.Trim();
            var code = Languages.SpokenForm(raw.ToLowerInvariant());
            if (Languages.Spoken.Contains(code))
            {
                if (code != now.From) Add(T("我说的语言"), Languages.Name(now.From), Languages.Name(code), config => config.From = code);
                return code;
            }
            if (FindTargetLanguage(raw) != null) Ignore(T($"语音识别还听不懂这种语言：{Short(raw)}"));
            else Ignore(T($"不认识语言代码：{Short(raw)}"));
            return now.From;
        }

        private string ReadTo()
        {
            if (!_fields.TryGetValue("to", out var field)) return now.To;
            if (field.ValueKind != JsonValueKind.String)
            {
                Ignore(T($"忽略了格式不对的设置：{T("翻译成")}"));
                return now.To;
            }
            var raw = field.GetString()!.Trim();
            if (FindTargetLanguage(raw) is not { } code)
            {
                Ignore(T($"不认识语言代码：{Short(raw)}"));
                return now.To;
            }
            if (code != now.To)
                Add(T("翻译成"), Languages.WrittenName(now.To), Languages.WrittenName(code), config =>
                {
                    config.To = code;
                    config.AlsoTo.RemoveAll(extra => extra.Equals(code, StringComparison.OrdinalIgnoreCase));
                });
            return code;
        }

        private void ReadAlsoTo(string targetTo)
        {
            if (!_fields.TryGetValue("alsoTo", out var field)) return;
            if (field.ValueKind != JsonValueKind.Array)
            {
                Ignore(T($"忽略了格式不对的设置：{T("同时翻译成")}"));
                return;
            }
            var list = new List<string>();
            var rawCount = 0;
            var hadTooMany = false;
            foreach (var item in field.EnumerateArray())
            {
                rawCount++;
                if (item.ValueKind != JsonValueKind.String)
                {
                    Ignore(T($"忽略了格式不对的设置：{T("同时翻译成")}"));
                    continue;
                }
                var raw = item.GetString()!.Trim();
                if (FindTargetLanguage(raw) is not { } code)
                {
                    Ignore(T($"不认识语言代码：{Short(raw)}"));
                    continue;
                }
                if (code.Equals(targetTo, StringComparison.OrdinalIgnoreCase) || list.Contains(code, StringComparer.OrdinalIgnoreCase)) continue;
                if (list.Count >= MaxAlsoTo) hadTooMany = true;
                else list.Add(code);
            }
            if (hadTooMany) Ignore(T("除了主要的语言，最多再加 2 种，多出来的没有加。"));
            // Only apply an empty list when the input was actually empty, not when every entry was rejected.
            if ((rawCount == 0 || list.Count > 0) && !now.AlsoTo.SequenceEqual(list, StringComparer.OrdinalIgnoreCase))
                Add(T("同时翻译成"), AlsoToLabel(now.AlsoTo), AlsoToLabel(list), config => config.AlsoTo = [.. list]);
        }

        private void ReadTone()
        {
            if (!_fields.TryGetValue("tone", out var field)) return;
            if (field.ValueKind != JsonValueKind.String)
            {
                Ignore(T($"忽略了格式不对的设置：{T("译文的语气")}"));
                return;
            }
            var raw = field.GetString()!.Trim();
            var tone = Tone.All.FirstOrDefault(t => t.Id.Equals(raw, StringComparison.OrdinalIgnoreCase));
            if (tone == null) Ignore(T($"不认识这种语气：{Short(raw)}"));
            else if (tone.Id != Tone.Find(now.Tone).Id)
                Add(T("译文的语气"), T(Tone.Find(now.Tone).Name), T(tone.Name), config => config.Tone = tone.Id);
        }

        /// <returns>What it will be.</returns>
        private bool ReadBool(string key, string label, bool current, Action<AppConfig, bool> set)
        {
            if (!_fields.TryGetValue(key, out var field)) return current;
            if (field.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            {
                Ignore(T($"忽略了格式不对的设置：{label}"));
                return current;
            }
            var next = field.GetBoolean();
            if (next != current) Add(label, OnOff(current), OnOff(next), config => set(config, next));
            return next;
        }

        private bool ReadClean()
        {
            if (!_fields.TryGetValue("clean", out var field)) return false;
            if (field.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            {
                Ignore(T($"忽略了格式不对的设置：{T("原文也显示")}"));
                return false;
            }
            var next = field.GetBoolean();
            if (next != now.Chatbox.Clean)
                Add(T("原文也显示"), OnOff(!now.Chatbox.Clean), OnOff(!next), config => config.Chatbox.Clean = next);
            return now.Chatbox.Clean && !next;
        }

        private void ReadFrame(bool ensureOriginal)
        {
            var next = now.Chatbox.Frame;
            if (_fields.TryGetValue("frame", out var field))
            {
                if (field.ValueKind != JsonValueKind.String)
                    Ignore(T($"忽略了格式不对的设置：{T("头顶的聊天框")}"));
                else
                {
                    var raw = field.GetString()!.ReplaceLineEndings("\n");
                    if (HasHidden(raw.Replace("\n", ""))) Ignore(T($"忽略了格式不对的设置：{T("头顶的聊天框")}"));
                    else if (raw.Length > MaxTemplateLength) Ignore(T("头顶的聊天框太长了，最多 300 个字。"));
                    else
                    {
                        var stored = Placeholders.ToStored(raw);
                        if (!stored.Contains(ChatboxFrame.Translation)) Ignore(T("头顶的聊天框里要有 {译文}，不然显示不出译文。"));
                        else next = stored;
                    }
                }
            }
            if (ensureOriginal) next = ChatboxFrame.WithOriginal(next);
            if (next != now.Chatbox.Frame)
                Add(T("头顶的聊天框"), TemplatePreview(now.Chatbox.Frame), TemplatePreview(next), config => config.Chatbox.Frame = next);
        }

        private void ReadIdle()
        {
            if (!_fields.TryGetValue("idle", out var field)) return;
            if (field.ValueKind != JsonValueKind.String)
            {
                Ignore(T($"忽略了格式不对的设置：{T("没人说话的时候显示")}"));
                return;
            }
            var raw = field.GetString()!.ReplaceLineEndings("\n").Trim();
            if (HasHidden(raw.Replace("\n", ""))) Ignore(T($"忽略了格式不对的设置：{T("没人说话的时候显示")}"));
            else if (raw.Length > MaxTemplateLength) Ignore(T("没人说话的时候显示的内容太长了，最多 300 个字。"));
            else
            {
                var stored = Placeholders.ToStored(raw);
                if (stored != now.Chatbox.Idle)
                    Add(T("没人说话的时候显示"),
                        now.Chatbox.Idle.Length == 0 ? T("不显示") : TemplatePreview(now.Chatbox.Idle),
                        stored.Length == 0 ? T("不显示") : TemplatePreview(stored),
                        config => config.Chatbox.Idle = stored);
            }
        }

        private void ReadVrSubtitles()
        {
            if (!_fields.TryGetValue("vrSubtitles", out var field)) return;
            if (field.ValueKind != JsonValueKind.String)
            {
                Ignore(T($"忽略了格式不对的设置：{T("VR 里的字幕")}"));
                return;
            }
            var place = field.GetString()!.Trim().ToLowerInvariant() switch
            {
                "off" => VrPlace.Off,
                "eyes" => VrPlace.Eyes,
                "wrist" => VrPlace.Wrist,
                _ => (VrPlace?)null,
            };
            if (place == null) Ignore(T("VR 里的字幕只能是 off（不显示）、eyes（眼前）或 wrist（手腕）。"));
            else if (place.Value != now.Extras.VrSubtitles)
                Add(T("VR 里的字幕"), VrPlaceName(now.Extras.VrSubtitles), VrPlaceName(place.Value), config => config.Extras.VrSubtitles = place.Value);
        }

        private void ReadOverlayStyle()
        {
            if (!_fields.TryGetValue("overlayStyle", out var field)) return;
            if (field.ValueKind != JsonValueKind.String)
            {
                Ignore(T($"忽略了格式不对的设置：{T("字幕样式")}"));
                return;
            }
            var style = field.GetString()!.Trim().ToLowerInvariant() switch
            {
                "bubble" => OverlayStyle.Bubble,
                "comic" => OverlayStyle.Comic,
                "subtitle" => OverlayStyle.Subtitle,
                "bar" => OverlayStyle.Bar,
                "candy" => OverlayStyle.Candy,
                _ => (OverlayStyle?)null,
            };
            if (style == null) Ignore(T("字幕样式只能是 bubble（气泡）、comic（漫画）、subtitle（字幕）、bar（黑条）或 candy（糖果）。"));
            else if (style.Value != now.Overlay.Style)
                Add(T("字幕样式"), OverlayStyleName(now.Overlay.Style), OverlayStyleName(style.Value), config => config.Overlay.Style = style.Value);
        }

        private void ReadOverlaySize()
        {
            if (!_fields.TryGetValue("overlaySize", out var field)) return;
            double? parsed = null;
            if (field.ValueKind == JsonValueKind.String)
            {
                if (OverlayLayout.TryParseSize(field.GetString()!, out var named)) parsed = named;
            }
            else if (field.ValueKind == JsonValueKind.Number)
            {
                if (field.TryGetDouble(out var number) && double.IsFinite(number) && number is >= OverlayLayout.MinSize and <= OverlayLayout.MaxSize)
                    parsed = Math.Round(number, 2);
            }
            else
            {
                Ignore(T($"忽略了格式不对的设置：{T("字幕字号")}"));
                return;
            }

            if (parsed == null) Ignore(T("字幕字号只能是 small（小）、medium（中）、large（大），或者 0.6 到 2 之间的数字。"));
            else if (Math.Abs(parsed.Value - now.Overlay.Size) > 0.005)
                Add(T("字幕字号"), OverlaySizeName(now.Overlay.Size), OverlaySizeName(parsed.Value), config => config.Overlay.Size = parsed.Value);
        }

        private void ReadUsage()
        {
            if (!_fields.TryGetValue("usage", out var field)) return;
            if (field.ValueKind != JsonValueKind.String)
            {
                Ignore(T($"忽略了格式不对的设置：{T("用多一点，还是省一点")}"));
                return;
            }
            var before = UsagePlan.Of(now.Translation.Usage);
            var plan = UsagePlan.All.FirstOrDefault(plan => plan.Mode.ToString().Equals(field.GetString()!.Trim(), StringComparison.OrdinalIgnoreCase));
            if (plan == null) Ignore(T("用量只能是 save（省着用）、normal（刚刚好）或 best（效果最好）。"));
            else if (plan != before) Add(T("用多一点，还是省一点"), T(before.Name), T(plan.Name), config => config.Translation.Usage = plan.Mode);
        }

        /// <summary>Only the amounts that can be picked in the window: a text from elsewhere must not take the limit away.</summary>
        private void ReadDailyLimit()
        {
            if (!_fields.TryGetValue("dailyLimit", out var field)) return;
            var limit = field.ValueKind == JsonValueKind.Number && field.TryGetDouble(out var number)
                ? UsageView.Limits.Select(choice => choice.Dollars).FirstOrDefault(dollars => dollars > 0 && Math.Abs(dollars - number) < 0.001)
                : 0;
            if (limit == 0) Ignore(T("每天最多花多少，只能是 0.15、0.3、0.75、1.5 或 3（美元）。"));
            else if (Math.Abs(limit - now.Translation.DailyLimit) > 0.001)
                Add(T("每天最多花多少"), LimitName(now.Translation.DailyLimit), LimitName(limit), config => config.Translation.DailyLimit = limit);

            string LimitName(double dollars) => dollars <= 0 ? T("不设上限") : UsageView.Money(UsageView.LimitIn(dollars, UsageView.InYuan(now.Translation)), UsageView.InYuan(now.Translation));
        }

        private void ReadHeadset()
        {
            if (!_fields.TryGetValue("headset", out var field)) return;
            if (field.ValueKind != JsonValueKind.String)
            {
                Ignore(T($"忽略了格式不对的设置：{T("VRChat 在哪里运行")}"));
                return;
            }
            var raw = field.GetString()!;
            if (Headset.Clean(raw).Length == 0)
            {
                if (now.Chatbox.OnHeadset)
                    Add(T("VRChat 在哪里运行"), now.Chatbox.Host, T("这台电脑（含连着的头显）"), config => config.Chatbox.Host = ChatboxConfig.ThisPc);
                return;
            }
            if (Headset.FindProblem(raw) is { } problem)
            {
                Ignore(problem);
                return;
            }
            // Everything the player says would go there.
            if (!Headset.IsAtHome(Headset.ReadAddress(raw)!))
            {
                Ignore(T("头显的地址要是家里网络里的，比如 192.168 开头的。"));
                return;
            }
            var address = Headset.ReadAddress(raw)!.ToString();
            if (!now.Chatbox.OnHeadset || now.Chatbox.Host != address)
                Add(T("VRChat 在哪里运行"),
                    now.Chatbox.OnHeadset ? now.Chatbox.Host : T("这台电脑（含连着的头显）"),
                    address,
                    config => config.Chatbox.Host = config.Chatbox.LastHeadset = address);
        }

        private void ReadGlossary()
        {
            if (!_fields.TryGetValue("glossary", out var field)) return;
            if (field.ValueKind != JsonValueKind.Object)
            {
                Ignore(T($"忽略了格式不对的设置：{T("我的词典")}"));
                return;
            }
            var added = new Dictionary<string, string>();
            var (hadInvalid, hadTooMany, accepted) = (false, false, 0);
            foreach (var entry in field.EnumerateObject())
            {
                if (entry.Value.ValueKind != JsonValueKind.String)
                {
                    hadInvalid = true;
                    continue;
                }
                var (term, meaning) = (entry.Name.Trim(), entry.Value.GetString()!.Trim());
                if (term.Length == 0 || meaning.Length == 0 || term.Length > MaxGlossaryTextLength || meaning.Length > MaxGlossaryTextLength
                    || HasHidden(term) || HasHidden(meaning) || term.IndexOfAny(['=', '＝']) >= 0)
                {
                    hadInvalid = true;
                    continue;
                }
                if (accepted >= MaxGlossaryEntries)
                {
                    hadTooMany = true;
                    continue;
                }
                accepted++;
                if (!now.Glossary.TryGetValue(term, out var existing) || existing != meaning) added[term] = meaning;
            }
            if (hadInvalid) Ignore(T("词典里有太长或不合适的条目，已经跳过。"));
            if (hadTooMany) Ignore(T("词典一次最多加 30 条，多出来的没有加。"));
            if (added.Count == 0) return;
            // The meanings go into every request to the translation model, so the player has to see them as well.
            var preview = string.Join(T("、"), added.Select(entry => $"{entry.Key} = {entry.Value}"));
            Add(T("我的词典"), T($"{now.Glossary.Count} 条"), T($"加上 {added.Count} 条（{preview}）"), config =>
            {
                foreach (var (term, meaning) in added) config.Glossary[term] = meaning;
            });
        }
    }

    private static void RefuseField(string name, JsonElement value, Action<string> ignore)
    {
        if (IsKeyField(name))
        {
            ignore(T("不会从这里读取 key：key 要直接贴到翻译器里，不要发到聊天里。"));
            return;
        }
        if (IsAddressField(name))
        {
            ignore(T("只能通过这种方式选择列表里的翻译服务，不能设置自定义地址。"));
            return;
        }

        // An AI may mimic config.json and nest sensitive fields inside an object such as "translation".
        if (value.ValueKind == JsonValueKind.Object)
        {
            var explained = false;
            foreach (var nested in value.EnumerateObject())
            {
                if (IsKeyField(nested.Name))
                {
                    ignore(T("不会从这里读取 key：key 要直接贴到翻译器里，不要发到聊天里。"));
                    explained = true;
                }
                else if (IsAddressField(nested.Name))
                {
                    ignore(T("只能通过这种方式选择列表里的翻译服务，不能设置自定义地址。"));
                    explained = true;
                }
            }
            if (explained) return;
        }

        ignore(T($"忽略了不支持的设置：{Short(name)}"));
    }

    private static bool IsKeyField(string name)
    {
        var normalized = NormalizeKey(name);
        if (normalized.Contains("hotkey")) return false;
        return normalized is "apikey" or "key" or "token" or "secret" or "password" or "auth" or "authorization" or "bearer" or "pulsoid" or "apikeyenv"
            || normalized.Contains("apikey") || normalized.Contains("token") || normalized.Contains("secret") || normalized.Contains("password");
    }

    private static bool IsAddressField(string name) =>
        NormalizeKey(name) is "baseurl" or "url" or "apiurl" or "endpoint" or "host" or "server" or "address" or "proxy" or "apiaddress";

    private static string NormalizeKey(string name) =>
        string.Concat(name.Where(c => c is not ('_' or '-' or ' '))).ToLowerInvariant();

    private static bool HasSavedKey(AppConfig now, Service service) =>
        now.Translation.Saved.GetValueOrDefault(service.BaseUrl)?.ApiKey is { Length: > 0 }
        || now.Translation.BaseUrl == service.BaseUrl && now.Translation.ResolveApiKey().Length > 0;

    private static bool IsValidModel(string model) =>
        model.Length <= MaxModelLength && !HasHidden(model) && !model.Any(char.IsWhiteSpace)
        && !model.Contains("://", StringComparison.Ordinal) && !model.Contains('\\') && !model.Contains("..", StringComparison.Ordinal);

    /// <summary>Whether there is something in the text that cannot be seen, or that makes it look different from what it is.</summary>
    private static bool HasHidden(string text) => text.EnumerateRunes().Any(rune => rune.Value is not (ZeroWidthJoiner or ZeroWidthNonJoiner) && Rune.GetUnicodeCategory(rune) is
        UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator or UnicodeCategory.OtherNotAssigned);

    /// <summary>The first holds the parts of many emoji together, the second keeps letters of Persian words apart.</summary>
    private const int ZeroWidthJoiner = 0x200D, ZeroWidthNonJoiner = 0x200C;

    private static string? FindTargetLanguage(string code) =>
        Languages.Targets.FirstOrDefault(target => target.Equals(code, StringComparison.OrdinalIgnoreCase));

    private static string OnOff(bool value) => value ? T("开") : T("关");

    private static string ModelLabel(string model) => model.Length > 0 ? model : T("未选");

    private static string AlsoToLabel(IReadOnlyList<string> codes) =>
        codes.Count == 0 ? T("不用") : string.Join(T("、"), codes.Select(Languages.WrittenName));

    private static string TemplatePreview(string stored) =>
        Placeholders.ToShown(stored).Replace("\n", " / ");

    private static string VrPlaceName(VrPlace place) => place switch
    {
        VrPlace.Eyes => T("眼前下方"),
        VrPlace.Wrist => T("左手腕上"),
        _ => T("不显示"),
    };

    private static string OverlayStyleName(OverlayStyle style) => style switch
    {
        OverlayStyle.Comic => T("漫画"),
        OverlayStyle.Subtitle => T("字幕"),
        OverlayStyle.Bar => T("黑条"),
        OverlayStyle.Candy => T("糖果"),
        _ => T("气泡"),
    };

    private static string OverlaySizeName(double size) => OverlayLayout.MatchSize(size) switch
    {
        OverlaySize.Small => T("小"),
        OverlaySize.Medium => T("中"),
        OverlaySize.Large => T("大"),
        _ => $"{size:0.##}x",
    };

    private static string UiLanguageName(string code)
    {
        if (code.Length == 0)
        {
            var own = Texts.Choices.First(choice => choice.Code == Texts.OfWindows).Name;
            return T($"跟随 Windows（{own}）");
        }
        return Texts.Choices.FirstOrDefault(choice => choice.Code == code).Name ?? code;
    }

    private static string Short(string text)
    {
        text = string.Concat(text.Trim().Select(c => HasHidden(c.ToString()) ? ' ' : c));
        return text.Length <= 24 ? text : text[..24] + "…";
    }

    // ---- Service name lookup ----

    private static (Service Service, string? Model)? FindService(string raw)
    {
        raw = raw.Trim();
        if (raw.Length == 0 || raw.Contains("://", StringComparison.Ordinal)) return null;
        var key = NormalizeService(raw);
        if (key.Length == 0) return null;
        if (ServiceAliases.Value.TryGetValue(key, out var found)) return found;
        if (key.Length > 2 && key.EndsWith("ai", StringComparison.Ordinal) && ServiceAliases.Value.TryGetValue(key[..^2], out found))
            return found;
        return null;
    }

    private static Dictionary<string, (Service Service, string? Model)> BuildServiceAliases()
    {
        var map = new Dictionary<string, (Service Service, string? Model)>(StringComparer.OrdinalIgnoreCase);
        using var table = OpenTable();

        // Its twin abroad has the same name with an addition.
        AddFor("volces.com", "doubao");
        foreach (var service in Service.All)
        {
            AddName(service.Name, service);
            if (table.RootElement.TryGetProperty(service.Name, out var translations))
                foreach (var entry in translations.EnumerateObject()) AddName(entry.Value.GetString()!, service);
        }

        // Common English spellings and platform names chat AIs often write.
        AddModel(Service.BuiltIn, LocalModel.Standard.Name, "local");
        AddModel(Service.BuiltIn, LocalModel.Light.Name, "locallight", "lmt60", "lmt600.6b");
        AddModel(Service.BuiltIn, LocalModel.Tiny.Name, "localtiny", "firefoxtranslations", "firefox");
        AddFor(Service.BuiltIn.BaseUrl, "builtin", "offline", "thispc", "pc");
        AddFor(Service.Ollama.BaseUrl, "ollama", "localollama");
        AddFor("index-translate.bilibili.com", "bilibili", "bili", "bilibiliindex", "indextranslate", "indextranslateonline", "index");
        AddFor("bigmodel.cn", "zhipu", "zhipuai", "glm", "bigmodel", "chatglm");
        AddFor("deepseek.com", "deepseek");
        AddFor("siliconflow.cn", "siliconflow");
        AddFor("dashscope.aliyuncs.com", "qwen", "dashscope", "aliyun", "alibaba", "alibabacloud", "bailian", "tongyi", "qianwen");
        AddFor("openrouter.ai", "openrouter");
        AddFor("groq.com", "groq");
        AddFor("googleapis.com", "gemini", "google", "googlegemini", "aistudio", "googleaistudio");
        AddFor("volces.com", "doubao", "ark", "volcengine", "volcanoengine", "volcanoark", "volcengineark", "bytedance");
        AddFor("bytepluses.com", "byteplus", "modelark", "byteplusmodelark", "doubaobyteplus", "seed");
        AddFor("api.openai.com", "openai", "chatgpt", "gpt");
        AddFor("anthropic.com", "claude", "anthropic", "claudeai", "anthropicclaude");
        return map;

        void AddName(string name, Service service)
        {
            map.TryAdd(NormalizeService(name), (service, null));
            var open = name.IndexOfAny(['(', '（']);
            if (open <= 0) return;
            map.TryAdd(NormalizeService(name[..open]), (service, null));
            var close = name.IndexOfAny([')', '）'], open + 1);
            if (close > open + 1) map.TryAdd(NormalizeService(name[(open + 1)..close]), (service, null));
        }

        void AddModel(Service service, string model, params string[] aliases)
        {
            foreach (var alias in aliases) map.TryAdd(alias, (service, model));
        }

        void AddFor(string hostPart, params string[] aliases)
        {
            var service = Service.All.FirstOrDefault(s => s.BaseUrl.Contains(hostPart, StringComparison.OrdinalIgnoreCase));
            if (service == null) return;
            foreach (var alias in aliases) map.TryAdd(alias, (service, null));
        }
    }

    private static string NormalizeService(string text) =>
        string.Concat(text.Where(c => !char.IsWhiteSpace(c) && c is not ('-' or '_' or '(' or ')' or '（' or '）'))).ToLowerInvariant();
}
