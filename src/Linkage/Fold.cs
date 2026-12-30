using System.Windows;
using System.Windows.Controls;

namespace VrcTranslator;

/// <summary>
/// A card with a title. Those that hold what is rarely needed can be closed, and then say in a few words how it is
/// set, so that a page stays short enough to be taken in at a glance.
/// </summary>
public sealed class Fold : ContentControl
{
    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(nameof(Title), typeof(string), typeof(Fold), new PropertyMetadata(""));
    public static readonly DependencyProperty SummaryProperty = DependencyProperty.Register(nameof(Summary), typeof(string), typeof(Fold), new PropertyMetadata(""));
    public static readonly DependencyProperty FoldsProperty = DependencyProperty.Register(nameof(Folds), typeof(bool), typeof(Fold), new PropertyMetadata(false));
    public static readonly DependencyProperty IsOpenProperty = DependencyProperty.Register(nameof(IsOpen), typeof(bool), typeof(Fold),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (sender, _) => ((Fold)sender).Toggled?.Invoke()));

    /// <summary>Raised when it was opened or closed.</summary>
    public event Action? Toggled;

    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    /// <summary>How it is set, seen while it is closed.</summary>
    public string Summary
    {
        get => (string)GetValue(SummaryProperty);
        set => SetValue(SummaryProperty, value);
    }

    /// <summary>Whether it can be closed at all.</summary>
    public bool Folds
    {
        get => (bool)GetValue(FoldsProperty);
        set => SetValue(FoldsProperty, value);
    }

    public bool IsOpen
    {
        get => (bool)GetValue(IsOpenProperty);
        set => SetValue(IsOpenProperty, value);
    }
}

/// <summary>Puts the first of two at the left end and the second at the right, or below it when both do not fit in a line.</summary>
public sealed class BothEnds : Panel
{
    private const double Between = 12;

    protected override Size MeasureOverride(Size available)
    {
        var (first, second) = (InternalChildren[0], InternalChildren[1]);
        first.Measure(available);
        second.Measure(available);
        var (one, two) = (first.DesiredSize, second.DesiredSize);
        return FitsInLine(available.Width)
            ? new Size(one.Width + (two.Width > 0 ? Between + two.Width : 0), Math.Max(one.Height, two.Height))
            : new Size(Math.Max(one.Width, two.Width), one.Height + two.Height);
    }

    protected override Size ArrangeOverride(Size final)
    {
        var (first, second) = (InternalChildren[0], InternalChildren[1]);
        if (FitsInLine(final.Width))
        {
            first.Arrange(new Rect(0, 0, first.DesiredSize.Width, final.Height));
            second.Arrange(new Rect(final.Width - second.DesiredSize.Width, 0, second.DesiredSize.Width, final.Height));
        }
        else
        {
            first.Arrange(new Rect(0, 0, final.Width, first.DesiredSize.Height));
            second.Arrange(new Rect(0, first.DesiredSize.Height, final.Width, second.DesiredSize.Height));
        }
        return final;
    }

    private bool FitsInLine(double width)
    {
        var (one, two) = (InternalChildren[0].DesiredSize.Width, InternalChildren[1].DesiredSize.Width);
        return two == 0 || one + Between + two <= width;
    }
}
