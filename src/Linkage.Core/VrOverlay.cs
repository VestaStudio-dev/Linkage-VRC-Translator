using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace VrcTranslator;

public enum VrPlace { Off, Eyes, Wrist }

/// <summary>
/// Shows a picture inside VR through SteamVR, whatever game is running. Uses the library that comes with the
/// player's own SteamVR, connects when SteamVR starts and lets go when it closes.
/// </summary>
public sealed class VrOverlay(VrPlace place)
{
    private const string OverlayInterface = "IVROverlay_029", SystemInterface = "IVRSystem_026";
    private const int BackgroundApplication = 3, LeftHand = 1, QuitEvent = 700;
    private const uint Headset = 0, NoDevice = uint.MaxValue;

    /// <summary>One open session with SteamVR, replaced in tests.</summary>
    public interface IConnection : IDisposable
    {
        bool PollQuit();
        uint DeviceOf(int role);
        void Attach(uint device);
        void SetPicture(byte[] pixels, int width, int height);
        void Show();
        void Hide();
    }

    private sealed record Picture(byte[] Pixels, int Width, int Height, TimeSpan Stay, long At);

    private Picture? _next;
    private volatile bool _connected;

    /// <summary>Whether SteamVR is open and this overlay is currently connected to it.</summary>
    public bool IsConnected => _connected;

    /// <summary>How long a picture stays when no new one comes.</summary>
    public TimeSpan Stay { get; init; } = TimeSpan.FromSeconds(8);

    // Replaced in tests.
    public TimeSpan LookAgain { get; init; } = TimeSpan.FromSeconds(3);
    public TimeSpan Pace { get; init; } = TimeSpan.FromMilliseconds(100);
    public Func<int[]> RunningServers { get; init; } = FindServers;
    public Func<VrPlace, IConnection> Connect { get; init; } = chosen => new SteamVrConnection(chosen);

    /// <summary>Tells the player what is wrong, or null when it is working.</summary>
    public event Action<string?>? StatusChanged;

    /// <param name="pixels">Red, green, blue and opacity of each pixel, one byte each, from the top left.</param>
    /// <param name="stay">How long to show it, if not the usual time.</param>
    public void Show(byte[] pixels, int width, int height, TimeSpan? stay = null) =>
        Interlocked.Exchange(ref _next, new Picture(pixels, width, height, stay ?? Stay, Stopwatch.GetTimestamp()));

    public async Task RunAsync(CancellationToken cancel)
    {
        while (true)
        {
            try
            {
                var servers = RunningServers();
                if (servers.Length > 0) await ConnectAsync(servers, cancel);
                else StatusChanged?.Invoke(T("等 SteamVR 打开后，字幕就会出现。"));
            }
            catch (Exception e) when (!cancel.IsCancellationRequested)
            {
                StatusChanged?.Invoke(T($"VR 字幕暂时用不了，会自动重试：{e.Message}"));
            }
            await Task.Delay(LookAgain, cancel);
        }
    }

    private static int[] FindServers()
    {
        var found = Process.GetProcessesByName("vrserver");
        var ids = new int[found.Length];
        for (var i = 0; i < found.Length; i++)
        {
            ids[i] = found[i].Id;
            found[i].Dispose();
        }
        return ids;
    }

