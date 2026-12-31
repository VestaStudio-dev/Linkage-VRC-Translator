using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using NAudio.Wave;

namespace VrcTranslator;

/// <param name="Id">What Windows calls it. Stays the same when other devices come and go.</param>
/// <param name="Name">What people see, such as "麦克风 (fifine Microphone)". Players can change the part before the bracket.</param>
/// <param name="Adapter">The hardware or driver behind it. Both ends of a virtual cable have the same.</param>
/// <param name="OnHead">Whether it says that it belongs to a headset.</param>
/// <param name="UsedByGame">Whether VRChat records from it or plays to it at this moment.</param>
public sealed record SoundDevice(string Id, string Name, string Adapter, bool OnHead = false, bool UsedByGame = false);

/// <summary>
/// Picks the microphone and the way to the game that a player would pick, so that nobody has to know the names of
/// sound devices. Many players have a voice changer or a mixer, and then Windows' default is not the microphone.
/// </summary>
public static partial class AudioDevices
{
    /// <summary>In the settings: empty means picked here, this means whatever Windows uses.</summary>
    public const string WindowsDefault = "windows";

    /// <summary>What goes in at one end comes out as a microphone at the other. Sound for the game can be sent through it.</summary>
    public static bool IsCable(SoundDevice device) => Cable().IsMatch(device.Adapter) && !Mixer().IsMatch(device.Adapter);

    /// <summary>Whether a person never speaks into it directly. Microphones of headsets that are connected wirelessly do not count.</summary>
    public static bool IsVirtual(SoundDevice device) =>
        Cable().IsMatch(device.Adapter) || Mixer().IsMatch(device.Adapter) || Remote().IsMatch(device.Adapter);

    /// <summary>The microphone that the player speaks into.</summary>
    /// <param name="usual">Id of Windows' default device.</param>
    /// <param name="calls">Id of Windows' default device for calls.</param>
    public static SoundDevice? PickMicrophone(IReadOnlyList<SoundDevice> microphones, string? usual, string? calls)
    {
        var real = microphones.Where(device => !IsVirtual(device)).ToList();
        return real.Find(device => device.UsedByGame)
            // With Steam Link, the microphone of the headset arrives through such a program.
            ?? microphones.FirstOrDefault(device => device.UsedByGame && Remote().IsMatch(device.Adapter))
            ?? real.Find(device => device.Id == usual)
            ?? real.Find(device => device.Id == calls)
            ?? real.OrderBy(device => Streamed().IsMatch(device.Adapter) ? 3 : Camera().IsMatch(device.Name) ? 2 : device.OnHead || Worn().IsMatch(device.Name) ? 0 : 1).FirstOrDefault()
            ?? microphones.FirstOrDefault(device => device.Id == usual)
            ?? microphones.FirstOrDefault();
    }

    /// <summary>The virtual cable that brings the read translation into the game, or null when there is none.</summary>
    public static SoundDevice? PickCable(IReadOnlyList<SoundDevice> outputs, IReadOnlyList<SoundDevice> microphones)
    {
        var cables = outputs.Where(IsCable).ToList();
        var heard = microphones.FirstOrDefault(device => device.UsedByGame && IsCable(device));
        return cables.Find(cable => cable.Adapter == heard?.Adapter)
            ?? cables.Find(cable => cable.Adapter == "VB-Audio Virtual Cable")
            ?? cables.FirstOrDefault();
    }

    /// <summary>The other end of a cable: what has to be VRChat's microphone.</summary>
    public static SoundDevice? OtherEnd(SoundDevice cable, IReadOnlyList<SoundDevice> microphones) =>
        microphones.FirstOrDefault(device => device.Adapter == cable.Adapter);

    /// <summary>
    /// Whether the privacy settings of Windows keep programs like this one away from every microphone. Then opening
    /// one fails with a message that explains nothing, or it only delivers silence.
    /// </summary>
    public static bool AreMicrophonesForbidden()
    {
        const string path = @"SOFTWARE\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\microphone";
        try
        {
            return IsDenied(Registry.LocalMachine, path) || IsDenied(Registry.CurrentUser, path) || IsDenied(Registry.CurrentUser, path + @"\NonPackaged");
        }
        catch (Exception e) when (e is SecurityException or UnauthorizedAccessException or IOException)
        {
            return false;
        }

        static bool IsDenied(RegistryKey root, string path)
        {
            using var key = root.OpenSubKey(path);
            return key?.GetValue("Value") as string == "Deny";
        }
    }

    /// <summary>All devices that are connected. Takes a moment while the game runs, so not on the window's own thread.</summary>
    public static (IReadOnlyList<SoundDevice> Devices, string? Usual, string? Calls) Read(DataFlow flow)
    {
        var game = GameProcesses();
        using var devices = new MMDeviceEnumerator();
        var found = new List<SoundDevice>();
        foreach (var device in devices.EnumerateAudioEndPoints(flow, DeviceState.Active))
            using (device)
                try
                {
                    found.Add(new SoundDevice(device.ID, device.FriendlyName, device.DeviceFriendlyName, IsOnHead(device), game.Count > 0 && IsUsedBy(device, game)));
                }
                catch (COMException)
                {
                    // It was unplugged just now.
                }
        return (found, Default(devices, flow, Role.Console), Default(devices, flow, Role.Communications));
    }

