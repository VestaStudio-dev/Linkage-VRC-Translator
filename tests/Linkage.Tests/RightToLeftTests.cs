namespace VrcTranslator.Tests;

/// <summary>Arabic, Persian and Urdu for a chatbox that puts one character after the other from left to right.</summary>
public sealed class RightToLeftTests
{
    /// <summary>"Hello" in Arabic, and how it has to be sent: the last letter first, each in its joined shape.</summary>
    private const string Hello = "مرحبا", Sent = "\uFE8E\uFE92\uFEA3\uFEAE\uFEE3";

    [Theory]
    [InlineData(Hello, Sent)]
    // Lam and alef become one character, also with a mark between them.
    [InlineData("سلام", "\uFEE1\uFEFC\uFEB3")]
    [InlineData("سلَام", "\uFEE1\u064E\uFEFC\uFEB3")]
    // Letters join across marks. A mark is drawn over what follows it.
    [InlineData("شُكْرًا", "\uFE8D\u064B\uFEAE\u0652\uFEDC\u064F\uFEB7")]
    // Persian: the invisible character keeps two letters apart and is not sent itself.
    [InlineData("می\u200Cخواهم", "\uFEE2\uFEEB\uFE8D\uFEEE\uFEA7\uFBFD\uFEE3")]
    [InlineData("پژگچ", "\uFB7B\uFB94\uFB8B\uFB58")]
    // Urdu.
    [InlineData("ٹھیک ہے", "\uFBAF\uFBA8 \uFB8F\uFBFF\uFBAD\uFB68")]
    [InlineData("ڈڑںۓ", "\uFBB0\uFB9E\uFB8C\uFB88")]
    // A stretched word.
    [InlineData("مـم", "\uFEE2ـ\uFEE3")]
    public void Letters_are_joined_and_the_last_one_comes_first(string text, string sent) =>
        Assert.Equal(sent, RightToLeft.ForChatbox(text));

    [Theory]
    [InlineData("W VRC 3.5 (W)!", "!(S) VRC 3.5 S")]
    [InlineData("W 10:30 VRChat", "VRChat 10:30 S")]
    [InlineData("W -5 50% ۱۲", "۱۲ 50% -5 S")]
    [InlineData("W 2026-12-30.", ".2026-12-30 S")]
    [InlineData("W، W؟", "؟S ،S")]
    [InlineData("【 W 】 «W»", "«S» 【 S 】")]
    // Emoji and faces. This one would look sad with its eyes swapped.
    [InlineData("W 👍🏽 👨‍👩‍👧 ♡", "♡ 👨‍👩‍👧 👍🏽 S")]
    [InlineData("♡ W ♡ (`Д´)", "(`Д´) ♡ S ♡")]
    [InlineData("W VRChat \\(^o^)/", "\\(^o^)/ VRChat S")]
    // A name at the beginning does not turn an Arabic sentence into an English one.
    [InlineData("VRChat W W", "S S VRChat")]
    [InlineData("I say W to you!", "I say S to you!")]
    // Only the lines that need it.
    [InlineData("W!\nHello (you)!", "!S\nHello (you)!")]
    public void Names_numbers_brackets_and_faces_stay_readable(string text, string sent) =>
        Assert.Equal(sent.Replace("S", Sent), RightToLeft.ForChatbox(text.Replace("W", Hello)));

    [Theory]
    [InlineData("")]
    [InlineData("Hello (you)! 3.5\n你好 👨‍👩‍👧 שלום\n")]
    [InlineData("(•̀ᴗ•́)و ٩(◕‿◕)۶")]
    [InlineData("a\u200Cb\u200F")]
    public void Everything_else_is_sent_as_it_is(string text) => Assert.Same(text, RightToLeft.ForChatbox(text));

    [Fact]
    public void The_first_words_stand_on_the_first_line()
    {
        var lines = RightToLeft.ForChatbox($"{Hello} one {Hello} two {Hello} three {Hello} {Hello} four {Hello}").Split('\n');

        Assert.Equal([$"two {Sent} one {Sent}", $"{Sent} {Sent} three {Sent}", $"{Sent} four"], lines);
    }

    [Fact]
    public void Turns_the_page_when_its_own_lines_are_too_many()
    {
        // Two of these are too wide for a line, so eleven of them need eleven, although they are only 142 characters.
        var text = string.Join(' ', Enumerable.Repeat("والاستقلالية", 11));
        var pages = ChatboxFrame.Layout("{译文}", text, "", "", Chatbox.MaxLength);

        Assert.Equal(2, pages.Count);
        Assert.All(pages, page => Assert.InRange(RightToLeft.ForChatbox(page).Split('\n').Length, 1, ChatboxFrame.MaxLines));
    }

    [Fact]
    public void Any_text_stays_within_the_limits_and_loses_nothing()
    {
        string[] words = [Hello, "سلام", "می\u200Cخواهم", "ہے", "والاستقلالية", "VRChat", "10:30", "-5", "👍🏽", "(>ω<)", "extraordinarily"];
        var random = new Random(1);
        for (var run = 0; run < 500; run++)
        {
            var text = string.Join(' ', Enumerable.Range(0, random.Next(1, 60)).Select(_ => words[random.Next(words.Length)]));
            var pages = ChatboxFrame.Layout("{译文}", text, "", "", Chatbox.MaxLength);
            Assert.Equal(text, string.Join(' ', pages));

            var sent = pages.Select(RightToLeft.ForChatbox).ToList();
            Assert.All(sent, page =>
            {
                Assert.InRange(page.Length, 1, Chatbox.MaxLength);
                Assert.InRange(page.Split('\n').Length, 1, ChatboxFrame.MaxLines);
            });
            Assert.Equal(text.Split(' ').Select(RightToLeft.ForChatbox).Order(StringComparer.Ordinal),
                sent.SelectMany(page => page.Split(' ', '\n')).Order(StringComparer.Ordinal));
        }
    }
}
