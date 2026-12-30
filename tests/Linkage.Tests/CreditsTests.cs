using System.Reflection;
using System.Text.RegularExpressions;

namespace VrcTranslator.Tests;

/// <summary>Whatever the program contains or downloads has to be named in the file with the licences.</summary>
public partial class CreditsTests
{
    private static readonly string Project = Folder(), Licences = File.ReadAllText(Path.Combine(Project, "packaging", "第三方许可.txt"));

    [Fact]
    public void Every_package_is_credited()
    {
        // What a package is called in the licences, where that is something else.
        var known = new Dictionary<string, string>
        {
            ["NAudio.Wasapi"] = "NAudio",
            ["NAudio.WinMM"] = "NAudio",
            ["org.k2fsa.sherpa.onnx"] = "sherpa-onnx",
            ["Microsoft.ML.OnnxRuntime.Managed"] = "ONNX Runtime",
            ["System.Security.Cryptography.ProtectedData"] = ".NET Runtime",
        };
        var packages = Directory.EnumerateFiles(Path.Combine(Project, "src"), "*.csproj", SearchOption.AllDirectories)
            .SelectMany(file => Package().Matches(File.ReadAllText(file))).Select(match => match.Groups[1].Value).Distinct().ToList();
        Assert.NotEmpty(packages);
        Assert.All(packages, package => Assert.Contains(Titles(), title => title.Contains(known.GetValueOrDefault(package, package))));
    }

    [Fact]
    public void Every_file_of_the_translation_engine_is_credited()
    {
        var engine = Path.Combine(Project, "packaging", "engine");
        var known = new[] { "ggml", "llama", "mtmd", "libomp", "msvcp140", "vcruntime140", "LICENSE" };
        Assert.All(Directory.EnumerateFiles(engine).Select(Path.GetFileName), file => Assert.Contains(known, file!.StartsWith));
    }

    [Fact]
    public void Every_model_that_can_be_downloaded_is_credited()
    {
        // Part of the name of a repository, and what the licences call it.
        var known = new Dictionary<string, string>
        {
            ["sense-voice"] = "SenseVoiceSmall", ["qwen3-asr"] = "Qwen3-ASR", ["supertonic"] = "Supertonic 3", ["speaker-embedding"] = "3D-Speaker",
            ["silero"] = "Silero VAD", ["Index-Translate"] = "Index-Translate-2B", ["LMT-60"] = "LMT-60-0.6B", ["PP-OCR"] = "PP-OCRv6",
            ["bergamot-translation-models"] = "Firefox translation models",
        };
        var packages = typeof(ModelFiles).GetFields(BindingFlags.Static | BindingFlags.Public).Select(field => field.GetValue(null)).OfType<ModelPackage>()
            .Concat(Languages.Targets.Select(language => NaturalVoices.ModelFor(language)?.Package).OfType<ModelPackage>())
            .Concat(new[] { "zh", "ja", "ko" }.Select(language => FirefoxModels.Between(language, "en")).OfType<ModelPackage>());
        var repositories = packages.SelectMany(package => package.Files).Select(file => file.Repository).Distinct().ToList();
        Assert.True(repositories.Count >= 8, string.Join(", ", repositories));
        Assert.All(repositories, repository => Assert.Contains(known, pair => repository.Contains(pair.Key) && Titles().Any(title => title.Contains(pair.Value))));
    }

    [Fact]
    public void The_license_and_the_notice_come_with_the_program()
    {
        var project = File.ReadAllText(Path.Combine(Project, "src", "Linkage", "Linkage.csproj"));
        Assert.Contains("Version 2.0, January 2004", File.ReadAllText(Path.Combine(Project, "LICENSE")));
        Assert.Contains("Copyright 2026 Linkage", File.ReadAllText(Path.Combine(Project, "NOTICE")));
        Assert.Contains("LICENSE.txt", project);
        Assert.Contains("NOTICE.txt", project);
    }

    [Fact]
    public void The_conditions_of_the_natural_voices_come_with_the_program() => Assert.Contains("You agree not to use the Model", Licences);

    [Fact]
    public void Every_language_of_the_window_has_a_guide_with_the_part_about_support()
    {
        foreach (var (language, _) in Texts.Choices)
        {
            var guide = File.ReadAllText(Path.Combine(Project, Product.GuideFor(language)));
            Assert.Contains("name=\"support\"", guide);
            foreach (var (other, _) in Texts.Choices)
                if (other != language) Assert.Contains($"({Product.GuideFor(other)})", guide);
        }
        Assert.Equal(Texts.Choices.Count, Texts.Choices.Select(choice => Product.GuideFor(choice.Code)).Distinct().Count());
        Assert.EndsWith("/README.ja.md#support", Product.SupportPage("ja"));
    }

    [Fact]
    public void Pictures_and_pages_named_in_the_guides_exist()
    {
        foreach (var guide in Directory.EnumerateFiles(Project, "*.md"))
            foreach (Match link in LocalLink().Matches(File.ReadAllText(guide)))
            {
                var path = Uri.UnescapeDataString(link.Groups[1].Success ? link.Groups[1].Value : link.Groups[2].Value).Split('#')[0];
                if (path.Length > 0 && !path.StartsWith("../"))
                    Assert.True(Path.Exists(Path.Combine(Project, path)), $"{Path.GetFileName(guide)} names {path}, which is not there.");
            }
    }

    private static IEnumerable<string> Titles() => Title().Matches(Licences).Select(match => match.Groups[1].Value);

    private static string Folder()
    {
        for (var folder = AppContext.BaseDirectory; folder != null; folder = Path.GetDirectoryName(folder))
            if (Directory.Exists(Path.Combine(folder, "packaging"))) return folder;
        throw new DirectoryNotFoundException();
    }

    [GeneratedRegex("<PackageReference Include=\"([^\"]+)\"")]
    private static partial Regex Package();

    [GeneratedRegex(@"={78}\r?\n(.+?)\r?\n(?:.+\r?\n)?={78}")]
    private static partial Regex Title();

    [GeneratedRegex(@"\]\((?!https?:|#|mailto:)([^)\s]+)\)|(?:src|srcset|href)=""(?!https?:|#)([^""]+)""")]
    private static partial Regex LocalLink();
}
