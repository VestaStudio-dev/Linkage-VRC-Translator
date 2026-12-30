using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using SherpaOnnx;

namespace VrcTranslator;

/// <summary>
/// Makes sure that the speech recognition gets the onnxruntime.dll it came with. Windows 11 has an older one of the
/// same name. Once anything has loaded that into the program, Windows hands it out to everybody who asks for the
/// name. The speech recognition then calls functions that it does not have, and the whole program is gone.
/// </summary>
internal static partial class SpeechLibrary
{
    private const string Speech = "sherpa-onnx-c-api.dll";
    private const string Runtime = "onnxruntime.dll";
    /// <summary>Exactly as long, since it takes the place of the name above inside of the file.</summary>
    private const string OtherName = "linkage-ort.dll";

    // Has to be there before the first call, wherever in the program that comes from.
#pragma warning disable CA2255
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void Register() => NativeLibrary.SetDllImportResolver(typeof(OfflineRecognizer).Assembly, Resolve);

    private static nint Resolve(string name, Assembly assembly, DllImportSearchPath? path)
    {
        if (name != Path.GetFileNameWithoutExtension(Speech) || FindFolder() is not { } folder) return 0;
        var runtime = NativeLibrary.Load(Path.Combine(folder, Runtime));
        // Whichever was there first is the one that others get.
        return NativeLibrary.Load(Path.Combine(GetModuleHandle(Runtime) == runtime ? folder : Rename(folder), Speech));
    }

    /// <summary>Where the program has unpacked them, or next to it while developing.</summary>
    private static string? FindFolder() =>
        ((AppContext.GetData("NATIVE_DLL_SEARCH_DIRECTORIES") as string)?.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries) ?? [])
            .Append(AppContext.BaseDirectory)
            .FirstOrDefault(folder => File.Exists(Path.Combine(folder, Speech)) && File.Exists(Path.Combine(folder, Runtime)));

    /// <summary>Makes a copy of both in which ours has a name that nobody else uses.</summary>
    /// <returns>The folder with the copies.</returns>
    internal static string Rename(string folder)
    {
        var copies = Path.Combine(folder, "renamed");
        Directory.CreateDirectory(copies);
        Put(Path.Combine(copies, OtherName), () => File.ReadAllBytes(Path.Combine(folder, Runtime)));
        Put(Path.Combine(copies, Speech), () =>
        {
            var speech = File.ReadAllBytes(Path.Combine(folder, Speech));
            var name = Encoding.ASCII.GetBytes(Runtime + '\0');
            var at = speech.AsSpan().IndexOf(name);
            if (at < 0 || speech.AsSpan(at + 1).IndexOf(name) >= 0) throw new DllNotFoundException($"{Speech} does not name {Runtime} exactly once.");
            Encoding.ASCII.GetBytes(OtherName, speech.AsSpan(at));
            return speech;
        });
        return copies;
    }

    /// <summary>Never leaves half a file, also when the program runs twice.</summary>
    private static void Put(string file, Func<byte[]> content)
    {
        if (File.Exists(file)) return;
        var part = $"{file}.{Guid.NewGuid():N}";
        try
        {
            File.WriteAllBytes(part, content());
            File.Move(part, file);
        }
        catch (IOException) when (File.Exists(file))
        {
            // The other one was faster.
        }
        finally
        {
            File.Delete(part);
        }
    }

    [LibraryImport("kernel32", EntryPoint = "GetModuleHandleW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint GetModuleHandle(string name);
}
