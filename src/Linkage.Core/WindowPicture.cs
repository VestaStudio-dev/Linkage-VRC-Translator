using System.Diagnostics;
using System.Runtime.InteropServices;

namespace VrcTranslator;

/// <summary>
/// Takes one picture of a window, also of a game and also while other windows cover it. Uses Windows.Graphics.Capture:
/// the picture comes from Windows itself, so the game is neither asked nor made to wait, unlike with PrintWindow, and
/// nothing else on the screen is seen, unlike with desktop duplication.
/// </summary>
public static unsafe class WindowPicture
{
    private static readonly Guid ItemInterop = new("3628e81b-3cac-4c60-b7f4-23ce0e0c3356");
    private static readonly Guid Item = new("79c3f95b-31f7-4ec2-a464-632ef5d30760");
    private static readonly Guid PoolStatics = new("589b103f-6bbc-5df5-a991-02e28b3b66d5");
    private static readonly Guid SessionWithCursor = new("2c39ae40-7d2e-5044-804e-8b6799d4cf9e");
    private static readonly Guid SessionWithBorder = new("f2cdd966-22ae-5ea1-9596-3a289344c3be");
    private static readonly Guid RuntimeDevice = new("a37624ab-8d5f-4650-9d3e-9eae3d9bc670");
    private static readonly Guid DxgiDevice = new("54ec77fa-1377-44e6-8c32-88fd5f44c84c");
    private static readonly Guid SurfaceAccess = new("a9b3d012-3df2-4ee3-b8d1-8695f457d3c1");
    private static readonly Guid Texture = new("6f15aaf2-d208-4e89-9ab4-489535d34f9c");
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(2);

    // Positions of the functions in Windows.Graphics.winmd, windows.graphics.capture.interop.h and d3d11.h.
    private const int CreateForWindow = 3, ItemSize = 7, CreateFreeThreaded = 6, NextFrame = 7, CreateSession = 10, StartCapture = 6;
    private const int FrameSurface = 6, SetOption = 7, GetInterface = 3;
    private const int CreateTexture2D = 5, GetDescription = 10, Map = 14, Unmap = 15, CopyRegion = 46;
    private const int BlueGreenRedAlpha = 87;

    /// <summary>The first window of a program, or zero when it is not running.</summary>
    public static IntPtr Find(string program)
    {
        var found = Process.GetProcessesByName(program);
        try
        {
            return found.Select(process => process.MainWindowHandle).FirstOrDefault(window => window != IntPtr.Zero);
        }
        finally
        {
            foreach (var process in found) process.Dispose();
        }
    }

    /// <summary>A minimized window has no picture.</summary>
    public static bool IsMinimized(IntPtr window) => IsIconic(window);

    /// <summary>The window currently receiving input, or zero when none is.</summary>
    public static IntPtr Foreground() => GetForegroundWindow();

    /// <summary>Where the inside of a window sits on the desktop, in physical pixels, or null when hidden or minimized.</summary>
    public static PixelRect? ClientRect(IntPtr window)
    {
        if (window == IntPtr.Zero || !IsWindowVisible(window) || IsIconic(window)) return null;
        const int perMonitor = -4;
        var before = SetThreadDpiAwarenessContext(perMonitor);
        try
        {
            if (!GetClientRect(window, out var size)) return null;
            var corner = default(Point);
            if (!ClientToScreen(window, ref corner)) return null;
            var rect = new PixelRect(corner.X, corner.Y, size.Right - size.Left, size.Bottom - size.Top);
            return rect.IsEmpty ? null : rect;
        }
        finally
        {
            SetThreadDpiAwarenessContext(before);
        }
    }

    /// <summary>Work area of the primary monitor, in physical pixels.</summary>
    public static PixelRect PrimaryScreen()
    {
        const int perMonitor = -4, defaultToPrimary = 1;
        var before = SetThreadDpiAwarenessContext(perMonitor);
        try
        {
            var monitor = MonitorFromPoint(default, defaultToPrimary);
            var info = new MonitorInfo { Size = sizeof(MonitorInfo) };
            if (monitor == IntPtr.Zero || !GetMonitorInfoW(monitor, ref info)) return PixelRect.Empty;
            var work = info.Work;
            return new PixelRect(work.Left, work.Top, work.Right - work.Left, work.Bottom - work.Top);
        }
        finally
        {
            SetThreadDpiAwarenessContext(before);
        }
    }

    /// <summary>Scaling factor (such as 1.0 or 1.5) of the monitor holding <paramref name="rect"/>.</summary>
    public static double MonitorDpiScale(PixelRect rect)
    {
        if (rect.IsEmpty) return 1.0;
        const int perMonitor = -4, defaultToNearest = 2, effectiveDpi = 0;
        var before = SetThreadDpiAwarenessContext(perMonitor);
        try
        {
            var bounds = new Rectangle { Left = rect.Left, Top = rect.Top, Right = rect.Right, Bottom = rect.Bottom };
            var monitor = MonitorFromRect(ref bounds, defaultToNearest);
            if (monitor != IntPtr.Zero && GetDpiForMonitor(monitor, effectiveDpi, out _, out var dpiY) == 0 && dpiY > 0)
                return dpiY / 96.0;
            return 1.0;
        }
        finally
        {
            SetThreadDpiAwarenessContext(before);
        }
    }

