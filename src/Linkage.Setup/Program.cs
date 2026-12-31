using System;
using System.IO;
using System.Threading;
using System.Windows.Interop;
using System.Windows.Media;

namespace VrcTranslator.Setup;

/// <summary>
/// Entry point for VrcTranslator-Setup.exe and uninstall.exe.
/// Handles --pack, --announce and /S without starting WPF, so silent runs never create a window.
/// </summary>
public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        SetupTexts.UseWindowsLanguage();

        SetupArgs parsed;
        try
        {
            parsed = SetupArgs.Parse(args);
        }
        catch (SetupException e)
        {
            if (args.Length > 0 && args[0].StartsWith("--", StringComparison.Ordinal))
                Console.Error.WriteLine(e.Message);
            return e.ExitCode;
        }

        if (parsed.IsPackMode) return RunPack(parsed);

        var currentExe = InstallPaths.CurrentExecutablePath();
        BundleFooter? footer = null;
        SetupException? footerError = null;
        try
        {
            footer = Bundle.TryReadFooter(currentExe);
            // The uninstaller is tiny. A big file without its end is a download that broke off.
            if (footer == null && new FileInfo(currentExe).Length > Bundle.LargestStub)
                throw new SetupException(ExitCodes.BadPackage, SetupTexts.T("安装包好像损坏了，请重新下载一份。"));
        }
        catch (SetupException e)
        {
            footerError = e;
        }

        var isInstall = !parsed.ForceUninstall && (footer != null || footerError != null);
        var rawTarget = parsed.CustomDirectory ?? (isInstall ? InstallPaths.DefaultInstallDir : Path.GetDirectoryName(currentExe)!);

        if (parsed.Silent) return RunSilent(parsed, currentExe, rawTarget, isInstall, footerError);

        var app = new App();
        app.InitializeComponent();
        App.ApplyLanguage(SetupTexts.Language);
        // Leave the graphics card to VRChat or any game the player has open.
        RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;

        var window = new MainWindow(parsed, currentExe, rawTarget, isInstall, footerError);
        app.Run(window);

        if (window.PendingSelfDelete is { } pending)
            Installer.ScheduleSelfDelete(pending.ExePath, pending.InstallDir);

        return window.ExitCode;
    }

    private static int RunPack(SetupArgs args)
    {
        try
        {
            if (args.PackStub != null) Bundle.Pack(args.PackStub, args.PackZip!, args.PackOutput!);
            Bundle.Announce(args.PackOutput!, InstallPaths.CurrentVersion);
            return ExitCodes.Success;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine(e.Message);
            return ExitCodes.Failure;
        }
    }

    private static int RunSilent(SetupArgs args, string currentExe, string rawTarget, bool isInstall, SetupException? footerError)
    {
        try
        {
            if (isInstall && footerError != null) return footerError.ExitCode;
            var targetDir = InstallPaths.NormalizeTargetDir(rawTarget);

            if (Directory.Exists(targetDir) && ProcessGuard.FindInFolder(targetDir).Count > 0)
            {
                var closed = ProcessGuard.ClosePolitelyAsync(targetDir, ProcessGuard.CloseTimeout, CancellationToken.None)
                    .GetAwaiter().GetResult();
                if (!closed) return ExitCodes.StillRunning;
            }

            if (isInstall)
            {
                Installer.Install(new InstallOptions
                {
                    SetupExecutablePath = currentExe,
                    TargetDir = targetDir,
                    IsOwnFolder = InstallPaths.IsDefaultInstallDir(targetDir),
                    DisplayName = InstallPaths.ProductName,
                    Version = InstallPaths.CurrentVersion,
                    CreateDesktopShortcut = !args.NoShortcuts,
                    NoShortcuts = args.NoShortcuts,
                    NoRegistry = args.NoRegistry,
                    UnpackedDir = args.UnpackedDir,
                }, progress: null, CancellationToken.None);
                return ExitCodes.Success;
            }

            var result = Installer.Uninstall(new UninstallOptions
            {
                InstallDir = targetDir,
                CurrentExecutablePath = currentExe,
                DataDir = InstallPaths.DefaultDataDir,
                // Silent uninstall keeps the player's settings, keys and models.
                DeleteDataDir = false,
                AllowsTouchingDataFolder = false,
                NoShortcuts = args.NoShortcuts,
                NoRegistry = args.NoRegistry,
                UnpackedDir = args.UnpackedDir,
            }, progress: null, CancellationToken.None);

            if (result.SelfDeleteExecutable != null)
                Installer.ScheduleSelfDelete(result.SelfDeleteExecutable, result.InstallDir);

            return ExitCodes.Success;
        }
        catch (SetupException e)
        {
            return e.ExitCode;
        }
        catch
        {
            return ExitCodes.Failure;
        }
    }
}
