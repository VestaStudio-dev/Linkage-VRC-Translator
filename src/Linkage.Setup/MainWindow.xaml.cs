using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;

namespace VrcTranslator.Setup;

/// <summary>Location of uninstall.exe to remove right after the process exits.</summary>
public sealed class SelfDeleteInfo(string exePath, string installDir)
{
    public string ExePath { get; } = exePath;
    public string InstallDir { get; } = installDir;
}

public partial class MainWindow : Window
{
    private enum Stage { Ready, ConfirmClose, Working, Done, Error }

    private static readonly Regex KoreanWordJoin = new(@"(?<=[\w\)\}’'])(?=[가-힣])", RegexOptions.Compiled);

    private readonly SetupArgs _args;
    private readonly string _currentExe;
    private readonly bool _isInstall;
    private readonly string _targetDir;
    private readonly bool _isUpdate;
    private readonly bool _canOfferDataDelete;

    private Stage _stage = Stage.Ready;
    private bool _canCancelWork;
    private bool _canRetry;
    private bool _deletedData;
    private bool _desktopChoice = true;
    private bool _deleteDataChoice;
    private string? _dataSizeText;
    private CancellationTokenSource? _workCancel;

    public int ExitCode { get; private set; } = ExitCodes.Cancelled;
    public SelfDeleteInfo? PendingSelfDelete { get; private set; }

    public MainWindow(SetupArgs args, string currentExe, string rawTargetDir, bool isInstall, SetupException? initialError)
    {
        (_args, _currentExe, _isInstall) = (args, currentExe, isInstall);
        InitializeComponent();

        // Keep the window inside the work area even at 200% DPI scaling on a 1080p screen.
        Width = Math.Min(Width, Math.Max(MinWidth, SystemParameters.WorkArea.Width - 20));
        Height = Math.Min(Height, Math.Max(MinHeight, SystemParameters.WorkArea.Height - 20));

        Title = InstallPaths.ProductName;
        AutomationProperties.SetName(Progress, SetupTexts.T("安装进度"));
        Announce(NoticeText);
        SizeChanged += (_, _) => Arrange();
        Loaded += (_, _) =>
        {
            Arrange();
            PrimaryButton.Focus();
        };
        Closing += OnWindowClosing;

        var startError = initialError;
        var normalized = "";
        if (startError == null)
        {
            try
            {
                normalized = InstallPaths.NormalizeTargetDir(rawTargetDir);
            }
            catch (SetupException e)
            {
                startError = e;
            }
        }
        _targetDir = normalized;
        _isUpdate = _isInstall && startError == null && Installer.IsAlreadyInstalled(_targetDir);
        _canOfferDataDelete = !_isInstall && startError == null && _args.AllowsTouchingDataFolder &&
            InstallPaths.IsDefaultInstallDir(_targetDir) &&
            Directory.Exists(InstallPaths.DefaultDataDir);

        if (startError != null)
        {
            ShowError(startError.Message, startError.ExitCode, startError.CanRetry);
            return;
        }

        if (!_isInstall && !File.Exists(Path.Combine(_targetDir, InstallPaths.InstalledFilesName)))
        {
            ShowError(SetupTexts.T("这个文件夹里找不到安装记录，没法自动卸载。"), ExitCodes.NotInstalled, canRetry: false);
            return;
        }

        if (_args.FromProgram && _isInstall)
        {
            // The icons that are there stay as they are.
            _desktopChoice = false;
            ShowWorking(SetupTexts.T("正在关闭翻译器…"), fraction: null, canCancel: false);
            Loaded += async (_, _) => await StartOrAskCloseAsync(closeApproved: true);
            return;
        }
        ShowReady();
        if (_canOfferDataDelete) _ = LoadDataSizeAsync();
    }

    private void Arrange()
    {
        // The question about the settings and models needs the room.
        CatPicture.Height = OptionCard.Visibility == Visibility.Visible && OptionHint.Visibility == Visibility.Visible ? 72 : ActualHeight >= 500 ? 160 : ActualHeight >= 380 ? 110 : 72;
        Body.Margin = ActualWidth < 380 ? new Thickness(16) : new Thickness(24);
    }

