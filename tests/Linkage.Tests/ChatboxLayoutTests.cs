using System.Text;

namespace VrcTranslator.Tests;

public class ChatboxLayoutTests
{
    [Fact]
    public void Original_goes_under_the_translation() =>
        Assert.Equal(["Hello\n你好"], Layout("Hello", "你好", showOriginal: true));

    [Fact]
    public void Original_is_left_out_when_turned_off() =>
        Assert.Equal(["Hello"], Layout("Hello", "你好", showOriginal: false));

    [Fact]
    public void Original_is_shown_only_while_both_fit()
    {
        var translation = new string('a', 100);
        var fits = new string('b', Chatbox.MaxLength - 101); // One character goes to the line break.

        Assert.Equal([$"{translation}\n{fits}"], Layout(translation, fits, true));
        Assert.Equal([translation], Layout(translation, fits + "b", true));
    }

    [Theory]
    [InlineData('a', 144, 1)]
    [InlineData('a', 145, 2)]
    // Nine lines, as measured in the game: 15 of these to a line, or 16 Korean ones.
    [InlineData('あ', 135, 1)]
    [InlineData('あ', 136, 2)]
    [InlineData('字', 135, 1)]
    [InlineData('字', 136, 2)]
    [InlineData('아', 144, 1)]
    public void Only_text_over_the_limit_is_split(char letter, int length, int pages)
    {
        var text = new string(letter, length);
        var shown = Layout(text, "", false);
        Assert.Equal(pages, shown.Count);
        Assert.Equal(text, string.Concat(shown));
    }

    [Theory]
    [InlineData("", 1)]
    [InlineData("あいうえおかきくけこさしすせそ", 1)]
    [InlineData("あいうえおかきくけこさしすせそた", 2)]
    [InlineData("あいうえおかきくけこさしすせそ ", 1)] // The space stays at the end of the first line.
    [InlineData("아야어여오요우유으이가나다라마바", 1)]
    [InlineData("아야어여오요우유으이가나다라마바사", 2)]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAA", 1)]
    [InlineData("Hello\n你好\n안녕", 3)]
    public void Lines_that_VRChat_starts_by_itself_count_too(string text, int lines) =>
        Assert.Equal(lines, ChatboxFrame.CountLines(text));

    [Fact]
    public void The_original_is_left_out_when_it_would_push_the_end_off_the_box()
    {
        // 5 and 4 lines, then 5 and 5: fewer than 144 characters both times.
        var translation = new string('あ', 70);
        Assert.Equal([$"{translation}\n{new string('字', 60)}"], Layout(translation, new string('字', 60), true));
        Assert.Equal([translation], Layout(translation, new string('字', 61), true));
    }

    [Fact]
    public void Decoration_that_takes_most_of_the_lines_is_dropped_instead_of_cutting_scraps()
    {
        const string frame = "1\n2\n3\n4\n{译文}\n5\n6\n7";
        Assert.Equal([frame.Replace("{译文}", "Hello")], ChatboxFrame.Layout(frame, "Hello", "", "", Chatbox.MaxLength));

        var text = new string('あ', 100);
        Assert.Equal([text], ChatboxFrame.Layout(frame, text, "", "", Chatbox.MaxLength));
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("", true)]
    [InlineData("   ", false)]
    public void Nothing_to_say_gives_no_pages(string translation, bool showOriginal) =>
        Assert.Empty(Layout(translation, "", showOriginal));

    [Fact]
    public void Turns_the_page_at_a_line_break_between_languages_instead_of_cutting_the_next_one()
    {
        const string first = "That world was really cozy, let's come back together tomorrow!";
        const string second = "あのワールドすごく居心地よかったね、また明日も一緒に遊びに来ようよ！";
        const string third = "저 월드 정말 아늑하고 좋았어. 내일도 꼭 같이 놀러 오자! 오늘 만난 친구들한테도 꼭 알려 주자.";
        var joined = $"{first}\n{second}\n{third}";
        Assert.True(joined.Length > Chatbox.MaxLength);

        Assert.Equal([$"{first}\n{second}", third], Layout(joined, "", false));

        // Even when the first two languages fill the whole page right up to the break.
        var padded = first + new string('!', Chatbox.MaxLength - first.Length - second.Length - 1);
        Assert.Equal([$"{padded}\n{second}", third], Layout($"{padded}\n{second}\n{third}", "", false));
    }

    [Theory]
    [InlineData(". ")]
    [InlineData("? ")]
    [InlineData("。")]
    [InlineData("！")]
    public void Breaks_after_a_sentence_even_when_a_later_word_break_exists(string end)
    {
        var first = new string('a', 90) + end;
        var second = string.Join(' ', Enumerable.Repeat("word", 20));

        Assert.Equal([first.Trim(), second], Layout(first + second, "", false));
    }

