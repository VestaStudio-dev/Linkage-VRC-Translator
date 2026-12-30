using System.Runtime.InteropServices;
using System.Windows;

namespace VrcTranslator;

/// <summary>
/// The copy of a key on the clipboard. Every program can read it there, and the next paste into a chat would give it away.
/// </summary>
internal static class CopiedKey
{
    private static Action _empty = Clipboard.Clear;

    /// <summary>The text on the clipboard, or null.</summary>
    public static Func<string?> Read { get; private set; } = ReadClipboard;

    /// <summary>Takes a key that is safely stored off the clipboard, unless something else has been copied since.</summary>
    /// <returns>A line for the player when it was there, otherwise nothing.</returns>
    public static string Remove(string key)
    {
        if (key.Length == 0 || !KeyShape.IsJust(key, Read())) return "";
        try
        {
            _empty();
            return "\n" + T("key 已经加密存好，剪贴板里的那份也清掉了。");
        }
        catch (ExternalException)
        {
            // Another program is using it right now.
            return "";
        }
    }

    private static string? ReadClipboard()
    {
        try
        {
            return Clipboard.ContainsText() ? Clipboard.GetText() : null;
        }
        catch (ExternalException)
        {
            // Another program is using it right now. The next change or the return to the window reads it.
            return null;
        }
    }
}