    private async Task ConnectAsync(int[] serverIds, CancellationToken cancel)
    {
        using var connection = Connect(place);
        _connected = true;
        try
        {
            var attachedTo = NoDevice;
            var visible = false;
            var uploaded = false;
            Picture? current = null;
            var checkedServer = Stopwatch.GetTimestamp();
            StatusChanged?.Invoke(null);

            while (!cancel.IsCancellationRequested)
            {
                if (Stopwatch.GetElapsedTime(checkedServer) >= LookAgain)
                {
                    checkedServer = Stopwatch.GetTimestamp();
                    // SteamVR can crash or be killed without sending a quit event.
                    if (!RunningServers().Any(serverIds.Contains)) return;
                }
                if (connection.PollQuit()) return;

                if (Interlocked.Exchange(ref _next, null) is { } picture) (current, uploaded) = (picture, false);
                if (current != null && Stopwatch.GetElapsedTime(current.At) > current.Stay) (current, uploaded) = (null, false);

                // The number of a controller changes when it is switched off and on.
                var device = place == VrPlace.Eyes ? Headset : connection.DeviceOf(LeftHand);
                if (device == NoDevice)
                {
                    attachedTo = NoDevice;
                    if (visible)
                    {
                        connection.Hide();
                        visible = false;
                    }
                }
                else
                {
                    if (device != attachedTo)
                    {
                        connection.Attach(device);
                        attachedTo = device;
                    }

                    if (current != null)
                    {
                        if (!uploaded)
                        {
                            connection.SetPicture(current.Pixels, current.Width, current.Height);
                            uploaded = true;
                        }
                        if (!visible)
                        {
                            connection.Show();
                            visible = true;
                        }
                    }
                    else if (visible)
                    {
                        connection.Hide();
                        visible = false;
                    }
                }
                await Task.Delay(Pace, cancel).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
        }
        finally
        {
            _connected = false;
        }
    }

    private static void Check(int error)
    {
        if (error != 0) throw new InvalidOperationException(T($"SteamVR 返回错误 {error}"));
    }

    /// <summary>Whether this PC has SteamVR. Only looks for the file, because asking SteamVR itself would start it.</summary>
    public static bool IsInstalled => SteamVr.FindLibrary() != null;

    /// <summary>Reads the folders of SteamVR from the text of openvrpaths.vrpath, ignoring broken entries.</summary>
    public static IReadOnlyList<string> ReadRuntimeFolders(string text)
    {
        try
        {
            using var paths = JsonDocument.Parse(text);
            if (paths.RootElement.ValueKind != JsonValueKind.Object ||
                !paths.RootElement.TryGetProperty("runtime", out var runtimes) ||
                runtimes.ValueKind != JsonValueKind.Array) return [];
            var folders = new List<string>();
            foreach (var runtime in runtimes.EnumerateArray())
                if (runtime.ValueKind == JsonValueKind.String && runtime.GetString() is { Length: > 0 } folder)
                    folders.Add(folder);
            return folders;
        }
        catch (JsonException)
        {
            return [];
        }
    }

    // ---- Where the picture hangs, in meters: x to the right, y up, z towards the player ----

    private static Matrix InFrontOfTheEyes => Matrix.Place(y: -0.42f, z: -1.3f, tilt: -18);
    private static Matrix OnTheWrist => Matrix.Place(y: 0.06f, z: 0.12f, tilt: -80);

    [StructLayout(LayoutKind.Sequential)]
    private struct Matrix
    {
        private float _xx, _xy, _xz, _x, _yx, _yy, _yz, _y, _zx, _zy, _zz, _z;

        /// <param name="tilt">Degrees around the horizontal axis; negative turns the picture upwards.</param>
        public static Matrix Place(float y, float z, float tilt)
        {
            var (sin, cos) = MathF.SinCos(tilt * MathF.PI / 180);
            return new Matrix { _xx = 1, _yy = cos, _yz = -sin, _y = y, _zy = sin, _zz = cos, _z = z };
        }
    }

    private sealed class SteamVrConnection : IConnection
    {
        private readonly VrPlace _place;
        private readonly SteamVr _steamVr;
        private readonly Overlay _overlay;
        private readonly HeadsetSystem _system;
        private readonly ulong _handle;

        public SteamVrConnection(VrPlace place)
        {
            _place = place;
            _steamVr = new SteamVr(BackgroundApplication);
            try
            {
                _overlay = new Overlay(_steamVr.GetInterface(OverlayInterface));
                _system = new HeadsetSystem(_steamVr.GetInterface(SystemInterface));
                Check(_overlay.Create("vrc-translator.subtitles", Product.Name, out _handle));
                Check(_overlay.SetWidth(_handle, place == VrPlace.Eyes ? 0.95f : 0.3f));
                Check(_overlay.SetSortOrder(_handle, 10));
            }
            catch
            {
                _steamVr.Dispose();
                throw;
            }
        }

        public bool PollQuit()
        {
            while (_system.PollEvent(out var happened))
            {
                if (happened != QuitEvent) continue;
                // SteamVR ends programs that hold on to it while it closes.
                _system.AcknowledgeQuit();
                return true;
            }
            return false;
        }

        public uint DeviceOf(int role) => _system.DeviceOf(role);

        public void Attach(uint device)
        {
            var position = _place == VrPlace.Eyes ? InFrontOfTheEyes : OnTheWrist;
            Check(_overlay.Attach(_handle, device, ref position));
        }

        public void SetPicture(byte[] pixels, int width, int height) =>
            Check(_overlay.SetPicture(_handle, pixels, (uint)width, (uint)height, 4));

        public void Show() => Check(_overlay.Show(_handle));
        public void Hide() => Check(_overlay.Hide(_handle));
        public void Dispose() => _steamVr.Dispose();
    }

    // ---- SteamVR's C interface, from openvr_capi.h: tables of functions in a fixed order ----

    private sealed class SteamVr : IDisposable
    {
        private static readonly object LibraryLock = new();
        private static IntPtr _library;

        public SteamVr(int applicationType)
        {
            LoadLibrary();
            Export<Init>("VR_InitInternal")(out var error, applicationType);
            if (error != 0) throw new UserFacingException($"连不上 SteamVR（错误 {error}）");
        }

        private static void LoadLibrary()
        {
            lock (LibraryLock)
            {
                if (_library == IntPtr.Zero)
                    _library = NativeLibrary.Load(FindLibrary() ?? throw new UserFacingException("这台电脑上没有找到 SteamVR"));
            }
        }

        /// <summary>SteamVR writes down where it is installed, in a file that every VR program reads.</summary>
        public static string? FindLibrary()
        {
            var registry = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "openvr", "openvrpaths.vrpath");
            if (!File.Exists(registry)) return null;
            string text;
            try { text = File.ReadAllText(registry); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
            foreach (var folder in ReadRuntimeFolders(text))
            {
                var library = Path.Combine(folder, "bin", "win64", "openvr_api.dll");
                if (File.Exists(library)) return library;
            }
            return null;
        }

        public IntPtr GetInterface(string version)
        {
            var table = Export<GetGenericInterface>("VR_GetGenericInterface")("FnTable:" + version, out _);
            return table != IntPtr.Zero ? table : throw new UserFacingException("SteamVR 的版本太旧，请先更新");
        }

        private static T Export<T>(string name) where T : Delegate =>
            Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(_library, name));

        // The library itself stays loaded: SteamVR's own threads may still be inside it for a moment.
        public void Dispose() => Export<Shutdown>("VR_ShutdownInternal")();

        private delegate IntPtr Init(out int error, int applicationType);
        private delegate void Shutdown();
        private delegate IntPtr GetGenericInterface([MarshalAs(UnmanagedType.LPUTF8Str)] string version, out int error);
    }

