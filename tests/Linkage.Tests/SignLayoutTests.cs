namespace VrcTranslator.Tests;

public class SignLayoutTests
{
    [Fact]
    public void Broken_lines_become_one_text_again()
    {
        var signs = Read("zh", Line(1172, 340, 38, "WeIcome", 11, "tO", 13, "the", 14, "Midnight"), Line(1175, 390, 38, "Rooftop,", 14, "enjoy", 11, "the", 11, "view"));
        Assert.Equal(["Welcome to the Midnight Rooftop, enjoy the view"], signs);
    }

    [Fact]
    public void Entries_of_a_list_stay_apart_and_in_order()
    {
        var signs = Read("zh",
            Line(702, 427, 29, "HOUSE", 14, "RULES"),
            Line(700, 475, 27, "1", 4, "．", 15, "Be", 13, "kind", 13, "t0", 13, "everyone"),
            Line(698, 526, 27, "2", 3, "．", 14, "NO", 13, "crashers"),
            Line(698, 576, 27, "3", 3, "．", 13, "Ask", 11, "yo", 4, "u", 13, "ta", 4, "ke", 13, "photos"));
        Assert.Equal(["HOUSE RULES", "1. Be kind to everyone", "2. NO crashers", "3. Ask you take photos"], signs);
    }

    [Fact]
    public void A_menu_with_wide_gaps_stays_in_order()
    {
        // Found in a picture of a menu. The line in the middle of the picture would come first on its own.
        var signs = Read("zh",
            Line(772, 223, 41, "Drinks"),
            Line(559, 357, 24, "lced", 13, "lemon", 11, "tea"), Line(1269, 358, 23, "500"),
            Line(559, 465, 24, "H", 4, "ot", 11, "chocolate"), Line(1269, 466, 23, "650"),
            Line(558, 573, 31, "Strawberry", 11, "milk"), Line(1268, 574, 23, "480"));
        Assert.Equal(["Drinks", "lced lemon tea", "Hot chocolate", "Strawberry milk"], signs);
    }

    [Fact]
    public void Chinese_characters_are_joined_without_spaces()
    {
        // Each character is found on its own, as Windows does it.
        Assert.Equal(["欢迎来到午夜天台请不要喧哗"], Read("en", "zh-Hans-CN",
            Line(356, 277, 42, "欢", 1, "迎", 1, "来", 3, "到", 4, "午", 1, "夜", 1, "天", 3, "台"),
            Line(356, 335, 42, "请", 1, "不", 1, "要", 3, "喧", 2, "哗")));
    }

    [Fact]
    public void Columns_at_the_same_height_are_not_mixed()
    {
        var signs = Read("zh", Line(300, 400, 30, "Hot", 12, "chocolate", 500, "Mirror", 12, "here"));
        Assert.Equal(["Hot chocolate", "Mirror here"], signs.Order());
    }

    [Theory]
    [InlineData("500")] // A price.
    [InlineData("Trusted User")]
    [InlineData("xX_Kitsune_Xx")]
    [InlineData("XX-Kitsune Xx")]
    [InlineData("SeraphimZz")]
    [InlineData("Neko42")]
    [InlineData("O")]
    [InlineData("〈凵℃丨 a")]
    [InlineData("---- |||| no")]
    [InlineData("欢迎来到夜市")] // Already in the player's language.
    [InlineData("歡迎來到夜市")]
    public void What_needs_no_translation_is_left_out(string text) => Assert.Empty(Read("zh", Line(500, 500, 30, text)));

    [Theory]
    [InlineData("EXIT")]
    [InlineData("Room 101")]
    [InlineData("3階")]
    [InlineData("10時OPEN")]
    [InlineData("入口はこちら")]
    [InlineData("거울 켜기")]
    [InlineData("Добро пожаловать")]
    [InlineData("mirror on/off")]
    public void What_is_worth_translating_is_kept(string text) => Assert.Equal([text], Read(text == "3階" ? "en" : "zh", Line(500, 500, 30, text)));

    [Fact]
    public void The_players_own_language_depends_on_the_letters()
    {
        Assert.Empty(Read("ja", Line(500, 500, 30, "入口はこちら")));
        Assert.Equal(["欢迎来到午夜天台"], Read("ja", Line(500, 500, 30, "欢迎来到午夜天台")));
        Assert.Empty(Read("ko", Line(500, 500, 30, "거울 켜기")));
        Assert.Equal(["거울 켜기"], Read("yue", Line(500, 500, 30, "거울 켜기")));
    }

