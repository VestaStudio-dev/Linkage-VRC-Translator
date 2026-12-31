using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace VrcTranslator;

/// <summary>
/// What online translating has cost today, how much may be used for each sentence, and where to stop. The same on the
/// main page and in the settings.
/// </summary>
public partial class UsagePanel : UserControl
{
    private readonly Wording _wording;
    private AppConfig? _config;
    private bool _filling;

    /// <summary>The player has chosen something else, which is in the settings already but not in their file.</summary>
    public event Action? Changed;

    public UsagePanel()
    {
        InitializeComponent();
        _wording = new Wording(this);
        FillModes();
    }

    public void ShowLanguage()
    {
        _wording.Show();
        FillModes();
        if (_config != null) Show(_config);
    }

    private void FillModes()
    {
        ModeList.Children.Clear();
        foreach (var plan in UsagePlan.All)
        {
            var button = new RadioButton { Content = T(plan.Name), Tag = plan.Mode };
            AutomationProperties.SetHelpText(button, T(plan.About));
            button.Click += (_, _) =>
            {
                if (_config == null || _config.Translation.Usage == plan.Mode) return;
                _config.Translation.Usage = plan.Mode;
                Show(_config);
                Changed?.Invoke();
            };
            ModeList.Children.Add(button);
        }
    }

    /// <summary>Everything as it is now.</summary>
    public void Show(AppConfig config)
    {
        _config = config;
        var translation = config.Translation;
        var plan = UsagePlan.Of(translation);
        ModeTitle.Visibility = ModeList.Visibility = ModeText.Visibility = UsagePlan.HasModes(translation) ? Visibility.Visible : Visibility.Collapsed;
        foreach (RadioButton button in ModeList.Children) button.IsChecked = (UsageMode)button.Tag == plan.Mode;
        var (service, price) = (Service.Find(translation.BaseUrl), Prices.Of(translation.BaseUrl, translation.Model));
        ModeText.Text = T(plan.About) + (price is { IsFree: false, IsGuess: false } known ? known.InWords(plan.Mode) : "");

        var inYuan = UsageView.InYuan(translation);
        _filling = true;
        var limits = UsageView.Limits.Select(limit => (limit.Dollars, Text: limit.Dollars == 0 ? T("不设上限") : UsageView.Money(inYuan ? limit.Yuan : limit.Dollars, inYuan))).ToList();
        // Written into the file by hand, or by the player's AI.
        if (limits.All(limit => Math.Abs(limit.Dollars - translation.DailyLimit) >= 0.001))
            limits.Add((translation.DailyLimit, UsageView.Money(UsageView.LimitIn(translation.DailyLimit, inYuan), inYuan)));
        LimitBox.ItemsSource = limits.Select(limit => new Choice(limit.Dollars.ToString("R"), limit.Text)).ToList();
        LimitBox.SelectedIndex = limits.FindIndex(limit => Math.Abs(limit.Dollars - translation.DailyLimit) < 0.001);
        _filling = false;
        var monthly = UsageView.LimitIn(translation.DailyLimit, inYuan) * 30;
        LimitText.Text = translation.DailyLimit <= 0
            ? T("一直翻，不会停。记得时不时看一眼花了多少。")
            : T($"到了就停，明天自动继续。一个月最多大约 {UsageView.Money(monthly, inYuan)}。");

        // Nothing to stop where nothing costs money, or where nobody knows whether it does.
        LimitPanel.Visibility = price is null or { IsFree: true } ? Visibility.Collapsed : Visibility.Visible;
        SiteButton.Visibility = LimitPanel.Visibility == Visibility.Visible && service is { LimitPage.Length: > 0 } ? Visibility.Visible : Visibility.Collapsed;
        NoteText.Text = price switch
        {
            _ when service is { IsOpen: true } => T("不花钱，也不用 key。B 站没有说一天最多能用多少次。"),
            null => T("这个服务的价格不清楚，没法算钱，也设不了上限。"),
            { IsFree: true } => T("这个模型不用钱。用得太多时，服务会让你等一会儿。"),
            { IsGuess: true } => T("这个模型的价格还不清楚，先按偏贵的算。真正的账单以官网为准。"),
            _ when service is { GivesSomeFree: true } => T("按官网的价格估算。如果你用的是免费额度，其实没有花钱。"),
            _ => T("按官网的价格估算，真正的账单以官网为准。"),
        } + T("只记次数和钱，不记你说了什么。");
        ShowToday();
    }

    /// <summary>Only what changes with every sentence.</summary>
    public void ShowToday()
    {
        if (_config == null || UsageMeter.Shared is not { } meter || UsageView.Of(_config.Translation, meter) is not { } view)
        {
            TodayText.Text = T("今天还没用过");
            (Bar.Visibility, DetailText.Visibility, MoreButton.Visibility) = (Visibility.Collapsed, Visibility.Collapsed, Visibility.Collapsed);
            return;
        }
        TodayText.Text = view.IsOver ? T("今天到上限了，先停在这里") : view.Text;
        Bar.Value = view.Part ?? 0;
        Bar.Visibility = view.Part == null ? Visibility.Collapsed : Visibility.Visible;

        var (today, month, inYuan) = (meter.Today, meter.Month, UsageView.InYuan(_config.Translation));
        var parts = new List<string>();
        if (view.IsOver) parts.Add(view.Text + "\n");
        parts.Add(today.ForOthers > 0
            ? T($"今天一共问了 {today.Requests} 次，其中 {today.ForOthers} 次是翻译别人说的话。")
            : T($"今天一共用了 {today.Requests} 次。"));
        if (month.Money(inYuan) > 0) parts.Add(T($"最近 30 天约 {UsageView.Money(month.Money(inYuan), inYuan)}。"));
        DetailText.Text = string.Concat(parts);
        DetailText.Visibility = today.Requests > 0 ? Visibility.Visible : Visibility.Collapsed;

        MoreButton.Content = MoreWords(_config.Translation);
        MoreButton.Visibility = view.IsOver ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>What the button says that allows the limit once more.</summary>
    public static string MoreWords(TranslationConfig config)
    {
        var inYuan = UsageView.InYuan(config);
        return T($"今天再加 {UsageView.Money(UsageView.LimitIn(config.DailyLimit, inYuan), inYuan)}");
    }

    private void AllowMore(object sender, RoutedEventArgs e)
    {
        UsageMeter.Shared?.AllowMore();
        ShowToday();
    }

    private void ChangeLimit(object sender, SelectionChangedEventArgs e)
    {
        if (_filling || _config == null || LimitBox.SelectedItem is not Choice choice) return;
        _config.Translation.DailyLimit = double.Parse(choice.Value);
        Show(_config);
        Changed?.Invoke();
    }

    private void OpenLimitPage(object sender, RoutedEventArgs e)
    {
        if (_config != null && Service.Find(_config.Translation.BaseUrl) is { LimitPage.Length: > 0 } service)
            Process.Start(new ProcessStartInfo(service.LimitPage) { UseShellExecute = true });
    }
}