    /// <summary>Current mouse cursor position on the desktop in physical pixels.</summary>
    public static (int X, int Y)? CursorPosition()
    {
        const int perMonitor = -4;
        var before = SetThreadDpiAwarenessContext(perMonitor);
        try
        {
            return GetCursorPos(out var point) ? (point.X, point.Y) : null;
        }
        finally
        {
            SetThreadDpiAwarenessContext(before);
        }
    }

    /// <summary>Places a top-most overlay window at an exact physical-pixel rectangle across monitors.</summary>
    public static void PlaceOverlay(IntPtr window, PixelRect rect)
    {
        if (window == IntPtr.Zero || rect.IsEmpty) return;
        const int perMonitor = -4;
        const uint noActivate = 0x0010, noOwnerZOrder = 0x0200;
        var before = SetThreadDpiAwarenessContext(perMonitor);
        try
        {
            SetWindowPos(window, new IntPtr(-1), rect.Left, rect.Top, rect.Width, rect.Height, noActivate | noOwnerZOrder);
        }
        finally
        {
            SetThreadDpiAwarenessContext(before);
        }
    }

    /// <summary>Whether <paramref name="foreground"/> belongs to VRChat or to this program's own window.</summary>
    public static bool IsGameOrAppForeground(IntPtr foreground, IntPtr gameWindow, IntPtr appWindow, IntPtr overlayWindow)
    {
        if (foreground == IntPtr.Zero || foreground == overlayWindow) return false;
        if (gameWindow != IntPtr.Zero && foreground == gameWindow) return true;
        if (appWindow != IntPtr.Zero && foreground == appWindow) return true;
        GetWindowThreadProcessId(foreground, out var fgPid);
        if (fgPid == 0) return false;
        if (appWindow != IntPtr.Zero && GetWindowThreadProcessId(appWindow, out var appPid) != 0 && fgPid == appPid) return true;
        if (gameWindow != IntPtr.Zero && GetWindowThreadProcessId(gameWindow, out var gamePid) != 0 && fgPid == gamePid) return true;
        return false;
    }

    /// <summary>Takes a picture of what is inside the window, without its frame and title.</summary>
    public static Picture Take(IntPtr window, CancellationToken cancel = default)
    {
        IntPtr created, context;
        const int software = 5, supportBlueFirst = 0x20, version = 7;
        RawObject.Check(D3D11CreateDevice(default, software, default, supportBlueFirst, default, 0, version, &created, null, &context));
        using var device = new RawObject(created);
        using var draw = new RawObject(context);
        using var dxgi = device.As(DxgiDevice);
        RawObject.Check(CreateDirect3D11DeviceFromDXGIDevice(dxgi.Pointer, out var wrapped));
        using var inspectable = new RawObject(wrapped);
        using var runtimeDevice = inspectable.As(RuntimeDevice);

        using var items = RawObject.Class("Windows.Graphics.Capture.GraphicsCaptureItem", ItemInterop);
        IntPtr captured;
        fixed (Guid* id = &Item)
            RawObject.Check(((delegate* unmanaged<IntPtr, IntPtr, Guid*, void*, int>)items[CreateForWindow])(items.Pointer, window, id, &captured));
        using var item = new RawObject(captured);

        using var pools = RawObject.Class("Windows.Graphics.Capture.Direct3D11CaptureFramePool", PoolStatics);
        IntPtr made;
        RawObject.Check(((delegate* unmanaged<IntPtr, IntPtr, int, int, long, void*, int>)pools[CreateFreeThreaded])(
            pools.Pointer, runtimeDevice.Pointer, BlueGreenRedAlpha, 1, item.GetValue<long>(ItemSize), &made));
        using var pool = new RawObject(made);
        using var session = pool.Get(CreateSession, item);
        try
        {
            TurnOff(session, SessionWithCursor);
            // Older versions of Windows show a yellow border around the window for a moment.
            TurnOff(session, SessionWithBorder);
            RawObject.Check(((delegate* unmanaged<IntPtr, int>)session[StartCapture])(session.Pointer));
            using var frame = WaitForFrame(pool, cancel);
            try
            {
                // The next pictures are of no use, so stop before working on this one.
                session.Close();
                using var surface = frame.Get(FrameSurface);
                using var access = surface.As(SurfaceAccess);
                IntPtr inside;
                fixed (Guid* id = &Texture)
                    RawObject.Check(((delegate* unmanaged<IntPtr, Guid*, void*, int>)access[GetInterface])(access.Pointer, id, &inside));
                using var texture = new RawObject(inside);
                return Read(device, draw, texture, Inside(window));
            }
            finally
            {
                frame.Close();
            }
        }
        finally
        {
            session.Close();
            pool.Close();
        }
    }

    private static void TurnOff(RawObject session, in Guid part)
    {
        if (!session.TryAs(part, out var options)) return;
        using (options) ((delegate* unmanaged<IntPtr, byte, int>)options[SetOption])(options.Pointer, 0);
    }