    [Theory]
    // What the Chinese recognizer of Windows really made of these.
    [InlineData("ja", "ようこそ、ゆめ温泉へ！", "次氵二乇、净温泉八！")]
    [InlineData("ja", "靴を脱いでお入りください", "靴脱凵℃為入9〈茫芑凵")]
    [InlineData("ja", "ミラーをつける", "氵一0什為")]
    [InlineData("ja", "出口はこちら", "出口二焉心")]
    [InlineData("ko", "환영합니다! 신발을 벗어 주세요", "献凵[卜！号熨窒且")]
    [InlineData("ko", "거울 켜기", "刁号叫刁")]
    [InlineData("ru", "Добро пожаловать в клуб", "层06p0nOXaJIOBaTbBKJIY6")]
    public void The_recognizer_that_knows_the_language_wins(string language, string right, string chinese)
    {
        var place = new Box(400, 400, 500, 40);
        FoundLine[] In(string text) => [new FoundLine([(text, place)])];
        Assert.Equal([right], SignLayout.Read([("zh-Hans-CN", In(chinese)), (language, In(right))], 1920, 1080, "zh"));
        Assert.Equal([right], SignLayout.Read([(language, In(right)), ("zh-Hans-CN", In(chinese))], 1920, 1080, "zh"));
    }

