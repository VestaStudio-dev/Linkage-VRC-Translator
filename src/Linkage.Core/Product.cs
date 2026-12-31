namespace VrcTranslator;

public static class Product
{
    /// <summary>The same in every language. The files and folders keep their first name, so that updates find them.</summary>
    public const string Name = "Linkage VRC Translator";

    /// <summary>GitHub leads from here to the new address if the account ever gets another name.</summary>
    public const string Home = "https://github.com/VestaStudio-dev/Linkage-VRC-Translator";

    public const string ProblemPage = Home + "/issues/new/choose";

    /// <summary>What is new and the files for it. The program itself never asks there, so nobody hears who uses it.</summary>
    public const string NewestPage = Home + "/releases/latest";

    /// <summary>
    /// The part of the guide about supporting the project. Where to give money stands there and not here, so
    /// that versions already installed never lead to a page that is gone.
    /// </summary>
    /// <param name="language">Of the window.</param>
    public static string SupportPage(string language) => $"{Home}/blob/main/{GuideFor(language)}#support";

    /// <summary>The guide in that language, a file in the top folder.</summary>
    public static string GuideFor(string language) => language switch
    {
        "zh" => "README.zh-CN.md",
        "zh-tw" => "README.zh-TW.md",
        "ja" => "README.ja.md",
        "ko" => "README.ko.md",
        _ => "README.md",
    };
}