    private static T Function<T>(IntPtr table, int index) where T : Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(table, index * IntPtr.Size));

    private sealed class Overlay(IntPtr table)
    {
        public readonly CreateOverlay Create = Function<CreateOverlay>(table, 1);
        public readonly SetNumber SetSortOrder = Function<SetNumber>(table, 20);
        public readonly SetFloat SetWidth = Function<SetFloat>(table, 22);
        public readonly AttachToDevice Attach = Function<AttachToDevice>(table, 35);
        public readonly Simple Show = Function<Simple>(table, 43);
        public readonly Simple Hide = Function<Simple>(table, 44);
        public readonly SetRaw SetPicture = Function<SetRaw>(table, 63);

        public delegate int CreateOverlay([MarshalAs(UnmanagedType.LPUTF8Str)] string key, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, out ulong handle);
        public delegate int SetNumber(ulong handle, uint value);
        public delegate int SetFloat(ulong handle, float value);
        public delegate int AttachToDevice(ulong handle, uint device, ref Matrix position);
        public delegate int Simple(ulong handle);
        public delegate int SetRaw(ulong handle, byte[] pixels, uint width, uint height, uint bytesPerPixel);
    }

    private sealed class HeadsetSystem(IntPtr table)
    {
        /// <summary>Larger than the event of any version; its first field is the type.</summary>
        private const int EventSize = 128;

        public readonly DeviceForRole DeviceOf = Function<DeviceForRole>(table, 18);
        public readonly Acknowledge AcknowledgeQuit = Function<Acknowledge>(table, 47);
        private readonly PollNextEvent _poll = Function<PollNextEvent>(table, 30);
        private readonly byte[] _event = new byte[EventSize];

        public bool PollEvent(out int type)
        {
            var any = _poll(_event, EventSize);
            type = BitConverter.ToInt32(_event);
            return any;
        }

        public delegate uint DeviceForRole(int role);
        public delegate void Acknowledge();
        [return: MarshalAs(UnmanagedType.U1)]
        private delegate bool PollNextEvent([Out] byte[] happened, uint size);
    }
}
