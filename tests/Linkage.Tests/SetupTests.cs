using System.IO.Compression;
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
    [InlineData("uninstall.exe")]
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

    // ---- Uninstall ----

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