    [Fact]
    public void Breaks_between_words_when_no_sentence_ends_in_the_second_half()
    {
        var text = "Oh. " + string.Join(' ', Enumerable.Repeat("banana", 40));
        var pages = Layout(text, "", false);

        Assert.True(pages[0].Length > Chatbox.MaxLength / 2, "The early full stop would waste most of the page.");
        Assert.Equal(text.Split(' '), pages.SelectMany(page => page.Split(' ')));
    }

    [Theory]
    [InlineData("3.5")]
    [InlineData("10,000")]
    public void Does_not_break_inside_a_number(string number)
    {
        // The number starts at character 139, so it crosses the end of the first page or sits right before it.
        var text = $"{string.Concat(Enumerable.Repeat("word ", 27))}now {number} million people were there";
        var pages = Layout(text, "", false);

        Assert.Equal(text.Split(' '), pages.SelectMany(page => page.Split(' ')));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void Never_splits_a_surrogate_pair(int offset)
    {
        var text = new string('字', offset) + string.Concat(Enumerable.Repeat("😀", 150));
        var pages = Layout(text, "", false);

        Assert.All(pages, AssertValidPage);
        Assert.Equal(text, string.Concat(pages));
    }

    [Theory]
    [InlineData("👍🏽")]
    [InlineData("👨‍👩‍👧")]
    [InlineData("🇯🇵")]
    public void Never_splits_an_emoji_made_of_several_characters(string emoji)
    {
        for (var offset = 0; offset < emoji.Length; offset++)
        {
            var pages = Layout(new string('字', offset) + string.Concat(Enumerable.Repeat(emoji, 60)), "", false);
            Assert.All(pages, page => Assert.Equal("", page.Trim('字').Replace(emoji, "")));
        }
    }

    [Fact]
    public void Never_has_more_lines_than_VRChat_shows()
    {
        var frame = "1\n2\n3\n4\n5\n{译文}\n{原文}\n6\n7\n8";
        Assert.All(ChatboxFrame.Layout(frame, "Hello", "你好", "", Chatbox.MaxLength), page => Assert.InRange(page.Split('\n').Length, 1, ChatboxFrame.MaxLines));
        Assert.Contains("Hello", ChatboxFrame.Layout(frame, "Hello", "你好", "", Chatbox.MaxLength)[0]);
        Assert.Equal(ChatboxFrame.MaxLines, ChatboxFrame.FillIdle(string.Join('\n', Enumerable.Range(1, 12)), "").Split('\n').Length);
    }

    [Fact]
    public void Any_text_stays_within_the_limit_and_loses_nothing()
    {
        string[] parts = ["word", "a", "你好", "，", "。", ". ", " ", "! ", "😀", "extraordinarily", "、", "\n", "ですね"];
        var random = new Random(1);
        for (var run = 0; run < 500; run++)
        {
            var text = string.Concat(Enumerable.Range(0, random.Next(400)).Select(_ => parts[random.Next(parts.Length)]));
            var pages = Layout(text, "", false);

            Assert.All(pages, AssertValidPage);
            Assert.Equal(WithoutSpaces(text), WithoutSpaces(string.Concat(pages)));
        }
    }

    [Fact]
    public void Decoration_goes_around_every_page()
    {
        var pages = ChatboxFrame.Layout("♡ {译文} ♡ {表情}\n{原文}", new string('字', 200), "原文", "(>ω<)", Chatbox.MaxLength);

        Assert.Equal(2, pages.Count);
        Assert.All(pages, page => Assert.Matches("^♡ 字+ ♡ \\(>ω<\\)$", page));
        Assert.All(pages, AssertValidPage);
    }

    [Theory]
    [InlineData("♡ {译文} ♡ {表情}\n{原文}", "", "♡ Hi ♡\n你好")] // No gap where the emoji would be.
    [InlineData("{表情} {译文}\r\n— {原文}", "☆", "☆ Hi\n— 你好")]
    [InlineData("{原文} = {译文}", "☆", "你好 = Hi")]
    [InlineData("no placeholder", "☆", "Hi ☆\n你好")] // Falls back to the default frame.
    public void Placeholders_are_filled_in(string frame, string emoji, string expected) =>
        Assert.Equal([expected], ChatboxFrame.Layout(frame, "Hi", "你好", emoji, Chatbox.MaxLength));

    [Theory]
    [InlineData(100)]
    [InlineData(200)]
    public void Decoration_that_leaves_no_room_is_dropped(int length)
    {
        var frame = new string('♡', length) + "{译文}{译文}";
        var text = new string('字', 60);

        Assert.Equal([text], ChatboxFrame.Layout(frame, text, "", "", Chatbox.MaxLength));
    }

    [Fact]
    public void Every_preset_shows_the_translation_and_fits()
    {
        Assert.DoesNotContain(ChatboxFrame.Presets, preset => preset.Name == "只有译文");
        Assert.Contains(ChatboxFrame.Original, ChatboxFrame.Default);
        Assert.All(ChatboxFrame.Presets, preset =>
        {
            var dirty = Assert.Single(ChatboxFrame.Layout(preset.Template, "Hello", "你好", "(>ω<)", Chatbox.MaxLength, clean: false));
            Assert.Contains("Hello", dirty);
            Assert.Contains("你好", dirty);

            var clean = Assert.Single(ChatboxFrame.Layout(preset.Template, "Hello", "你好", "(>ω<)", Chatbox.MaxLength, clean: true));
            Assert.Contains("Hello", clean);
            Assert.DoesNotContain("你好", clean);
        });
    }

    [Theory]
    [InlineData(ChatboxFrame.Default, "☆", "Hi ☆", "Hi ☆\n你好")]
    [InlineData("{译文} {表情}", "☆", "Hi ☆", "Hi ☆")] // Removed preset keeps working in old configs.
    [InlineData("no placeholder", "☆", "Hi ☆", "Hi ☆\n你好")]
    [InlineData("✿ ─── ✿\n{译文} {表情}\n{原文}\n✿ ─── ✿", "☆", "✿ ─── ✿\nHi ☆\n✿ ─── ✿", "✿ ─── ✿\nHi ☆\n你好\n✿ ─── ✿")]
    public void Clean_mode_leaves_out_the_original_and_turning_it_off_brings_it_back(string frame, string emoji, string cleanExpected, string withOriginalExpected)
    {
        Assert.Equal([cleanExpected], ChatboxFrame.Layout(frame, "Hi", "你好", emoji, Chatbox.MaxLength, clean: true));
        Assert.Equal([withOriginalExpected], ChatboxFrame.Layout(frame, "Hi", "你好", emoji, Chatbox.MaxLength, clean: false));
    }

    [Theory]
    [InlineData("{译文} ({原文})", "", "Hi")]
    [InlineData("{译文}（{原文}）", "", "Hi")]
    [InlineData("{译文} ( {原文} )", "", "Hi")]
    [InlineData("{译文} 【 {原文} 】", "", "Hi")]
    [InlineData("{译文} ({原文}) {表情}", "☆", "Hi ☆")]
    [InlineData("{原文} = {译文}", "", "Hi")]
    [InlineData("{译文} / {原文}", "", "Hi")]
    [InlineData("{译文}, {原文}", "", "Hi")]
    [InlineData("{译文} | {原文} | {表情}", "☆", "Hi | ☆")]
    [InlineData("{译文} — ({原文})", "", "Hi")]
    [InlineData("({译文} / {原文})", "", "(Hi)")]
    [InlineData("({原文} / {译文})", "", "(Hi)")]
    [InlineData("({译文})({原文})", "", "(Hi)")]
    [InlineData("♡ {译文} ♡ {原文}", "", "♡ Hi ♡")]
    [InlineData("【 {译文} 】 ({原文})", "", "【 Hi 】")]
    [InlineData("{译文}\n({原文})", "", "Hi")]
    [InlineData("{译文}\n— {原文}", "", "Hi")]
    public void Clean_mode_leaves_no_lonely_brackets_or_symbols_around_the_original(string frame, string emoji, string expected)
    {
        Assert.Equal([expected], ChatboxFrame.Layout(frame, "Hi", "你好", emoji, Chatbox.MaxLength, clean: true));
        // The same cleanup applies when there is no original to show.
        Assert.Equal([expected], ChatboxFrame.Layout(frame, "Hi", "", emoji, Chatbox.MaxLength, clean: false));
    }

    [Fact]
    public void Clean_mode_keeps_other_placeholders_sharing_the_line_with_original()
    {
        Assert.Equal(["Hi\n♡85"], ChatboxFrame.Layout("{译文}\n{原文} ♡{心率}", "Hi", "你好", "", Chatbox.MaxLength, heartRate: "85", clean: true));
        Assert.Equal(["Hi"], ChatboxFrame.Layout("{译文}\n{原文} ♡{心率}", "Hi", "你好", "", Chatbox.MaxLength, heartRate: "", clean: true));
        Assert.Matches(@"^Hi\n\d\d:\d\d$", Assert.Single(ChatboxFrame.Layout("{译文}\n{时间} ({原文})", "Hi", "你好", "", Chatbox.MaxLength, clean: true)));
        Assert.Equal(["{原文}"], ChatboxFrame.Layout(ChatboxFrame.Default, "{原文}", "你好", "", Chatbox.MaxLength, clean: true));
    }

    [Fact]
    public void Long_sentences_never_leak_the_original_or_empty_brackets()
    {
        var longText = new string('字', 200);
        var cleanPages = ChatboxFrame.Layout("♡ {译文} ♡ ({原文})", longText, "原话", "", Chatbox.MaxLength, clean: true);
        Assert.Equal(2, cleanPages.Count);
        Assert.All(cleanPages, page =>
        {
            AssertValidPage(page);
            Assert.Matches("^♡ 字+ ♡$", page);
            Assert.DoesNotContain("原话", page);
        });

        // Even with clean off, a sentence too long for both drops the original without leaving empty brackets.
        var translation = new string('a', 110);
        Assert.Equal([translation], ChatboxFrame.Layout("{译文} ({原文})", translation, new string('你', 50), "", Chatbox.MaxLength, clean: false));
    }

    [Theory]
    [InlineData("{译文} {表情}", "{译文} {表情}\n{原文}")]
    [InlineData("♡ {译文} ♡", "♡ {译文} ♡\n{原文}")]
    [InlineData("♡ {译文} ♡\n", "♡ {译文} ♡\n{原文}")]
    [InlineData("♡ {译文} ♡\n{原文}", "♡ {译文} ♡\n{原文}")]
    [InlineData("{translation} {emoji}", "{译文} {表情}\n{原文}")]
    [InlineData("{translation}\n{original}", "{译文}\n{原文}")]
    [InlineData("", ChatboxFrame.Default)]
    public void Turning_clean_off_adds_the_original_placeholder_when_missing(string before, string expected) =>
        Assert.Equal(expected, ChatboxFrame.WithOriginal(before));

    private static IReadOnlyList<string> Layout(string translation, string original, bool showOriginal) =>
        ChatboxFrame.Layout(showOriginal ? ChatboxFrame.Default : "{译文}", translation, original, "", Chatbox.MaxLength);

    private static void AssertValidPage(string page)
    {
        Assert.InRange(page.Length, 1, Chatbox.MaxLength);
        Assert.InRange(ChatboxFrame.CountLines(page), 1, ChatboxFrame.MaxLines);
        new UTF8Encoding(false, throwOnInvalidBytes: true).GetBytes(page); // Throws on half an emoji.
    }

    private static string WithoutSpaces(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));

