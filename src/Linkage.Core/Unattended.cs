using System.Runtime.InteropServices;

namespace VrcTranslator;

/// <summary>Keeps the program working while the user is in a headset and cannot see its window.</summary>
public static partial class Unattended
{
    public static void Enable()
    {
        // With QuickEdit on, one stray click in the console freezes the whole program until a key is pressed.
        var input = GetStdHandle(StdInputHandle);
        if (GetConsoleMode(input, out var mode))
            SetConsoleMode(input, (mode & ~EnableQuickEdit) | EnableExtendedFlags);

        // Windows 11 slows down programs whose window is hidden or covered. Opt out.
        var throttling = new PowerThrottlingState { Version = 1, ControlMask = ExecutionSpeed, StateMask = 0 };
        SetProcessInformation(GetCurrentProcess(), ProcessPowerThrottling, ref throttling,
            (uint)Marshal.SizeOf<PowerThrottlingState>());
    }

    /// <summary>Keeps the PC from going to sleep by itself. Always call from the main thread, which the request belongs to.</summary>
    public static void StayAwake(bool on) => SetThreadExecutionState(on ? EsContinuous | EsSystemRequired : EsContinuous);

    /// <summary>Turned on in tests so that failures do not play a beep.</summary>
    internal static bool Silent;

    /// <summary>A short low tone, which reaches the headset when a message on screen would not.</summary>
    public static void AlertSound()
    {
        if (Silent) return;
        _ = Task.Run(() =>
        {
            try { Console.Beep(330, 250); }
            catch (Exception) { /* No sound device: nothing more to do. */ }
        });
    }

    private const int StdInputHandle = -10;
    private const uint EnableQuickEdit = 0x0040, EnableExtendedFlags = 0x0080;
    private const int ProcessPowerThrottling = 4;
    private const uint ExecutionSpeed = 1;
    private const uint EsContinuous = 0x80000000, EsSystemRequired = 0x00000001;

    [StructLayout(LayoutKind.Sequential)]
    private struct PowerThrottlingState
    {
        public uint Version, ControlMask, StateMask;
    }

    [DllImport("kernel32.dll")] private static extern IntPtr GetStdHandle(int handle);
    [DllImport("kernel32.dll")] private static extern bool GetConsoleMode(IntPtr handle, out uint mode);
    [DllImport("kernel32.dll")] private static extern bool SetConsoleMode(IntPtr handle, uint mode);
    [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll")] private static extern uint SetThreadExecutionState(uint flags);
    [DllImport("kernel32.dll")]
    private static extern bool SetProcessInformation(IntPtr process, int kind, ref PowerThrottlingState state, uint size);
}
