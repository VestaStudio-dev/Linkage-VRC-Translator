using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace VrcTranslator.Setup;

/// <summary>Stage and fraction reported while installing or uninstalling.</summary>
public sealed class InstallProgress(string message, double? fraction = null, bool canCancel = true)
{
    public string Message { get; } = message;
    public double? Fraction { get; } = fraction;
    public bool CanCancel { get; } = canCancel;
}

/// <summary>Parameters for one install or update run.</summary>
public sealed class InstallOptions
{
    public string SetupExecutablePath { get; set; } = "";
    public string TargetDir { get; set; } = InstallPaths.DefaultInstallDir;

    /// <summary>Whether the setup chose the folder itself. Then what is in it was left by an earlier uninstall.</summary>
    public bool IsOwnFolder { get; set; }

    public string DisplayName { get; set; } = InstallPaths.ProductName;
    public string Version { get; set; } = InstallPaths.CurrentVersion;
    public bool CreateDesktopShortcut { get; set; } = true;
    public bool NoShortcuts { get; set; }
    public bool NoRegistry { get; set; }

    /// <summary>Where .NET has unpacked earlier versions, see <see cref="InstallPaths.UnpackedDir"/>; null leaves them.</summary>
    public string? UnpackedDir { get; set; }

    /// <summary>Overridable in tests to simulate low disk space without filling a real drive.</summary>
    public Func<string, long?> GetFreeSpace { get; set; } = InstallPaths.GetFreeDiskSpace;

    /// <summary>Overridable in tests to verify rollback if moving the staged folder fails.</summary>
    internal Action<string, string>? MoveDirectory { get; set; }
}

/// <summary>Parameters for one uninstall run.</summary>
public sealed class UninstallOptions
{
    public string InstallDir { get; set; } = "";
    public string CurrentExecutablePath { get; set; } = "";
    public string? DataDir { get; set; }
    public bool DeleteDataDir { get; set; }
    public bool AllowsTouchingDataFolder { get; set; }
    public bool NoShortcuts { get; set; }
    public bool NoRegistry { get; set; }

    /// <summary>Where .NET has unpacked the program, see <see cref="InstallPaths.UnpackedDir"/>; null leaves it.</summary>
    public string? UnpackedDir { get; set; }
}

/// <summary>Result of uninstalling; tells the caller whether uninstall.exe still needs to remove itself on exit.</summary>
public sealed class UninstallResult(string? selfDeleteExecutable, string installDir, bool deletedDataDir)
{
    public string? SelfDeleteExecutable { get; } = selfDeleteExecutable;
    public string InstallDir { get; } = installDir;
    public bool DeletedDataDir { get; } = deletedDataDir;
}

