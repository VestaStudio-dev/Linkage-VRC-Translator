using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace VrcTranslator;

/// <param name="Key">Made up anew for every start, so that no web page and no other program can use the engine.</param>
public sealed record EngineAddress(string BaseUrl, string Key);

/// <summary>A running local translation server process.</summary>
internal interface IEngine : IDisposable
{
    EngineAddress Address { get; }
    bool HasEnded { get; }
}

/// <summary>
/// The program that runs the translation model (llama-server of llama.cpp), without a window and behind everything
/// else on this PC. It leaves the graphics card alone and ends with this program, also when that crashes.
/// </summary>
internal sealed class EngineProcess : IEngine
{
    private static readonly TimeSpan StartLimit = TimeSpan.FromMinutes(3);

    private readonly Process _process;

    public EngineAddress Address { get; }

    public bool HasEnded => _process.HasExited;

    private EngineProcess(Process process, EngineAddress address) => (_process, Address) = (process, address);

    /// <summary>Few enough to leave most of the processor to the game. More hardly make it faster.</summary>
    public static int Threads(int processors) => Math.Clamp(processors / 3, 2, 4);

    /// <summary>Returns once the model is loaded.</summary>
    public static async Task<EngineProcess> StartAsync(string program, string model, CancellationToken cancel)
    {
        if (!File.Exists(program))
            throw new UserFacingException("翻译器少了 engine 文件夹里的东西。重新装一次，或者把压缩包里的文件全部解压出来。");

        var address = new EngineAddress($"http://127.0.0.1:{FreePort()}", Convert.ToHexString(RandomNumberGenerator.GetBytes(24)));
        var engine = new EngineProcess(Launch(program, Path.GetFullPath(model), address), address with { BaseUrl = address.BaseUrl + "/v1" });
        try
        {
            await engine.WaitUntilLoadedAsync(address, cancel);
            return engine;
        }
        catch
        {
            engine.Dispose();
            throw;
        }
    }

    private static Process Launch(string program, string model, EngineAddress address)
    {
        var threads = Threads(Environment.ProcessorCount).ToString();
        var start = new ProcessStartInfo(program,
        [
            "--model", model, "--host", "127.0.0.1", "--port", new Uri(address.BaseUrl).Port.ToString(),
            "--jinja", "--no-webui", "--no-slots", "--offline", "--log-disable",
            // One sentence after the other, in as little memory as possible.
            "--parallel", "1", "--ctx-size", "2048", "--batch-size", "256", "--ubatch-size", "128",
            "--no-repack", "--cache-ram", "0", "--ctx-checkpoints", "0",
            // The game comes first, and waiting must not cost anything.
            "--device", "none", "--gpu-layers", "0", "--threads", threads, "--threads-batch", threads, "--prio", "-1", "--poll", "0",
        ])
        {
            WorkingDirectory = Path.GetDirectoryName(program)!, UseShellExecute = false, CreateNoWindow = true,
        };
        // Settings of somebody who also uses llama.cpp otherwise would go before some of these.
        foreach (var name in start.Environment.Keys.Where(name => name.StartsWith("LLAMA_", StringComparison.OrdinalIgnoreCase)).ToList())
            start.Environment.Remove(name);
        // Other programs can read what stands in a command line.
        start.Environment["LLAMA_API_KEY"] = address.Key;
        try
        {
            var process = Process.Start(start)!;
            EndsWithUs.Add(process);
            TryLowerPriority(process);
            return process;
        }
        catch (System.ComponentModel.Win32Exception e)
        {
            throw Failed(e.Message);
        }
    }

    private static void TryLowerPriority(Process process)
    {
        try
        {
            process.PriorityClass = ProcessPriorityClass.BelowNormal;
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // It has just ended, which is noticed next.
        }
    }

    private async Task WaitUntilLoadedAsync(EngineAddress address, CancellationToken cancel)
    {
        using var http = new HttpClient(new SocketsHttpHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(5) };
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", address.Key);
        var waited = Stopwatch.StartNew();
        while (waited.Elapsed < StartLimit)
        {
            if (_process.HasExited) throw Failed($"0x{_process.ExitCode:X}");
            try
            {
                using var answer = await http.GetAsync(address.BaseUrl + "/health", cancel);
                if (answer.IsSuccessStatusCode) return;
            }
            catch (Exception e) when (e is HttpRequestException or OperationCanceledException)
            {
                cancel.ThrowIfCancellationRequested();
            }
            await Task.Delay(100, cancel);
        }
        throw Failed(T("等了太久"));
    }

    internal static UserFacingException Failed(string reason) =>
        new($"这台电脑上的翻译没能启动（{reason}）。重启翻译器再试一次，还不行就在“设置”里换成云端服务。");

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    public void Dispose()
    {
        try
        {
            if (!_process.HasExited) _process.Kill();
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // It has ended by itself at this very moment.
        }
        _process.Dispose();
    }

    /// <summary>A job that Windows ends together with this program, however that ends.</summary>
    private static class EndsWithUs
    {
        private const int ExtendedLimits = 9;
        private const uint KillOnClose = 0x2000;

        // Never closed on purpose: Windows does it when this program is gone.
        private static readonly IntPtr Job = Create();

        public static void Add(Process process) => AssignProcessToJobObject(Job, process.Handle);

        private static IntPtr Create()
        {
            var job = CreateJobObjectW(IntPtr.Zero, null);
            var limits = new Limits { Flags = KillOnClose };
            SetInformationJobObject(job, ExtendedLimits, ref limits, Marshal.SizeOf<Limits>());
            return job;
        }

        /// <summary>JOBOBJECT_EXTENDED_LIMIT_INFORMATION for 64-bit Windows, of which only the flags are used.</summary>
        [StructLayout(LayoutKind.Explicit, Size = 144)]
        private struct Limits
        {
            [FieldOffset(16)] public uint Flags;
        }

        [DllImport("kernel32", CharSet = CharSet.Unicode)]
        private static extern IntPtr CreateJobObjectW(IntPtr security, string? name);

        [DllImport("kernel32")]
        private static extern bool SetInformationJobObject(IntPtr job, int kind, ref Limits limits, int size);

        [DllImport("kernel32")]
        private static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
    }
}
