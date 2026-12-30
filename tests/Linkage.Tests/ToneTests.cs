namespace VrcTranslator.Tests;

public class ToneTests
{
    [Fact]
    public void Built_in_model_uses_natural_tone_without_losing_the_saved_choice()
    {
        var config = AppConfig.Default();
        config.Translation.SwitchTo(Service.BuiltIn.BaseUrl, LocalModel.Standard.Name);
        Assert.False(Tone.Supported(config));

        foreach (var tone in Tone.All)
        {
            config.Tone = tone.Id;
            Assert.Equal(Tone.Natural, Tone.InUse(config));
            Assert.Equal(tone.Id, config.Tone);
        }

        // Switching to a cloud service brings the saved choice back.
        config.Tone = "cute";
        config.Translation.SwitchTo(Service.Cloud.BaseUrl, Service.Cloud.DefaultModel);
        Assert.True(Tone.Supported(config));
        Assert.Equal("cute", Tone.InUse(config).Id);

        // Switching back hides it again without forgetting it.
        config.Translation.SwitchTo(Service.BuiltIn.BaseUrl, LocalModel.Standard.Name);
        Assert.False(Tone.Supported(config));
        Assert.Equal(Tone.Natural, Tone.InUse(config));
        Assert.Equal("cute", config.Tone);
    }

    [Theory]
    [InlineData("https://index-translate.bilibili.com/v1")]
    [InlineData("https://api.deepseek.com/v1")]
    [InlineData("http://127.0.0.1:11434/v1")]
    [InlineData("http://127.0.0.1:1234/v1")]
    public void Other_services_use_the_chosen_tone_and_fall_back_to_natural_when_unknown(string address)
    {
        var config = new AppConfig { Tone = "happy", Translation = { BaseUrl = address } };
        Assert.True(Tone.Supported(config));
        Assert.Equal("happy", Tone.InUse(config).Id);

        config.Tone = "unknown";
        Assert.Equal(Tone.Natural, Tone.InUse(config));
    }

    [Fact]
    public void System_prompt_leaves_tone_out_for_the_built_in_model()
    {
        var config = new AppConfig { Tone = "cute", Translation = { BaseUrl = Service.BuiltIn.BaseUrl, Model = LocalModel.Standard.Name } };
        var builtInPrompt = ChatTranslator.BuildSystemPrompt(config);
        Assert.DoesNotContain(Tone.Find("cute").Style, builtInPrompt);

        config.Translation.SwitchTo(Service.Cloud.BaseUrl, Service.Cloud.DefaultModel);
        var cloudPrompt = ChatTranslator.BuildSystemPrompt(config);
        Assert.Contains(Tone.Find("cute").Style, cloudPrompt);
        Assert.Equal("cute", config.Tone);
    }

    [Fact]
    public void Chinese_tone_instructions_exist_for_every_tone_except_natural()
    {
        Assert.Empty(Tone.Natural.InChinese);
        Assert.Empty(Tone.Natural.InstructionsInChinese);
        foreach (var tone in Tone.All.Where(tone => tone != Tone.Natural))
        {
            Assert.NotEmpty(tone.InChinese);
            Assert.Contains(tone.InChinese, tone.InstructionsInChinese);
            Assert.Contains(tone.Examples[0], tone.InstructionsInChinese);
        }
    }
}
