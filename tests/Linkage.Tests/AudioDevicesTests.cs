using NAudio;

namespace VrcTranslator.Tests;

/// <summary>Tests the rules for picking microphones and virtual cables with made-up device lists.</summary>
public sealed class AudioDevicesTests
{
    private static readonly SoundDevice DeskMic = new("desk", "麦克风 (fifine Microphone)", "fifine Microphone");
    private static readonly SoundDevice HeadsetMic = new("headset", "耳机麦克风 (HyperX Cloud II)", "HyperX Cloud II", OnHead: true);
    private static readonly SoundDevice WebcamMic = new("cam", "麦克风 (HD Pro Webcam C920)", "HD Pro Webcam C920");
    private static readonly SoundDevice VirtualDesktopMic = new("vd", "Headset Microphone (Virtual Desktop Audio)", "Virtual Desktop Audio", OnHead: true);
    private static readonly SoundDevice MixerMic = new("mixer", "Voicemeeter Out B1 (VB-Audio Voicemeeter VAIO)", "VB-Audio Voicemeeter VAIO");
    private static readonly SoundDevice CableMic = new("cable-mic", "CABLE Output (VB-Audio Virtual Cable)", "VB-Audio Virtual Cable");
    private static readonly SoundDevice CableAMic = new("cable-a-mic", "CABLE-A Output (VB-Audio Cable A)", "VB-Audio Cable A");
    private static readonly SoundDevice ToDeskMic = new("todesk", "ToDesk Virtual Audio (ToDesk Virtual Audio)", "ToDesk Virtual Audio");

    private static readonly SoundDevice SteamLinkMic = new("steam", "Microphone (Steam Streaming Microphone)", "Steam Streaming Microphone");

    private static readonly SoundDevice Speakers = new("spk", "扬声器 (Realtek High Definition Audio)", "Realtek High Definition Audio");
    private static readonly SoundDevice HeadsetPhones = new("headset-out", "耳机 (HyperX Cloud II)", "HyperX Cloud II", OnHead: true);
    private static readonly SoundDevice MixerOut = new("mixer-out", "Voicemeeter Input (VB-Audio Voicemeeter VAIO)", "VB-Audio Voicemeeter VAIO");
    private static readonly SoundDevice CableOut = new("cable-out", "CABLE Input (VB-Audio Virtual Cable)", "VB-Audio Virtual Cable");
    private static readonly SoundDevice CableAOut = new("cable-a-out", "CABLE-A Input (VB-Audio Cable A)", "VB-Audio Cable A");

    // ---- Picking a microphone ----

    [Fact]
    public void Skips_voice_changer_or_mixer_default_when_a_real_microphone_exists()
    {
        var picked = AudioDevices.PickMicrophone([MixerMic, CableMic, DeskMic], usual: MixerMic.Id, calls: null);
        Assert.Equal(DeskMic, picked);
    }

    [Fact]
    public void Prefers_the_real_microphone_that_VRChat_is_using()
    {
        var used = HeadsetMic with { UsedByGame = true };
        var picked = AudioDevices.PickMicrophone([DeskMic, used], usual: DeskMic.Id, calls: DeskMic.Id);
        Assert.Equal(used, picked);

        // VRChat using a virtual cable (for reading aloud) must not pull speech recognition onto the cable.
        var cableInGame = CableMic with { UsedByGame = true };
        Assert.Equal(DeskMic, AudioDevices.PickMicrophone([cableInGame, DeskMic], usual: DeskMic.Id, calls: null));
    }

    [Fact]
    public void Uses_communications_default_and_headsets_before_other_microphones()
    {
        Assert.Equal(DeskMic, AudioDevices.PickMicrophone([MixerMic, HeadsetMic, DeskMic], usual: MixerMic.Id, calls: DeskMic.Id));
        Assert.Equal(HeadsetMic, AudioDevices.PickMicrophone([MixerMic, DeskMic, HeadsetMic], usual: MixerMic.Id, calls: null));
    }

