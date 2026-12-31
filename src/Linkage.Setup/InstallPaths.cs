using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

namespace VrcTranslator.Setup;

/// <summary>Safe path checks, default locations, disk space and executable path helpers.</summary>
public static class InstallPaths
{
    /// <summary>The name that players see, the same in every language.</summary>
    public const string ProductName = "Linkage VRC Translator";
    public const string AppExeName = "VrcTranslator.exe";
    public const string UninstallerName = "uninstall.exe";
    public const string InstalledFilesName = "installed-files.txt";
    public const string InstalledShortcutsName = "installed-shortcuts.txt";

    private static readonly char[] InvalidFileChars = Path.GetInvalidFileNameChars();
    private static readonly char[] InvalidPathChars = Path.GetInvalidPathChars();

    /// <summary>Whoever has it in the folder with the earlier name keeps it there, with pinned icons and all.</summary>
    public static string DefaultInstallDir => ChooseInstallDir(ProgramsDir);

    internal static string ChooseInstallDir(string programs)
    {
        var earlier = Path.Combine(programs, "VrcTranslator");
        return Installer.IsAlreadyInstalled(earlier) ? earlier : Path.Combine(programs, ProductName);
    }

    /// <summary>Whether it is one of the folders that the setup chooses by itself.</summary>
    public static bool IsDefaultInstallDir(string folder) =>
        IsSamePath(folder, Path.Combine(ProgramsDir, "VrcTranslator")) || IsSamePath(folder, Path.Combine(ProgramsDir, ProductName));

    private static string ProgramsDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs");

    public static string DefaultDataDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VrcTranslator");

    /// <summary>Where .NET unpacks the libraries inside the program, into a new folder for every version.</summary>
    public static string UnpackedDir =>
        Path.Combine(Path.GetTempPath(), ".net", Path.GetFileNameWithoutExtension(AppExeName));

    /// <summary>Version string written to Windows' installed apps list.</summary>
    public static string CurrentVersion
    {
        get
        {
            var assembly = Assembly.GetEntryAssembly() ?? Assembly.GetExecutingAssembly();
            var info = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            if (!string.IsNullOrWhiteSpace(info))
            {
                var plus = info!.IndexOf('+');
                return plus >= 0 ? info.Substring(0, plus) : info;
            }
            var version = assembly.GetName().Version;
            return version == null ? "0.1.0" : $"{version.Major}.{version.Minor}.{Math.Max(0, version.Build)}";
        }
    }

    /// <summary>Full path of the running executable, using Win32 directly so it works on both .NET 4.7.1 and .NET 10.</summary>
    public static string CurrentExecutablePath()
    {
        var buffer = new StringBuilder(1024);
        while (true)
        {
            var length = GetModuleFileNameW(IntPtr.Zero, buffer, buffer.Capacity);
            if (length == 0) throw new IOException("Could not determine the executable path.");
            if (length < buffer.Capacity - 1) return buffer.ToString(0, length);
            buffer.EnsureCapacity(buffer.Capacity * 2);
        }
    }

