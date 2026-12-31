using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Threading;

namespace VrcTranslator;

/// <summary>The card about a newer version, and the way from there to the new one.</summary>
public partial class MainWindow
{
    /// <summary>Not right at the start, which has enough to do.</summary>
    private readonly DispatcherTimer _updateCheck = new() { Interval = TimeSpan.FromSeconds(8) };
    private Update? _update;
    private CancellationTokenSource? _updateFetch;
    private int _updatePercent;
    private bool _updateReady;
    private string? _updateProblem;
    private bool _showsUpdate;

    /// <summary>Replaced when the window is tried out, so that nothing real is asked or installed.</summary>
    private HttpMessageHandler? _updateSite = null;
    private string _programFolder = AppContext.BaseDirectory;
    private Action<ProcessStartInfo> _startSetup = setup => Process.Start(setup)?.Dispose();

    private static Version OwnVersion => typeof(MainWindow).Assembly.GetName().Version!;

    private static string UpdateFolder => Path.GetFullPath("update");

    /// <summary>Whether something would be interrupted if the program closed now.</summary>
    private bool IsInUse => _mine != null || _overhearing || MainPage.Visibility != Visibility.Visible || Signs.Visibility == Visibility.Visible
        || Settings.IsDownloadingModel || TypeInput.Text.Length > 0;

    private void ConnectUpdates()
    {
        _updateCheck.Tick += async (_, _) =>
        {
            // Many leave the program open for days.
            _updateCheck.Interval = TimeSpan.FromHours(12);
            if (_updateFetch != null) return;
            await Task.Run(() => Updates.CleanUp(UpdateFolder, OwnVersion));
            if (!_config.Interface.LookForUpdates) return;
            try
            {
                await LookForUpdateAsync();
            }
            catch (UserFacingException)
            {
                // The player has not asked, so there is nothing to say.
                _updateCheck.Interval = TimeSpan.FromHours(1);
            }
        };
        Loaded += (_, _) => _updateCheck.Start();
        Closed += (_, _) => _updateCheck.Stop();
        Settings.LookForUpdate = async () =>
        {
            var found = await LookForUpdateAsync();
            // Whoever asks wants to see it again.
            if (found?.Name == _config.Interface.SkippedVersion) _config.Interface.SkippedVersion = "";
            ShowUpdate();
            return found;
        };
        Settings.UpdateChosen += () => StartUpdate();
    }

    private async Task<Update?> LookForUpdateAsync()
    {
        var found = await Task.Run(() => Updates.FindAsync(OwnVersion, CancellationToken.None, _updateSite));
        if (_updateFetch != null || found == _update) return found;
        (_update, _updateReady, _updateProblem) = (found, false, null);
        ShowUpdate();
        return found;
    }

    private void ShowUpdate()
    {
        _showsUpdate = _update != null && (_updateFetch != null || _updateReady || _updateProblem != null || _update.Name != _config.Interface.SkippedVersion);
        if (_showsUpdate)
        {
            var (loading, installs) = (_updateFetch != null, Updates.CanInstall(_programFolder));
            UpdateTitle.Text = loading ? T($"正在下载新版本… {_updatePercent}%")
                : _updateProblem != null ? T("更新没有成功")
                : _updateReady ? T("新版本下好了") : T($"有新版本 {_update!.Name}");
            UpdateText.Text = loading ? "" : _updateProblem ?? (_updateReady ? T("点一下，翻译器会关掉，更新好再自己打开。") : "");
            UpdateText.Visibility = UpdateText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            UpdateBar.Value = _updatePercent / 100.0;
            UpdateBar.Visibility = loading ? Visibility.Visible : Visibility.Collapsed;
            UpdateButton.Content = loading ? T("先停下") : _updateProblem != null ? T("再试一次") : _updateReady ? T("重启更新")
                : installs ? T($"更新（{_update!.Megabytes} MB）") : T("去下载");
            UpdatePageText.Text = _updateProblem != null ? T("改用浏览器下载") : T("更新了什么？");
            UpdatePageButton.Visibility = loading || _updateReady || !installs ? Visibility.Collapsed : Visibility.Visible;
            UpdateClose.Visibility = loading ? Visibility.Collapsed : Visibility.Visible;
        }
        Arrange();
    }

    private void UseUpdate(object sender, RoutedEventArgs e)
    {
        if (_updateFetch != null) _updateFetch.Cancel();
        else StartUpdate(atOnce: _updateReady);
    }

    /// <param name="atOnce">The player has just agreed to be interrupted.</param>
    private async void StartUpdate(bool atOnce = false)
    {
        if (_update is not { } update || _updateFetch != null || _closing) return;
        if (!Updates.CanInstall(_programFolder))
        {
            _openPage(Product.NewestPage);
            return;
        }
        string? setup = null;
        (_updateProblem, _updateReady, _updatePercent) = (null, false, 0);
        using (var fetch = _updateFetch = new CancellationTokenSource())
        {
            ShowUpdate();
            try
            {
                setup = await Task.Run(() => Updates.FetchAsync(update, UpdateFolder, ShowProgress, fetch.Token, _updateSite));
            }
            catch (OperationCanceledException)
            {
                // What is there already is kept for the next time.
            }
            catch (Exception error) when (error is UserFacingException or IOException or UnauthorizedAccessException)
            {
                _updateProblem = error.Message;
            }
            _updateFetch = null;
        }
        if (_closing) return;
        _updateReady = setup != null;
        if (setup != null && (atOnce || !IsInUse)) Install(setup);
        else ShowUpdate();

        void ShowProgress(long bytes)
        {
            var percent = (int)(100 * bytes / update.Size);
            if (Interlocked.Exchange(ref _updatePercent, percent) != percent) Dispatcher.BeginInvoke(ShowUpdate, DispatcherPriority.Background);
        }
    }

    private void Install(string setup)
    {
        try
        {
            _startSetup(Updates.Installation(setup, _programFolder));
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            (_updateReady, _updateProblem) = (false, T("安装程序打不开，可能被杀毒软件拦住了。"));
            ShowUpdate();
            return;
        }
        Close();
    }

    private void OpenUpdatePage(object sender, RoutedEventArgs e) => _openPage(Product.NewestPage);

    private void SkipUpdate(object sender, RoutedEventArgs e)
    {
        (_updateReady, _updateProblem) = (false, null);
        _config.Interface.SkippedVersion = _update?.Name ?? "";
        Save();
        ShowUpdate();
    }
}
