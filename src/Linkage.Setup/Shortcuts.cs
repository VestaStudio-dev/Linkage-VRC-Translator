using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace VrcTranslator.Setup;

/// <summary>Creates and removes Windows .lnk shortcuts via Shell COM without WScript.Shell or extra packages.</summary>
public static class Shortcuts
{
    public static string StartMenuProgramsDir =>
        Environment.GetFolderPath(Environment.SpecialFolder.Programs);

    public static string DesktopDir =>
        Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);

    /// <summary>What the program was called before, in every language of the window.</summary>
    internal static readonly string[] EarlierNames =
        ["VRChat 语音翻译", "VRChat 語音翻譯", "VRChat Voice Translator", "VRChat ボイス翻訳", "VRChat 음성 번역"];

    public static string ShortcutFileName(string displayName) => displayName + ".lnk";

    public static void Create(string shortcutPath, string targetPath, string workingDir, string description)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(shortcutPath))!);
        var link = (IShellLinkW)new ShellLink();
        try
        {
            link.SetPath(targetPath);
            link.SetWorkingDirectory(workingDir);
            link.SetDescription(description);
            link.SetIconLocation(targetPath, 0);
            ((IPersistFile)link).Save(shortcutPath, true);
        }
        finally
        {
            Marshal.FinalReleaseComObject(link);
        }
    }

    /// <summary>Reads the target path of a .lnk file, or null if it cannot be read.</summary>
    public static string? ReadTarget(string shortcutPath)
    {
        if (!File.Exists(shortcutPath)) return null;
        var link = (IShellLinkW)new ShellLink();
        try
        {
            ((IPersistFile)link).Load(shortcutPath, 0);
            var target = new StringBuilder(1024);
            link.GetPath(target, target.Capacity, IntPtr.Zero, 0);
            return target.Length > 0 ? target.ToString() : null;
        }
        catch
        {
            return null;
        }
        finally
        {
            Marshal.FinalReleaseComObject(link);
        }
    }

    /// <summary>Creates the Start Menu shortcut and optionally the Desktop shortcut, returning their paths.</summary>
    public static IReadOnlyList<string> CreateForInstall(string installDir, string displayName, bool includeDesktop)
    {
        // An update of the program under its earlier name leaves one icon with the new name, not two.
        var hasDesktop = includeDesktop || FindEarlier(DesktopDir, installDir).Count > 0;
        return CreateIn(hasDesktop ? [StartMenuProgramsDir, DesktopDir] : [StartMenuProgramsDir], installDir, displayName);
    }

    /// <summary>Shortcuts of this installation that still have an earlier name.</summary>
    private static List<string> FindEarlier(string folder, string installDir)
    {
        var found = new List<string>();
        foreach (var name in EarlierNames)
        {
            var shortcut = Path.Combine(folder, ShortcutFileName(name));
            if (ReadTarget(shortcut) is { } target && InstallPaths.IsInsideFolder(target, installDir)) found.Add(shortcut);
        }
        return found;
    }

    internal static IReadOnlyList<string> CreateIn(IEnumerable<string> folders, string installDir, string displayName)
    {
        var target = Path.Combine(installDir, InstallPaths.AppExeName);
        var created = new List<string>();
        var fileName = ShortcutFileName(displayName);
        foreach (var folder in folders)
        {
            var shortcut = Path.Combine(folder, fileName);
            try
            {
                Create(shortcut, target, installDir, displayName);
                created.Add(shortcut);
                foreach (var earlier in FindEarlier(folder, installDir)) File.Delete(earlier);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or COMException)
            {
                // Windows can guard the desktop against new programs. The program itself is installed and works.
            }
        }
        return created;
    }

    /// <summary>
    /// Removes only shortcuts recorded for this installation (or known shortcuts pointing into it),
    /// and only from Start Menu or Desktop.
    /// </summary>
    public static void RemoveForInstall(string installDir, IEnumerable<string> recordedPaths)
    {
        var candidates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in recordedPaths)
            if (!string.IsNullOrWhiteSpace(path)) candidates.Add(path.Trim());

        // Also catch a shortcut with the present or an earlier name if the list was missing.
        foreach (var name in new List<string>(EarlierNames) { InstallPaths.ProductName })
        {
            candidates.Add(Path.Combine(StartMenuProgramsDir, ShortcutFileName(name)));
            candidates.Add(Path.Combine(DesktopDir, ShortcutFileName(name)));
        }

        foreach (var candidate in candidates)
        {
            if (!candidate.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) || !File.Exists(candidate)) continue;
            if (!InstallPaths.IsInsideFolder(candidate, StartMenuProgramsDir) && !InstallPaths.IsInsideFolder(candidate, DesktopDir)) continue;
            var target = ReadTarget(candidate);
            if (target != null && !InstallPaths.IsInsideFolder(target, installDir)) continue;
            try
            {
                File.Delete(candidate);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Keep uninstalling even if a shortcut is temporarily locked.
            }
        }
    }

    [ComImport]
    [Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLink;

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("000214F9-0000-0000-C000-000000000046")]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int maxPath, IntPtr findData, uint flags);
        void GetIDList(out IntPtr idList);
        void SetIDList(IntPtr idList);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder name, int maxName);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder dir, int maxPath);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string dir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder args, int maxPath);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);
        void GetHotkey(out short hotkey);
        void SetHotkey(short hotkey);
        void GetShowCmd(out int showCmd);
        void SetShowCmd(int showCmd);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder iconPath, int maxPath, out int icon);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string iconPath, int icon);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pathRel, uint reserved);
        void Resolve(IntPtr hwnd, uint flags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
    }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("0000010b-0000-0000-C000-000000000046")]
    private interface IPersistFile
    {
        void GetClassID(out Guid classId);
        [PreserveSig] int IsDirty();
        void Load([MarshalAs(UnmanagedType.LPWStr)] string fileName, uint mode);
        void Save([MarshalAs(UnmanagedType.LPWStr)] string fileName, [MarshalAs(UnmanagedType.Bool)] bool remember);
        void SaveCompleted([MarshalAs(UnmanagedType.LPWStr)] string fileName);
        void GetCurFile([MarshalAs(UnmanagedType.LPWStr)] out string fileName);
    }
}