    /// <summary>
    /// The number that the recording functions use for a device, or null when it is gone. Names do not tell, because
    /// those functions cut them off, and two devices of the same kind have the same one.
    /// </summary>
    public static int? RecordingNumber(string id)
    {
        for (var number = 0; number < WaveInEvent.DeviceCount; number++)
            if (IdOf(number) == id) return number;
        return null;
    }

    private static string? IdOf(int number)
    {
        const int size = 0x0800 + 18, name = 0x0800 + 17;
        if (waveInMessage(number, size, out var bytes, 0) != 0 || bytes is <= 0 or > 4096) return null;
        var text = new char[bytes / 2];
        return waveInMessage(number, name, text, bytes) == 0 ? new string(text).TrimEnd('\0') : null;
    }

    private static bool IsOnHead(MMDevice device)
    {
        // EndpointFormFactor in mmdeviceapi.h.
        const uint headset = 5;
        return device.Properties.Contains(PropertyKeys.PKEY_AudioEndpoint_FormFactor)
            && device.Properties[PropertyKeys.PKEY_AudioEndpoint_FormFactor].Value is headset;
    }

    /// <summary>
    /// Whether one of <paramref name="processes"/> is playing sound on any active output device right now, or in
    /// one of three looks within 300 ms so a brief silent gap between notes does not look paused.
    /// </summary>
    public static bool IsPlayingSound(IReadOnlyCollection<uint> processes)
    {
        if (processes.Count == 0) return false;
        var ids = processes as HashSet<uint> ?? [.. processes];
        var active = new List<AudioSessionControl>();
        var opened = new List<MMDevice>();
        try
        {
            using var devices = new MMDeviceEnumerator();
            foreach (var device in devices.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
            {
                opened.Add(device);
                try
                {
                    foreach (var session in ActiveSessionsOf(device, ids))
                    {
                        if (IsSounding(session))
                        {
                            session.Dispose();
                            return true;
                        }
                        active.Add(session);
                    }
                }
                catch (COMException)
                {
                    // It was unplugged just now.
                }
            }
            if (active.Count == 0) return false;
            for (var look = 0; look < 3; look++)
            {
                Thread.Sleep(100);
                foreach (var session in active)
                    if (IsSounding(session)) return true;
            }
            return false;
        }
        catch (COMException)
        {
            return false;
        }
        finally
        {
            foreach (var session in active) session.Dispose();
            foreach (var device in opened) device.Dispose();
        }
    }

    private static bool IsUsedBy(MMDevice device, HashSet<uint> game)
    {
        foreach (var session in ActiveSessionsOf(device, game))
        {
            session.Dispose();
            return true;
        }
        return false;
    }

    /// <summary>Active audio sessions on <paramref name="device"/> belonging to <paramref name="processes"/>. The caller disposes each.</summary>
    private static IEnumerable<AudioSessionControl> ActiveSessionsOf(MMDevice device, HashSet<uint> processes)
    {
        var sessions = device.AudioSessionManager.Sessions;
        for (var i = 0; i < sessions.Count; i++)
        {
            var session = sessions[i];
            var matched = false;
            try
            {
                matched = session.State == AudioSessionState.AudioSessionStateActive && processes.Contains(session.GetProcessID);
            }
            catch (COMException)
            {
                // The session ended while we looked.
            }
            if (matched) yield return session;
            else session.Dispose();
        }
    }

    private static bool IsSounding(AudioSessionControl session)
    {
        try
        {
            return session.State == AudioSessionState.AudioSessionStateActive && session.AudioMeterInformation?.MasterPeakValue > 0;
        }
        catch (COMException)
        {
            return false;
        }
    }

    private static HashSet<uint> GameProcesses()
    {
        var ids = new HashSet<uint>();
        foreach (var process in Process.GetProcessesByName("VRChat"))
            using (process) ids.Add((uint)process.Id);
        return ids;
    }

    private static string? Default(MMDeviceEnumerator devices, DataFlow flow, Role role)
    {
        if (!devices.HasDefaultAudioEndpoint(flow, role)) return null;
        using var device = devices.GetDefaultAudioEndpoint(flow, role);
        return device.ID;
    }

    [DllImport("winmm.dll")]
    private static extern int waveInMessage(nint device, int message, out int result, nint nothing);

    [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
    private static extern int waveInMessage(nint device, int message, [Out] char[] text, nint bytes);

    [GeneratedRegex(@"VB-Audio|Virtual (Audio )?Cable|Hi-?Fi Cable", RegexOptions.IgnoreCase)]
    private static partial Regex Cable();

    [GeneratedRegex(@"Voicemeeter", RegexOptions.IgnoreCase)]
    private static partial Regex Mixer();

    /// <summary>Programs for remote control and streaming bring microphones that are silent most of the time.</summary>
    [GeneratedRegex(@"ToDesk|Sunlogin|向日葵|Oray|Parsec|Steam Streaming|Remote Audio|OBS", RegexOptions.IgnoreCase)]
    private static partial Regex Remote();

    /// <summary>Always there once it is installed, also while the wireless headset it belongs to is off.</summary>
    [GeneratedRegex(@"Virtual Desktop", RegexOptions.IgnoreCase)]
    private static partial Regex Streamed();

    [GeneratedRegex(@"camera|webcam|摄像头|攝影機|カメラ|카메라", RegexOptions.IgnoreCase)]
    private static partial Regex Camera();

    [GeneratedRegex(@"headset|headphone|耳机|耳麦|耳機|ヘッドセット|헤드셋|Oculus|Vive|Index|Pico", RegexOptions.IgnoreCase)]
    private static partial Regex Worn();
}