    [Fact]
    public void Falls_back_to_virtual_microphones_when_there_are_no_real_ones()
    {
        Assert.Equal(MixerMic, AudioDevices.PickMicrophone([CableMic, MixerMic], usual: MixerMic.Id, calls: null));
        Assert.Equal(CableMic, AudioDevices.PickMicrophone([CableMic, MixerMic], usual: null, calls: null));
    }

    [Fact]
    public void Returns_null_when_there_are_no_devices_at_all()
    {
        Assert.Null(AudioDevices.PickMicrophone([], null, null));
        Assert.Null(AudioDevices.PickCable([], []));
        Assert.Null(DeviceOutput.PickAutomatic([], null, [], null, null));
    }

    [Fact]
    public void Leaves_camera_microphones_until_last_among_local_microphones()
    {
        var chineseCam = new SoundDevice("cam-zh", "麦克风 (USB 摄像头)", "USB Camera");
        Assert.Equal(DeskMic, AudioDevices.PickMicrophone([MixerMic, WebcamMic, chineseCam, DeskMic], usual: MixerMic.Id, calls: null));
        Assert.Equal(WebcamMic, AudioDevices.PickMicrophone([MixerMic, VirtualDesktopMic, WebcamMic], usual: MixerMic.Id, calls: null));
    }

    [Fact]
    public void Picks_Virtual_Desktop_only_when_the_game_uses_it_or_nothing_else_is_there()
    {
        // Virtual Desktop stays installed while the wireless headset is off, even though it reports OnHead.
        Assert.Equal(DeskMic, AudioDevices.PickMicrophone([MixerMic, VirtualDesktopMic, DeskMic], usual: MixerMic.Id, calls: null));

        var vdInGame = VirtualDesktopMic with { UsedByGame = true };
        Assert.Equal(vdInGame, AudioDevices.PickMicrophone([MixerMic, DeskMic, vdInGame], usual: DeskMic.Id, calls: null));
    }

    [Fact]
    public void Avoids_remote_control_microphones_such_as_ToDesk()
    {
        var sunlogin = new SoundDevice("oray", "向日葵虚拟麦克风", "Oray Virtual Audio");
        Assert.True(AudioDevices.IsVirtual(ToDeskMic));
        Assert.True(AudioDevices.IsVirtual(sunlogin));
        Assert.Equal(WebcamMic, AudioDevices.PickMicrophone([ToDeskMic, sunlogin, WebcamMic], usual: ToDeskMic.Id, calls: sunlogin.Id));
    }

    [Fact]
    public void Picks_the_microphone_of_Steam_Link_only_while_the_game_records_from_it()
    {
        var inGame = SteamLinkMic with { UsedByGame = true };
        Assert.Equal(inGame, AudioDevices.PickMicrophone([WebcamMic, inGame], usual: inGame.Id, calls: null));
        Assert.Equal(inGame, AudioDevices.PickMicrophone([DeskMic, WebcamMic, inGame], usual: DeskMic.Id, calls: DeskMic.Id));

        // It stays installed while nobody plays over Steam Link.
        Assert.Equal(WebcamMic, AudioDevices.PickMicrophone([SteamLinkMic, WebcamMic], usual: SteamLinkMic.Id, calls: null));
        var webcamInGame = WebcamMic with { UsedByGame = true };
        Assert.Equal(webcamInGame, AudioDevices.PickMicrophone([SteamLinkMic, DeskMic, webcamInGame], usual: SteamLinkMic.Id, calls: null));
    }

    // ---- Virtual cables and reading aloud ----

    [Fact]
    public void Matches_cable_pairs_prefers_the_one_VRChat_uses_and_ignores_mixers()
    {
        Assert.True(AudioDevices.IsCable(CableOut));
        Assert.True(AudioDevices.IsCable(CableAOut));
        Assert.False(AudioDevices.IsCable(MixerOut));
        Assert.Null(AudioDevices.PickCable([Speakers, MixerOut], [DeskMic, MixerMic]));

        var picked = AudioDevices.PickCable([Speakers, CableOut], [DeskMic, CableMic]);
        Assert.Equal(CableOut, picked);
        Assert.Equal(CableMic, AudioDevices.OtherEnd(picked!, [DeskMic, CableMic]));

        // Two cables: VB-Audio Virtual Cable wins by default, unless VRChat is recording from the other one.
        Assert.Equal(CableOut, AudioDevices.PickCable([CableAOut, CableOut], [CableAMic, CableMic]));
        var usingCableA = CableAMic with { UsedByGame = true };
        var fromGame = AudioDevices.PickCable([CableAOut, CableOut], [usingCableA, CableMic]);
        Assert.Equal(CableAOut, fromGame);
        Assert.Equal(usingCableA, AudioDevices.OtherEnd(fromGame!, [usingCableA, CableMic]));
    }

