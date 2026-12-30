namespace VrcTranslator.Tests;

public class SpokenTextTests
{
    [Theory]
    [InlineData("en", "Your avatar is so cute! Where did you get it?", "Your avatar is so cute!", "Where did you get it?")]
    // Short ones stay together.
    [InlineData("en", "Hi! Oh wow. I love that song so much.", "Hi! Oh wow. I love that song so much.")]
    [InlineData("en", "I have been waiting for you all day. Bye!", "I have been waiting for you all day. Bye!")]
    [InlineData("en", "It costs about 3.5 dollars on vrchat.com right now", "It costs about 3.5 dollars on vrchat.com right now")]
    [InlineData("en", "She said \"never come back here.\" Then she left me alone.", "She said \"never come back here.\"", "Then she left me alone.")]
    [InlineData("en", "Are you really sure about it?!... Then we should go now.", "Are you really sure about it?!...", "Then we should go now.")]
    [InlineData("ja", "そのアバターかわいい！どこで買ったの？", "そのアバターかわいい！", "どこで買ったの？")]
    [InlineData("zh", "你这个模型好可爱！哪里买的？", "你这个模型好可爱！", "哪里买的？")]
    [InlineData("hi", "आपका अवतार बहुत प्यारा है। आपने इसे कहाँ से लिया है?", "आपका अवतार बहुत प्यारा है।", "आपने इसे कहाँ से लिया है?")]
    public void Cuts_text_into_sentences(string language, string text, params string[] parts) =>
        Assert.Equal(parts, SpokenText.Split(text, language));

    [Theory]
    [InlineData("en", "You're so cute 😍❤️✨")]
    [InlineData("en", "<laugh>You're so cute</laugh> <3")]
    public void Leaves_out_what_nobody_would_say(string language, string text)
    {
        var spoken = string.Join(' ', SpokenText.Split(text, language));
        Assert.Contains("You're so cute", spoken);
        Assert.DoesNotContain(spoken, c => "<>❤\uFE0F✨".Contains(c) || char.IsSurrogate(c));
    }

    [Theory]
    [InlineData("en", "You're here~ I missed you~", "You're here,  I missed you")]
    [InlineData("en", "Really~?!", "Really?!")]
    [InlineData("ja", "すご〜い", "すごーい")]
    [InlineData("zh", "你来啦～我等你好久了～", "你来啦, 我等你好久了")]
    [InlineData("ja", "VRChatで遊ぼう", "ブイアールチャットで遊ぼう")]
    [InlineData("ko", "VRChat에서 놀자", "브이알챗에서 놀자")]
    [InlineData("en", "Let's play VRChat", "Let's play VRChat")]
    public void Changes_what_the_voices_would_get_wrong(string language, string text, string spoken) =>
        Assert.Equal([spoken], SpokenText.Split(text, language));

    [Theory]
    [InlineData("")]
    [InlineData("  \n ")]
    [InlineData("😍!!")]
    [InlineData("...")]
    public void Says_nothing_when_there_are_no_words(string text) => Assert.Empty(SpokenText.Split(text, "en"));

    [Fact]
    public void Starts_a_long_sentence_with_a_short_part_and_loses_nothing()
    {
        var text = "Well, so yesterday I went to that new world everybody is talking about, and first nobody was there, "
                   + "but then suddenly the whole group of people from last week came in, and we danced until four in the morning";
        var parts = SpokenText.Split(text, "en");
        Assert.InRange(parts.Count, 2, 4);
        Assert.InRange(parts[0].Length, 20, 80);
        Assert.Equal(text, string.Join(' ', parts));
    }

    [Theory]
    [InlineData('a')]
    [InlineData('あ')]
    public void Even_text_without_any_breaks_is_cut_somewhere(char letter)
    {
        var parts = SpokenText.Split(new string(letter, 2000), "ja");
        Assert.True(parts.Count > 2);
        Assert.Equal(2000, parts.Sum(part => part.Length));
    }
}
