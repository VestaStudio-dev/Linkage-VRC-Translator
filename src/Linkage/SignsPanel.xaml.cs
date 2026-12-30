using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace VrcTranslator;

/// <summary>Shows what is written in the game next to its translation.</summary>
public partial class SignsPanel : UserControl
{
    private static readonly TimeSpan TimeToRead = TimeSpan.FromSeconds(20);

    private readonly Wording _wording;
    private long _shownAt;

    public static readonly DependencyProperty CopyHintProperty =
        DependencyProperty.Register(nameof(CopyHint), typeof(string), typeof(SignsPanel));

    /// <summary>Tooltip on each sign, kept in the player's language because Wording cannot reach inside a template.</summary>
    public string CopyHint
    {
        get => (string)GetValue(CopyHintProperty);
        private set => SetValue(CopyHintProperty, value);
    }

    /// <summary>Called when the player closes the panel.</summary>
    public Action? Closed { get; set; }

    public SignsPanel()
    {
        InitializeComponent();
        _wording = new Wording(this);
        CopyHint = T("点一下复制");
        SizeChanged += (_, _) => ShowCat();
    }

    /// <summary>Writes everything again after the player has chosen another language for the window.</summary>
    public void ShowLanguage()
    {
        _wording.Show();
        CopyHint = T("点一下复制");
    }

    /// <param name="status">What is still going on, or empty when finished.</param>
    /// <param name="advice">Which language to add to Windows.</param>
    public void Show(string status, IReadOnlyList<Sign> signs, string? advice = null) => Fill(status, "", signs, advice);

    public void ShowProblem(string message, string? advice) => Fill("", message, [], advice);

    private Action? _agreed;
    private bool _downloading;

    /// <summary>Whether there is a question or a download instead of signs.</summary>
    public bool IsAsking => AskPanel.Visibility == Visibility.Visible;

    /// <summary>Asks before something is downloaded.</summary>
    public void Ask(string question, string yes, Action agreed)
    {
        Fill("", question, [], null);
        (_agreed, AskButton.Content) = (agreed, yes);
        Cat.State = FaceState.Reading;
        AskPanel.Visibility = AskButtons.Visibility = Visibility.Visible;
        AskProgress.Visibility = Visibility.Collapsed;
    }

    /// <param name="done">From 0 to 1.</param>
    public void ShowDownload(double done)
    {
        if (!_downloading)
        {
            Fill("", T("正在下载认字的模型…"), [], null);
            Cat.State = FaceState.Reading;
            AskButtons.Visibility = Visibility.Collapsed;
            AskPanel.Visibility = AskProgress.Visibility = Visibility.Visible;
            _downloading = true;
        }
        AskProgress.Value = done;
        StatusText.Text = $"{done * 100:0}%";
    }

    private void Agree(object sender, RoutedEventArgs e) => _agreed?.Invoke();

    private void Fill(string status, string problem, IReadOnlyList<Sign> signs, string? advice)
    {
        (StatusText.Text, ProblemText.Text, AdviceText.Text) = (status, problem, advice);
        _downloading = false;
        AskPanel.Visibility = Visibility.Collapsed;
        ProblemText.Visibility = Shown(problem.Length > 0);
        // Without any language there is no other problem, and it says the same.
        AdvicePanel.Visibility = Shown(advice != null);
        AdviceText.Visibility = Shown(advice != problem);
        List.ItemsSource = signs;
        Cat.State = problem.Length > 0 ? FaceState.Worried : FaceState.Reading;
        ShowCat();
        if (Visibility != Visibility.Visible) Scroll.ScrollToTop();
        Visibility = Visibility.Visible;
        _shownAt = Stopwatch.GetTimestamp();
    }

    /// <summary>Keeps the player company while there is nothing to read, if there is room.</summary>
    private void ShowCat() => Cat.Visibility = Shown(List.Items.Count == 0 && ActualHeight >= 320);

    /// <summary>Gives the place back to the conversation when it goes on and there was time to read.</summary>
    public void MakeRoom()
    {
        // Closing would stop the download.
        if (!_downloading && Stopwatch.GetElapsedTime(_shownAt) > TimeToRead) Close();
    }

    private void Close(object sender, RoutedEventArgs e) => Close();

    public void Close()
    {
        Visibility = Visibility.Collapsed;
        Closed?.Invoke();
    }

    private void CopySign(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: Sign { Translation.Length: > 0 } sign } sheet) Copying.Copy(sheet, sign.Translation);
    }

    private void OpenLanguageSettings(object sender, RoutedEventArgs e) => SettingsPage.OpenLanguageSettings();

    private static Visibility Shown(bool shown) => shown ? Visibility.Visible : Visibility.Collapsed;
}
