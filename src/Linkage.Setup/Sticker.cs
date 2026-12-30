using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;

namespace VrcTranslator.Setup;

/// <summary>A decorative picture: clicks pass through it, and screen readers skip over it.</summary>
public sealed class Sticker : Image
{
    public Sticker()
    {
        IsHitTestVisible = false;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
    }

    protected override AutomationPeer? OnCreateAutomationPeer() => null;
}
