using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace VrcTranslator;

/// <summary>Lets the player copy a tailored question for their own chat AI and apply the setup block it returns.</summary>
public partial class AiHelpPage : UserControl
{
    private readonly Wording _wording;
    private AppConfig _config = new();
    private string? _problem;
    private bool _undecided;
    private Service? _trying;
    private SetupCode? _pending;

    // Replaceable so tests do not touch the real clipboard.
    private Func<string?> ReadClipboard = () => Clipboard.ContainsText() ? Clipboard.GetText() : null;
    private Action<string> WriteClipboard = Clipboard.SetText;

    /// <summary>Raised after the player applies the changes.</summary>
    public event Action<SetupCode>? Applied;

    /// <summary>Raised when the player leaves without applying.</summary>
    public event Action? Closed;

    public AiHelpPage()
    {
        InitializeComponent();
        Comfort.Announce(CopyResult);
        Comfort.Announce(PasteError);
        _wording = new Wording(this);
        SizeChanged += (_, _) => Arrange();
    }

    /// <summary>Writes everything again after the player has chosen another language for the window.</summary>
    public void ShowLanguage() => _wording.Show();

    /// <param name="undecided">Whether the player has not chosen a translation service yet.</param>
    /// <param name="trying">The service the player is getting a key for right now, which is not in the settings yet.</param>
    public void Open(AppConfig config, string? problem = null, bool undecided = false, Service? trying = null)
    {
        (_config, _problem, _undecided, _trying, _pending) = (config, problem, undecided, trying, null);
        CopyResult.Text = PasteError.Text = KeyHint.Text = NoChangesText.Text = "";
        CopyResult.Visibility = PasteError.Visibility = ResultPanel.Visibility = Visibility.Collapsed;
        ShowPicture();
        ShowApply(false);
        ChangesList.Children.Clear();
        IgnoredList.Children.Clear();
        Scroll.ScrollToTop();
    }

    private void CopyQuestion(object sender, RoutedEventArgs e)
    {
        try
        {
            WriteClipboard(AiHelp.Question(_config, Hardware.Detect(), _problem, _undecided, _trying));
            CopyResult.Text = T("复制好了");
        }
        catch (COMException)
        {
            CopyResult.Text = T("剪贴板现在打不开，再点一次试试。");
        }
        CopyResult.Visibility = Visibility.Visible;
    }

    private void PasteAnswer(object sender, RoutedEventArgs e)
    {
        string? text;
        try
        {
            text = ReadClipboard();
        }
        catch (COMException)
        {
            ShowError(T("剪贴板现在打不开，再点一次试试。"));
            return;
        }
        if (string.IsNullOrWhiteSpace(text))
        {
            ShowError(T("剪贴板里还没有文字，先复制 AI 给你的那段设置。"));
            return;
        }

        try
        {
            ShowResult(SetupCode.Read(text, _config, _undecided));
        }
        catch (UserFacingException error)
        {
            ShowError(error.Message);
        }
    }

    private void ShowError(string message)
    {
        _pending = null;
        PasteError.Text = message;
        PasteError.Visibility = Visibility.Visible;
        ResultPanel.Visibility = Visibility.Collapsed;
        ShowPicture();
        ShowApply(false);
    }

    private void ShowResult(SetupCode setup)
    {
        _pending = setup;
        PasteError.Visibility = Visibility.Collapsed;
        ChangesList.Children.Clear();
        IgnoredList.Children.Clear();

        var softInk = (Brush)FindResource("SoftInk");
        for (var i = 0; i < setup.Changes.Count; i++)
        {
            var change = setup.Changes[i];
            var values = new TextBlock { FontSize = 15, LineHeight = 22, Margin = new Thickness(0, 1, 0, 0) };
            values.Inlines.Add(new Run(change.After) { FontWeight = FontWeights.Bold });
            values.Inlines.Add(new Run($"  ← {change.Before}") { Foreground = softInk, FontSize = 13 });
            ChangesList.Children.Add(new StackPanel
            {
                Margin = new Thickness(0, i == 0 ? 0 : 10, 0, 0),
                Children =
                {
                    new TextBlock { Text = change.Name, FontSize = 13, Foreground = softInk },
                    values,
                },
            });
        }

        var hasChanges = setup.Changes.Count > 0;
        ChangesPanel.Visibility = Shown(hasChanges);
        KeyHint.Text = hasChanges && setup.NeedsKey != null ? T($"设置好之后，还需要填 {T(setup.NeedsKey.Name)} 的 API key。") : "";
        KeyHint.Visibility = Shown(KeyHint.Text.Length > 0);

        NoChangesText.Text = hasChanges ? ""
            : setup.NeedsKey != null ? T($"翻译服务已经是 {T(setup.NeedsKey.Name)} 了，只差它的 API key。")
            : setup.Ignored.Count > 0 ? T("没有可以用的设置。")
            : T("和现在的设置一样，不用改。");
        NoChangesText.Visibility = Shown(NoChangesText.Text.Length > 0);

        var hintStyle = (Style)FindResource("Hint");
        var ink = (Brush)FindResource("Ink");
        foreach (var reason in setup.Ignored)
            IgnoredList.Children.Add(new TextBlock
            {
                Text = reason,
                Style = hintStyle,
                Foreground = ink,
                Margin = new Thickness(0, 2, 0, 2),
            });
        IgnoredPanel.Visibility = Shown(setup.Ignored.Count > 0);
        ResultPanel.Visibility = Visibility.Visible;
        ShowPicture();
        ApplyButton.Content = hasChanges ? T("就这样设置") : T("去官网领 API key");
        ShowApply(hasChanges || setup.NeedsKey != null);
    }

    private void ShowApply(bool shown)
    {
        ApplyButton.Visibility = Shown(shown);
        Grid.SetColumnSpan(CancelButton, shown ? 1 : 2);
        CancelButton.HorizontalAlignment = shown ? HorizontalAlignment.Left : HorizontalAlignment.Center;
    }

    /// <summary>Keeps both buttons legible and leaves room for scrolling in a small window.</summary>
    private void Arrange()
    {
        var (narrow, low) = (ActualWidth > 0 && ActualWidth < 400, ActualHeight > 0 && ActualHeight < 460);
        var side = narrow ? 12 : 20;
        ActionBar.Margin = low ? new Thickness(side, 6, side, 8) : new Thickness(side, 10, side, 16);
        ApplyButton.MinHeight = low ? 44 : 56;
        ApplyButton.FontSize = narrow ? 15 : 18;
        ShowPicture();
        CancelButton.Padding = narrow ? new Thickness(12, 9, 12, 9) : new Thickness(16, 9, 16, 9);
    }

    /// <summary>Only for as long as there is no answer, which takes all the room.</summary>
    private void ShowPicture() => Scene.Arrange(this, SidePicture, TopPicture, Steps, ResultPanel.Visibility != Visibility.Visible && ActualHeight >= 560);

    private void ApplySetup(object sender, RoutedEventArgs e)
    {
        if (_pending is not { } setup) return;
        _pending = null;
        setup.Apply(_config);
        Applied?.Invoke(setup);
    }

    private void Cancel(object sender, RoutedEventArgs e)
    {
        _pending = null;
        Closed?.Invoke();
    }

    private static Visibility Shown(bool shown) => shown ? Visibility.Visible : Visibility.Collapsed;
}
