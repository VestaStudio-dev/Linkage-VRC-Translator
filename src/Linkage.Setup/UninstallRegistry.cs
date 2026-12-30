using System;
using System.IO;
using Microsoft.Win32;

namespace VrcTranslator.Setup;

/// <summary>Writes and removes the per-user entry in Windows' Installed Apps list.</summary>
public static class UninstallRegistry
{
    public const string KeyPath = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\VrcTranslator";

    public static void Write(string installDir, string displayName, string version, long installedBytes)
    {
        using var key = Registry.CurrentUser.CreateSubKey(KeyPath)
            ?? throw new IOException("Could not create the uninstall registry key.");

        var appExe = Path.Combine(installDir, InstallPaths.AppExeName);
        var uninstaller = Path.Combine(installDir, InstallPaths.UninstallerName);
        var sizeKb = (int)Math.Min(int.MaxValue, Math.Max(1L, (installedBytes + 1023L) / 1024L));

        key.SetValue("DisplayName", displayName, RegistryValueKind.String);
        key.SetValue("DisplayVersion", version, RegistryValueKind.String);
        key.SetValue("DisplayIcon", appExe + ",0", RegistryValueKind.String);
        // Publisher is intentionally left out.
        key.DeleteValue("Publisher", throwOnMissingValue: false);
        key.SetValue("InstallLocation", installDir, RegistryValueKind.String);
        key.SetValue("UninstallString", $"\"{uninstaller}\"", RegistryValueKind.String);
        key.SetValue("QuietUninstallString", $"\"{uninstaller}\" /S", RegistryValueKind.String);
        key.SetValue("EstimatedSize", sizeKb, RegistryValueKind.DWord);
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
    }

    public static void Remove(string installDir)
    {
        using (var existing = Registry.CurrentUser.OpenSubKey(KeyPath))
        {
            if (existing == null) return;
            var location = existing.GetValue("InstallLocation") as string;
            // Only remove the entry if it belongs to this folder.
            if (!string.IsNullOrWhiteSpace(location) && !InstallPaths.IsSamePath(location!, installDir)) return;
        }
        Registry.CurrentUser.DeleteSubKeyTree(KeyPath, throwOnMissingSubKey: false);
    }
}
