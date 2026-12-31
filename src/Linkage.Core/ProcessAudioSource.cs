using System.Diagnostics;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using NAudio.Wasapi.CoreAudioApi.Interfaces;
using NAudio.Wave;

namespace VrcTranslator;

/// <summary>What one program plays, without the sound of anything else on the PC. Needs Windows 10 2004 or later.</summary>
public sealed class ProcessAudioSource(int processId) : IAudioSource
{
    public static bool WorksHere => OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041);

    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(20);
    private static readonly Guid AudioClientId = new("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2");

    public async Task RunAsync(Action<float[]> onAudio, CancellationToken cancel)
    {
        using var process = Process.GetProcessById(processId);
        using var client = await OpenAsync(processId, cancel);
        // Windows converts to the requested format.
        client.Initialize(AudioClientShareMode.Shared, AudioClientStreamFlags.Loopback, 2_000_000, 0,
            WaveFormat.CreateIeeeFloatWaveFormat(IAudioSource.SampleRate, 2), Guid.Empty);
        using var capture = client.AudioCaptureClient;
        client.Start();

        var ear = new NearerEar();
        var running = Stopwatch.StartNew();
        long delivered = 0;
        while (!process.HasExited)
        {
            await Task.Delay(PollInterval, cancel);
            while (capture.GetNextPacketSize() > 0)
            {
                var buffer = capture.GetBuffer(out var count, out var flags);
                var samples = new float[count * 2];
                if ((flags & AudioClientBufferFlags.Silent) == 0) Marshal.Copy(buffer, samples, 0, samples.Length);
                capture.ReleaseBuffer(count);
                Deliver(ear.Take(samples));
            }

            // A silent program may send nothing at all, but a sentence only ends when silence is heard.
            var missing = (long)(running.Elapsed.TotalSeconds * IAudioSource.SampleRate) - delivered;
            if (missing <= IAudioSource.SampleRate / 4) continue;
            Deliver(new float[Math.Min(missing, IAudioSource.SampleRate)]);
            // The PC was asleep. One second of silence ends any sentence, and hours of it would take gigabytes.
            if (missing > 2 * IAudioSource.SampleRate) delivered += missing - IAudioSource.SampleRate;
        }

        void Deliver(float[] samples)
        {
            delivered += samples.Length;
            onAudio(samples);
        }
    }

    /// <summary>https://learn.microsoft.com/windows/win32/api/audioclientactivationparams</summary>
    private static async Task<AudioClient> OpenAsync(int processId, CancellationToken cancel)
    {
        var wanted = new ActivationParameters { Type = 1 /* process loopback */, ProcessId = processId, Mode = 0 /* with child processes */ };
        var size = Marshal.SizeOf<ActivationParameters>();
        var memory = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(wanted, memory, false);
            var parameters = new BlobVariant { Type = 65 /* VT_BLOB */, Size = size, Data = memory };
            var activated = new Activated();
            ActivateAudioInterfaceAsync("VAD\\Process_Loopback", AudioClientId, ref parameters, activated, out _);
            return new AudioClient(await activated.Client.WaitAsync(TimeSpan.FromSeconds(10), cancel));
        }
        finally
        {
            Marshal.FreeHGlobal(memory);
        }
    }

    private sealed class Activated : IActivateAudioInterfaceCompletionHandler
    {
        private readonly TaskCompletionSource<IAudioClient> _client = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<IAudioClient> Client => _client.Task;

        public void ActivateCompleted(IActivateAudioInterfaceAsyncOperation operation)
        {
            operation.GetActivateResult(out var result, out var client);
            if (result < 0) _client.TrySetException(Marshal.GetExceptionForHR(result)!);
            else _client.TrySetResult((IAudioClient)client);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ActivationParameters
    {
        public int Type, ProcessId, Mode;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BlobVariant
    {
        public ushort Type, Reserved1, Reserved2, Reserved3;
        public int Size;
        public IntPtr Data;
    }

    [DllImport("Mmdevapi.dll", ExactSpelling = true, PreserveSig = false)]
    private static extern void ActivateAudioInterfaceAsync(
        [MarshalAs(UnmanagedType.LPWStr)] string device, [MarshalAs(UnmanagedType.LPStruct)] Guid type,
        ref BlobVariant parameters, IActivateAudioInterfaceCompletionHandler handler,
        out IActivateAudioInterfaceAsyncOperation operation);
}
