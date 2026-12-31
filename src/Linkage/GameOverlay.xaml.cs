using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace VrcTranslator;

/// <summary>Places its child vertically inside the subtitle band according to the 0..1 anchor fraction.</summary>
internal sealed class OverlayAnchorPanel : Panel
{
    public double AnchorY { get; set; } = 1.0;

    protected override Size MeasureOverride(Size available)
    {
        var needed = new Size();
        foreach (UIElement child in InternalChildren)
        {
            child.Measure(available);
            needed = new Size(Math.Max(needed.Width, child.DesiredSize.Width), Math.Max(needed.Height, child.DesiredSize.Height));
        }
        // A window that is not shown yet asks with endless room, which is no answer.
        return new Size(
            double.IsInfinity(available.Width) ? needed.Width : available.Width,
            double.IsInfinity(available.Height) ? needed.Height : available.Height);
    }

    protected override Size ArrangeOverride(Size final)
    {
        foreach (UIElement child in InternalChildren)
        {
            var height = Math.Min(final.Height, child.DesiredSize.Height);
            var top = Math.Clamp(AnchorY, 0.0, 1.0) * Math.Max(0, final.Height - height);
            child.Arrange(new Rect(0, top, final.Width, height));
        }
        return final;
    }
}

/// <summary>
/// Borderless transparent click-through subtitle window drawn over VRChat's desktop client area.
/// Switches temporarily into an interactive frame only while the player arranges its position.
/// </summary>
public partial class GameOverlay : Window
{
    private const int GwlExStyle = -20;
    private const int WmMouseActivate = 0x0021, MaNoActivate = 3;
    private const int WmNcHitTest = 0x0084, HtTransparent = -1;
    private const long WsExTransparent = 0x00000020L;
    private const long WsExToolWindow = 0x00000080L;
    private const long WsExLayered = 0x00080000L;
    private const long WsExNoActivate = 0x08000000L;

    private static readonly TimeSpan FadeDuration = TimeSpan.FromMilliseconds(150);

