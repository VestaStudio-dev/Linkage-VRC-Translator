using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace VrcTranslator.Setup;

/// <summary>
/// Finds running processes whose executable lives inside the installation folder and closes them politely
/// with WM_CLOSE. Never terminates a process forcefully.
/// </summary>
public static class ProcessGuard
{
    public static readonly TimeSpan CloseTimeout = TimeSpan.FromSeconds(10);

    /// <summary>Process IDs of other running processes whose executable is inside <paramref name="installDir"/>.</summary>
    public static IReadOnlyList<int> FindInFolder(string installDir, int? ignorePid = null)
    {
        var self = ignorePid ?? Process.GetCurrentProcess().Id;
        var found = new List<int>();
        foreach (var process in Process.GetProcesses())
        {
            try
            {
                if (process.Id == self) continue;
                var path = TryGetProcessPath(process.Id);
                if (path != null && InstallPaths.IsInsideFolder(path, installDir)) found.Add(process.Id);
            }
            catch
            {
                // Processes that exit mid-scan or refuse access are not ours.
            }
            finally
            {
                process.Dispose();
            }
        }
        return found;
    }

    /// <summary>
    /// Posts WM_CLOSE to the main windows of processes inside <paramref name="installDir"/> and waits up to
    /// <paramref name="timeout"/> for every process in that folder (including llama-server.exe) to exit.
    /// </summary>
    /// <returns>True when no process inside the folder is left running.</returns>
    public static async Task<bool> ClosePolitelyAsync(string installDir, TimeSpan timeout, CancellationToken cancel)
    {
        var running = FindInFolder(installDir);
        if (running.Count == 0) return true;

        var targets = new HashSet<int>(running);
        PostCloseToWindows(targets);

        var waited = Stopwatch.StartNew();
        while (waited.Elapsed < timeout)
        {
            cancel.ThrowIfCancellationRequested();
            await Task.Delay(150, cancel).ConfigureAwait(false);
            if (FindInFolder(installDir).Count == 0) return true;
        }
        return FindInFolder(installDir).Count == 0;
    }

    private static void PostCloseToWindows(HashSet<int> processIds)
    {
        var posted = new HashSet<IntPtr>();
        EnumWindows((hwnd, _) =>
        {
            GetWindowThreadProcessId(hwnd, out var pid);
            if (processIds.Contains((int)pid) && IsWindowVisible(hwnd) && posted.Add(hwnd))
                PostMessageW(hwnd, WmClose, IntPtr.Zero, IntPtr.Zero);
            return true;
        }, IntPtr.Zero);

        // Also cover a minimized or hidden main window if none were visible.
        foreach (var pid in processIds)
        {
            try
            {
                using var process = Process.GetProcessById(pid);
                if (process.MainWindowHandle != IntPtr.Zero && posted.Add(process.MainWindowHandle))
                    PostMessageW(process.MainWindowHandle, WmClose, IntPtr.Zero, IntPtr.Zero);
            }
            catch
            {
                // Process already exited.
            }
        }
    }

    private static string? TryGetProcessPath(int pid)
    {
        var handle = OpenProcess(ProcessQueryLimitedInformation, false, pid);
        if (handle == IntPtr.Zero) return null;
        try
        {
            var capacity = 1024;
            var buffer = new StringBuilder(capacity);
            var size = capacity;
            return QueryFullProcessImageNameW(handle, 0, buffer, ref size) ? buffer.ToString(0, size) : null;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const uint WmClose = 0x0010;

    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint desiredAccess, bool inheritHandle, int processId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool QueryFullProcessImageNameW(IntPtr process, int flags, StringBuilder exeName, ref int size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hwnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool PostMessageW(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);
}
