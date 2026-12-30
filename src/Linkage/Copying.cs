using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace VrcTranslator;

/// <summary>Copies text that was clicked.</summary>
internal static class Copying
{
    /// <returns>False if another program is using the clipboard right now. A second click does it.</returns>
    public static bool Set(string text)
    {
        try
        {
            Clipboard.SetText(text);
            return true;
        }
        catch (COMException)
        {
            return false;
        }
    }

    /// <summary>Copies the text and says so next to the pointer.</summary>
    public static async void Copy(UIElement clicked, string text)
    {
        if (!Set(text)) return;
        var said = new ToolTip { Content = T("复制好了"), PlacementTarget = clicked, Placement = PlacementMode.Mouse, IsOpen = true };
        await Task.Delay(1200);
        said.IsOpen = false;
    }
}