    private readonly AppConfig _config;
    private readonly Func<IntPtr> _appWindow;
    private readonly Func<bool> _vrOverlayConnected;
    private readonly OverlayBoard _board = new();
    private readonly Wording _wording;
    private readonly long _started = Stopwatch.GetTimestamp();
    private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromMilliseconds(500) };
    // A translation grows word by word; drawing it a few times a second is enough and leaves the processor to the game.
    private readonly DispatcherTimer _growing = new() { Interval = TimeSpan.FromMilliseconds(120) };

    private IntPtr _hwnd;
    private IntPtr _game;
    private long _gameFound = long.MinValue;
    private PixelRect _lastRect;
    private PixelRect _arrangeTarget;
    private int _arrangeHeightPx;
    private bool _arranging;
    private bool _hiding;
    private bool _closing;

    private bool _dragging;
    private OverlayEdge? _dragEdge;
    private (int X, int Y) _dragStartCursor;
    private OverlayPlacement _dragStartPlacement;

    /// <summary>Raised whenever the player moves, resizes or resets the overlay while arranging.</summary>
    public event Action? PlacementChanged;

    /// <summary>Raised when the player finishes arranging and clicks go through again.</summary>
    public event Action? ArrangeEnded;

    public bool IsArranging => _arranging;

    /// <summary>The window in front; a desktop nobody sees, as in a check, has none.</summary>
    internal Func<IntPtr> InFront { get; set; } = WindowPicture.Foreground;

    public GameOverlay(AppConfig config, Func<IntPtr> appWindow, Func<bool> vrOverlayConnected)
    {
        (_config, _appWindow, _vrOverlayConnected) = (config, appWindow, vrOverlayConnected);
        InitializeComponent();
        // Start off-screen until SetWindowPos places it in exact physical pixels.
        Left = -32000;
        Top = -32000;
        Width = 1;
        Height = 1;
        _wording = new Wording(this);
        _tick.Tick += (_, _) => Refresh();
        _growing.Tick += (_, _) => Refresh();
        SourceInitialized += OnSourceInitialized;
        PreviewKeyDown += OnArrangeKeyDown;
        // Alt+F4 while it is being moved only ends that. A closed window could never be shown again.
        Closing += (_, e) =>
        {
            if (_closing) return;
            e.Cancel = true;
            EndArrange();
        };
        PreviewMouseWheel += OnArrangeMouseWheel;
    }

    private TimeSpan Now => Stopwatch.GetElapsedTime(_started);

    public void ShowLanguage()
    {
        _wording.Show();
        if (_arranging) RenderArrange();
        else Refresh();
    }

    public void ShowLine(OverlayLine line)
    {
        if (_closing) return;
        _board.ShowLine(line, Now);
        if (_arranging) return;
        if (!line.InProgress) Refresh();
        else if (!_growing.IsEnabled) _growing.Start();
    }

    public void ShowSigns(IReadOnlyList<Sign> signs)
    {
        if (_closing) return;
        _board.ShowSigns(signs, Now);
        if (!_arranging) Refresh();
    }

    public void ShowPreview(TimeSpan duration)
    {
        if (_closing) return;
        if (_arranging) EndArrange();
        _board.ShowPreview(SampleLines(), Now, duration);
        Refresh();
    }

    public void RemoveOwn()
    {
        _board.RemoveOwn();
        if (!_arranging) Refresh();
    }

    /// <summary>Applies changed overlay settings immediately to live subtitles or the arrange frame.</summary>
    public void ApplySettings()
    {
        if (_closing) return;
        if (!_config.Overlay.Own) _board.RemoveOwn();
        if (!_config.Overlay.Enabled || _config.Chatbox.OnHeadset)
        {
            if (_arranging) EndArrange();
            else HideOverlay(fade: false);
            return;
        }
        if (_arranging) RenderArrange();
        else Refresh();
    }

    /// <summary>Enters interactive arrange mode over VRChat (or the primary screen when VRChat is not running).</summary>
    public void StartArrange()
    {
        if (_closing || !_config.Overlay.Enabled || _config.Chatbox.OnHeadset) return;
        var target = WindowPicture.ClientRect(Game()) ?? WindowPicture.PrimaryScreen();
        if (target.IsEmpty) return;

        _arranging = true;
        _arrangeTarget = target;
        _tick.Stop();
        CancelFade();
        SubtitleStage.Visibility = Visibility.Collapsed;
        ArrangeStage.Visibility = Visibility.Visible;

        ShowActivated = true;
        Focusable = true;
        if (!IsVisible) Show();
        ApplyClickThrough(clickThrough: false);
        RenderArrange();
        Activate();
        Focus();
    }

    /// <summary>Leaves interactive arrange mode and makes clicks pass through again.</summary>
    public void EndArrange()
    {
        if (!_arranging) return;
        _arranging = false;
        _dragging = false;
        Mouse.Capture(null);
        ArrangeStage.Visibility = Visibility.Collapsed;
        SubtitleStage.Visibility = Visibility.Visible;
        ApplyClickThrough(clickThrough: true);
        _lastRect = PixelRect.Empty;
        ArrangeEnded?.Invoke();
        Refresh();
    }

    public void CloseOverlay()
    {
        _closing = true;
        _tick.Stop();
        _growing.Stop();
        _arranging = false;
        _dragging = false;
        Close();
    }

    // ---- Refreshing and rendering ----

    /// <summary>Looking through all running programs takes a while, so not more often than twice a second.</summary>
    private IntPtr Game()
    {
        if (_gameFound != long.MinValue && Environment.TickCount64 - _gameFound < 450) return _game;
        _gameFound = Environment.TickCount64;
        return _game = WindowPicture.Find("VRChat");
    }

    private void Refresh()
    {
        _growing.Stop();
        if (_closing || _arranging) return;
        var now = Now;
        var hasContent = _board.HasContent(now);
        var isPreview = _board.IsPreviewAt(now);
        var game = Game();
        var minimized = game != IntPtr.Zero && WindowPicture.IsMinimized(game);
        var gameRect = game != IntPtr.Zero && !minimized ? WindowPicture.ClientRect(game) : null;
        var foreground = InFront();
        var gameOrApp = WindowPicture.IsGameOrAppForeground(foreground, game, _appWindow(), _hwnd);

        var state = new OverlayCondition(
            Enabled: _config.Overlay.Enabled,
            OnHeadset: _config.Chatbox.OnHeadset,
            VrOverlayConnected: _vrOverlayConnected(),
            HasContent: hasContent,
            GameFound: gameRect is { IsEmpty: false },
            GameMinimized: minimized,
            GameOrAppInForeground: gameOrApp,
            IsPreview: isPreview);

        var target = OverlayLayout.TargetRect(state, gameRect, isPreview ? WindowPicture.PrimaryScreen() : null);
        if (target is not { IsEmpty: false } bounds)
        {
            // Fade out only when subtitles naturally expired; hide at once if focus left VRChat.
            HideOverlay(fade: !hasContent && state.Enabled && !state.OnHeadset && state.GameOrAppInForeground);
            // Whoever comes back to the game in time still wants to read it.
            if (hasContent && state is { Enabled: true, OnHeadset: false, VrOverlayConnected: false }) _tick.Start();
            return;
        }

        var placement = OverlayLayout.PlacementOf(_config.Overlay);
        var rect = OverlayLayout.Rect(bounds, placement);
        RenderSubtitles(now, bounds, rect);
        ShowOverlay(rect);
    }

    private void RenderSubtitles(TimeSpan now, PixelRect target, PixelRect rect)
    {
        var look = OverlayLook.Of(_config.Overlay.Style);
        var dpi = WindowPicture.MonitorDpiScale(rect);
        var fontDip = OverlayLayout.FontSize(target.Height, _config.Overlay.Size) / dpi;
        var (align, textAlign) = AlignmentOf(_config.Overlay);
        var font = CurrentFont();

        SubtitleStage.AnchorY = _config.Overlay.Top;
        SubtitleStage.InvalidateArrange();
        ApplyBand(BandBox, look, fontDip);

        LineList.Children.Clear();
        foreach (var line in _board.VisibleLines(now))
            LineList.Children.Add(look.RenderLine(line, fontDip, _config.Overlay.Original, align, textAlign, font));
        if (_board.VisibleSigns(now) is { } signs)
            LineList.Children.Add(look.RenderSigns(signs, fontDip, align, textAlign, font));
    }

    private void RenderArrange()
    {
        if (!_arranging || _arrangeTarget.IsEmpty) return;
        var placement = OverlayLayout.PlacementOf(_config.Overlay);
        var initial = OverlayLayout.Rect(_arrangeTarget, placement);
        var dpi = WindowPicture.MonitorDpiScale(initial);
        var fontDip = OverlayLayout.FontSize(_arrangeTarget.Height, _config.Overlay.Size) / dpi;
        var look = OverlayLook.Of(_config.Overlay.Style);
        var (align, textAlign) = AlignmentOf(_config.Overlay);
        var font = CurrentFont();

        ApplyBand(ArrangeBandBox, look, fontDip);
        ArrangeList.Children.Clear();
        foreach (var sample in SampleLines())
            ArrangeList.Children.Add(look.RenderLine(sample, fontDip, _config.Overlay.Original, align, textAlign, font));

        var widthDip = Math.Max(1, initial.Width / dpi);
        ArrangeFrame.InvalidateMeasure();
        ArrangeFrame.Measure(new Size(widthDip, double.PositiveInfinity));
        var measuredHeightPx = Math.Max(OverlayLayout.MinHeightPx, (int)Math.Ceiling(ArrangeFrame.DesiredSize.Height * dpi) + 6);
        var rect = OverlayLayout.Rect(_arrangeTarget, placement, measuredHeightPx);
        _arrangeHeightPx = rect.Height;
        Place(rect);
    }

    private static void ApplyBand(Border band, OverlayLook look, double fontDip)
    {
        band.Background = look.BandBackground ?? Brushes.Transparent;
        if (look.BandBackground != null)
        {
            var padX = Math.Max(10, fontDip * 0.55);
            var padY = Math.Max(6, fontDip * 0.35);
            band.Padding = new Thickness(padX, padY, padX, padY);
            band.CornerRadius = new CornerRadius(Math.Min(look.CornerRadius, Math.Max(8, fontDip * 0.55)));
        }
        else
        {
            band.Padding = default;
            band.CornerRadius = default;
        }
    }

    private void ShowOverlay(PixelRect rect)
    {
        CancelFade();
        if (!IsVisible)
        {
            ShowActivated = false;
            Focusable = false;
            Root.Opacity = 0;
            Show();
            ApplyClickThrough(clickThrough: true);
            Place(rect);
            AnimateOpacity(0, 1);
        }
        else
        {
            if (_lastRect != rect) Place(rect);
            if (Root.Opacity < 0.99) AnimateOpacity(Root.Opacity, 1);
        }
        if (!_tick.IsEnabled) _tick.Start();
    }

    private void HideOverlay(bool fade)
    {
        _tick.Stop();
        if (!IsVisible) return;
        if (!fade)
        {
            CancelFade();
            Hide();
            _lastRect = PixelRect.Empty;
            return;
        }
        if (_hiding) return;
        _hiding = true;
        var animation = FadeAnimation(Root.Opacity, 0);
        animation.Completed += (_, _) =>
        {
            if (!_hiding) return;
            _hiding = false;
            Hide();
            Root.BeginAnimation(OpacityProperty, null);
            Root.Opacity = 1;
            _lastRect = PixelRect.Empty;
        };
        Root.BeginAnimation(OpacityProperty, animation);
    }

    private void CancelFade()
    {
        _hiding = false;
        Root.BeginAnimation(OpacityProperty, null);
        Root.Opacity = 1;
    }

    private void AnimateOpacity(double from, double to) =>
        Root.BeginAnimation(OpacityProperty, FadeAnimation(from, to));

    private static DoubleAnimation FadeAnimation(double from, double to)
    {
        var animation = new DoubleAnimation(from, to, FadeDuration);
        // Keep software rendering light.
        Timeline.SetDesiredFrameRate(animation, 30);
        return animation;
    }

    private void Place(PixelRect rect)
    {
        _lastRect = rect;
        if (_hwnd != IntPtr.Zero) WindowPicture.PlaceOverlay(_hwnd, rect);
    }

    // ---- Arranging by mouse and keyboard ----

    private void StartMove(object sender, MouseButtonEventArgs e)
    {
        if (!_arranging || e.OriginalSource is DependencyObject source && IsInsideButton(source)) return;
        BeginDrag((UIElement)sender, edge: null, e);
    }

    private void StartResize(object sender, MouseButtonEventArgs e)
    {
        if (!_arranging || sender is not FrameworkElement { Tag: string tag } element || !Enum.TryParse<OverlayEdge>(tag, out var edge)) return;
        BeginDrag(element, edge, e);
    }

    private void BeginDrag(UIElement handle, OverlayEdge? edge, MouseButtonEventArgs e)
    {
        if (WindowPicture.CursorPosition() is not { } cursor) return;
        _dragging = true;
        _dragEdge = edge;
        _dragStartCursor = cursor;
        _dragStartPlacement = OverlayLayout.PlacementOf(_config.Overlay);
        handle.CaptureMouse();
        e.Handled = true;
    }

    private void TrackDrag(object sender, MouseEventArgs e)
    {
        if (!_dragging || !_arranging || WindowPicture.CursorPosition() is not { } cursor) return;
        var (dx, dy) = (cursor.X - _dragStartCursor.X, cursor.Y - _dragStartCursor.Y);
        var next = _dragEdge is { } edge
            ? OverlayLayout.Resize(_arrangeTarget, _dragStartPlacement, edge, dx, dy, _arrangeHeightPx)
            : OverlayLayout.Move(_arrangeTarget, _dragStartPlacement, dx, dy, _arrangeHeightPx);
        var beforeAlign = OverlayLayout.AlignOf(_config.Overlay.Left, _config.Overlay.Width);
        StorePlacement(next);
        if (_dragEdge != null || OverlayLayout.AlignOf(next.Left, next.Width) != beforeAlign) RenderArrange();
        else Place(OverlayLayout.Rect(_arrangeTarget, next, _arrangeHeightPx));
        PlacementChanged?.Invoke();
    }

    private void EndDrag(object sender, MouseButtonEventArgs e)
    {
        if (!_dragging) return;
        _dragging = false;
        ((UIElement)sender).ReleaseMouseCapture();
        e.Handled = true;
    }

    private void CancelDrag(object sender, MouseEventArgs e) => _dragging = false;

    private void OnArrangeMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (!_arranging) return;
        _config.Overlay.Size = OverlayLayout.ScaleSize(_config.Overlay.Size, e.Delta > 0 ? 0.05 : -0.05);
        RenderArrange();
        PlacementChanged?.Invoke();
        e.Handled = true;
    }

    private void OnArrangeKeyDown(object sender, KeyEventArgs e)
    {
        if (!_arranging) return;
        if (e.Key == Key.Escape)
        {
            EndArrange();
            e.Handled = true;
            return;
        }
        var step = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 40 : 16;
        var (dx, dy) = e.Key switch
        {
            Key.Left => (-step, 0),
            Key.Right => (step, 0),
            Key.Up => (0, -step),
            Key.Down => (0, step),
            _ => (0, 0),
        };
        if (dx != 0 || dy != 0)
        {
            var beforeAlign = OverlayLayout.AlignOf(_config.Overlay.Left, _config.Overlay.Width);
            var next = OverlayLayout.Move(_arrangeTarget, OverlayLayout.PlacementOf(_config.Overlay), dx, dy, _arrangeHeightPx);
            StorePlacement(next);
            if (OverlayLayout.AlignOf(next.Left, next.Width) != beforeAlign) RenderArrange();
            else Place(OverlayLayout.Rect(_arrangeTarget, next, _arrangeHeightPx));
            PlacementChanged?.Invoke();
            e.Handled = true;
            return;
        }
        var scaleDelta = e.Key switch
        {
            Key.OemPlus or Key.Add => 0.05,
            Key.OemMinus or Key.Subtract => -0.05,
            _ => 0.0,
        };
        if (scaleDelta != 0)
        {
            _config.Overlay.Size = OverlayLayout.ScaleSize(_config.Overlay.Size, scaleDelta);
            RenderArrange();
            PlacementChanged?.Invoke();
            e.Handled = true;
        }
    }

    private void ResetPlacement(object sender, RoutedEventArgs e)
    {
        var (left, top, width) = OverlayLayout.Preset(OverlayPlace.Bottom);
        StorePlacement(new OverlayPlacement(left, top, width, OverlayLayout.MediumSize));
        RenderArrange();
        PlacementChanged?.Invoke();
    }

    private void FinishArrange(object sender, RoutedEventArgs e) => EndArrange();

    private void StorePlacement(OverlayPlacement placement) =>
        (_config.Overlay.Left, _config.Overlay.Top, _config.Overlay.Width, _config.Overlay.Size) =
            (placement.Left, placement.Top, placement.Width, placement.Size);

    // ---- Sample lines and helpers ----

    private IReadOnlyList<OverlayLine> SampleLines()
    {
        var secondOriginal = Texts.Language == Texts.English ? "Vamos a un mundo nuevo luego!" : "Let's check out a new world later!";
        return
        [
            new OverlayLine(OverlayBoard.PreviewKey(1), T("你的模型好可爱，哪里买的？"), Languages.Sample(_config.To), Speaker: 1),
            new OverlayLine(OverlayBoard.PreviewKey(2), T("等会儿一起去新地图玩吧！"), secondOriginal, Speaker: 2),
        ];
    }

    private static (HorizontalAlignment Align, TextAlignment Text) AlignmentOf(OverlayConfig overlay) =>
        OverlayLayout.AlignOf(overlay.Left, overlay.Width) switch
        {
            OverlayAlign.Left => (HorizontalAlignment.Left, TextAlignment.Left),
            OverlayAlign.Right => (HorizontalAlignment.Right, TextAlignment.Right),
            _ => (HorizontalAlignment.Center, TextAlignment.Center),
        };

    private static FontFamily CurrentFont() =>
        Application.Current?.TryFindResource("Face") as FontFamily ?? new FontFamily("Microsoft YaHei UI");

    private static bool IsInsideButton(DependencyObject? element)
    {
        while (element != null)
        {
            if (element is Button) return true;
            element = VisualTreeHelper.GetParent(element);
        }
        return false;
    }

    // ---- Win32 window styles ----

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        if (HwndSource.FromHwnd(_hwnd) is { } source)
        {
            source.CompositionTarget.RenderMode = RenderMode.SoftwareOnly;
            source.AddHook(WndProc);
        }
        ApplyClickThrough(clickThrough: !_arranging);
        if (!_lastRect.IsEmpty) WindowPicture.PlaceOverlay(_hwnd, _lastRect);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (!_arranging && msg == WmMouseActivate)
        {
            handled = true;
            return new IntPtr(MaNoActivate);
        }
        if (!_arranging && msg == WmNcHitTest)
        {
            handled = true;
            return new IntPtr(HtTransparent);
        }
        return IntPtr.Zero;
    }

    private void ApplyClickThrough(bool clickThrough)
    {
        Focusable = !clickThrough;
        ShowActivated = !clickThrough;
        if (_hwnd == IntPtr.Zero) return;
        var style = GetWindowLongPtr(_hwnd, GwlExStyle).ToInt64();
        style |= WsExToolWindow | WsExLayered;
        if (clickThrough) style |= WsExTransparent | WsExNoActivate;
        else style &= ~(WsExTransparent | WsExNoActivate);
        SetWindowLongPtr(_hwnd, GwlExStyle, new IntPtr(style));
        const uint flags = 0x0001 | 0x0002 | 0x0010 | 0x0020; // NOSIZE | NOMOVE | NOACTIVATE | FRAMECHANGED
        SetWindowPos(_hwnd, new IntPtr(-1), 0, 0, 0, 0, flags);
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr window, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr(IntPtr window, int index, IntPtr value);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr window, IntPtr insertAfter, int x, int y, int width, int height, uint flags);
}