    private void ShowReady()
    {
        _stage = Stage.Ready;
        NoticeBox.Visibility = Visibility.Collapsed;
        Progress.Visibility = Visibility.Collapsed;
        PrimaryButton.Visibility = Visibility.Visible;

        if (_isInstall)
        {
            SetText(TitleText, _isUpdate ? SetupTexts.T("更新 Linkage VRC Translator") : SetupTexts.T("安装 Linkage VRC Translator"));
            SetText(SubtitleText, _isUpdate
                ? SetupTexts.T("你的设置和 API key 都原样留着。")
                : SetupTexts.T("装在你的账户里，不用管理员权限。"));
            OptionCard.Visibility = _args.NoShortcuts ? Visibility.Collapsed : Visibility.Visible;
            PrivacyText.Visibility = Visibility.Visible;
            SetText(PrivacyText, SetupTexts.T("你的声音留在电脑里。变成的文字只发给你选的翻译；打开时还会问 GitHub 有没有新版本，在设置里能关掉。"));
            OptionBox.IsChecked = _desktopChoice;
            SetText(OptionText, SetupTexts.T("在桌面放一个图标"));
            OptionHint.Visibility = Visibility.Collapsed;
            PrimaryButton.Content = KeepKorean(SetupTexts.T(_isUpdate ? "开始更新" : "开始安装"));
            SecondaryButton.Visibility = Visibility.Collapsed;
        }
        else
        {
            SetText(TitleText, SetupTexts.T("卸载 Linkage VRC Translator"));
            SetText(SubtitleText, SetupTexts.T("只会删掉当初装进去的文件，你自己放的文件会留着。"));
            OptionCard.Visibility = _canOfferDataDelete ? Visibility.Visible : Visibility.Collapsed;
            OptionBox.IsChecked = _deleteDataChoice;
            if (_canOfferDataDelete)
            {
                SetText(OptionText, SetupTexts.T("同时删掉设置、API key、聊天记录和已下载的模型（{0}）", _dataSizeText ?? SetupTexts.T("正在计算大小…")));
                SetText(OptionHint, SetupTexts.T("不勾选就会留着，以后重装还能接着用。"));
                OptionHint.Visibility = Visibility.Visible;
                Arrange();
            }
            PrimaryButton.Content = KeepKorean(SetupTexts.T("开始卸载"));
            SecondaryButton.Content = KeepKorean(SetupTexts.T("取消"));
            SecondaryButton.Visibility = Visibility.Visible;
        }
        PrimaryButton.Focus();
    }

    private async Task LoadDataSizeAsync()
    {
        var bytes = await Task.Run(() => InstallPaths.CalculateDirectorySize(InstallPaths.DefaultDataDir));
        _dataSizeText = SetupTexts.FormatSize(bytes);
        if (_stage != Stage.Ready || !_canOfferDataDelete) return;
        SetText(OptionText, SetupTexts.T("同时删掉设置、API key、聊天记录和已下载的模型（{0}）", _dataSizeText));
    }

    private void ShowConfirmClose()
    {
        _stage = Stage.ConfirmClose;
        NoticeBox.Visibility = Visibility.Collapsed;
        OptionCard.Visibility = PrivacyText.Visibility = Visibility.Collapsed;
        Progress.Visibility = Visibility.Collapsed;

        SetText(TitleText, SetupTexts.T("翻译器正在运行"));
        SetText(SubtitleText, SetupTexts.T("要先关掉它才能继续。现在帮你关掉吗？"));
        PrimaryButton.Visibility = Visibility.Visible;
        PrimaryButton.Content = KeepKorean(SetupTexts.T("关掉并继续"));
        SecondaryButton.IsEnabled = true;
        SecondaryButton.Content = KeepKorean(SetupTexts.T("取消"));
        SecondaryButton.Visibility = Visibility.Visible;
        PrimaryButton.Focus();
    }

    private void ShowWorking(string status, double? fraction, bool canCancel)
    {
        _stage = Stage.Working;
        _canCancelWork = canCancel;
        NoticeBox.Visibility = Visibility.Collapsed;
        OptionCard.Visibility = PrivacyText.Visibility = Visibility.Collapsed;
        Progress.Visibility = Visibility.Visible;
        Progress.IsIndeterminate = !fraction.HasValue;
        if (fraction.HasValue) Progress.Value = Math.Max(0, Math.Min(1, fraction.Value));

        SetText(TitleText, SetupTexts.T(_isInstall ? (_isUpdate ? "正在更新…" : "正在安装…") : "正在卸载…"));
        SetText(SubtitleText, status);
        PrimaryButton.Visibility = Visibility.Collapsed;
        SecondaryButton.Content = KeepKorean(SetupTexts.T("取消"));
        SecondaryButton.Visibility = canCancel ? Visibility.Visible : Visibility.Collapsed;
        SecondaryButton.IsEnabled = canCancel;
    }

