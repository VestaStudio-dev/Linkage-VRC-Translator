using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;

namespace VrcTranslator;

/// <summary>A key combination that works while another program, such as the game, is in front.</summary>
internal sealed class Hotkey : IDisposable
{
    private const int HotkeyMessage = 0x0312, NoRepeat = 0x4000;

    private readonly HwndSource _window;
    private readonly Action _pressed;
    private readonly int _id;

    private Hotkey(HwndSource window, Action pressed, int id)
    {
        (_window, _pressed, _id) = (window, pressed, id);
        _window.AddHook(Receive);
    }

    /// <param name="id">A different number for each hotkey of the window.</param>
    /// <returns>Null when the text is no usable combination or another program already has it.</returns>
    public static Hotkey? Register(Window window, string text, Action pressed, int id = 1)
    {
        if (Parse(text) is not { } keys || PresentationSource.FromVisual(window) is not HwndSource source) return null;
        var modifiers = (uint)keys.Modifiers | NoRepeat;
        return RegisterHotKey(source.Handle, id, modifiers, (uint)KeyInterop.VirtualKeyFromKey(keys.Key)) ? new Hotkey(source, pressed, id) : null;
    }

    /// <summary>Text for what is being pressed, or null while it is not a complete combination.</summary>
    public static string? Describe(KeyEventArgs e)
    {
        var key = e.Key switch
        {
            Key.System => e.SystemKey,
            // An input method for Chinese or Japanese saw it first.
            Key.ImeProcessed => e.ImeProcessedKey,
            var pressed => pressed,
        };
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin) return null;
        if (!IsFree(key, Keyboard.Modifiers)) return null;
        var text = new KeyGestureConverter();
        try
        {
            return text.ConvertToInvariantString(new KeyGesture(key, Keyboard.Modifiers));
        }
        catch (NotSupportedException)
        {
            // Windows itself uses some combinations.
            return null;
        }
    }

    /// <summary>A key on its own is taken away from every other program, so only the ones nobody types with will do.</summary>
    private static bool IsFree(Key key, ModifierKeys modifiers) =>
        key is >= Key.F1 and <= Key.F24 || (modifiers & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Windows)) != 0;

    private static KeyGesture? Parse(string text)
    {
        try
        {
            var keys = text.Length == 0 ? null : (KeyGesture?)new KeyGestureConverter().ConvertFromInvariantString(text);
            return keys != null && IsFree(keys.Key, keys.Modifiers) ? keys : null;
        }
        catch (Exception e) when (e is NotSupportedException or ArgumentException)
        {
            return null;
        }
    }

    private IntPtr Receive(IntPtr window, int message, IntPtr id, IntPtr details, ref bool handled)
    {
        if (message != HotkeyMessage || id != _id) return IntPtr.Zero;
        handled = true;
        _pressed();
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        _window.RemoveHook(Receive);
        UnregisterHotKey(_window.Handle, _id);
    }

    [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr window, int id);
}
