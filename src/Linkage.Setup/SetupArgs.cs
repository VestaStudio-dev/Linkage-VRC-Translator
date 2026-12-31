using System;

namespace VrcTranslator.Setup;

/// <summary>Command-line options for installing, uninstalling or packing the setup file.</summary>
public sealed class SetupArgs
{
    public bool Silent { get; private set; }
    public bool NoShortcuts { get; private set; }
    public bool NoRegistry { get; private set; }
    public bool ForceUninstall { get; private set; }

    /// <summary>Started by the program after the player has agreed there: asks nothing, and opens the new version at the end.</summary>
    public bool FromProgram { get; private set; }

    public string? CustomDirectory { get; private set; }

    public string? PackStub { get; private set; }
    public string? PackZip { get; private set; }
    public string? PackOutput { get; private set; }

    /// <summary>--pack makes the setup file, --announce only writes what installed copies read about a finished one.</summary>
    public bool IsPackMode => PackOutput != null;

    /// <summary>With /D= the user's data folder in %LOCALAPPDATA%\VrcTranslator is never touched.</summary>
    public bool AllowsTouchingDataFolder => CustomDirectory == null;

    /// <summary>For the same reason, null with /D= and a folder that the setup would not choose itself.</summary>
    public string? UnpackedDir => CustomDirectory == null || InstallPaths.IsDefaultInstallDir(CustomDirectory) ? InstallPaths.UnpackedDir : null;

    public static SetupArgs Parse(string[] args)
    {
        var parsed = new SetupArgs();
        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            if (string.IsNullOrWhiteSpace(arg)) continue;

            if (arg.Equals("--pack", StringComparison.OrdinalIgnoreCase))
            {
                if (i + 3 >= args.Length)
                    throw new SetupException(ExitCodes.Failure, "Usage: --pack <stub.exe> <payload.zip> <output.exe>");
                parsed.PackStub = args[++i];
                parsed.PackZip = args[++i];
                parsed.PackOutput = args[++i];
                continue;
            }
            if (arg.Equals("--announce", StringComparison.OrdinalIgnoreCase))
            {
                if (i + 1 >= args.Length) throw new SetupException(ExitCodes.Failure, "Usage: --announce <setup.exe>");
                parsed.PackOutput = args[++i];
                continue;
            }
            if (arg.Equals("/S", StringComparison.OrdinalIgnoreCase))
            {
                parsed.Silent = true;
                continue;
            }
            if (arg.Equals("/NOSHORTCUTS", StringComparison.OrdinalIgnoreCase))
            {
                parsed.NoShortcuts = true;
                continue;
            }
            if (arg.Equals("/NOREGISTRY", StringComparison.OrdinalIgnoreCase))
            {
                parsed.NoRegistry = true;
                continue;
            }
            if (arg.Equals("/UNINSTALL", StringComparison.OrdinalIgnoreCase))
            {
                parsed.ForceUninstall = true;
                continue;
            }
            if (arg.Equals("/UPDATE", StringComparison.OrdinalIgnoreCase))
            {
                parsed.FromProgram = true;
                continue;
            }
            if (arg.StartsWith("/D=", StringComparison.OrdinalIgnoreCase))
            {
                var value = arg.Substring(3).Trim();
                // Allow unquoted paths with spaces when /D= is placed at the end, matching NSIS habit.
                while (i + 1 < args.Length && !IsSwitch(args[i + 1])) value += " " + args[++i];
                value = value.Trim('"').Trim();
                if (value.Length == 0)
                    throw new SetupException(ExitCodes.Failure, SetupTexts.T("安装位置无效，请换一个文件夹。"));
                parsed.CustomDirectory = value;
                continue;
            }
            throw new SetupException(ExitCodes.Failure, $"Unknown option: {arg}");
        }
        return parsed;
    }

    private static bool IsSwitch(string value) =>
        value.StartsWith("/", StringComparison.Ordinal) || value.StartsWith("--", StringComparison.Ordinal);
}
