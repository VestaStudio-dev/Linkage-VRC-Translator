using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace VrcTranslator;

/// <summary>How to let the translator into VRChat. Nearly everybody has to do this once, and nobody guesses it.</summary>
public sealed class OscSteps : StackPanel
{
    public OscSteps() => ShowLanguage();

    public void ShowLanguage()
    {
        Children.Clear();
        var steps = new[]
        {
            T("在 VRChat 里按键盘上的 R，打开圆盘菜单。戴着头显就按下摇杆，Vive 手柄是按住菜单键。"),
            T("点 Options，再点 OSC。"),
            T("点 Enabled，让它亮起来。"),
        };
        for (var i = 0; i < steps.Length; i++)
        {
            var number = new Border
            {
                Width = 28,
                Height = 28,
                CornerRadius = new CornerRadius(14),
                Background = (Brush)Application.Current.Resources["Ink"],
                Margin = new Thickness(0, 0, 12, 0),
                VerticalAlignment = VerticalAlignment.Top,
                Child = new TextBlock
                {
                    Text = $"{i + 1}",
                    Foreground = (Brush)Application.Current.Resources["Paper"],
                    FontSize = 14,
                    FontWeight = FontWeights.Bold,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                },
            };
            DockPanel.SetDock(number, Dock.Left);
            var text = new TextBlock { Text = steps[i], FontSize = 15, LineHeight = 23, VerticalAlignment = VerticalAlignment.Center };
            Children.Add(new DockPanel { Margin = new Thickness(0, i == 0 ? 0 : 10, 0, 0), Children = { number, text } });
        }
    }
}
