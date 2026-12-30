using System.Globalization;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Media;

namespace VrcTranslator.Setup;

public partial class App : Application
{
    private const string FallbackFonts = "Microsoft YaHei UI, Yu Gothic UI, Malgun Gothic, Segoe UI";

    /// <summary>Matches the main window's font family and reading language for the chosen Windows display language.</summary>
    public static void ApplyLanguage(string language)
    {
        var (culture, font) = language switch
        {
            SetupTexts.Chinese => ("zh-CN", "Microsoft YaHei UI"),
            SetupTexts.Traditional => ("zh-TW", "Segoe UI, Microsoft JhengHei UI"),
            SetupTexts.Japanese => ("ja-JP", "Segoe UI, Yu Gothic UI"),
            SetupTexts.Korean => ("ko-KR", "Segoe UI, Malgun Gothic"),
            _ => ("en-US", "Segoe UI, Yu Gothic UI"),
        };
        Current.Resources["Face"] = new FontFamily($"{font}, {FallbackFonts}");
        Current.Resources["ReadingLanguage"] = XmlLanguage.GetLanguage(culture);
        var info = CultureInfo.GetCultureInfo(culture);
        CultureInfo.CurrentUICulture = CultureInfo.DefaultThreadCurrentUICulture = info;
    }
}
