using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using VrcTranslator.Setup;

namespace VrcTranslator.Tests;

public sealed partial class SetupTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "VrcTranslatorSetupTests_" + Guid.NewGuid().ToString("N"));

    public SetupTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
        }
        catch
        {
            // Ignore cleanup lock in temp folder.
        }
    }

    // ---- Footer and bundle ----

    [Fact]
    public void Packs_and_reads_footer_and_recovers_stub()
    {
        var stubBytes = Encoding.ASCII.GetBytes("MZ-pretend-stub-executable-bytes");
        var setupPath = PackBundle(stubBytes, ("VrcTranslator.exe", "app-v1"), ("engine/llama.dll", "dll-v1"));

        using var stream = Bundle.OpenSharedRead(setupPath);
        var footer = Bundle.TryReadFooter(stream);
        Assert.NotNull(footer);
        Assert.Equal(Bundle.FormatVersion, footer.Version);
        Assert.Equal(stubBytes.Length, footer.Offset);
        Assert.Equal(stream.Length - Bundle.FooterSize - stubBytes.Length, footer.Length);
        Assert.True(Bundle.VerifyHash(stream, footer, onProgress: null, CancellationToken.None));

        var recovered = Path.Combine(_root, "uninstall.exe");
        Bundle.CopyStub(stream, footer.Offset, recovered, CancellationToken.None);
        Assert.Equal(stubBytes, File.ReadAllBytes(recovered));
        Assert.Null(Bundle.TryReadFooter(recovered));
    }

    [Fact]
    public void Bare_executable_without_footer_returns_null()
    {
        var bare = Path.Combine(_root, "bare.exe");
        File.WriteAllBytes(bare, Encoding.ASCII.GetBytes("MZ-just-a-small-uninstaller-without-any-zip-footer-at-all"));
        Assert.Null(Bundle.TryReadFooter(bare));
    }

    [Fact]
    public void Rejects_footer_with_unknown_version_or_bad_bounds()
    {
        using var wrongVersion = new MemoryStream();
        wrongVersion.Write(new byte[100]);
        Bundle.WriteFooter(wrongVersion, new BundleFooter(20, 80, new byte[32], Bundle.FormatVersion + 1));
        var error = Assert.Throws<SetupException>(() => Bundle.TryReadFooter(wrongVersion));
        Assert.Equal(ExitCodes.BadPackage, error.ExitCode);

        using var badLength = new MemoryStream();
        badLength.Write(new byte[100]);
        Bundle.WriteFooter(badLength, new BundleFooter(20, 999, new byte[32], Bundle.FormatVersion));
        Assert.Equal(ExitCodes.BadPackage, Assert.Throws<SetupException>(() => Bundle.TryReadFooter(badLength)).ExitCode);
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(false, 3)]
    [InlineData(true, 0)]
    [InlineData(true, 7)]
    public void Installs_from_a_setup_with_a_digital_signature(bool wide, int more)
    {
        var target = Path.Combine(_root, "app");
        var stub = ProgramWithHeader(wide, 700 + more);
        var setup = PackBundle(stub, ("VrcTranslator.exe", "app-v1"));
        var plain = new FileInfo(setup).Length;
        Sign(setup, wide);

        var footer = Bundle.TryReadFooter(setup);
        Assert.NotNull(footer);
        Assert.Equal(stub.Length, footer.Offset);
        Assert.Equal(plain - Bundle.FooterSize - stub.Length, footer.Length);

        Installer.Install(OptionsFor(setup, target), progress: null, CancellationToken.None);
        Assert.Equal("app-v1", File.ReadAllText(Path.Combine(target, "VrcTranslator.exe")));
        // The signature belongs to the setup, so the uninstaller must not point to it.
        Assert.Equal(stub, File.ReadAllBytes(Path.Combine(target, InstallPaths.UninstallerName)));
    }

    [Fact]
    public void A_signed_setup_that_was_cut_off_is_no_setup()
    {
        var setup = PackBundle(ProgramWithHeader(wide: false, 700), ("VrcTranslator.exe", "app-v1"));
        Sign(setup, wide: false);
        using (var file = File.OpenWrite(setup)) file.SetLength(file.Length - 8);
        Assert.Null(Bundle.TryReadFooter(setup));
    }

    [Fact]
    public void A_signed_uninstaller_is_kept_and_removed_with_the_rest()
    {
        var target = Path.Combine(_root, "app");
        var setup = PackBundle("stub-1", ("VrcTranslator.exe", "app-v1"), ("uninstall.exe", "signed"));
        Installer.Install(OptionsFor(setup, target), progress: null, CancellationToken.None);

        var uninstaller = Path.Combine(target, InstallPaths.UninstallerName);
        Assert.Equal("signed", File.ReadAllText(uninstaller));
        Assert.Single(File.ReadAllLines(Path.Combine(target, InstallPaths.InstalledFilesName)), line => line == InstallPaths.UninstallerName);

        Installer.Uninstall(new UninstallOptions { InstallDir = target, CurrentExecutablePath = Path.Combine(_root, "elsewhere.exe"), NoShortcuts = true, NoRegistry = true }, progress: null, CancellationToken.None);
        Assert.False(Directory.Exists(target));
    }

    /// <summary>As much of a Windows program as a signature needs, for 32 or 64 bits.</summary>
    private static byte[] ProgramWithHeader(bool wide, int length)
    {
        var bytes = Enumerable.Range(0, length).Select(index => (byte)(index % 251)).ToArray();
        Array.Clear(bytes, 0, 400);
        (bytes[0], bytes[1], bytes[0x3C]) = ((byte)'M', (byte)'Z', 128);
        BitConverter.GetBytes(0x4550).CopyTo(bytes, 128);
        BitConverter.GetBytes((ushort)(wide ? 0x20B : 0x10B)).CopyTo(bytes, 128 + 24);
        BitConverter.GetBytes(16).CopyTo(bytes, 128 + 24 + (wide ? 108 : 92));
        return bytes;
    }

    /// <summary>Does to a file what a signing tool does: fills up to a multiple of eight, adds the signature and notes both in the header.</summary>
    private static void Sign(string file, bool wide)
    {
        var bytes = File.ReadAllBytes(file).ToList();
        while (bytes.Count % 8 != 0) bytes.Add(0);
        var signed = bytes.Concat(Enumerable.Repeat((byte)0x5A, 1640)).ToArray();
        BitConverter.GetBytes(0x12345).CopyTo(signed, 128 + 24 + 64);
        BitConverter.GetBytes(bytes.Count).CopyTo(signed, 128 + 24 + (wide ? 144 : 128));
        BitConverter.GetBytes(1640).CopyTo(signed, 128 + 24 + (wide ? 148 : 132));
        File.WriteAllBytes(file, signed);
    }

    [Fact]
    public void Tampered_zip_fails_hash_before_touching_existing_install()
    {
        var target = Path.Combine(_root, "app");
        var v1 = PackBundle("stub-1", ("VrcTranslator.exe", "working-v1"));
        Installer.Install(OptionsFor(v1, target), progress: null, CancellationToken.None);

        var damaged = PackBundle("stub-2", ("VrcTranslator.exe", "broken-v2"));
        var bytes = File.ReadAllBytes(damaged);
        // Flip one byte inside the embedded zip payload without updating the footer hash.
        bytes[10] ^= 0xFF;
        File.WriteAllBytes(damaged, bytes);

        var error = Assert.Throws<SetupException>(() => Installer.Install(OptionsFor(damaged, target), progress: null, CancellationToken.None));
        Assert.Equal(ExitCodes.BadPackage, error.ExitCode);
        Assert.Equal("working-v1", File.ReadAllText(Path.Combine(target, "VrcTranslator.exe")));
        AssertNoTempSiblings(_root);
    }

    // ---- Refused zip entries ----

    [Theory]
    [InlineData("../outside.txt")]
    [InlineData("engine/../../outside.txt")]
    [InlineData("/rooted.txt")]
    [InlineData("\\rooted.txt")]
    [InlineData("C:\\evil.exe")]
    [InlineData("C:evil.exe")]
    [InlineData("\\\\server\\share\\file.txt")]
    [InlineData("installed-files.txt")]
    [InlineData("installed-shortcuts.txt")]
    public void Refuses_entries_that_leave_the_folder_or_overwrite_metadata(string badEntry)
    {
        var target = Path.Combine(_root, "app");
        var v1 = PackBundle("stub-1", ("VrcTranslator.exe", "safe-v1"));
        Installer.Install(OptionsFor(v1, target), progress: null, CancellationToken.None);

        var malicious = PackBundle("stub-2", ("VrcTranslator.exe", "v2"), (badEntry, "bad"));
        var error = Assert.Throws<SetupException>(() => Installer.Install(OptionsFor(malicious, target), progress: null, CancellationToken.None));
        Assert.Equal(ExitCodes.BadPackage, error.ExitCode);
        Assert.Equal("safe-v1", File.ReadAllText(Path.Combine(target, "VrcTranslator.exe")));
        Assert.False(File.Exists(Path.Combine(_root, "outside.txt")));
        AssertNoTempSiblings(_root);
    }

    // ---- Damaged zip ----

    [Fact]
    public void Rejects_non_zip_payload_even_with_valid_footer_hash()
    {
        var target = Path.Combine(_root, "app");
        var v1 = PackBundle("stub-1", ("VrcTranslator.exe", "working-v1"));
        Installer.Install(OptionsFor(v1, target), progress: null, CancellationToken.None);

        var stub = Path.Combine(_root, "stub.exe");
        var fakeZip = Path.Combine(_root, "not-a-zip.zip");
        var setup = Path.Combine(_root, "bad-zip-setup.exe");
        File.WriteAllBytes(stub, Encoding.ASCII.GetBytes("MZ-stub"));
        File.WriteAllBytes(fakeZip, Encoding.ASCII.GetBytes("definitely not a zip archive"));
        Bundle.Pack(stub, fakeZip, setup);

        var error = Assert.Throws<SetupException>(() => Installer.Install(OptionsFor(setup, target), progress: null, CancellationToken.None));
        Assert.Equal(ExitCodes.BadPackage, error.ExitCode);
        Assert.Equal("working-v1", File.ReadAllText(Path.Combine(target, "VrcTranslator.exe")));
        AssertNoTempSiblings(_root);
    }

    [Fact]
    public void Rejects_corrupted_deflate_entry_and_leaves_old_version_working()
    {
        var target = Path.Combine(_root, "app");
        var v1 = PackBundle("stub-1", ("VrcTranslator.exe", "working-v1"));
        Installer.Install(OptionsFor(v1, target), progress: null, CancellationToken.None);

        // Create a real compressed zip, corrupt its deflate stream bytes, then re-pack with a matching outer SHA-256.
        var zipPath = Path.Combine(_root, "corrupt-deflate.zip");
        using (var archive = ZipFile.Open(zipPath, ZipArchiveMode.Create))
        {
            var entry = archive.CreateEntry("VrcTranslator.exe", CompressionLevel.Optimal);
            using var writer = new StreamWriter(entry.Open());
            writer.Write(new string('A', 4096) + new string('B', 4096));
        }
        var zipBytes = File.ReadAllBytes(zipPath);
        // Flip bytes right after the local file header (30 bytes + 17-byte filename = 47).
        for (var i = 50; i < Math.Min(zipBytes.Length, 80); i++) zipBytes[i] ^= 0xAA;
        File.WriteAllBytes(zipPath, zipBytes);

        var stub = Path.Combine(_root, "stub2.exe");
        var setup = Path.Combine(_root, "corrupt-entry-setup.exe");
        File.WriteAllBytes(stub, Encoding.ASCII.GetBytes("MZ-stub-2"));
        Bundle.Pack(stub, zipPath, setup);

        var error = Assert.Throws<SetupException>(() => Installer.Install(OptionsFor(setup, target), progress: null, CancellationToken.None));
        Assert.Equal(ExitCodes.BadPackage, error.ExitCode);
        Assert.Equal("working-v1", File.ReadAllText(Path.Combine(target, "VrcTranslator.exe")));
        AssertNoTempSiblings(_root);
    }

    // ---- Free space and cancellation ----

    [Fact]
    public void Checks_free_space_before_unpacking()
    {
        var target = Path.Combine(_root, "app");
        var setup = PackBundle("stub-1", ("VrcTranslator.exe", "app-v1"));
        var options = OptionsFor(setup, target);
        options.GetFreeSpace = _ => 1024;

        var error = Assert.Throws<SetupException>(() => Installer.Install(options, progress: null, CancellationToken.None));
        Assert.Equal(ExitCodes.DiskFull, error.ExitCode);
        Assert.False(Directory.Exists(target));
        AssertNoTempSiblings(_root);
    }

    [Fact]
    public void Cancelled_update_leaves_old_version_working_and_cleans_up_staging()
    {
        var target = Path.Combine(_root, "app");
        var v1 = PackBundle("stub-1", ("VrcTranslator.exe", "working-v1"));
        Installer.Install(OptionsFor(v1, target), progress: null, CancellationToken.None);

        var v2 = PackBundle("stub-2", ("VrcTranslator.exe", new string('x', 200_000)));
        using var cts = new CancellationTokenSource();
        var progress = new Progress<InstallProgress>(p =>
        {
            if (p.Fraction is > 0.15) cts.Cancel();
        });
        // Use synchronous cancellation during hash/unpack via an already-cancelled or callback-cancelled token.
        cts.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() => Installer.Install(OptionsFor(v2, target), progress, cts.Token));
        Assert.Equal("working-v1", File.ReadAllText(Path.Combine(target, "VrcTranslator.exe")));
        AssertNoTempSiblings(_root);
    }

    // ---- Atomic swap and rollback ----

    [Fact]
    public void Updates_atomically_replaces_old_files_and_preserves_foreign_files()
    {
        var target = Path.Combine(_root, "app");
        var v1 = PackBundle("stub-1",
            ("VrcTranslator.exe", "exe-v1"),
            ("old-only.txt", "obsolete"),
            ("engine/old.dll", "old-dll"),
            ("engine/shared.dll", "shared-v1"));
        Installer.Install(OptionsFor(v1, target), progress: null, CancellationToken.None);

        File.WriteAllText(Path.Combine(target, "my-notes.txt"), "keep-me");
        File.WriteAllText(Path.Combine(target, "engine", "my-model.bin"), "keep-me-too");

        var v2 = PackBundle("stub-2",
            ("VrcTranslator.exe", "exe-v2"),
            ("new-only.txt", "fresh"),
            ("engine/new.dll", "new-dll"),
            ("engine/shared.dll", "shared-v2"));
        Installer.Install(OptionsFor(v2, target), progress: null, CancellationToken.None);

        Assert.Equal("exe-v2", File.ReadAllText(Path.Combine(target, "VrcTranslator.exe")));
        Assert.Equal("fresh", File.ReadAllText(Path.Combine(target, "new-only.txt")));
        Assert.Equal("new-dll", File.ReadAllText(Path.Combine(target, "engine", "new.dll")));
        Assert.Equal("shared-v2", File.ReadAllText(Path.Combine(target, "engine", "shared.dll")));
        Assert.False(File.Exists(Path.Combine(target, "old-only.txt")));
        Assert.False(File.Exists(Path.Combine(target, "engine", "old.dll")));
        Assert.Equal("keep-me", File.ReadAllText(Path.Combine(target, "my-notes.txt")));
        Assert.Equal("keep-me-too", File.ReadAllText(Path.Combine(target, "engine", "my-model.bin")));
        Assert.True(File.Exists(Path.Combine(target, InstallPaths.UninstallerName)));
        Assert.Null(Bundle.TryReadFooter(Path.Combine(target, InstallPaths.UninstallerName)));
        AssertNoTempSiblings(_root);
    }

    [Fact]
    public void Nothing_happens_to_a_folder_somewhere_else_that_a_link_leads_to()
    {
        var (target, elsewhere) = (Path.Combine(_root, "app"), Path.Combine(_root, "elsewhere"));
        Directory.CreateDirectory(Path.Combine(elsewhere, "empty"));
        File.WriteAllText(Path.Combine(elsewhere, "mine.txt"), "mine");
        Installer.Install(OptionsFor(PackBundle("stub-1", ("VrcTranslator.exe", "v1"), ("engine/a.dll", "dll")), target), progress: null, CancellationToken.None);
        Link(Path.Combine(target, "engine", "link"), elsewhere);

        Installer.Install(OptionsFor(PackBundle("stub-2", ("VrcTranslator.exe", "v2"), ("engine/b.dll", "dll")), target), progress: null, CancellationToken.None);
        Assert.Equal("mine", File.ReadAllText(Path.Combine(elsewhere, "mine.txt")));
        Assert.Equal("mine", File.ReadAllText(Path.Combine(target, "engine", "link", "mine.txt")));
        Assert.True(File.GetAttributes(Path.Combine(target, "engine", "link")).HasFlag(FileAttributes.ReparsePoint));
        AssertNoTempSiblings(_root);

        Installer.Uninstall(new UninstallOptions { InstallDir = target, NoShortcuts = true, NoRegistry = true }, progress: null, CancellationToken.None);
        Assert.False(File.Exists(Path.Combine(target, "VrcTranslator.exe")));
        Assert.True(Directory.Exists(Path.Combine(elsewhere, "empty")));
        Assert.Equal("mine", File.ReadAllText(Path.Combine(elsewhere, "mine.txt")));
    }

    [Fact]
    public void A_file_of_the_player_stays_when_the_new_version_brings_one_with_its_name()
    {
        var target = Path.Combine(_root, "app");
        var v2 = PackBundle("stub-2", ("VrcTranslator.exe", "v2"), ("engine/notes.txt", "ours"));
        Installer.Install(OptionsFor(PackBundle("stub-1", ("VrcTranslator.exe", "v1"), ("engine/a.dll", "dll")), target), progress: null, CancellationToken.None);
        File.WriteAllText(Path.Combine(target, "engine", "notes.txt"), "mine");
        File.WriteAllText(Path.Combine(target, "engine", "notes (2).txt"), "mine too");

        // The second time, the file with this name is ours, and only the others are the player's.
        for (var i = 0; i < 2; i++)
        {
            Installer.Install(OptionsFor(v2, target), progress: null, CancellationToken.None);

            Assert.Equal("ours", File.ReadAllText(Path.Combine(target, "engine", "notes.txt")));
            Assert.Equal(["mine", "mine too", "ours"], Directory.GetFiles(Path.Combine(target, "engine")).Select(File.ReadAllText).Order());
            AssertNoTempSiblings(_root);
        }
    }

    [Fact]
    public void Without_a_record_an_earlier_version_of_a_file_is_not_taken_for_one_of_the_player()
    {
        var target = Folder("app", "VrcTranslator.exe", "engine/a.dll", "my-notes.txt");

        Installer.Install(OptionsFor(PackBundle("stub", ("VrcTranslator.exe", "v1"), ("engine/a.dll", "dll")), target), progress: null, CancellationToken.None);

        Assert.Equal("v1", File.ReadAllText(Path.Combine(target, "VrcTranslator.exe")));
        Assert.Equal(["a.dll"], Directory.GetFiles(Path.Combine(target, "engine")).Select(Path.GetFileName));
        Assert.True(File.Exists(Path.Combine(target, "my-notes.txt")));
        Assert.False(File.Exists(Path.Combine(target, "VrcTranslator (2).exe")));
    }

    [Fact]
    public void A_file_of_somebody_else_that_cannot_be_moved_is_not_deleted()
    {
        var target = Path.Combine(_root, "app");
        Installer.Install(OptionsFor(PackBundle("stub-1", ("VrcTranslator.exe", "v1")), target), progress: null, CancellationToken.None);
        Directory.CreateDirectory(Path.Combine(target, "notes"));
        File.WriteAllText(Path.Combine(target, "notes", "mine.txt"), "keep-me");

        // The new version has a file where the folder with the notes would have to go.
        Installer.Install(OptionsFor(PackBundle("stub-2", ("VrcTranslator.exe", "v2"), ("notes", "a file")), target), progress: null, CancellationToken.None);

        Assert.Equal("v2", File.ReadAllText(Path.Combine(target, "VrcTranslator.exe")));
        Assert.Equal("keep-me", File.ReadAllText(Directory.EnumerateFiles(_root, "mine.txt", SearchOption.AllDirectories).Single()));
    }

    [Fact]
    public void A_folder_with_other_things_is_left_alone()
    {
        var target = Path.Combine(_root, "documents");
        Directory.CreateDirectory(target);
        File.WriteAllText(Path.Combine(target, "letter.txt"), "mine");

        Assert.Throws<SetupException>(() => Installer.Install(OptionsFor(PackBundle("stub", ("VrcTranslator.exe", "v1")), target), progress: null, CancellationToken.None));

        Assert.Equal(["letter.txt"], Directory.EnumerateFileSystemEntries(target).Select(Path.GetFileName));
    }

    [Fact]
    public void Whoever_comes_back_can_install_again_where_an_uninstall_has_left_something()
    {
        var target = Path.Combine(_root, "app");
        var options = OptionsFor(PackBundle("stub", ("VrcTranslator.exe", "v1")), target);
        options.IsOwnFolder = true;
        Installer.Install(options, progress: null, CancellationToken.None);
        File.WriteAllText(Path.Combine(target, "my-notes.txt"), "keep-me");
        // As when the uninstaller could not delete itself in the end.
        Installer.Uninstall(new UninstallOptions { InstallDir = target, CurrentExecutablePath = Path.Combine(target, InstallPaths.UninstallerName), NoShortcuts = true, NoRegistry = true }, progress: null, CancellationToken.None);
        Assert.False(Installer.IsAlreadyInstalled(target));

        Installer.Install(options, progress: null, CancellationToken.None);

        Assert.Equal("v1", File.ReadAllText(Path.Combine(target, "VrcTranslator.exe")));
        Assert.Equal("keep-me", File.ReadAllText(Path.Combine(target, "my-notes.txt")));
        AssertNoTempSiblings(_root);
    }

    [Fact]
    public void Rolls_back_to_old_version_if_final_swap_fails()
    {
        var target = Path.Combine(_root, "app");
        var v1 = PackBundle("stub-1", ("VrcTranslator.exe", "working-v1"));
        Installer.Install(OptionsFor(v1, target), progress: null, CancellationToken.None);

        var v2 = PackBundle("stub-2", ("VrcTranslator.exe", "broken-v2"));
        var options = OptionsFor(v2, target);
        var moveCount = 0;
        options.MoveDirectory = (src, dst) =>
        {
            moveCount++;
            // First move backs up target -> backup; second move stages new -> target and fails.
            if (moveCount == 2) throw new IOException("Simulated swap failure");
            Directory.Move(src, dst);
        };

        var error = Assert.Throws<SetupException>(() => Installer.Install(options, progress: null, CancellationToken.None));
        Assert.Equal(ExitCodes.Failure, error.ExitCode);
        Assert.Equal("working-v1", File.ReadAllText(Path.Combine(target, "VrcTranslator.exe")));
        AssertNoTempSiblings(_root);
    }

    // ---- What an interrupted setup and earlier versions leave behind ----

    [Fact]
    public void An_abandoned_setup_is_cleaned_up_by_the_next_one_and_nothing_else()
    {
        var target = Path.Combine(_root, "app");
        var elsewhere = Folder("elsewhere", "precious.txt");
        var id = Guid.NewGuid().ToString("N");
        var abandoned = Folder($".app.new.{id}", "engine/half.dll");
        string[] others = [Folder(".app.new.notes", "mine.txt"), Folder($".other.new.{id}", "mine.txt"), Folder($".app.old.{id}", "mine.txt"), Folder($"app.new.{id}", "mine.txt")];
        var link = Path.Combine(_root, $".app.new.{Guid.NewGuid():N}");
        Link(link, elsewhere);

        // Its room counts, or the next setup would not fit any more.
        var options = OptionsFor(PackBundle("stub", ("VrcTranslator.exe", "v1")), target);
        options.GetFreeSpace = _ => Directory.Exists(abandoned) ? 0 : long.MaxValue;
        Installer.Install(options, progress: null, CancellationToken.None);

        Assert.False(Directory.Exists(abandoned));
        Assert.All(others, folder => Assert.True(File.Exists(Path.Combine(folder, "mine.txt"))));
        Assert.True(Directory.Exists(link));
        Assert.True(File.Exists(Path.Combine(elsewhere, "precious.txt")));
    }

    [Fact]
    public void A_setup_leaves_another_one_alone_that_is_still_at_work()
    {
        var target = Path.Combine(_root, "app");
        var second = PackBundle("stub-2", ("VrcTranslator.exe", "second"));
        var started = false;
        var progress = new AtOnce(now =>
        {
            // Everything is unpacked then, and no file open by chance.
            if (started || now.CanCancel) return;
            started = true;
            Installer.Install(OptionsFor(second, target), progress: null, CancellationToken.None);
        });

        Installer.Install(OptionsFor(PackBundle("stub-1", ("VrcTranslator.exe", "first"), ("a.txt", "a"), ("b.txt", "b")), target), progress, CancellationToken.None);

        Assert.True(started);
        Assert.Equal("first", File.ReadAllText(Path.Combine(target, "VrcTranslator.exe")));
        AssertNoTempSiblings(_root);
    }

    [Fact]
    public void Libraries_unpacked_for_earlier_versions_go_with_an_update_and_with_the_program()
    {
        var target = Path.Combine(_root, "app");
        var unpacked = Path.Combine(_root, ".net", "VrcTranslator");
        var options = OptionsFor(PackBundle("stub", ("VrcTranslator.exe", "v1")), target);
        options.UnpackedDir = unpacked;
        var stranger = Folder(".net/VrcTranslator/stranger", "other.dll");
        var elsewhere = Folder("elsewhere", "sherpa-onnx-c-api.dll");
        Link(Path.Combine(unpacked, "link"), elsewhere);
        var changed = Folder(".net/VrcTranslator/changed", "sherpa-onnx-c-api.dll");
        Link(Path.Combine(changed, "link"), elsewhere);

        foreach (var work in new Action[]
        {
            () => Installer.Install(options, progress: null, CancellationToken.None),
            () => Installer.Uninstall(new UninstallOptions { InstallDir = target, UnpackedDir = unpacked, NoShortcuts = true, NoRegistry = true }, progress: null, CancellationToken.None),
        })
        {
            var earlier = Folder(".net/VrcTranslator/N9j3tiw8Xg9I", "sherpa-onnx-c-api.dll", "onnxruntime.dll", "renamed/linkage-ort.dll");
            var used = Folder(".net/VrcTranslator/0y7oH7Rg7599", "sherpa-onnx-c-api.dll", "bergamot.dll");
            // As a running copy has it: loaded, with no file open.
            var library = Path.Combine(used, "wpfgfx_cor3.dll");
            File.Copy(Path.Combine(Environment.SystemDirectory, "version.dll"), library, overwrite: true);
            var loaded = NativeLibrary.Load(library);
            try
            {
                work();
            }
            finally
            {
                NativeLibrary.Free(loaded);
            }

            Assert.False(Directory.Exists(earlier));
            Assert.Equal(3, Directory.GetFiles(used).Length);
            Assert.True(File.Exists(Path.Combine(stranger, "other.dll")));
            Assert.True(File.Exists(Path.Combine(elsewhere, "sherpa-onnx-c-api.dll")));
            Assert.True(File.Exists(Path.Combine(changed, "sherpa-onnx-c-api.dll")));
            Assert.Equal(["0y7oH7Rg7599", "changed", "link", "stranger"], Directory.GetDirectories(unpacked).Select(Path.GetFileName).Order());
        }
    }

    [Fact]
    public void Unpacked_libraries_behind_a_link_stay_and_so_do_those_of_a_trial_run()
    {
        var elsewhere = Folder("elsewhere/N9j3tiw8Xg9I", "sherpa-onnx-c-api.dll");
        Directory.CreateDirectory(Path.Combine(_root, ".net"));
        Link(Path.Combine(_root, ".net", "VrcTranslator"), Path.GetDirectoryName(elsewhere)!);
        var options = OptionsFor(PackBundle("stub", ("VrcTranslator.exe", "v1")), Path.Combine(_root, "app"));
        options.UnpackedDir = Path.Combine(_root, ".net", "VrcTranslator");

        Installer.Install(options, progress: null, CancellationToken.None);

        Assert.True(File.Exists(Path.Combine(elsewhere, "sherpa-onnx-c-api.dll")));
        Assert.Equal(InstallPaths.UnpackedDir, SetupArgs.Parse([]).UnpackedDir);
        Assert.Null(SetupArgs.Parse(["/D=C:\\trial"]).UnpackedDir);
    }

    // ---- Uninstall ----

    [Theory]
    [InlineData("app/VrcTranslator.exe")]
    [InlineData("data/models/voice.onnx")]
    public void A_second_try_finishes_an_uninstall_that_a_file_in_use_has_stopped(string inUse)
    {
        var (target, data) = (Path.Combine(_root, "app"), Folder("data", "config.json", "models/voice.onnx"));
        Installer.Install(OptionsFor(PackBundle("stub", ("LICENSE.txt", "text"), ("VrcTranslator.exe", "app"), ("engine/a.dll", "dll")), target), progress: null, CancellationToken.None);
        var uninstaller = Path.Combine(target, InstallPaths.UninstallerName);
        UninstallResult Try() => Installer.Uninstall(new UninstallOptions
        {
            InstallDir = target,
            CurrentExecutablePath = uninstaller,
            DataDir = data,
            DeleteDataDir = true,
            AllowsTouchingDataFolder = true,
            NoShortcuts = true,
            NoRegistry = true,
        }, progress: null, CancellationToken.None);

        using (File.Open(Path.Combine(_root, inUse), FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.True(Assert.Throws<SetupException>(Try).CanRetry);
        // Started from Windows' list of installed programs again, it still knows what it is.
        Assert.True(File.Exists(uninstaller));
        Assert.True(Installer.IsAlreadyInstalled(target));

        var result = Try();
        Assert.Equal(uninstaller, result.SelfDeleteExecutable);
        Assert.True(result.DeletedDataDir);
        Assert.False(Directory.Exists(data));
        Assert.Equal([InstallPaths.UninstallerName], Directory.EnumerateFileSystemEntries(target).Select(Path.GetFileName));
    }

    [Fact]
    public void Uninstall_removes_installed_files_and_empty_folders_while_leaving_foreign_files_alone()
    {
        var target = Path.Combine(_root, "app");
        var setup = PackBundle("stub-1",
            ("VrcTranslator.exe", "app"),
            ("engine/a.dll", "dll-a"),
            ("extra/only-ours.txt", "ours"));
        Installer.Install(OptionsFor(setup, target), progress: null, CancellationToken.None);

        var foreignRoot = Path.Combine(target, "somebody-else.txt");
        var foreignNested = Path.Combine(target, "engine", "custom.txt");
        File.WriteAllText(foreignRoot, "do-not-delete");
        File.WriteAllText(foreignNested, "do-not-delete-either");

        var result = Installer.Uninstall(new UninstallOptions
        {
            InstallDir = target,
            CurrentExecutablePath = Path.Combine(_root, "external-runner.exe"),
            NoShortcuts = true,
            NoRegistry = true,
        }, progress: null, CancellationToken.None);

        Assert.Null(result.SelfDeleteExecutable);
        Assert.False(File.Exists(Path.Combine(target, "VrcTranslator.exe")));
        Assert.False(File.Exists(Path.Combine(target, "engine", "a.dll")));
        Assert.False(File.Exists(Path.Combine(target, InstallPaths.UninstallerName)));
        Assert.False(File.Exists(Path.Combine(target, InstallPaths.InstalledFilesName)));
        Assert.False(Directory.Exists(Path.Combine(target, "extra")));
        Assert.Equal("do-not-delete", File.ReadAllText(foreignRoot));
        Assert.Equal("do-not-delete-either", File.ReadAllText(foreignNested));
    }

    [Fact]
    public void Uninstall_removes_install_folder_completely_when_nothing_else_remains()
    {
        var target = Path.Combine(_root, "clean-app");
        var setup = PackBundle("stub-1", ("VrcTranslator.exe", "app"), ("engine/a.dll", "dll"));
        Installer.Install(OptionsFor(setup, target), progress: null, CancellationToken.None);

        Installer.Uninstall(new UninstallOptions
        {
            InstallDir = target,
            CurrentExecutablePath = Path.Combine(_root, "external-runner.exe"),
            NoShortcuts = true,
            NoRegistry = true,
        }, progress: null, CancellationToken.None);

        Assert.False(Directory.Exists(target));
    }

    [Fact]
    public void Uninstall_refuses_tampered_manifest_entries_outside_install_folder()
    {
        var target = Path.Combine(_root, "app");
        var outside = Path.Combine(_root, "outside.txt");
        File.WriteAllText(outside, "precious");

        var setup = PackBundle("stub-1", ("VrcTranslator.exe", "app"));
        Installer.Install(OptionsFor(setup, target), progress: null, CancellationToken.None);
        File.AppendAllText(Path.Combine(target, InstallPaths.InstalledFilesName), "../outside.txt\n");

        Installer.Uninstall(new UninstallOptions
        {
            InstallDir = target,
            CurrentExecutablePath = Path.Combine(_root, "external-runner.exe"),
            NoShortcuts = true,
            NoRegistry = true,
        }, progress: null, CancellationToken.None);

        Assert.Equal("precious", File.ReadAllText(outside));
    }

    [Fact]
    public void Uninstall_never_touches_data_folder_unless_allowed_and_requested()
    {
        var target = Path.Combine(_root, "app");
        var fakeData = Path.Combine(_root, "fake-data");
        Directory.CreateDirectory(fakeData);
        File.WriteAllText(Path.Combine(fakeData, "config.json"), "{}");

        var setup = PackBundle("stub-1", ("VrcTranslator.exe", "app"));
        Installer.Install(OptionsFor(setup, target), progress: null, CancellationToken.None);

        var kept = Installer.Uninstall(new UninstallOptions
        {
            InstallDir = target,
            CurrentExecutablePath = Path.Combine(_root, "external-runner.exe"),
            DataDir = fakeData,
            DeleteDataDir = true,
            AllowsTouchingDataFolder = false,
            NoShortcuts = true,
            NoRegistry = true,
        }, progress: null, CancellationToken.None);

        Assert.False(kept.DeletedDataDir);
        Assert.True(File.Exists(Path.Combine(fakeData, "config.json")));

        Installer.Install(OptionsFor(setup, target), progress: null, CancellationToken.None);
        var deleted = Installer.Uninstall(new UninstallOptions
        {
            InstallDir = target,
            CurrentExecutablePath = Path.Combine(_root, "external-runner.exe"),
            DataDir = fakeData,
            DeleteDataDir = true,
            AllowsTouchingDataFolder = true,
            NoShortcuts = true,
            NoRegistry = true,
        }, progress: null, CancellationToken.None);

        Assert.True(deleted.DeletedDataDir);
        Assert.False(Directory.Exists(fakeData));
    }

    [Fact]
    public void Uninstall_without_manifest_refuses_to_delete_anything()
    {
        var target = Path.Combine(_root, "not-installed");
        Directory.CreateDirectory(target);
        var stray = Path.Combine(target, "keep.txt");
        File.WriteAllText(stray, "stay");

        var error = Assert.Throws<SetupException>(() => Installer.Uninstall(new UninstallOptions
        {
            InstallDir = target,
            NoShortcuts = true,
            NoRegistry = true,
        }, progress: null, CancellationToken.None));

        Assert.Equal(ExitCodes.NotInstalled, error.ExitCode);
        Assert.True(File.Exists(stray));
    }

    // ---- Shortcuts, args and texts ----

    [Fact]
    public void Creates_and_reads_shortcut_in_temp_folder()
    {
        var target = Path.Combine(_root, "VrcTranslator.exe");
        var link = Path.Combine(_root, "VRChat 语音翻译.lnk");
        File.WriteAllText(target, "exe");

        Shortcuts.Create(link, target, _root, "VRChat 语音翻译");
        Assert.True(File.Exists(link));
        Assert.Equal(target, Shortcuts.ReadTarget(link), StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public void An_update_gives_icons_with_an_earlier_name_the_new_one()
    {
        var (install, desktop) = (Path.Combine(_root, "app"), Path.Combine(_root, "desktop"));
        Directory.CreateDirectory(install);
        Directory.CreateDirectory(desktop);
        var target = Path.Combine(install, InstallPaths.AppExeName);
        var foreign = Path.Combine(_root, "other.exe");
        File.WriteAllText(target, "exe");
        File.WriteAllText(foreign, "exe");
        var (own, others) = (Path.Combine(desktop, "VRChat 语音翻译.lnk"), Path.Combine(desktop, "VRChat Voice Translator.lnk"));
        Shortcuts.Create(own, target, install, "before");
        // Somebody else's icon that only happens to have the name.
        Shortcuts.Create(others, foreign, _root, "other");

        var created = Assert.Single(Shortcuts.CreateIn([desktop], install, InstallPaths.ProductName));

        Assert.Equal(Path.Combine(desktop, "Linkage VRC Translator.lnk"), created);
        Assert.Equal(target, Shortcuts.ReadTarget(created), StringComparer.OrdinalIgnoreCase);
        Assert.False(File.Exists(own));
        Assert.True(File.Exists(others));
    }

    [Fact]
    public void The_setup_and_the_program_have_the_same_name() => Assert.Equal(Product.Name, InstallPaths.ProductName);

    [Fact]
    public void Parses_silent_and_test_command_line_options()
    {
        var parsed = SetupArgs.Parse(["/S", "/NOSHORTCUTS", "/NOREGISTRY", "/D=C:\\Temp\\My App"]);
        Assert.True(parsed.Silent);
        Assert.True(parsed.NoShortcuts);
        Assert.True(parsed.NoRegistry);
        Assert.Equal("C:\\Temp\\My App", parsed.CustomDirectory);
        Assert.False(parsed.AllowsTouchingDataFolder);

        var defaults = SetupArgs.Parse([]);
        Assert.False(defaults.Silent);
        Assert.True(defaults.AllowsTouchingDataFolder);
    }

    [Theory]
    [InlineData("zh-CN", "zh")]
    [InlineData("zh-SG", "zh")]
    [InlineData("zh-TW", "zh-tw")]
    [InlineData("zh-Hant-HK", "zh-tw")]
    [InlineData("ja-JP", "ja")]
    [InlineData("ko-KR", "ko")]
    [InlineData("en-US", "en")]
    [InlineData("de-DE", "en")]
    [InlineData("", "en")]
    public void Setup_texts_follow_Windows_display_language(string windows, string expected) =>
        Assert.Equal(expected, SetupTexts.Closest(windows));

    [Fact]
    public void Every_setup_text_has_all_languages_and_matching_placeholders()
    {
        var expectedLanguages = new[] { SetupTexts.Traditional, SetupTexts.English, SetupTexts.Japanese, SetupTexts.Korean }.Order().ToArray();
        Assert.All(SetupTexts.AllEntries, entry =>
        {
            Assert.DoesNotContain("国内", entry.Key);
            Assert.Equal(expectedLanguages, entry.Value.Keys.Order().ToArray());
            var originalSlots = SlotPattern().Matches(entry.Key).Select(m => m.Value).Order().ToArray();
            Assert.All(entry.Value.Values, translation =>
            {
                Assert.False(string.IsNullOrWhiteSpace(translation));
                Assert.DoesNotContain("国内", translation);
                Assert.Equal(originalSlots, SlotPattern().Matches(translation).Select(m => m.Value).Order().ToArray());
            });
        });
    }

    // ---- Helpers ----

    private InstallOptions OptionsFor(string setupExe, string targetDir) => new()
    {
        SetupExecutablePath = setupExe,
        TargetDir = targetDir,
        NoShortcuts = true,
        NoRegistry = true,
    };

    private string PackBundle(string stubText, params (string Name, string Content)[] files) =>
        PackBundle(Encoding.ASCII.GetBytes(stubText), files);

    private string PackBundle(byte[] stubBytes, params (string Name, string Content)[] files)
    {
        var id = Guid.NewGuid().ToString("N");
        var stubPath = Path.Combine(_root, $"stub-{id}.exe");
        var zipPath = Path.Combine(_root, $"payload-{id}.zip");
        var outPath = Path.Combine(_root, $"setup-{id}.exe");
        File.WriteAllBytes(stubPath, stubBytes);

        using (var archive = ZipFile.Open(zipPath, ZipArchiveMode.Create))
        {
            foreach (var (name, content) in files)
            {
                var entry = archive.CreateEntry(name);
                using var writer = new StreamWriter(entry.Open(), Encoding.UTF8);
                writer.Write(content);
            }
        }
        Bundle.Pack(stubPath, zipPath, outPath);
        return outPath;
    }

    private string Folder(string name, params string[] files)
    {
        var folder = Path.Combine(_root, name);
        foreach (var file in files.Select(file => Path.Combine(folder, file)))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, "x");
        }
        return folder;
    }

    /// <summary>A junction, which needs no special rights.</summary>
    private static void Link(string path, string target)
    {
        using var process = Process.Start(new ProcessStartInfo("cmd.exe", $"/d /c mklink /J \"{Path.GetFullPath(path)}\" \"{Path.GetFullPath(target)}\"") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true })!;
        process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
    }

    private sealed class AtOnce(Action<InstallProgress> report) : IProgress<InstallProgress>
    {
        public void Report(InstallProgress value) => report(value);
    }

    private static void AssertNoTempSiblings(string parentDir) =>
        Assert.Empty(Directory.GetDirectories(parentDir, ".*.new.*").Concat(Directory.GetDirectories(parentDir, ".*.old.*")));

    [GeneratedRegex(@"\{\d+\}")]
    private static partial Regex SlotPattern();

    [Fact]
    public void New_players_get_a_folder_with_the_name_they_know_and_earlier_ones_keep_theirs()
    {
        var programs = Directory.CreateTempSubdirectory("programs").FullName;
        try
        {
            Assert.Equal(Path.Combine(programs, "Linkage VRC Translator"), InstallPaths.ChooseInstallDir(programs));
            // An empty folder that is left over is no program.
            var earlier = Directory.CreateDirectory(Path.Combine(programs, "VrcTranslator")).FullName;
            Assert.Equal(Path.Combine(programs, "Linkage VRC Translator"), InstallPaths.ChooseInstallDir(programs));
            File.WriteAllText(Path.Combine(earlier, "VrcTranslator.exe"), "");
            Assert.Equal(earlier, InstallPaths.ChooseInstallDir(programs));
        }
        finally
        {
            Directory.Delete(programs, recursive: true);
        }
        Assert.True(InstallPaths.IsDefaultInstallDir(InstallPaths.DefaultInstallDir));
        Assert.False(InstallPaths.IsDefaultInstallDir(programs));
    }
}