    private void ShowDone()
    {
        _stage = Stage.Done;
        ExitCode = ExitCodes.Success;
        NoticeBox.Visibility = Visibility.Collapsed;
        OptionCard.Visibility = PrivacyText.Visibility = Visibility.Collapsed;
        Progress.Visibility = Visibility.Collapsed;
        PrimaryButton.Visibility = Visibility.Visible;

        if (_isInstall)
        {
            SetText(TitleText, SetupTexts.T(_isUpdate ? "更新好了" : "装好了"));
            SetText(SubtitleText, SetupTexts.T(_isUpdate ? "你的设置和 API key 都原样留着。" : "在开始菜单里也能找到它。"));
            PrimaryButton.Content = KeepKorean(SetupTexts.T("打开"));
            SecondaryButton.Content = KeepKorean(SetupTexts.T("关闭"));
            SecondaryButton.Visibility = Visibility.Visible;
            SecondaryButton.IsEnabled = true;
        }
        else
        {
            SetText(TitleText, SetupTexts.T("已经卸载了"));
            var dataRemains = !_deletedData && _canOfferDataDelete && Directory.Exists(InstallPaths.DefaultDataDir);
            SetText(SubtitleText, SetupTexts.T(_deletedData
                ? "设置和模型也一起删掉了。"
                : dataRemains
                    ? "设置和模型还留在 %LOCALAPPDATA%\\VrcTranslator。"
                    : "随时欢迎回来玩。"));
            PrimaryButton.Content = KeepKorean(SetupTexts.T("关闭"));
            SecondaryButton.Visibility = Visibility.Collapsed;
        }
        PrimaryButton.Focus();
        if (_args.FromProgram && _isInstall) LaunchTranslator();
    }

    private void ShowError(string message, int exitCode, bool canRetry)
    {
        _stage = Stage.Error;
        _canRetry = canRetry;
        ExitCode = exitCode;
        OptionCard.Visibility = PrivacyText.Visibility = Visibility.Collapsed;
        Progress.Visibility = Visibility.Collapsed;
        NoticeBox.Visibility = Visibility.Visible;
        SetText(NoticeText, message);

        SetText(TitleText, SetupTexts.T(_isInstall ? (_isUpdate ? "更新 Linkage VRC Translator" : "安装 Linkage VRC Translator") : "卸载 Linkage VRC Translator"));
        SetText(SubtitleText, "");
        PrimaryButton.Visibility = Visibility.Visible;
        PrimaryButton.Content = KeepKorean(SetupTexts.T(canRetry ? "重试" : "关闭"));
        SecondaryButton.Content = KeepKorean(SetupTexts.T("关闭"));
        SecondaryButton.Visibility = canRetry ? Visibility.Visible : Visibility.Collapsed;
        SecondaryButton.IsEnabled = true;
        PrimaryButton.Focus();
    }

    private async void OnPrimaryClick(object sender, RoutedEventArgs e)
    {
        switch (_stage)
        {
            case Stage.Ready:
                if (_isInstall) _desktopChoice = OptionBox.IsChecked == true;
                else _deleteDataChoice = OptionBox.IsChecked == true;
                await StartOrAskCloseAsync(closeApproved: false);
                break;

            case Stage.ConfirmClose:
                await StartOrAskCloseAsync(closeApproved: true);
                break;

            case Stage.Done:
                if (_isInstall) LaunchTranslator();
                else Close();
                break;

            case Stage.Error:
                if (_canRetry) await StartOrAskCloseAsync(closeApproved: _args.FromProgram);
                else Close();
                break;
        }
    }

    private void OnSecondaryClick(object sender, RoutedEventArgs e)
    {
        if (_stage == Stage.Working)
        {
            if (_canCancelWork)
            {
                SecondaryButton.IsEnabled = false;
                _workCancel?.Cancel();
            }
            return;
        }
        if (_stage == Stage.ConfirmClose)
        {
            ShowReady();
            return;
        }
        Close();
    }