    /// <summary>Where the text engine of VRChat may start a new line, by its rules for spaces, hyphens and East Asian characters.</summary>
    private static bool CanEndLine(char c) => char.IsWhiteSpace(c) || c is '-' or '\u200B' or '\u00AD' or (> '\u1100' and < '\u11FF') or (> '\u2E80' and < '\u9FFF')
        or (> '\uA960' and < '\uA97F') or (> '\uAC00' and < '\uD7FF') or (> '\uF900' and < '\uFAFF') or (> '\uFE30' and < '\uFE4F') or (> '\uFF00' and < '\uFFEF');

    [Fact]
    public void No_face_can_be_torn_apart_by_the_end_of_a_line() =>
        Assert.All(Tone.All.SelectMany(tone => tone.Emoji), face => Assert.DoesNotContain(face, CanEndLine));

    [Theory]
    [InlineData("yeah. (・ω・)", "yeah. (•ω•)")]
    [InlineData("（；´Д｀）", "(;´Д`)")]
    [InlineData("好耶（＞ω＜）！", "好耶(>ω<)！")]
    [InlineData("(￣▽￣) (^o^)", "(¯▽¯) (^o^)")]
    // Words in brackets stay as they are.
    [InlineData("(メアリー・スー)", "(メアリー・スー)")]
    [InlineData("（笑）", "（笑）")]
    [InlineData("（好！）", "（好！）")]
    [InlineData("ok (really?)", "ok (really?)")]
    public void Faces_in_a_sentence_or_a_frame_are_kept_whole(string text, string shown)
    {
        Assert.Equal(shown, ChatboxFrame.KeepFacesWhole(text));
        Assert.Equal([shown], ChatboxFrame.Layout("{译文}", text, "", "", Chatbox.MaxLength));
        Assert.Equal(["Hi " + shown], ChatboxFrame.Layout("{译文} " + text, "Hi", "", "", Chatbox.MaxLength));
    }
}
