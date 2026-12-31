using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace VrcTranslator;

public partial class App : Application
{
    private Mutex? _onlyOne;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (TryGetCheckPath(e.Args, out var reportPath))
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            if (reportPath == null)
            {
                Shutdown(2);
                return;
            }
            _ = RunCheckAsync(reportPath);
            return;
        }

        AppFolder.Enter();
        // Two copies would both listen and write everything into the chatbox twice.
        var first = false;
        try
        {
            _onlyOne = new Mutex(true, "VrcTranslator.Window", out first);
        }
        catch (UnauthorizedAccessException)
        {
            // The other copy was started as an administrator.
        }
        // For what may be wrong with the settings, which say what the player wants to read.
        Wording.Use("");
        if (!first)
        {
            // Only reads, because they still belong to the other copy.
            Wording.Use(AppFolder.ReadConfig().Config.Interface.Language);
            if (!TakesOver())
            {
                Shutdown();
                return;
            }
        }
        // Loading them may write to the file, and the copy that has just ended may have saved something at the last moment.
        var (config, problem) = AppFolder.LoadConfig();
        Wording.Use(config.Interface.Language);

        UsageMeter.Shared = new UsageMeter(Path.Combine(Environment.CurrentDirectory, "usage.json"));
        Exit += (_, _) => UsageMeter.Shared.Save();

        // Leave the graphics card to the game. This window is simple enough to draw without it.
        RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
        Unattended.Enable();
        DispatcherUnhandledException += (_, error) =>
        {
            // Nobody can restart the program from inside a headset, so a display problem must not end it.
            error.Handled = MainWindow is MainWindow { IsLoaded: true } window;
            if (error.Handled) ((MainWindow)MainWindow).Problem(T($"界面出了点问题：{error.Exception.Message}"));
        };

        MainWindow = new MainWindow(config, problem);
        MainWindow.Show();
        ComeWhenCalled(MainWindow);
    }

    /// <summary>Brings the copy that is already open to the front, or waits for one that is just closing.</summary>
    /// <returns>True if this copy takes its place.</returns>
    private bool TakesOver()
    {
        for (var tries = 0; _onlyOne != null && tries < 40; tries++)
        {
            try
            {
                if (EventWaitHandle.TryOpenExisting(ShowName, out var show))
                {
                    using (show)
                    {
                        // Only the program the player has just started may put a window in front of the others.
                        AllowSetForegroundWindow(AnyProcess);
                        show.Set();
                    }
                    return false;
                }
                // It is closing, or was only started a moment ago as well.
                if (_onlyOne.WaitOne(200)) return true;
            }
            catch (AbandonedMutexException)
            {
                return true;
            }
            catch (UnauthorizedAccessException)
            {
                break;
            }
        }
        MessageBox.Show(T("翻译器已经打开了。"), Product.Name);
        return false;
    }

    /// <summary>Shows the window when the player starts the program again, for as long as there is a window.</summary>
    private static void ComeWhenCalled(Window window)
    {
        var show = new EventWaitHandle(false, EventResetMode.AutoReset, ShowName);
        var waiting = ThreadPool.RegisterWaitForSingleObject(show, (_, _) => window.Dispatcher.BeginInvoke(() =>
        {
            if (!window.IsVisible) return;
            if (window.WindowState == WindowState.Minimized) SystemCommands.RestoreWindow(window);
            window.Activate();
        }), null, Timeout.Infinite, executeOnlyOnce: false);
        window.IsVisibleChanged += (_, _) =>
        {
            if (window.IsVisible) return;
            waiting.Unregister(null);
            show.Dispose();
        };
    }

    private const string ShowName = "VrcTranslator.Show";
    private const int AnyProcess = -1;
    [DllImport("user32.dll")] private static extern bool AllowSetForegroundWindow(int process);

    /// <returns>True when started in check mode; <paramref name="path"/> is null when the output file is missing.</returns>
    private static bool TryGetCheckPath(string[] args, out string? path)
    {
        path = null;
        var index = Array.IndexOf(args, "--check");
        if (index < 0) return false;
        if (index + 1 < args.Length && !string.IsNullOrWhiteSpace(args[index + 1]) && !args[index + 1].StartsWith("--", StringComparison.Ordinal))
            path = args[index + 1];
        return true;
    }

    private async Task RunCheckAsync(string reportPath)
    {
        var code = 2;
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            code = await Task.Run(async () =>
            {
                Texts.Use("");
                var (config, problem) = AppFolder.ReadConfig();
                Texts.Use(config.Interface.Language);
                var results = await SelfCheck.RunAsync(config, microphones: null, problem, limit.Token);
                SelfCheck.WriteReport(reportPath, results);
                return SelfCheck.ExitCode(results);
            }, limit.Token).WaitAsync(limit.Token);
        }
        catch (Exception)
        {
            code = 2;
        }
        finally
        {
            Shutdown(code);
        }
    }
}
