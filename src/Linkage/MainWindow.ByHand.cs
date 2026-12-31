using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;

namespace VrcTranslator;

/// <summary>
/// The way out when the program cannot download a model itself, for example because a security program or a game
/// booster holds it up: a browser gets the file, and it is picked up from there.
/// </summary>
public partial class MainWindow
{
    /// <summary>Without any progress for this long, nobody should have to wait for the error to see another way.</summary>
    private readonly DispatcherTimer _stuck = new() { Interval = TimeSpan.FromSeconds(20) };
    private readonly DispatcherTimer _lookout = new() { Interval = TimeSpan.FromSeconds(2) };
    /// <summary>By name and time, because a browser may put a better one in its place.</summary>
    private readonly HashSet<(string Path, DateTime Changed)> _wrongFiles = [];
    private Action<string> _openPage = address => Process.Start(new ProcessStartInfo(address) { UseShellExecute = true });
    /// <summary>Set when the window is tried out, so that it does not look into the real folder.</summary>
    private string? _downloads = null;
    private bool _taking;

    private void PrepareByHand()
    {
        _stuck.Tick += (_, _) => OfferByHand();
        _lookout.Tick += async (_, _) =>
        {
            if (SetupPage.Visibility != Visibility.Visible) _lookout.Stop();
            else if (!_taking && FileToFetch() is { } file && DownloadsFolder() is { } folder &&
                     ModelFiles.FindDownloaded(file, folder, found => _wrongFiles.Contains((found.FullName, found.LastWriteTimeUtc))) is { } found) await TakeAsync(found);
        };
    }

    private ModelFile? FileToFetch()
    {
        var package = _setupModel != null ? _setupModel.Package(_config) : ModelFiles.For(_config.From);
        return package == null ? null : new ModelFiles(_config.Speech.ModelDir).NextMissing(package);
    }

    private void HideByHand()
    {
        _stuck.Stop();
        _lookout.Stop();
        ByHand.Visibility = ByHandCard.Visibility = Visibility.Collapsed;
        BrowserButton.Visibility = Visibility.Visible;
    }

    private void OfferByHand()
    {
        _stuck.Stop();
        if (FileToFetch() == null) return;
        ByHand.Visibility = Visibility.Visible;
        Arrange();
        ByHand.BringIntoView();
    }

    private void FetchByHand(object sender, RoutedEventArgs e)
    {
        if (FileToFetch() is not { } file) return;
        try
        {
            // Hugging Face shows small text files otherwise.
            _openPage(file.Sources[0].Contains("/resolve/main/") ? file.Sources[0] + "?download=true" : file.Sources[0]);
        }
        catch (Exception error) when (error is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            // Without a browser the address still helps.
            Clipboard.SetText(file.Sources[0]);
        }
        BrowserButton.Visibility = Visibility.Collapsed;
        ByHandCard.Visibility = Visibility.Visible;
        ByHandText.Text = T("浏览器下好以后，这里会自动装上。没反应的话，把文件拖进这个窗口。");
        _lookout.Start();
    }

    private async void PickFetched(object sender, RoutedEventArgs e)
    {
        if (FileToFetch() is not { } file) return;
        var dialog = new OpenFileDialog { Filter = $"{file.Name}|*{Path.GetExtension(file.Path)}", InitialDirectory = DownloadsFolder() ?? "" };
        if (dialog.ShowDialog(this) == true) await TakeAsync(dialog.FileName);
    }

    private void DragFetched(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) && FileToFetch() != null ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private async void DropFetched(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files) await TakeAsync(files[0]);
    }

    private async Task TakeAsync(string path)
    {
        if (_taking || FileToFetch() is not { } file) return;
        _taking = true;
        var model = _setupModel;
        ByHand.Visibility = ByHandCard.Visibility = Visibility.Visible;
        BrowserButton.Visibility = Visibility.Collapsed;
        ByHandText.Text = T("正在检查文件…");
        PickButton.IsEnabled = false;
        string? problem = null;
        var looked = (path, default(DateTime));
        try
        {
            looked = (path, File.GetLastWriteTimeUtc(path));
            if (!await new ModelFiles(_config.Speech.ModelDir).TakeAsync(file, path, CancellationToken.None))
            {
                _wrongFiles.Add(looked);
                problem = T($"这不是要找的文件，或者没下完整。要的是 {file.Name}，{file.Size / 1e6:0} MB。");
            }
        }
        catch (Exception error) when (error is UserFacingException or IOException or UnauthorizedAccessException)
        {
            problem = error.Message;
            // Only while the browser still holds it, trying again helps. A full disk would be filled over and over.
            if (!IsHeld(path)) _wrongFiles.Add(looked);
        }
        _taking = false;
        PickButton.IsEnabled = true;
        if (problem != null)
        {
            ByHandText.Text = problem;
            return;
        }
        // Whoever has gone back meanwhile keeps the file, and is not taken anywhere.
        if (SetupPage.Visibility != Visibility.Visible || _setupModel != model) return;
        _download?.Cancel();
        _download = null;
        if (FileToFetch() != null)
        {
            // The large model has several files. The rest can come either way.
            _stuck.Stop();
            SetupButton.Content = T("继续下载");
            SetupButton.IsEnabled = true;
            SetupProgress.Visibility = Visibility.Collapsed;
            ShowMeanwhile();
            BrowserButton.Visibility = Visibility.Visible;
            ByHandText.Text = T("这个装好了，还有别的文件要下载。");
            return;
        }
        FinishSetup(model);
    }

    private static bool IsHeld(string path)
    {
        try
        {
            using var _ = File.OpenRead(path);
            return false;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    private string? DownloadsFolder()
    {
        if (_downloads != null) return _downloads;
        var id = new Guid("374DE290-123F-4565-9164-39C4925E467B");
        return SHGetKnownFolderPath(in id, 0, IntPtr.Zero, out var path) == 0 && Directory.Exists(path) ? path : null;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHGetKnownFolderPath(in Guid id, uint flags, IntPtr token, out string path);
}