    private void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        if (_stage != Stage.Working) return;
        // Let a cancellable unpack clean up its staging folder; block closing during the final commit.
        e.Cancel = true;
        if (_canCancelWork)
        {
            SecondaryButton.IsEnabled = false;
            _workCancel?.Cancel();
        }
    }

    private async Task StartOrAskCloseAsync(bool closeApproved)
    {
        // Looking for running copies takes a moment, in which a second click must not start everything again.
        (_stage, _canCancelWork) = (Stage.Working, false);
        if (Directory.Exists(_targetDir))
        {
            var running = await Task.Run(() => ProcessGuard.FindInFolder(_targetDir));
            if (running.Count > 0)
            {
                if (!closeApproved)
                {
                    ShowConfirmClose();
                    return;
                }
                using var closeCts = _workCancel = new CancellationTokenSource();
                ShowWorking(SetupTexts.T("正在关闭翻译器…"), fraction: null, canCancel: true);
                bool closed;
                try
                {
                    closed = await ProcessGuard.ClosePolitelyAsync(_targetDir, ProcessGuard.CloseTimeout, closeCts.Token);
                }
                catch (OperationCanceledException)
                {
                    ShowError(SetupTexts.T(_isInstall ? "安装已经取消，原来的版本没有动。" : "卸载已经取消，程序还在。"), ExitCodes.Cancelled, canRetry: true);
                    return;
                }
                finally
                {
                    if (_workCancel == closeCts) _workCancel = null;
                }

                if (!closed)
                {
                    ShowError(SetupTexts.T("翻译器还没关掉，请先手动关掉它，再试一次。"), ExitCodes.StillRunning, canRetry: true);
                    return;
                }
            }
        }

        await RunWorkAsync();
    }

    private async Task RunWorkAsync()
    {
        using var cts = _workCancel = new CancellationTokenSource();
        var progress = new Progress<InstallProgress>(p => ShowWorking(p.Message, p.Fraction, p.CanCancel));
        ShowWorking(SetupTexts.T(_isInstall ? "正在核对安装包…" : "正在卸载…"), _isInstall ? 0 : null, canCancel: _isInstall);

        try
        {
            if (_isInstall)
            {
                await Installer.InstallAsync(new InstallOptions
                {
                    SetupExecutablePath = _currentExe,
                    TargetDir = _targetDir,
                    IsOwnFolder = InstallPaths.IsDefaultInstallDir(_targetDir),
                    DisplayName = InstallPaths.ProductName,
                    Version = InstallPaths.CurrentVersion,
                    CreateDesktopShortcut = _desktopChoice && !_args.NoShortcuts,
                    NoShortcuts = _args.NoShortcuts,
                    NoRegistry = _args.NoRegistry,
                    UnpackedDir = _args.UnpackedDir,
                }, progress, cts.Token);
            }
            else
            {
                var result = await Installer.UninstallAsync(new UninstallOptions
                {
                    InstallDir = _targetDir,
                    CurrentExecutablePath = _currentExe,
                    DataDir = InstallPaths.DefaultDataDir,
                    DeleteDataDir = _deleteDataChoice,
                    AllowsTouchingDataFolder = _canOfferDataDelete,
                    NoShortcuts = _args.NoShortcuts,
                    NoRegistry = _args.NoRegistry,
                    UnpackedDir = _args.UnpackedDir,
                }, progress, cts.Token);

                _deletedData = result.DeletedDataDir;
                if (result.SelfDeleteExecutable != null)
                    PendingSelfDelete = new SelfDeleteInfo(result.SelfDeleteExecutable, result.InstallDir);
            }

            ShowDone();
        }
        catch (OperationCanceledException)
        {
            ShowError(SetupTexts.T("安装已经取消，原来的版本没有动。"), ExitCodes.Cancelled, canRetry: true);
        }
        catch (SetupException e)
        {
            ShowError(e.Message, e.ExitCode, e.CanRetry);
        }
        catch (Exception e)
        {
            var msg = _isInstall
                ? SetupTexts.T("安装没有完成：{0}", e.Message)
                : SetupTexts.T("卸载没有完成：{0}", e.Message);
            ShowError(msg, ExitCodes.Failure, canRetry: true);
        }
        finally
        {
            if (_workCancel == cts) _workCancel = null;
        }
    }

    private void LaunchTranslator()
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = Path.Combine(_targetDir, InstallPaths.AppExeName),
                WorkingDirectory = _targetDir,
                UseShellExecute = true,
            });
            Close();
        }
        catch (Exception e)
        {
            NoticeBox.Visibility = Visibility.Visible;
            SetText(NoticeText, SetupTexts.T("没法打开翻译器：{0}", e.Message));
        }
    }

    private void SetText(TextBlock block, string text)
    {
        block.Text = KeepKorean(text);
        if (block == SubtitleText) block.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Prevents WPF from breaking lines inside Korean words, matching Wording.cs in the main window.</summary>
    private static string KeepKorean(string text) =>
        SetupTexts.Language == SetupTexts.Korean ? KoreanWordJoin.Replace(text, "\u2060") : text;

    private static void Announce(TextBlock text) =>
        DependencyPropertyDescriptor.FromProperty(TextBlock.TextProperty, typeof(TextBlock))
            .AddValueChanged(text, (_, _) => UIElementAutomationPeer.FromElement(text)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged));
}
