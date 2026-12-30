using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;

namespace VrcTranslator;

/// <summary>A picture that only looks nice: the mouse goes through it, and a screen reader does not stop at it.</summary>
public sealed class Sticker : Image
{
    public Sticker()
    {
        IsHitTestVisible = false;
        // It is kept large and shown small.
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
    }

    protected override AutomationPeer? OnCreateAutomationPeer() => null;
}
