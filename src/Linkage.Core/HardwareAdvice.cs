using Microsoft.Win32;

namespace VrcTranslator;

public sealed record Hardware(string Gpu, double GpuMemoryGb, double MemoryGb, int Threads)
{
    private const string DisplayAdapters = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";

    public static Hardware Detect()
    {
        var (gpu, gpuBytes) = (T("未知显卡"), 0L);
        using var adapters = Registry.LocalMachine.OpenSubKey(DisplayAdapters);
        foreach (var name in adapters?.GetSubKeyNames() ?? [])
        {
            if (!int.TryParse(name, out _)) continue;
            using var adapter = adapters!.OpenSubKey(name);
            // The 64-bit value works for every vendor; the usual WMI field stops at 4 GB.
            if (adapter?.GetValue("HardwareInformation.qwMemorySize") is long bytes && bytes > gpuBytes)
                (gpu, gpuBytes) = (adapter.GetValue("DriverDesc") as string ?? gpu, bytes);
        }

        return new Hardware(gpu, gpuBytes / 1073741824.0,
            GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 1073741824.0, Environment.ProcessorCount);
    }

    /// <summary>
    /// Whether the translation model fits next to the game, or alone when that runs on a standalone headset. The
    /// limits are estimates: VRChat itself asks for 8 GB, and the model only uses the processor.
    /// </summary>
    public bool HasRoomForModel(bool onHeadset) => HasRoomForModel(onHeadset, LocalModel.Standard);

    /// <summary>Whether the given local model fits next to the game, or alone when that runs on a standalone headset.</summary>
    public bool HasRoomForModel(bool onHeadset, LocalModel model) =>
        model == LocalModel.Tiny ? MemoryGb >= 3 && Threads >= 2
        : model == LocalModel.Light ? MemoryGb >= (onHeadset ? 6 : 10) && Threads >= 6
        : MemoryGb >= (onHeadset ? 7 : 11) && Threads >= 8;
}
