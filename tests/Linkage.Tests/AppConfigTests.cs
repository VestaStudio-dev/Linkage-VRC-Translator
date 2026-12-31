namespace VrcTranslator.Tests;

public class AppConfigTests
{
    [Fact]
    public void Example_config_loads_despite_its_comments()
    {
        var config = AppConfig.Load(Path.Combine(AppContext.BaseDirectory, "config.example.json"));

        // Checks that each section is read, without pinning the example's exact values.
        Assert.Contains(config.From, Languages.Spoken);
        Assert.NotEqual(config.To, Languages.EnglishName(config.To));
        Assert.True(Uri.IsWellFormedUriString(config.Translation.BaseUrl, UriKind.Absolute));
        Assert.NotEmpty(config.Translation.Model);
        Assert.Equal("avatar", config.Glossary["模型"]);
        Assert.Equal(9000, config.Chatbox.Port);
        Assert.True(config.Chatbox.Clean);
        Assert.InRange(config.Speech.MinSilence, 0.1f, 2f);
    }

    /// <summary>Written by hand, by an AI or by a later version. The whole file would count as broken otherwise, and every key in it be gone.</summary>
    [Fact]
    public void One_strange_value_does_not_throw_the_other_settings_away()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, """
                { "from": "ja", "translation": { "usage": "Saver", "dailyLimit": "0.5" }, "chatbox": { "port": "9010" }, "extras": { "vrSubtitles": "ceiling" }, "later": { "a": 1 } }
                """);
            var config = AppConfig.Load(path);
            Assert.Equal("ja", config.From);
            Assert.Equal(UsageMode.Normal, config.Translation.Usage);
            Assert.Equal(0.5, config.Translation.DailyLimit);
            Assert.Equal(9010, config.Chatbox.Port);
            Assert.Equal(VrPlace.Off, config.Extras.VrSubtitles);

            (config.Translation.Usage, config.Extras.VrSubtitles) = (UsageMode.Best, VrPlace.Wrist);
            config.Save(path);
            config = AppConfig.Load(path);
            Assert.Equal((UsageMode.Best, VrPlace.Wrist), (config.Translation.Usage, config.Extras.VrSubtitles));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void What_makes_no_sense_in_the_file_does_not_stop_the_translator()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, """
                {
                  "alsoTo": [null, "", "ja"], "blockedWords": [null, " ", "bad"], "glossary": { "a": null, "b": "c" },
                  "speech": { "minSilence": -3, "maxSpeech": 0, "threads": 0, "vadThreshold": 7 },
                  "translation": { "timeoutSeconds": 0, "contextTurns": -1, "baseUrl": "nonsense", "saved": { "x": null } },
                  "chatbox": { "port": 99999, "minIntervalMs": 0, "pageHoldMs": -5 },
                  "overlay": { "style": "nonsense", "size": -3, "left": 9, "top": -4, "width": 0 }
                }
                """);
            var config = AppConfig.Load(path);

            Assert.Equal(["ja"], config.AlsoTo);
            Assert.Equal(["bad"], config.BlockedWords);
            Assert.Equal(["b"], config.Glossary.Keys);
            Assert.Empty(config.Translation.Saved);
            Assert.InRange(config.Speech.MinSilence, 0.1f, 5);
            Assert.InRange(config.Speech.MaxSpeech, 2, 60);
            Assert.InRange(config.Speech.VadThreshold, 0.05f, 0.95f);
            Assert.InRange(config.Speech.Threads, 1, Environment.ProcessorCount);
            Assert.InRange(config.Translation.TimeoutSeconds, 2, 300);
            Assert.Equal(0, config.Translation.ContextTurns);
            Assert.Equal(new ChatboxConfig().Port, config.Chatbox.Port);
            Assert.True(config.Chatbox.MinIntervalMs >= 500 && config.Chatbox.PageHoldMs >= 500);
            Assert.Equal(OverlayStyle.Bubble, config.Overlay.Style);
            Assert.Equal(OverlayLayout.MediumSize, config.Overlay.Size);
            Assert.Equal(OverlayLayout.DefaultLeft, config.Overlay.Left);
            Assert.Equal(OverlayLayout.DefaultTop, config.Overlay.Top);
            Assert.Equal(OverlayLayout.DefaultWidth, config.Overlay.Width);
            Assert.NotNull(config.Translation.FindMissing());
            using var translator = new ChatTranslator(config);
            Assert.False(translator.IsLocal);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Missing_settings_keep_their_defaults_and_null_turns_reasoning_effort_off()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, """{ "to": "ja", "translation": { "reasoningEffort": null, }, }""");
            var config = AppConfig.Load(path);

            Assert.Equal("ja", config.To);
            Assert.Null(config.Translation.ReasoningEffort);
            Assert.Equal(new TranslationConfig().Model, config.Translation.Model);
            Assert.Equal(new ChatboxConfig().MinIntervalMs, config.Chatbox.MinIntervalMs);
            Assert.True(config.Chatbox.Clean);
            Assert.True(config.Overlay.Enabled);
            Assert.Equal(OverlayStyle.Bubble, config.Overlay.Style);
            Assert.Equal(OverlayLayout.MediumSize, config.Overlay.Size);
            Assert.False(config.Overlay.Original);
            Assert.False(config.Overlay.Own);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Clean_chatbox_defaults_to_on_for_new_and_old_configs_and_saves_its_value()
    {
        Assert.True(new AppConfig().Chatbox.Clean);
        var chatbox = new AppConfig().Chatbox;
        chatbox.Frame = "♪ {译文}";
        chatbox.ShowOriginal(true);
        Assert.Equal((false, "♪ {译文}\n{原文}"), (chatbox.Clean, chatbox.Frame));
        chatbox.ShowOriginal(false);
        Assert.True(chatbox.Clean);
        Assert.True(AppConfig.Default().Chatbox.Clean);

        var path = Path.GetTempFileName();
        try
        {
            // An old file from before clean mode existed, using the removed "translation only" preset.
            File.WriteAllText(path, """{ "chatbox": { "frame": "{译文} {表情}" } }""");
            var old = AppConfig.Load(path);
            Assert.True(old.Chatbox.Clean);
            Assert.Equal("{译文} {表情}", old.Chatbox.Frame);

            old.Chatbox.Clean = false;
            old.Save(path);
            Assert.False(AppConfig.Load(path).Chatbox.Clean);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Overlay_accepts_named_sizes_and_recovers_from_wrong_json_types()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, """{ "overlay": { "style": "candy", "size": "large", "left": "bad", "top": null, "width": 0.5, "original": true, "own": true } }""");
            var config = AppConfig.Load(path);

            Assert.Equal(OverlayStyle.Candy, config.Overlay.Style);
            Assert.Equal(OverlayLayout.LargeSize, config.Overlay.Size);
            Assert.Equal(OverlayLayout.DefaultLeft, config.Overlay.Left);
            Assert.Equal(OverlayLayout.DefaultTop, config.Overlay.Top);
            Assert.Equal(0.5, config.Overlay.Width);
            Assert.True(config.Overlay.Original);
            Assert.True(config.Overlay.Own);

            File.WriteAllText(path, """{ "overlay": { "size": 99, "left": 0.9, "width": 0.5 } }""");
            var clamped = AppConfig.Load(path);
            Assert.Equal(OverlayLayout.MaxSize, clamped.Overlay.Size);
            Assert.Equal(0.5, clamped.Overlay.Left);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Keeps_the_default_where_a_file_says_null()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, """{ "translation": null, "to": null, "chatbox": { "frame": null }, "extras": { "hotkey": null } }""");
            var config = AppConfig.Load(path);
            Assert.Equal("en", config.To);
            Assert.NotEmpty(config.Translation.BaseUrl);
            Assert.Equal(ChatboxFrame.Default, config.Chatbox.Frame);
            Assert.Equal("", config.Extras.Hotkey);

            // Here null means something: do not send it at all.
            File.WriteAllText(path, """{ "translation": { "reasoningEffort": null } }""");
            Assert.Null(AppConfig.Load(path).Translation.ReasoningEffort);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
