using System.IO;
using System.Text.RegularExpressions;

namespace VrcTranslator;

/// <summary>Where settings and speech models are kept.</summary>
internal static partial class AppFolder
{
    private const string ConfigFile = "config.json";

    /// <summary>
    /// Works inside the project folder when the program is run from there, so that it shares settings and
    /// models with the command line version, and in the user's own folder otherwise.
    /// </summary>
    public static string Find()
    {
        var folder = Parents(Environment.CurrentDirectory).Concat(Parents(AppContext.BaseDirectory))
            .FirstOrDefault(path => File.Exists(Path.Combine(path, "config.example.json")) && Directory.Exists(Path.Combine(path, "src", "Linkage")));
        return folder ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VrcTranslator");
    }

    public static void Enter()
    {
        var folder = Find();
        Directory.CreateDirectory(folder);
        Environment.CurrentDirectory = folder;
    }

    /// <summary>Reads the settings without creating folders, modifying files or moving keys, for self-checks.</summary>
    public static (AppConfig Config, string? Problem) ReadConfig()
    {
        var folder = Find();
        var path = Path.Combine(folder, ConfigFile);
        AppConfig config;
        string? problem = null;
        if (!File.Exists(path)) config = AppConfig.DefaultFor(Texts.OfWindows, Texts.SpokenOfWindows);
        else
        {
            try
            {
                config = AppConfig.Load(path);
            }
            catch (Exception e) when (e is System.Text.Json.JsonException or InvalidDataException)
            {
                config = AppConfig.DefaultFor(Texts.OfWindows, Texts.SpokenOfWindows);
                problem = T("设置文件 config.json 格式有错，没法读取。");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                config = AppConfig.DefaultFor(Texts.OfWindows, Texts.SpokenOfWindows);
                problem = T("设置文件 config.json 打不开，可能正被别的程序占用。");
            }
        }
        if (!Path.IsPathRooted(config.Speech.ModelDir))
            config.Speech.ModelDir = Path.Combine(folder, config.Speech.ModelDir);
        return (config, problem);
    }

    private static bool _keepFile;

    /// <returns>The settings, and what went wrong with the old ones, if anything.</returns>
    public static (AppConfig Config, string? Problem) LoadConfig()
    {
        _keepFile = false;
        if (!File.Exists(ConfigFile)) return (ForNewPlayer(), null);
        try
        {
            try
            {
                var config = AppConfig.Load(ConfigFile);
                // Somebody wrote a key into the file by hand. It must not stay there for everyone to read.
                if (config.Translation.ApiKey.Length > 0)
                {
                    config.Translation.ProtectPlainKey();
                    return (config, SaveConfig(config));
                }
                return (config, null);
            }
            catch (Exception e) when (e is System.Text.Json.JsonException or InvalidDataException)
            {
                // Keep the broken file, because it may hold a glossary somebody wrote by hand.
                // A key that anybody can read does not stay in it, because nobody would think of deleting it there.
                File.WriteAllText(ConfigFile + ".broken", Redaction.HideKeys(KeyInFile().Replace(File.ReadAllText(ConfigFile), "$1\"\"")));
                return (ForNewPlayer(), T($"设置文件坏了，已经换回默认设置。原来的内容留在 {Path.GetFullPath(ConfigFile)}.broken"));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The old settings are probably fine, so these must not replace them.
            _keepFile = true;
            return (AppConfig.DefaultFor(Texts.OfWindows, Texts.SpokenOfWindows), T("设置文件打不开，可能正被别的程序占用。这次先用默认设置，改动不会保存。重启翻译器再试一次。"));
        }
    }

    /// <summary>Without a model, because a new player has yet to choose what translates.</summary>
    private static AppConfig ForNewPlayer()
    {
        var config = AppConfig.DefaultFor(Texts.OfWindows, Texts.SpokenOfWindows);
        config.Translation.Model = "";
        return config;
    }

    /// <summary>Whether the settings are really in the file now.</summary>
    public static bool IsStored(AppConfig config) => !_keepFile && SaveConfig(config) == null;

    /// <returns>What went wrong, or null.</returns>
    public static string? SaveConfig(AppConfig config)
    {
        if (_keepFile) return null;
        try
        {
            config.Save(ConfigFile);
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return T($"设置没能保存，下次打开会变回原来的样子：{e.Message}");
        }
    }

    // As loose as it gets, because the file has a mistake somewhere.
    [GeneratedRegex(@"(\bapiKey\b[""']?\s*:\s*)[^,}\r\n]*", RegexOptions.IgnoreCase)]
    private static partial Regex KeyInFile();

    private static IEnumerable<string> Parents(string? path)
    {
        for (; path != null; path = Path.GetDirectoryName(path)) yield return path;
    }
}