    [Fact]
    public void Reading_aloud_uses_a_cable_or_Windows_default_but_never_loops_back_into_the_microphone()
    {
        // Normal setup with a cable: picks the cable.
        Assert.Equal(CableOut, DeviceOutput.PickAutomatic([Speakers, CableOut], Speakers.Id, [DeskMic, CableMic], DeskMic.Id, null));

        // Without a cable: falls back to Windows default, even when headphones and mic share a headset adapter.
        Assert.Equal(HeadsetPhones, DeviceOutput.PickAutomatic([HeadsetPhones], HeadsetPhones.Id, [HeadsetMic], HeadsetMic.Id, null));

        // Only a virtual cable mic exists (or player explicitly chose it): never play back into that same cable.
        Assert.Equal(Speakers, DeviceOutput.PickAutomatic([Speakers, CableOut], Speakers.Id, [CableMic], CableMic.Id, null));
        Assert.Equal(Speakers, DeviceOutput.PickAutomatic([Speakers, CableOut], Speakers.Id, [DeskMic, CableMic], DeskMic.Id, null, microphone: "CABLE Output"));
        Assert.Equal(Speakers, DeviceOutput.PickAutomatic([Speakers, CableOut], Speakers.Id, [DeskMic, CableMic], CableMic.Id, null, microphone: AudioDevices.WindowsDefault));

        // With two cables, avoids the one whose other end is the active microphone and picks the other cable.
        Assert.Equal(CableAOut, DeviceOutput.PickAutomatic([Speakers, CableOut, CableAOut], Speakers.Id, [DeskMic, CableMic, CableAMic], DeskMic.Id, null, microphone: "CABLE Output"));

        // Even if Windows' default output is the looping cable itself, never play into it.
        Assert.Null(DeviceOutput.PickAutomatic([CableOut], CableOut.Id, [CableMic], CableMic.Id, null));
    }

    // ---- MicrophoneSource picking and switching ----

    [Fact]
    public void MicrophoneSource_picks_automatically_and_falls_back_to_default_number_when_missing()
    {
        var source = new MicrophoneSource("")
        {
            ReadDevices = () => ([MixerMic, DeskMic], MixerMic.Id, null),
            FindNumber = id => id == DeskMic.Id ? 2 : null,
        };
        var picked = source.Pick();
        Assert.Equal((2, DeskMic.Id, $"{DeskMic.Name}，自动选的"), (picked.Number, picked.Id, picked.Label));

        var noNumber = new MicrophoneSource("")
        {
            ReadDevices = () => ([DeskMic], DeskMic.Id, null),
            FindNumber = _ => null,
        };
        var fallback = noNumber.Pick();
        Assert.Equal((-1, DeskMic.Id, $"{DeskMic.Name}，自动选的"), (fallback.Number, fallback.Id, fallback.Label));

        var customPicker = new MicrophoneSource("")
        {
            ReadDevices = () => ([DeskMic, HeadsetMic], DeskMic.Id, null),
            PickDevice = (_, _, _) => HeadsetMic,
            FindNumber = id => id == HeadsetMic.Id ? 4 : null,
        };
        Assert.Equal((4, HeadsetMic.Id, $"{HeadsetMic.Name}，自动选的"), (customPicker.Pick().Number, customPicker.Pick().Id, customPicker.Pick().Label));
    }

