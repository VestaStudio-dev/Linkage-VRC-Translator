using System.Runtime.InteropServices;

namespace VrcTranslator;

/// <summary>Which languages can be read in a picture on this PC, and which the player should add to Windows.</summary>
public static class SignLanguages
{
    /// <summary>What readings of the program's own model are marked with.</summary>
    public const string Own = "own";

    /// <summary>Languages of <see cref="Languages"/> with letters that only Windows can read, once they were added to it.</summary>
    private static readonly string[] OfWindows = ["ru", "ar"];

    /// <summary>What nothing here can read.</summary>
    private static readonly string[] Unreadable = ["th", "hi", "mr", "bn", "ta", "te", "ur", "fa", "uk"];

    /// <summary>What Windows can read on this PC, or nothing when it does not say.</summary>
    public static IReadOnlyList<string> Installed()
    {
        try
        {
            return TextFinder.Installed();
        }
        catch (Exception e) when (e is COMException or InvalidCastException or InvalidOperationException or EntryPointNotFoundException or DllNotFoundException)
        {
            return [];
        }
    }

    /// <summary>The recognizers of Windows for letters that the program's own model does not know.</summary>
    public static IReadOnlyList<string> ToTry(IReadOnlyList<string> installed) =>
        installed.Where(tag => tag.Split('-')[0] is "ru" or "ar" or "el" or "bg" or "sr").ToList();

    /// <summary>One sentence about what is missing for the language the player translates into, or null.</summary>
    public static string? Advice(IReadOnlyList<string> installed, AppConfig config) =>
        !OfWindows.Contains(config.To) || Covers(installed, config.To) ? null
            : T($"Windows 还认不出{Languages.Name(config.To)}的字：打开 Windows 设置里的“时间和语言 → 语言”，点“添加语言”，加上{Languages.Name(config.To)}就行。");

    /// <summary>What cannot be read right now, for the settings, such as “泰语、印地语”.</summary>
    public static string Missing(IReadOnlyList<string> installed) =>
        string.Join(T("、"), OfWindows.Where(language => !Covers(installed, language)).Concat(Unreadable).Select(Languages.Name));

    private static bool Covers(IReadOnlyList<string> installed, string language) => installed.Any(tag => tag.Split('-')[0] == language);
}