    /// <summary>Normalizes an install directory and rejects empty paths or bare drive roots.</summary>
    public static string NormalizeTargetDir(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.IndexOfAny(InvalidPathChars) >= 0)
            throw new SetupException(ExitCodes.Failure, SetupTexts.T("安装位置无效，请换一个文件夹。"));
        string full;
        try
        {
            full = Path.GetFullPath(path).TrimEnd('\\', '/');
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new SetupException(ExitCodes.Failure, SetupTexts.T("安装位置无效，请换一个文件夹。"), inner: e);
        }
        if (string.IsNullOrEmpty(full) || Path.GetDirectoryName(full) == null)
            throw new SetupException(ExitCodes.Failure, SetupTexts.T("安装位置无效，请换一个文件夹。"));
        return full;
    }

    /// <summary>
    /// Resolves a relative path from a zip entry or manifest inside <paramref name="rootDir"/>,
    /// returning null for anything that could escape the folder or uses invalid path syntax.
    /// </summary>
    public static string? TryResolveInside(string rootDir, string relativePath, out string normalizedRelative)
    {
        normalizedRelative = "";
        if (string.IsNullOrWhiteSpace(relativePath) || relativePath.IndexOf('\0') >= 0) return null;

        var trimmed = relativePath.TrimEnd('/', '\\');
        if (trimmed.Length == 0) return null;
        if (trimmed[0] == '/' || trimmed[0] == '\\' || trimmed.IndexOf(':') >= 0) return null;
        if (Path.IsPathRooted(trimmed)) return null;

        var segments = trimmed.Split('/', '\\');
        for (var i = 0; i < segments.Length; i++)
        {
            var segment = segments[i];
            if (segment.Length == 0 || segment == "." || segment == "..") return null;
            if (segment.IndexOfAny(InvalidFileChars) >= 0) return null;
        }

        normalizedRelative = string.Join("\\", segments);
        var rootFull = Path.GetFullPath(rootDir).TrimEnd('\\', '/');
        var rootPrefix = rootFull + "\\";
        string combined;
        try
        {
            combined = Path.GetFullPath(Path.Combine(rootFull, normalizedRelative));
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }

        if (!combined.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase)) return null;
        return combined;
    }

    public static bool IsInsideFolder(string candidatePath, string folderPath)
    {
        if (string.IsNullOrWhiteSpace(candidatePath) || string.IsNullOrWhiteSpace(folderPath)) return false;
        try
        {
            var fullCandidate = Path.GetFullPath(candidatePath);
            var fullFolder = Path.GetFullPath(folderPath).TrimEnd('\\', '/') + "\\";
            return fullCandidate.StartsWith(fullFolder, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    public static bool IsSamePath(string left, string right)
    {
        if (string.IsNullOrWhiteSpace(left) || string.IsNullOrWhiteSpace(right)) return false;
        try
        {
            var a = Path.GetFullPath(left).TrimEnd('\\', '/');
            var b = Path.GetFullPath(right).TrimEnd('\\', '/');
            return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    /// <summary>Computes a relative path from <paramref name="rootDir"/> to <paramref name="childPath"/>.</summary>
    public static string GetRelativePath(string rootDir, string childPath)
    {
        var rootPrefix = Path.GetFullPath(rootDir).TrimEnd('\\', '/') + "\\";
        var fullChild = Path.GetFullPath(childPath);
        if (!fullChild.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Child path is not inside root directory.");
        return fullChild.Substring(rootPrefix.Length);
    }

    /// <summary>Free bytes available to the current user on the volume holding <paramref name="path"/>, or null if unknown.</summary>
    public static long? GetFreeDiskSpace(string path)
    {
        string? probe;
        try
        {
            probe = Path.GetFullPath(path);
        }
        catch
        {
            return null;
        }
        while (!string.IsNullOrEmpty(probe) && !Directory.Exists(probe))
            probe = Path.GetDirectoryName(probe);
        if (string.IsNullOrEmpty(probe)) return null;
        return GetDiskFreeSpaceExW(probe!, out var available, out _, out _) ? (long)Math.Min(available, long.MaxValue) : null;
    }

    /// <summary>Total size in bytes of all files under <paramref name="directory"/>, skipping unreadable entries.</summary>
    public static long CalculateDirectorySize(string directory)
    {
        if (!Directory.Exists(directory)) return 0;
        long total = 0;
        try
        {
            foreach (var file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
            {
                try
                {
                    total += new FileInfo(file).Length;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    // Skip files that disappeared or cannot be read while sizing.
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Return whatever was counted before hitting an unreadable folder.
        }
        return total;
    }

    /// <summary>Atomically replaces <paramref name="destination"/> with <paramref name="source"/> on the same volume.</summary>
    public static void ReplaceFile(string source, string destination)
    {
        if (!MoveFileExW(source, destination, MoveFileReplaceExisting))
            throw new IOException($"Could not move {source} to {destination}.", Marshal.GetHRForLastWin32Error());
    }

    private const uint MoveFileReplaceExisting = 0x1;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int GetModuleFileNameW(IntPtr module, StringBuilder buffer, int size);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool GetDiskFreeSpaceExW(string directoryName, out ulong freeBytesAvailable, out ulong totalBytes, out ulong totalFreeBytes);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool MoveFileExW(string existingFileName, string newFileName, uint flags);
}