    [Fact]
    public void MicrophoneSource_handles_windows_default_named_filter_and_no_microphones()
    {
        var windows = new MicrophoneSource(AudioDevices.WindowsDefault)
        {
            ReadDevices = () => ([MixerMic, DeskMic], MixerMic.Id, null),
        };
        var picked = windows.Pick();
        Assert.Equal((-1, MixerMic.Id, $"{MixerMic.Name}，Windows 默认"), (picked.Number, picked.Id, picked.Label));

        var named = new MicrophoneSource("fifine")
        {
            ReadDevices = () => ([MixerMic, DeskMic], MixerMic.Id, null),
            FindNumber = id => id == DeskMic.Id ? 3 : null,
        };
        var chosen = named.Pick();
        Assert.Equal((3, null, DeskMic.Name), (chosen.Number, chosen.Id, chosen.Label));

        var empty = new MicrophoneSource("") { ReadDevices = () => ([], null, null) };
        Assert.Throws<UserFacingException>(() => empty.Pick());

        var missing = new MicrophoneSource("No Such Mic")
        {
            ReadDevices = () => ([DeskMic], DeskMic.Id, null),
            FindNumber = _ => 0,
        };
        Assert.Throws<UserFacingException>(() => missing.Pick());
    }

    [Fact]
    public void The_player_learns_when_Windows_or_another_program_keeps_the_microphone()
    {
        string Explain(MmResult result, bool isForbidden) =>
            new MicrophoneSource("") { IsForbidden = () => isForbidden }.Explain(new MmException(result, "waveInOpen"));
        Assert.Contains("隐私和安全性", Explain(MmResult.UnspecifiedError, true));
        Assert.Contains("独占", Explain(MmResult.AlreadyAllocated, false));
        Assert.Contains("waveInOpen", Explain(MmResult.UnspecifiedError, false));

        var check = SelfCheck.CheckMicrophone(new AppConfig(), () => ([DeskMic], DeskMic.Id, null), isForbidden: true);
        Assert.Equal("missing", check.State);
        Assert.Contains("让桌面应用访问你的麦克风", check.Fix);
    }

    [Fact]
    public void Automatic_picking_switches_only_when_two_looks_in_a_row_agree()
    {
        var step = 0;
        var source = new MicrophoneSource("")
        {
            ReadDevices = () => step++ switch
            {
                0 => ([DeskMic, HeadsetMic], DeskMic.Id, null),
                // One look sees headset, next falls back to desk -> must not switch.
                1 => ([DeskMic, HeadsetMic with { UsedByGame = true }], DeskMic.Id, null),
                2 => ([DeskMic, HeadsetMic], DeskMic.Id, null),
                // One look sees headset, next sees webcam (different) -> must not switch.
                3 => ([DeskMic, HeadsetMic with { UsedByGame = true }], DeskMic.Id, null),
                4 => ([DeskMic, WebcamMic with { UsedByGame = true }], DeskMic.Id, null),
                // Transient empty read breaks the streak.
                5 => ([], null, null),
                6 => ([DeskMic, WebcamMic with { UsedByGame = true }], DeskMic.Id, null),
                // Two looks in a row agree on webcam -> switch.
                _ => ([DeskMic, WebcamMic with { UsedByGame = true }], DeskMic.Id, null),
            },
            FindNumber = _ => 0,
        };

        var picked = source.Pick();
        var watch = source.Watch(picked.Id!);
        Assert.False(watch.ShouldSwitch(source.CurrentPickId()));
        Assert.False(watch.ShouldSwitch(source.CurrentPickId()));
        Assert.False(watch.ShouldSwitch(source.CurrentPickId()));
        Assert.False(watch.ShouldSwitch(source.CurrentPickId()));
        Assert.False(watch.ShouldSwitch(source.CurrentPickId()));
        Assert.False(watch.ShouldSwitch(source.CurrentPickId()));
        Assert.True(watch.ShouldSwitch(source.CurrentPickId()));
    }

    [Fact]
    public void Windows_default_mode_switches_on_the_first_change()
    {
        var current = DeskMic.Id;
        var source = new MicrophoneSource(AudioDevices.WindowsDefault)
        {
            ReadDevices = () => ([DeskMic, HeadsetMic], current, null),
        };
        var watch = source.Watch(source.Pick().Id!);
        Assert.False(watch.ShouldSwitch(source.CurrentPickId()));
        current = HeadsetMic.Id;
        Assert.True(watch.ShouldSwitch(source.CurrentPickId()));
    }
}