/// <summary>
/// Unpacks, verifies, swaps and uninstalls VrcTranslator cleanly.
/// Everything goes into a sibling staging folder first so a broken or cancelled setup leaves the old copy working.
/// </summary>
public static class Installer
{
    private const long DiskSpaceMarginBytes = 16L * 1024 * 1024;
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private static readonly HashSet<string> ReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        InstallPaths.UninstallerName,
        InstallPaths.InstalledFilesName,
        InstallPaths.InstalledShortcutsName,
    };

    public static bool IsAlreadyInstalled(string targetDir) =>
        File.Exists(Path.Combine(targetDir, InstallPaths.AppExeName)) ||
        File.Exists(Path.Combine(targetDir, InstallPaths.InstalledFilesName));

    /// <summary>Verifies the embedded zip, unpacks next to <see cref="InstallOptions.TargetDir"/> and swaps it in.</summary>
    public static Task InstallAsync(InstallOptions options, IProgress<InstallProgress>? progress, CancellationToken cancel) =>
        Task.Run(() => Install(options, progress, cancel), cancel);

    public static void Install(InstallOptions options, IProgress<InstallProgress>? progress, CancellationToken cancel)
    {
        var targetDir = InstallPaths.NormalizeTargetDir(options.TargetDir);
        var parentDir = Path.GetDirectoryName(targetDir)!;
        var folderName = Path.GetFileName(targetDir);
        var moveDir = options.MoveDirectory ?? Directory.Move;

        // The whole folder is replaced below, so it must be ours, not one with somebody's documents.
        if (!options.IsOwnFolder && Directory.Exists(targetDir) && !IsAlreadyInstalled(targetDir) && Directory.EnumerateFileSystemEntries(targetDir).Any())
            throw new SetupException(ExitCodes.Failure, SetupTexts.T("安装位置无效，请换一个文件夹。"));

        using var exeStream = Bundle.OpenSharedRead(options.SetupExecutablePath);
        var footer = Bundle.TryReadFooter(exeStream)
            ?? throw new SetupException(ExitCodes.BadPackage, SetupTexts.T("安装包好像损坏了，请重新下载一份。"));

        progress?.Report(new InstallProgress(SetupTexts.T("正在核对安装包…"), 0, canCancel: true));
        if (!Bundle.VerifyHash(exeStream, footer, p => progress?.Report(new InstallProgress(SetupTexts.T("正在核对安装包…"), p * 0.15, canCancel: true)), cancel))
            throw new SetupException(ExitCodes.BadPackage, SetupTexts.T("安装包好像损坏了，请重新下载一份。"));

        using var zipSlice = new SliceStream(exeStream, footer.Offset, footer.Length);
        ZipArchive archive;
        try
        {
            archive = new ZipArchive(zipSlice, ZipArchiveMode.Read, leaveOpen: true);
        }
        catch (InvalidDataException e)
        {
            throw new SetupException(ExitCodes.BadPackage, SetupTexts.T("安装包好像损坏了，请重新下载一份。"), inner: e);
        }

        string? stagingDir = null;
        FileStream? atWork = null;
        try
        {
            using (archive)
            {
                var planned = ValidateAndMeasure(archive, targetDir, footer.Offset, out var totalPayloadBytes);
                RemoveAbandonedStaging(parentDir, folderName);
                var neededBytes = totalPayloadBytes + footer.Offset + DiskSpaceMarginBytes;
                var freeBytes = options.GetFreeSpace(targetDir);
                if (freeBytes.HasValue && freeBytes.Value < neededBytes)
                    throw new SetupException(ExitCodes.DiskFull,
                        SetupTexts.T("磁盘空间不够，一共需要大约 {0}。腾出一点空间再试一次。", SetupTexts.FormatSize(neededBytes)), canRetry: true);

                Directory.CreateDirectory(parentDir);
                stagingDir = NewStagingDir(parentDir, folderName);
                Directory.CreateDirectory(stagingDir);
                // Open until everything is there, which keeps a second setup from taking the folder for an abandoned one.
                atWork = new FileStream(Path.Combine(stagingDir, InstallPaths.InstalledFilesName), FileMode.CreateNew, FileAccess.Write, FileShare.None);

                var installedRelative = new List<string>();
                long unpackedBytes = 0;
                var denominator = Math.Max(1L, totalPayloadBytes);

                progress?.Report(new InstallProgress(SetupTexts.T("正在解压文件…"), 0.15, canCancel: true));
                foreach (var item in planned)
                {
                    cancel.ThrowIfCancellationRequested();
                    var destination = InstallPaths.TryResolveInside(stagingDir, item.RelativePath, out var normalized)
                        ?? throw new SetupException(ExitCodes.BadPackage, SetupTexts.T("安装包好像损坏了，请重新下载一份。"));

                    if (item.IsDirectory)
                    {
                        Directory.CreateDirectory(destination);
                        continue;
                    }

                    Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                    try
                    {
                        using var input = item.Entry.Open();
                        using var output = new FileStream(destination, FileMode.Create, FileAccess.Write, FileShare.None);
                        var buffer = new byte[1 << 16];
                        int read;
                        while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                        {
                            cancel.ThrowIfCancellationRequested();
                            output.Write(buffer, 0, read);
                            unpackedBytes += read;
                            var fraction = 0.15 + 0.75 * Math.Min(1.0, (double)unpackedBytes / denominator);
                            progress?.Report(new InstallProgress(SetupTexts.T("正在解压文件…"), fraction, canCancel: true));
                        }
                    }
                    catch (InvalidDataException e)
                    {
                        throw new SetupException(ExitCodes.BadPackage, SetupTexts.T("安装包好像损坏了，请重新下载一份。"), inner: e);
                    }
                    catch (IOException e) when (IsDiskFull(e))
                    {
                        throw new SetupException(ExitCodes.DiskFull,
                            SetupTexts.T("磁盘空间不够，一共需要大约 {0}。腾出一点空间再试一次。", SetupTexts.FormatSize(neededBytes)), canRetry: true, inner: e);
                    }
                    installedRelative.Add(normalized);
                }

                cancel.ThrowIfCancellationRequested();
                progress?.Report(new InstallProgress(SetupTexts.T("正在收尾…"), 0.92, canCancel: false));

                // A signed setup brings an uninstaller with a signature of its own.
                var uninstallerDest = Path.Combine(stagingDir, InstallPaths.UninstallerName);
                if (!File.Exists(uninstallerDest))
                {
                    Bundle.CopyStub(exeStream, footer.Offset, uninstallerDest, cancel);
                    installedRelative.Add(InstallPaths.UninstallerName);
                }
                installedRelative.Add(InstallPaths.InstalledFilesName);
                installedRelative.Add(InstallPaths.InstalledShortcutsName);
                installedRelative.Sort(StringComparer.OrdinalIgnoreCase);

                atWork.Dispose();
                WriteLines(Path.Combine(stagingDir, InstallPaths.InstalledFilesName), installedRelative);

                var oldShortcuts = SwapIntoPlace(stagingDir, targetDir, parentDir, folderName, moveDir);
                stagingDir = null;

                if (!options.NoShortcuts)
                {
                    var created = Shortcuts.CreateForInstall(targetDir, options.DisplayName, options.CreateDesktopShortcut);
                    var allShortcuts = oldShortcuts.Where(File.Exists).Concat(created).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                    WriteLines(Path.Combine(targetDir, InstallPaths.InstalledShortcutsName), allShortcuts);
                }

                if (!options.NoRegistry)
                    UninstallRegistry.Write(targetDir, options.DisplayName, options.Version, totalPayloadBytes + footer.Offset);
                RemoveUnpacked(options.UnpackedDir);

                progress?.Report(new InstallProgress(SetupTexts.T("正在收尾…"), 1.0, canCancel: false));
            }
        }
        finally
        {
            atWork?.Dispose();
            if (stagingDir != null) TryDeleteDirectory(stagingDir);
        }
    }

    /// <summary>Removes only the files listed in installed-files.txt, shortcuts, registry and empty folders.</summary>
    public static Task<UninstallResult> UninstallAsync(UninstallOptions options, IProgress<InstallProgress>? progress, CancellationToken cancel) =>
        Task.Run(() => Uninstall(options, progress, cancel), cancel);

    public static UninstallResult Uninstall(UninstallOptions options, IProgress<InstallProgress>? progress, CancellationToken cancel)
    {
        var installDir = InstallPaths.NormalizeTargetDir(options.InstallDir);
        var manifestPath = Path.Combine(installDir, InstallPaths.InstalledFilesName);
        if (!File.Exists(manifestPath))
            throw new SetupException(ExitCodes.NotInstalled, SetupTexts.T("这个文件夹里找不到安装记录，没法自动卸载。"));

        progress?.Report(new InstallProgress(SetupTexts.T("正在卸载…"), null, canCancel: false));
        var listed = ReadLines(manifestPath);
        var recordedShortcuts = ReadLines(Path.Combine(installDir, InstallPaths.InstalledShortcutsName));

        string? selfDelete = null;
        var currentExe = options.CurrentExecutablePath;

        foreach (var entry in listed)
        {
            cancel.ThrowIfCancellationRequested();
            var resolved = InstallPaths.TryResolveInside(installDir, entry, out var relative);
            // Refuse anything outside the install folder even if the manifest was edited by hand.
            if (resolved == null || ReservedNames.Contains(relative)) continue;
            Remove(resolved);
        }
        if (!options.NoShortcuts) Shortcuts.RemoveForInstall(installDir, recordedShortcuts);

        var deletedData = false;
        if (options.DeleteDataDir && options.AllowsTouchingDataFolder &&
            !string.IsNullOrWhiteSpace(options.DataDir) && Directory.Exists(options.DataDir))
        {
            try
            {
                Directory.Delete(options.DataDir!, recursive: true);
                deletedData = true;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                throw new SetupException(ExitCodes.Failure, SetupTexts.T("卸载没有完成：{0}", e.Message), canRetry: true, inner: e);
            }
        }

        // Whatever a second try needs goes last, so that one can finish what a file in use has stopped.
        if (!options.NoRegistry) UninstallRegistry.Remove(installDir);
        Remove(Path.Combine(installDir, InstallPaths.UninstallerName));
        Remove(Path.Combine(installDir, InstallPaths.InstalledShortcutsName));
        Remove(manifestPath);

        RemoveUnpacked(options.UnpackedDir);
        RemoveEmptySubdirectories(installDir);
        if (selfDelete == null && IsDirectoryEmpty(installDir))
        {
            try
            {
                Directory.Delete(installDir, recursive: false);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Leave the folder if something still holds it open.
            }
        }

        return new UninstallResult(selfDelete, installDir, deletedData);

        void Remove(string file)
        {
            if (!string.IsNullOrEmpty(currentExe) && InstallPaths.IsSamePath(file, currentExe))
            {
                selfDelete = file;
                return;
            }
            if (!File.Exists(file)) return;
            try
            {
                File.SetAttributes(file, FileAttributes.Normal);
                File.Delete(file);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                throw new SetupException(ExitCodes.Failure, SetupTexts.T("卸载没有完成：{0}", e.Message), canRetry: true, inner: e);
            }
        }
    }

    /// <summary>
    /// Starts a hidden cmd.exe helper right before process exit to delete uninstall.exe once it unlocks,
    /// then removes the installation folder only if it is completely empty.
    /// </summary>
    public static void ScheduleSelfDelete(string exePath, string installDir)
    {
        // Pass paths through environment variables so special characters or non-ASCII names cannot break cmd parsing.
        var info = new ProcessStartInfo
        {
            FileName = Path.Combine(Environment.SystemDirectory, "cmd.exe"),
            Arguments = "/d /c \"for /L %i in (1,1,15) do (del /f /q \"%VRC_UNINSTALL_EXE%\" >nul 2>&1 & if not exist \"%VRC_UNINSTALL_EXE%\" (rd \"%VRC_UNINSTALL_DIR%\" >nul 2>&1 & exit 0) & ping -n 2 127.0.0.1 >nul)\"",
            WorkingDirectory = Environment.SystemDirectory,
            CreateNoWindow = true,
            UseShellExecute = false,
            WindowStyle = ProcessWindowStyle.Hidden,
        };
        info.EnvironmentVariables["VRC_UNINSTALL_EXE"] = Path.GetFullPath(exePath);
        info.EnvironmentVariables["VRC_UNINSTALL_DIR"] = Path.GetFullPath(installDir);
        Process.Start(info);
    }

    private sealed class PlannedEntry(ZipArchiveEntry entry, string relativePath, bool isDirectory)
    {
        public ZipArchiveEntry Entry { get; } = entry;
        public string RelativePath { get; } = relativePath;
        public bool IsDirectory { get; } = isDirectory;
    }

    private static List<PlannedEntry> ValidateAndMeasure(ZipArchive archive, string targetDir, long stubLength, out long totalBytes)
    {
        var planned = new List<PlannedEntry>();
        totalBytes = 0;

        IReadOnlyCollection<ZipArchiveEntry> entries;
        try
        {
            entries = archive.Entries;
        }
        catch (InvalidDataException e)
        {
            throw new SetupException(ExitCodes.BadPackage, SetupTexts.T("安装包好像损坏了，请重新下载一份。"), inner: e);
        }

        if (entries.Count == 0)
            throw new SetupException(ExitCodes.BadPackage, SetupTexts.T("安装包好像损坏了，请重新下载一份。"));

        foreach (var entry in entries)
        {
            var raw = entry.FullName;
            var isDir = raw.EndsWith("/", StringComparison.Ordinal) || raw.EndsWith("\\", StringComparison.Ordinal);
            if (InstallPaths.TryResolveInside(targetDir, raw, out var normalized) == null)
                throw new SetupException(ExitCodes.BadPackage, SetupTexts.T("安装包好像损坏了，请重新下载一份。"));

            if (!isDir)
            {
                if (ReservedNames.Contains(normalized) && !normalized.Equals(InstallPaths.UninstallerName, StringComparison.OrdinalIgnoreCase))
                    throw new SetupException(ExitCodes.BadPackage, SetupTexts.T("安装包好像损坏了，请重新下载一份。"));
                if (entry.Length < 0)
                    throw new SetupException(ExitCodes.BadPackage, SetupTexts.T("安装包好像损坏了，请重新下载一份。"));
                try
                {
                    totalBytes = checked(totalBytes + entry.Length);
                }
                catch (OverflowException e)
                {
                    throw new SetupException(ExitCodes.BadPackage, SetupTexts.T("安装包好像损坏了，请重新下载一份。"), inner: e);
                }
            }
            planned.Add(new PlannedEntry(entry, normalized, isDir));
        }
        if (stubLength <= 0) throw new SetupException(ExitCodes.BadPackage, SetupTexts.T("安装包好像损坏了，请重新下载一份。"));
        return planned;
    }

    /// <summary>
    /// Swaps the staged folder into <paramref name="targetDir"/>, rolling back on error,
    /// and carries over any foreign files that were in the previous folder.
    /// </summary>
    private static List<string> SwapIntoPlace(
        string stagingDir, string targetDir, string parentDir, string folderName, Action<string, string> moveDir)
    {
        if (!Directory.Exists(targetDir))
        {
            try
            {
                moveDir(stagingDir, targetDir);
                return [];
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                throw new SetupException(ExitCodes.Failure, SetupTexts.T("安装没有完成：{0}", e.Message), canRetry: true, inner: e);
            }
        }

        var backupDir = Path.Combine(parentDir, $".{folderName}.old.{Guid.NewGuid():N}");
        try
        {
            moveDir(targetDir, backupDir);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new SetupException(ExitCodes.Failure, SetupTexts.T("文件夹里还有东西正在被占用，旧版本没有动。关掉相关程序后再试一次。"), canRetry: true, inner: e);
        }

        try
        {
            moveDir(stagingDir, targetDir);
        }
        catch (Exception e)
        {
            // Restore the previous working copy immediately.
            try
            {
                moveDir(backupDir, targetDir);
            }
            catch
            {
                // Keep the original error if rollback also fails.
            }
            throw new SetupException(ExitCodes.Failure, SetupTexts.T("安装没有完成：{0}", e.Message), canRetry: true, inner: e);
        }

        var oldShortcuts = ReadLines(Path.Combine(backupDir, InstallPaths.InstalledShortcutsName));
        // What could not be moved belongs to somebody else: then the old folder stays.
        if (PreserveForeignFiles(backupDir, targetDir)) TryDeleteDirectory(backupDir);
        return oldShortcuts;
    }

    /// <summary>Moves files that were not installed by us from the previous folder into the new one, and tells whether all of them arrived.</summary>
    private static bool PreserveForeignFiles(string backupDir, string targetDir)
    {
        var manifestPath = Path.Combine(backupDir, InstallPaths.InstalledFilesName);
        var oldInstalled = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var hasRecord = File.Exists(manifestPath);
        if (hasRecord)
        {
            foreach (var entry in ReadLines(manifestPath))
                if (InstallPaths.TryResolveInside(backupDir, entry, out var normalized) != null)
                    oldInstalled.Add(normalized);
            oldInstalled.Add(InstallPaths.InstalledFilesName);
            oldInstalled.Add(InstallPaths.InstalledShortcutsName);
            oldInstalled.Add(InstallPaths.UninstallerName);
        }

        var all = true;
        foreach (var file in FilesAndLinks(backupDir).ToList())
        {
            var relative = InstallPaths.GetRelativePath(backupDir, file);
            if (oldInstalled.Contains(relative)) continue;
            var destination = Path.Combine(targetDir, relative);
            if (File.Exists(destination) || Directory.Exists(destination))
            {
                // Without a record it is most likely an earlier version of the same file.
                if (!hasRecord) continue;
                destination = FreeNameFor(destination);
            }
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                if (File.Exists(file)) File.Move(file, destination);
                else Directory.Move(file, destination);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Do not fail an already completed update over an auxiliary file.
                all = false;
            }
        }
        return all;
    }

    /// <summary>Everything in a folder. A link to another folder counts as one thing, because what is in there is not ours.</summary>
    private static IEnumerable<string> FilesAndLinks(string folder) => Directory.EnumerateFileSystemEntries(folder)
        .SelectMany(entry => File.Exists(entry) || IsLink(entry) ? [entry] : FilesAndLinks(entry));

    /// <summary>The name that Windows would give a second file: "notes (2).txt".</summary>
    private static string FreeNameFor(string path)
    {
        var start = Path.Combine(Path.GetDirectoryName(path)!, Path.GetFileNameWithoutExtension(path));
        for (var i = 2; ; i++)
        {
            var free = $"{start} ({i}){Path.GetExtension(path)}";
            if (!File.Exists(free) && !Directory.Exists(free)) return free;
        }
    }

    private static void RemoveEmptySubdirectories(string rootDir)
    {
        if (!Directory.Exists(rootDir)) return;
        foreach (var dir in FoldersIn(rootDir))
        {
            // What a link leads to is not ours.
            if (IsLink(dir)) continue;
            RemoveEmptySubdirectories(dir);
            if (!IsDirectoryEmpty(dir)) continue;
            try
            {
                Directory.Delete(dir, recursive: false);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Leave locked folders alone.
            }
        }
    }

    private static bool IsDirectoryEmpty(string dir)
    {
        try
        {
            return Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any();
        }
        catch
        {
            return false;
        }
    }

    private static string NewStagingDir(string parentDir, string folderName) =>
        Path.Combine(parentDir, $".{folderName}.new.{Guid.NewGuid():N}");

    /// <summary>Removes what a setup has left behind that was ended in the middle of its work.</summary>
    private static void RemoveAbandonedStaging(string parentDir, string folderName)
    {
        var ours = new Regex($@"^\.{Regex.Escape(folderName)}\.new\.[0-9a-f]{{32}}$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        foreach (var folder in FoldersIn(parentDir))
            if (ours.IsMatch(Path.GetFileName(folder))) TryDeleteUnused(folder, NewStagingDir(parentDir, folderName));
    }

    /// <summary>
    /// Removes the libraries that .NET has unpacked for the versions so far. They are unpacked again when the
    /// program needs them. A copy of it that is running at the moment keeps its own.
    /// </summary>
    private static void RemoveUnpacked(string? unpackedDir)
    {
        if (unpackedDir == null || IsLink(unpackedDir) || IsLink(Path.GetDirectoryName(unpackedDir)!)) return;
        foreach (var folder in FoldersIn(unpackedDir))
            // Another program may have the same name.
            if (File.Exists(Path.Combine(folder, "sherpa-onnx-c-api.dll")))
                TryDeleteUnused(folder, Path.Combine(unpackedDir, Guid.NewGuid().ToString("N")));
    }

    private static List<string> FoldersIn(string path)
    {
        try
        {
            return Directory.EnumerateDirectories(path).ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>Deletes a folder, or leaves all of it alone when anything in it is in use or leads somewhere else.</summary>
    private static void TryDeleteUnused(string folder, string aside)
    {
        try
        {
            CheckUnused(folder);
            // Whoever starts the program now unpacks everything anew, instead of finding half of it.
            Directory.Move(folder, aside);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return;
        }
        TryDeleteDirectory(aside);
    }

    /// <summary>Fails when a file is open somewhere or loaded as a library, which moving the folder would not notice.</summary>
    private static void CheckUnused(string path)
    {
        if (IsLink(path)) throw new IOException("Leads somewhere else.");
        if (File.Exists(path)) new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete).Dispose();
        else foreach (var inner in Directory.EnumerateFileSystemEntries(path)) CheckUnused(inner);
    }

    /// <summary>Whether it leads somewhere else, or cannot be looked at.</summary>
    private static bool IsLink(string path)
    {
        try
        {
            return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
        }
        catch
        {
            // Best-effort cleanup of temporary directories.
        }
    }

    private static List<string> ReadLines(string path)
    {
        if (!File.Exists(path)) return [];
        return File.ReadAllLines(path, Encoding.UTF8)
            .Select(line => line.Trim())
            .Where(line => line.Length > 0)
            .ToList();
    }

    private static void WriteLines(string path, IEnumerable<string> lines) =>
        File.WriteAllText(path, string.Join("\n", lines) + "\n", Utf8NoBom);

    private static bool IsDiskFull(IOException e)
    {
        var code = e.HResult & 0xFFFF;
        return code == 0x70 || code == 0x27;
    }
}