    [Fact]
    public void Signs_in_several_languages_each_get_their_own_recognizer()
    {
        var signs = SignLayout.Read(
        [
            ("zh-Hans-CN", [Line(200, 200, 40, "欢迎来到夜市"), Line(200, 700, 40, "出口二焉心"), Line(1200, 200, 40, "R00", 9, "op", 9, "bar")]),
            ("ja", [Line(200, 200, 40, "迎来到夜市"), Line(200, 700, 40, "出口はこちら"), Line(1200, 200, 40, "R00", 9, "op", 9, "bar")]),
            ("en-US", [Line(200, 200, 40, "XXiW"), Line(200, 700, 40, "EE IC65"), Line(1200, 200, 40, "Rooftop", 14, "bar")]),
        ], 1920, 1080, "ko");
        Assert.Equal(["Rooftop bar", "出口はこちら", "欢迎来到夜市"], signs.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void What_the_player_looks_at_comes_first()
    {
        var signs = Read("zh", Line(30, 40, 30, "in the corner"), Line(900, 520, 30, "in the middle"), Line(300, 900, 90, "very large"));
        Assert.Equal(["very large", "in the middle", "in the corner"], signs);
    }

    [Fact]
    public void Only_so_much_is_sent_for_translation()
    {
        var many = Enumerable.Range(0, 60).Select(i => Line(900, 5 + i * 17, 6, $"{i}. sign number {(char)('a' + i % 26)}{i}")).ToArray();
        Assert.Equal(SignLayout.MaxSigns, Read("zh", many).Count);

        var wall = Enumerable.Range(0, 100).Select(i => Line(900, 5 + i * 10, 9, $"a wall of text that never ends {i}")).ToArray();
        Assert.InRange(Read("zh", wall).Sum(sign => sign.Length), SignLayout.MaxLetters * 0.9, SignLayout.MaxLetters + 1);
    }

    [Fact]
    public void A_whole_board_of_rules_is_read_label_by_label()
    {
        // From a picture that a player sent.
        var signs = Read("zh",
            Line(465, 172, 41, "Forge"), Line(481, 238, 29, "Rules"),
            Line(297, 294, 27, "Put in 5 items of one tier to forge 1 of the next tier."), Line(152, 295, 30, "How"),
            Line(293, 323, 26, "Locked or worn gear can't go in."),
            Line(297, 361, 28, "Same type: that type. Same slot: that slot, random"), Line(152, 363, 30, "Result"),
            Line(293, 391, 27, "type. Same category: that category. Mixed: random."), Line(296, 419, 28, "Random types come up once each per round."),
            Line(296, 460, 28, "May jump two tiers; see the table below. Godforged"), Line(151, 460, 31, "Great"),
            Line(292, 490, 27, "only comes from Starfall."),
            Line(135, 933, 29, "From → To"), Line(394, 935, 29, "Success"),
            Line(135, 969, 28, "Iron → Bronze"), Line(392, 966, 32, "87% 91% 3% 4% 10% 5% 5.6 5.3 items"),
            Line(134, 1005, 28, "Redgold → Starfall 60% 65%"));
        Assert.Equal(
        [
            "Forge", "Rules",
            "How", "Put in 5 items of one tier to forge 1 of the next tier. Locked or worn gear can't go in.",
            "Result", "Same type: that type. Same slot: that slot, random type. Same category: that category. Mixed: random. Random types come up once each per round.",
            "Great", "May jump two tiers; see the table below. Godforged only comes from Starfall.",
        ], signs.Where(sign => !sign.Contains('→') && sign != "Success"));
        Assert.Equal(["From → To", "Iron → Bronze", "Redgold → Starfall"], signs.Where(sign => sign.Contains('→')));
    }

    [Fact]
    public void Spaces_that_the_own_model_saw_are_kept_however_narrow() =>
        Assert.Equal(["Put in 5 items"], Read("zh", SignLanguages.Own, Line(500, 400, 30, "Put", 2, "in", 1, "5", 0, "items")));

    [Fact]
    public void Entries_of_a_menu_without_numbers_stay_apart_but_broken_sentences_do_not()
    {
        Assert.Equal(["Mirror on", "Video player settings", "Respawn"],
            Read("zh", Line(500, 400, 30, "Mirror on"), Line(500, 440, 30, "Video player settings"), Line(500, 480, 30, "Respawn")));
        Assert.Equal(["Please take off your shoes before entering"], Read("zh", Line(500, 400, 30, "Please take off"), Line(500, 440, 30, "your shoes before entering")));
        Assert.Equal(["WELCOME TO THE BEACH"], Read("zh", Line(500, 400, 30, "WELCOME"), Line(500, 440, 30, "TO THE BEACH")));
        Assert.Equal(["靴を脱いでお入りください"], Read("zh", Line(500, 400, 30, "靴を脱いで"), Line(500, 440, 30, "お入りください")));
    }

    [Fact]
    public void Text_cut_in_half_by_the_edge_is_left_out() =>
        Assert.Equal(["Below it"], Read("zh", Line(500, 0, 14, "TYCOPDrT letters"), Line(500, 300, 30, "Below it"), Line(500, 1068, 12, "half a line")));

    [Theory]
    [InlineData("Добро пожаловать в клуб", "Ao6po noxanoBaTb B Kny6")]
    [InlineData("Выход", "Bbixon")]
    public void Letters_that_only_look_Latin_lose_against_the_right_alphabet(string right, string latin)
    {
        FoundLine[] In(string text) => [new FoundLine([(text, new Box(400, 400, 500, 40))])];
        Assert.Equal([right], SignLayout.Read([(SignLanguages.Own, In(latin)), ("ru", In(right))], 1920, 1080, "zh"));
        // The other way round, a recognizer for Russian finds letters in "HOPE" that look the same.
        Assert.Equal(["CAMP HOPE"], SignLayout.Read([(SignLanguages.Own, In("CAMP HOPE")), ("ru", In("САМР НОРЕ"))], 1920, 1080, "zh"));
    }

    [Fact]
    public void The_same_text_twice_is_sent_once() =>
        Assert.Single(Read("zh", Line(100, 100, 30, "No entry"), Line(1500, 800, 30, "NO ENTRY")));

    [Fact]
    public void Nothing_found_is_no_problem()
    {
        Assert.Empty(SignLayout.Read([], 1920, 1080, "zh"));
        Assert.Empty(Read("zh", new FoundLine([])));
    }

    [Theory]
    [InlineData("t0 the R00ftop", "to the Rooftop")]
    [InlineData("0ff", "Off")]
    [InlineData("L0BBY", "LOBBY")]
    [InlineData("May jump two tiers;see the table.Godforged only", "May jump two tiers; see the table. Godforged only")]
    [InlineData("discord.gg/fox and vrchat.com", "discord.gg/fox and vrchat.com")]
    [InlineData("https://vrchat.com, 7:30pm", "https://vrchat.com, 7:30pm")]
    [InlineData("WeIcome！", "Welcome!")]
    [InlineData("10 minutes, 500", "10 minutes, 500")]
    [InlineData("Room 100", "Room 100")]
    [InlineData("温泉へ！", "温泉へ！")]
    [InlineData("Portal 蜘 the beach world", "Portal the beach world")]
    [InlineData("3階 Rooftop", "3階 Rooftop")]
    [InlineData("Tea 茶 Coffee", "Tea 茶 Coffee")]
    public void Common_mistakes_are_repaired(string found, string repaired) => Assert.Equal(repaired, SignLayout.Tidy(found));

    [Fact]
    public void A_picture_is_enlarged_smoothly()
    {
        var large = new Picture([0, 100, 100, 200], 2, 2).Resize(2);
        Assert.Equal((4, 4), (large.Width, large.Height));
        Assert.Equal((0, 200), (large.Pixels[0], large.Pixels[^1]));
        Assert.InRange(large.Pixels[5], 40, 60);
        Assert.Equal([7, 7, 7], new Picture([7], 1, 1).Resize(3).Pixels.Take(3).Select(p => (int)p));
    }

    [Fact]
    public void Readings_at_another_size_and_angle_are_brought_together()
    {
        var picture = new Picture(new byte[2000 * 1000], 2000, 1000);
        var middle = new FoundText([new FoundLine([("a", new Box(990, 490, 20, 20)), ("b", new Box(1190, 490, 20, 20))])], 10);
        Assert.Same("a", middle.Fit(picture, 1, 10).Lines[0].Words[0].Text);
        Assert.Equal(new Box(1190, 490, 20, 20), middle.Fit(picture, 1, 10).Lines[0].Words[1].Place);

        // Seen level, something that is turned by 10 degrees clockwise ends up lower on the right.
        var level = middle.Fit(picture, 1, 0).Lines[0];
        Assert.Equal(new Box(990, 490, 20, 20), level.Words[0].Place);
        Assert.Equal(200 * Math.Cos(Math.PI / 18), level.Words[1].Place.X - 990, 0.01);
        Assert.Equal(200 * Math.Sin(Math.PI / 18), level.Words[1].Place.Y - 490, 0.01);

        var enlarged = new FoundText([new FoundLine([("a", new Box(1980, 980, 40, 40))])]);
        Assert.Equal(new Box(990, 490, 20, 20), enlarged.Fit(picture, 2, 0).Lines[0].Words[0].Place);
    }

    [Fact]
    public void The_reading_with_spaces_is_preferred() => Assert.Equal(["Opens at 9 pm every Friday"], SignLayout.Read(
        [
            ("en-US", [Line(872, 512, 18, "Opensat9pmeveryFriday")]),
            ("en-US", [Line(872, 512, 18, "Opens", 5, "at", 5, "9", 5, "pm", 5, "every", 5, "Friday")]),
        ], 1920, 1080, "zh"));

    [Fact]
    public void Two_readings_of_a_sign_become_one()
    {
        var signs = SignLayout.Read(
        [
            ("en-US", [Line(500, 400, 30, "Please", 12, "take", 12, "0ff", 12, "your"), Line(500, 450, 30, "shoes")]),
            ("en-US", [Line(502, 398, 31, "PIease", 12, "take", 12, "off", 12, "your"), Line(501, 452, 30, "shoes"), Line(1200, 800, 30, "Exit", 12, "here")]),
        ], 1920, 1080, "zh");
        Assert.Equal(["Please take off your shoes", "Exit here"], signs.Select(sign => sign.Replace("Off", "off").Replace("PI", "Pl")));
    }

    private static IReadOnlyList<string> Read(string own, params FoundLine[] lines) => Read(own, "zh-Hans-CN", lines);

    private static IReadOnlyList<string> Read(string own, string language, params FoundLine[] lines) =>
        SignLayout.Read([(language, lines)], 1920, 1080, own);

    /// <summary>Words with the gaps between them, in pixels.</summary>
    private static FoundLine Line(float x, float y, float height, params object[] wordsAndGaps)
    {
        var words = new List<(string, Box)>();
        foreach (var part in wordsAndGaps)
        {
            if (part is int gap) x += gap;
            if (part is not string word) continue;
            var width = word.Sum(letter => letter >= '\u1100' ? height : height / 2);
            words.Add((word, new Box(x, y, width, height)));
            x += width;
        }
        return new FoundLine(words);
    }
}