    private static RawObject WaitForFrame(RawObject pool, CancellationToken cancel)
    {
        for (var started = Stopwatch.GetTimestamp(); Stopwatch.GetElapsedTime(started) < Limit; Thread.Sleep(2))
        {
            cancel.ThrowIfCancellationRequested();
            var frame = pool.Get(NextFrame);
            if (!frame.IsNull) return frame;
        }
        throw new TimeoutException();
    }

    /// <summary>Where the inside of a window is, measured from the corner of its picture.</summary>
    private static (int X, int Y, int Width, int Height) Inside(IntPtr window)
    {
        // Without this Windows would answer in units that depend on the scaling of the screen.
        const int perMonitor = -4, frameBounds = 9;
        var before = SetThreadDpiAwarenessContext(perMonitor);
        try
        {
            GetClientRect(window, out var size);
            var corner = default(Point);
            ClientToScreen(window, ref corner);
            RawObject.Check(DwmGetWindowAttribute(window, frameBounds, out var frame, sizeof(Rectangle)));
            return (corner.X - frame.Left, corner.Y - frame.Top, size.Right, size.Bottom);
        }
        finally
        {
            SetThreadDpiAwarenessContext(before);
        }
    }

    private static Picture Read(RawObject device, RawObject draw, RawObject texture, (int X, int Y, int Width, int Height) inside)
    {
        TextureDescription description;
        ((delegate* unmanaged<IntPtr, TextureDescription*, void>)texture[GetDescription])(texture.Pointer, &description);
        var (x, y) = (Math.Clamp(inside.X, 0, description.Width - 1), Math.Clamp(inside.Y, 0, description.Height - 1));
        var (width, height) = (Math.Min(inside.Width, description.Width - x), Math.Min(inside.Height, description.Height - y));
        if (width <= 0 || height <= 0) throw new TimeoutException();

        const int readable = 3, canRead = 0x20000, read = 1;
        var copyAs = new TextureDescription { Width = width, Height = height, Levels = 1, Count = 1, Format = BlueGreenRedAlpha, Samples = 1, Usage = readable, Access = canRead };
        IntPtr created;
        RawObject.Check(((delegate* unmanaged<IntPtr, TextureDescription*, void*, void*, int>)device[CreateTexture2D])(device.Pointer, &copyAs, null, &created));
        using var copy = new RawObject(created);
        var part = new Part { Left = x, Top = y, Right = x + width, Bottom = y + height, Back = 1 };
        ((delegate* unmanaged<IntPtr, IntPtr, int, int, int, int, IntPtr, int, Part*, void>)draw[CopyRegion])(draw.Pointer, copy.Pointer, 0, 0, 0, 0, texture.Pointer, 0, &part);

        Mapped mapped;
        RawObject.Check(((delegate* unmanaged<IntPtr, IntPtr, int, int, int, Mapped*, int>)draw[Map])(draw.Pointer, copy.Pointer, 0, read, 0, &mapped));
        try
        {
            var pixels = new byte[width * height];
            for (var row = 0; row < height; row++) ToGray(mapped.Pixels + row * (long)mapped.RowLength, pixels.AsSpan(row * width, width));
            return new Picture(pixels, width, height);
        }
        finally
        {
            ((delegate* unmanaged<IntPtr, IntPtr, int, void>)draw[Unmap])(draw.Pointer, copy.Pointer, 0);
        }
    }

    private static void ToGray(byte* colors, Span<byte> gray)
    {
        for (var i = 0; i < gray.Length; i++, colors += 4) gray[i] = (byte)((colors[0] * 29 + colors[1] * 150 + colors[2] * 77) >> 8);
    }

    [StructLayout(LayoutKind.Sequential)] private struct Point { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct Rectangle { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct MonitorInfo { public int Size; public Rectangle Monitor, Work; public uint Flags; }
    [StructLayout(LayoutKind.Sequential)] private struct Part { public int Left, Top, Front, Right, Bottom, Back; }
    [StructLayout(LayoutKind.Sequential)] private struct Mapped { public byte* Pixels; public int RowLength, LayerLength; }
    [StructLayout(LayoutKind.Sequential)] private struct TextureDescription { public int Width, Height, Levels, Count, Format, Samples, Quality, Usage, Binding, Access, Other; }

    [DllImport("d3d11.dll")] private static extern int D3D11CreateDevice(IntPtr adapter, int type, IntPtr software, int flags, IntPtr levels, int count, int version, void* device, void* level, void* context);
    [DllImport("d3d11.dll")] private static extern int CreateDirect3D11DeviceFromDXGIDevice(IntPtr dxgi, out IntPtr device);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out Rectangle value, int size);
    [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(IntPtr monitor, int dpiType, out uint dpiX, out uint dpiY);
    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr window, out Rectangle size);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr window, ref Point point);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(Point point, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromRect(ref Rectangle rect, uint flags);
    [DllImport("user32.dll")] private static extern bool GetMonitorInfoW(IntPtr monitor, ref MonitorInfo info);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out Point point);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr insertAfter, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
}
