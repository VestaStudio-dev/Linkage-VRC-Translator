using System.ComponentModel;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;

namespace VrcTranslator;

/// <summary>
/// Shows the texts of a page's XAML in the language the player reads. They stand there in Chinese as in the code,
/// but need no T(…): every Chinese text in the page is found by itself, whatever property it is in.
/// </summary>
internal sealed partial class Wording
{
    /// <summary>The same as in Theme.xaml. What suits the player's language goes before these.</summary>
    private const string Fonts = "Microsoft YaHei UI, Yu Gothic UI, Malgun Gothic, Segoe UI";

    private readonly List<(DependencyObject Element, DependencyProperty Property, string Chinese)> _texts = [];

    /// <summary>Call right after InitializeComponent, while nothing but the texts from the XAML is there.</summary>
    public Wording(DependencyObject page)
    {
        Collect(page);
        Show();
    }

    /// <summary>Call again when the language has changed. Texts that the code has replaced meanwhile come back.</summary>
    public void Show()
    {
        foreach (var (element, property, chinese) in _texts) element.SetValue(property, T(chinese));
    }

    private void Collect(DependencyObject element)
    {
        for (var values = element.GetLocalValueEnumerator(); values.MoveNext();)
            if (values.Current is { Value: string text, Property: { ReadOnly: false } property } && text.Any(c => c > 0x2E80))
                _texts.Add((element, property, text));
        if (element is TextBlock block) Whole.AddValueChanged(block, (_, _) => KeepWords(block));
        foreach (var child in LogicalTreeHelper.GetChildren(element).OfType<DependencyObject>())
            // Another page looks after its own texts.
            if (child is not UserControl) Collect(child);
    }

    private static readonly DependencyPropertyDescriptor Whole = DependencyPropertyDescriptor.FromProperty(TextBlock.TextProperty, typeof(TextBlock));

    /// <summary>
    /// WPF starts a new line inside Korean words, which reads badly. An invisible joiner prevents it. Only what is
    /// shown gets it, never a text that goes to VRChat or into a file.
    /// </summary>
    private static void KeepWords(TextBlock block)
    {
        if (Texts.Language != "ko") return;
        var whole = InsideWord().Replace(block.Text, "\u2060");
        if (whole != block.Text) block.SetCurrentValue(TextBlock.TextProperty, whole);
    }

    [GeneratedRegex(@"(?<=[\w\)\}’'])(?=[가-힣])")]
    private static partial Regex InsideWord();

    /// <param name="language">As in the settings; empty follows Windows.</param>
    public static void Use(string language)
    {
        Texts.Use(language);
        var (culture, font) = Texts.Language switch
        {
            Texts.Chinese => ("zh-CN", "Microsoft YaHei UI"),
            // The Latin letters of these are thinner than the rest of the window.
            Texts.Traditional => ("zh-TW", "Segoe UI, Microsoft JhengHei UI"),
            "ja" => ("ja-JP", "Segoe UI, Yu Gothic UI"),
            "ko" => ("ko-KR", "Segoe UI, Malgun Gothic"),
            // Japanese is what an English speaker meets most. Its letters look strange in a Chinese font.
            _ => ("en-US", "Segoe UI, Yu Gothic UI"),
        };
        // Decides which country's shape of a Chinese character is used, and the language of the menu in text boxes.
        Application.Current.Resources["Face"] = new FontFamily($"{font}, {Fonts}");
        Application.Current.Resources["ReadingLanguage"] = XmlLanguage.GetLanguage(culture);
        CultureInfo.CurrentUICulture = CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.GetCultureInfo(culture);
    }
}
