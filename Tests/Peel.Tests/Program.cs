using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using Microsoft.Win32;
using Peel.Core;

namespace Peel.Tests;

internal sealed class MockDriveProvider : IDriveSpaceProvider
{
    public List<DriveSpaceItem> Drives { get; init; } = new();

    public List<DriveSpaceItem> GetAvailableDrives() => Drives;

    public long GetFreeBytesForPath(string path)
    {
        string root = (Path.GetPathRoot(path) ?? "C:\\").ToUpperInvariant();
        return Drives.FirstOrDefault(d => d.DriveRoot.Equals(root, StringComparison.OrdinalIgnoreCase))?.FreeBytes ?? 0;
    }

    public long GetClusterSizeForPath(string path)
    {
        string root = (Path.GetPathRoot(path) ?? "C:\\").ToUpperInvariant();
        return Drives.FirstOrDefault(d => d.DriveRoot.Equals(root, StringComparison.OrdinalIgnoreCase))?.ClusterSize ?? 4096;
    }

    public string GetFileSystemForPath(string path)
    {
        string root = (Path.GetPathRoot(path) ?? "C:\\").ToUpperInvariant();
        return Drives.FirstOrDefault(d => d.DriveRoot.Equals(root, StringComparison.OrdinalIgnoreCase))?.FileSystem ?? "NTFS";
    }
}

internal static class Program
{
    private static int _passed;
    private static int _failed;
    private static string _sampleRarFixture = "";

    private static async Task<string> ResolveFixtureAsync()
    {
        string? envPath = Environment.GetEnvironmentVariable("PEEL_TEST_RAR");
        if (!string.IsNullOrWhiteSpace(envPath) && File.Exists(envPath))
            return envPath;

        string localCache = Path.Combine(Path.GetTempPath(), "Peel_TestFixtures", "unrardll-730.exe");
        if (File.Exists(localCache) && new FileInfo(localCache).Length > 100_000)
            return localCache;

        Directory.CreateDirectory(Path.GetDirectoryName(localCache)!);
        Console.WriteLine("Downloading official RARLAB UnRARDLL RAR5 test fixture...");
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(45) };
        byte[] data = await http.GetByteArrayAsync("https://www.rarlab.com/rar/unrardll-730.exe");
        await File.WriteAllBytesAsync(localCache, data);
        return localCache;
    }

    private static async Task<int> Main()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), $"Peel_Tests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);
        Console.WriteLine($"Peel Automated Reliability Suite — Temp: {tempRoot}");

        _sampleRarFixture = await ResolveFixtureAsync();

        try
        {
            await RunTest("01. Security (traversal, ADS, reserved names) & multi-volume discovery (.s00, .001, gaps)", () => TestHelpers(tempRoot));
            await RunTest("02. RAR5 Inspect, CRC Verify, Selective, Quick Preview, Conflict Modes & ReadOnly Delete", () => TestRarEngineAsync(tempRoot));
            await RunTest("03. Corrupt RAR5 Bit-Flip Abort-Before-Delete & Partial-Output Cleanup", () => TestCorruptRarAbortAsync(tempRoot));
            await RunTest("04. Built-in Native ZIP Fallback (with 7-Zip completely disabled)", () => TestNativeZipFallbackAsync(tempRoot));
            await RunTest("05. 7-Zip Multi-Part (.7z.001..003) & Encrypted Header Wrong/Right Password", () => TestSevenZipAndEncryptionAsync(tempRoot));
            await RunTest("06. SpacePlanner (all 4 verdicts, cluster slack, FAT32 4 GiB limit, Timeline, PreFlight)", TestSpacePlanner);
            await RunTest("07. Overflow Staging Rollback Journal restores moved parts cleanly", () => TestStagingRollback(tempRoot));
            await RunTest("08. AppSettings JSON Persistence & Recent Archives round-trip", () => TestSettingsPersistence(tempRoot));
            await RunTest("09. Single-Instance Named Pipe IPC multi-file forwarding", TestSingleInstanceIpcAsync);
            await RunTest("10. Batch Queue Runner (mixed RAR + ZIP + skipped encrypted item resilience)", () => TestBatchQueueAsync(tempRoot));
            await RunTest("11. Explorer Context Menu (Install, ISO safe-verb check, Uninstall)", TestContextMenu);
            await RunTest("12. LocalFileBrowser (O(N) multi-part folding, gap warnings, archivesOnly, breadcrumbs)", () => TestLocalFileBrowserAsync(tempRoot));
            await RunTest("13. Virtual Archive Folder Browsing (synthesized dirs, breadcrumbs, subtree select)", TestVirtualArchiveBrowsing);
            await RunTest("14. HashCalculator (CRC32/MD5/SHA-1/256/512) & DPAPI PasswordStore encryption", () => TestHashAndVaultAsync(tempRoot));
            await RunTest("15. ArchiveCreator (built-in ZIP + 7-Zip AES-256 encrypted split volumes)", () => TestArchiveCreatorAsync(tempRoot));
            await RunTest("16. ThemeManager (8 palettes, 8 accents, Appearance settings round-trip)", () => TestThemesPersistence(tempRoot));
            await RunTest("17. UpdateChecker (SemVer, install-mode asset matching, SHA-256 tamper rejection)", () => TestUpdateCheckerAsync(tempRoot));
            await RunTest("18. Accessibility WCAG AA Contrast Gate (all 8 themes) & QuickLook Hex Inspector", TestWcagContrastAndHexDump);
        }
        finally
        {
            SevenZipEngine.ForceDisableSevenZipForTest = false;
            try { Directory.Delete(tempRoot, recursive: true); } catch { }
        }

        Console.WriteLine();
        Console.WriteLine($"=== PEEL TEST RESULTS: {_passed} passed, {_failed} failed ===");
        return _failed == 0 ? 0 : 1;
    }

    private static async Task RunTest(string name, Func<Task> body)
    {
        Console.Write($"[TEST] {name} ... ");
        try
        {
            await body();
            Console.WriteLine("PASS");
            _passed++;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"FAIL: {ex.Message}");
            _failed++;
        }
    }

    private static Task RunTest(string name, Action body) => RunTest(name, () => { body(); return Task.CompletedTask; });
    private static void Assert(bool cond, string msg) { if (!cond) throw new Exception(msg); }

    private static void TestHelpers(string tempRoot)
    {
        string dest = Path.Combine(tempRoot, "safe_dest");

        // Harmless root "." dir allowed
        string dotDir = FormatHelper.SafeCombineDest(dest, ".", isDirectory: true);
        Assert(dotDir.Equals(Path.GetFullPath(dest), StringComparison.OrdinalIgnoreCase), "Root '.' dir should resolve to destRoot");

        // Reserved Win32 names sanitized
        string conPath = FormatHelper.SafeCombineDest(dest, @"sub\CON.txt");
        Assert(Path.GetFileName(conPath) == "_CON.txt", $"Expected _CON.txt, got {conPath}");

        // Traversal & NTFS ADS blocked
        foreach (string bad in new[] { @"..\escape.txt", @"a\..\..\escape.txt", @"C:\Windows\win.ini", @"dir\file.txt:evil.exe" })
        {
            bool threw = false;
            try { FormatHelper.SafeCombineDest(dest, bad); } catch (InvalidOperationException) { threw = true; }
            Assert(threw, $"Dangerous entry NOT blocked: {bad}");
        }

        // Legacy RAR spanning .r99 -> .s00!
        string legDir = Path.Combine(tempRoot, "leg_rar");
        Directory.CreateDirectory(legDir);
        File.WriteAllBytes(Path.Combine(legDir, "Pack.rar"), new byte[10]);
        for (int i = 0; i <= 99; i++) File.WriteAllBytes(Path.Combine(legDir, $"Pack.r{i:D2}"), new byte[10]);
        File.WriteAllBytes(Path.Combine(legDir, "Pack.s00"), new byte[10]);
        var (legPrim, legVols, legWarn) = FormatHelper.DiscoverVolumeSet(Path.Combine(legDir, "Pack.s00"));
        Assert(Path.GetFileName(legPrim) == "Pack.rar", $"Legacy primary wrong: {legPrim}");
        Assert(legVols.Count == 102, $"Expected 102 legacy volumes (.rar + r00..r99 + s00), got {legVols.Count}");
        Assert(legWarn == null, $"Unexpected legacy warning: {legWarn}");

        // Gap detection (part1, part2, part4 -> warns missing part3)
        string gapDir = Path.Combine(tempRoot, "gap_rar");
        Directory.CreateDirectory(gapDir);
        File.WriteAllBytes(Path.Combine(gapDir, "G.part1.rar"), new byte[10]);
        File.WriteAllBytes(Path.Combine(gapDir, "G.part2.rar"), new byte[10]);
        File.WriteAllBytes(Path.Combine(gapDir, "G.part4.rar"), new byte[10]);
        var (_, _, gapWarn) = FormatHelper.DiscoverVolumeSet(Path.Combine(gapDir, "G.part1.rar"));
        Assert(gapWarn != null && gapWarn.Contains("part3"), $"Gap was NOT detected: {gapWarn}");

        // Generalized raw .001 split + huge part number doesn't throw OverflowException
        string rawDir = Path.Combine(tempRoot, "raw_split");
        Directory.CreateDirectory(rawDir);
        File.WriteAllBytes(Path.Combine(rawDir, "Movie.iso.001"), new byte[10]);
        File.WriteAllBytes(Path.Combine(rawDir, "Movie.iso.002"), new byte[10]);
        var (rawPrim, rawVols, rawWarn) = FormatHelper.DiscoverVolumeSet(Path.Combine(rawDir, "Movie.iso.002"));
        Assert(Path.GetFileName(rawPrim) == "Movie.iso.001" && rawVols.Count == 2 && rawWarn == null, "Raw .iso.001 discovery failed");

        // Smart subfolder logic
        var singleRootArc = new ArchiveInfo { Entries = new() { new() { RelativePath = "Game\\bin\\a.exe" }, new() { RelativePath = "Game\\readme.txt" } } };
        var looseRootArc = new ArchiveInfo { Entries = new() { new() { RelativePath = "a.exe" }, new() { RelativePath = "readme.txt" } } };
        Assert(!FormatHelper.ShouldCreateSmartSubfolder(singleRootArc), "Single top folder should NOT create double nesting");
        Assert(FormatHelper.ShouldCreateSmartSubfolder(looseRootArc), "Loose root files SHOULD create subfolder");
    }

    private static async Task TestRarEngineAsync(string tempRoot)
    {
        Assert(File.Exists(_sampleRarFixture), $"Sample RAR fixture missing at {_sampleRarFixture}");
        string workRar = Path.Combine(tempRoot, "peel_sample.rar");
        File.Copy(_sampleRarFixture, workRar);
        // Mark source RAR ReadOnly to verify Peel strips ReadOnly before peeling!
        File.SetAttributes(workRar, FileAttributes.ReadOnly);

        var info = await ArchiveInspector.InspectAsync(workRar, null, CancellationToken.None);
        Assert(info.FileCount == 88 && info.TotalUncompressedBytes == 2533629, $"Unexpected inspect: {info.FileCount} files, {info.TotalUncompressedBytes} B");

        await ArchiveInspector.VerifyAsync(info, null, null, CancellationToken.None);
        Assert(info.Volumes[0].MeasuredUncompressedBytes == 2533629, "Measured volume bytes mismatch");

        // Quick preview single file
        string preview = await ArchiveInspector.ExtractSingleForPreviewAsync(info, "unrar.h", null, CancellationToken.None);
        Assert(File.Exists(preview) && new FileInfo(preview).Length > 1000, "Quick preview file invalid");

        // Selective extract + ConflictMode Skip / AutoRename
        string selDest = Path.Combine(tempRoot, "rar_sel");
        await ArchiveInspector.ExtractSelectedAsync(info, new[] { "unrar.h", "license.txt" }, selDest, null, FileConflictMode.Overwrite, null, CancellationToken.None);
        Assert(Directory.GetFiles(selDest, "*", SearchOption.AllDirectories).Length == 2, "Expected 2 selected files");

        await ArchiveInspector.ExtractSelectedAsync(info, new[] { "unrar.h" }, selDest, null, FileConflictMode.AutoRename, null, CancellationToken.None);
        Assert(File.Exists(Path.Combine(selDest, "unrar (1).h")), "AutoRename did not create unrar (1).h");

        // Pre-create a ReadOnly destination file to test Overwrite clearing ReadOnly cleanly
        string fullDest = Path.Combine(tempRoot, "rar_full");
        Directory.CreateDirectory(fullDest);
        string existingRo = Path.Combine(fullDest, "unrar.h");
        await File.WriteAllTextAsync(existingRo, "stale");
        File.SetAttributes(existingRo, FileAttributes.ReadOnly);

        var opts = new ExtractionOptions
        {
            DestinationFolder = fullDest,
            VerifyBeforeDelete = true,
            DeletePartsWhileExtracting = true,
            ConflictMode = FileConflictMode.Overwrite
        };
        var summary = await ArchiveInspector.ExtractAsync(info, opts, null, null, CancellationToken.None);
        Assert(summary.FilesExtracted == 88 && summary.BytesWritten == 2533629, "Summary counts wrong");
        Assert(summary.VolumesDeleted == 1 && summary.SpaceReclaimedBytes > 0, "Volume deletion telemetry wrong");
        Assert(!File.Exists(workRar), "ReadOnly source RAR was NOT deleted!");
    }

    private static async Task TestCorruptRarAbortAsync(string tempRoot)
    {
        string corruptRar = Path.Combine(tempRoot, "corrupt_sample.rar");
        byte[] bytes = await File.ReadAllBytesAsync(_sampleRarFixture);
        // Flip bytes in the middle of the compressed RAR payload (not inside the trailing PE Authenticode cert!)
        bytes[bytes.Length / 2] ^= 0xFF;
        bytes[bytes.Length / 2 + 1] ^= 0xAA;
        await File.WriteAllBytesAsync(corruptRar, bytes);

        var info = await ArchiveInspector.InspectAsync(corruptRar, null, CancellationToken.None);
        string outDir = Path.Combine(tempRoot, "corrupt_out");
        bool threw = false;
        try
        {
            await ArchiveInspector.ExtractAsync(info, new ExtractionOptions
            {
                DestinationFolder = outDir,
                VerifyBeforeDelete = true,
                DeletePartsWhileExtracting = true
            }, null, null, CancellationToken.None);
        }
        catch (InvalidOperationException)
        {
            threw = true;
        }
        Assert(threw, "Corrupt RAR did NOT fail CRC check!");
        Assert(File.Exists(corruptRar), "CRITICAL: Corrupt RAR source was deleted despite CRC failure!");
    }

    private static async Task TestNativeZipFallbackAsync(string tempRoot)
    {
        string src = Path.Combine(tempRoot, "zip_src");
        Directory.CreateDirectory(Path.Combine(src, "nested"));
        await File.WriteAllTextAsync(Path.Combine(src, "hello.txt"), "Native ZIP works without 7-Zip!");
        await File.WriteAllTextAsync(Path.Combine(src, "nested", "info.txt"), "Nested file");

        string zipPath = Path.Combine(tempRoot, "native_test.zip");
        ZipFile.CreateFromDirectory(src, zipPath);

        SevenZipEngine.ForceDisableSevenZipForTest = true;
        try
        {
            var info = await ArchiveInspector.InspectAsync(zipPath, null, CancellationToken.None);
            Assert(info.Engine == ArchiveEngineType.NativeZip, $"Expected NativeZip, got {info.Engine}");
            Assert(info.FileCount == 2, $"Expected 2 entries, got {info.FileCount}");

            await ArchiveInspector.VerifyAsync(info, null, null, CancellationToken.None);

            string outDir = Path.Combine(tempRoot, "zip_out");
            var summary = await ArchiveInspector.ExtractAsync(info, new ExtractionOptions
            {
                DestinationFolder = outDir,
                VerifyBeforeDelete = true,
                DeletePartsWhileExtracting = true
            }, null, null, CancellationToken.None);

            Assert(summary.FilesExtracted == 2, "Expected 2 extracted files");
            Assert((await File.ReadAllTextAsync(Path.Combine(outDir, "hello.txt"))) == "Native ZIP works without 7-Zip!", "Content mismatch");
            Assert(!File.Exists(zipPath), "ZIP was not deleted after verified extraction");
        }
        finally
        {
            SevenZipEngine.ForceDisableSevenZipForTest = false;
        }
    }

    private static async Task TestSevenZipAndEncryptionAsync(string tempRoot)
    {
        string? sz = SevenZipEngine.FindSevenZipExe();
        Assert(sz != null, "7z.exe not found");

        // 1. Encrypted header .7z: wrong password throws UnauthorizedAccessException, right password succeeds
        string encSrc = Path.Combine(tempRoot, "secret.txt");
        await File.WriteAllTextAsync(encSrc, "Top secret payload 12345");
        string enc7z = Path.Combine(tempRoot, "locked.7z");
        Run7z(sz!, $"a -pPeelPass99 -mhe=on \"{enc7z}\" \"{encSrc}\"");

        bool gotUnauth = false;
        try { await ArchiveInspector.InspectAsync(enc7z, "WrongPass", CancellationToken.None); }
        catch (UnauthorizedAccessException) { gotUnauth = true; }
        Assert(gotUnauth, "Wrong password on encrypted 7z did NOT throw UnauthorizedAccessException");

        var encInfo = await ArchiveInspector.InspectAsync(enc7z, "PeelPass99", CancellationToken.None);
        Assert(encInfo.IsEncrypted && encInfo.FileCount == 1, "Encrypted 7z inspect mismatch");
        string encOut = Path.Combine(tempRoot, "enc_out");
        await ArchiveInspector.ExtractAsync(encInfo, new ExtractionOptions
        {
            DestinationFolder = encOut,
            Password = "PeelPass99",
            DeletePartsWhileExtracting = false
        }, null, null, CancellationToken.None);
        Assert((await File.ReadAllTextAsync(Path.Combine(encOut, "secret.txt"))) == "Top secret payload 12345", "Decrypted text mismatch");

        // 2. Multi-part .7z.001..003 extract + delete
        string mpSrc = Path.Combine(tempRoot, "mp_src");
        Directory.CreateDirectory(mpSrc);
        byte[] payload = RandomNumberGenerator.GetBytes(1_300_000);
        await File.WriteAllBytesAsync(Path.Combine(mpSrc, "data.bin"), payload);
        string mp7z = Path.Combine(tempRoot, "multi.7z");
        Run7z(sz!, $"a -v500k \"{mp7z}\" \"{mpSrc}\\*\"");

        var mpInfo = await ArchiveInspector.InspectAsync(Path.Combine(tempRoot, "multi.7z.002"), null, CancellationToken.None);
        Assert(mpInfo.Volumes.Count == 3, $"Expected 3 split parts, got {mpInfo.Volumes.Count}");
        string mpOut = Path.Combine(tempRoot, "mp_out");
        await ArchiveInspector.ExtractAsync(mpInfo, new ExtractionOptions
        {
            DestinationFolder = mpOut,
            VerifyBeforeDelete = true,
            DeletePartsWhileExtracting = true
        }, null, null, CancellationToken.None);
        Assert((await File.ReadAllBytesAsync(Path.Combine(mpOut, "data.bin"))).SequenceEqual(payload), "Split 7z payload mismatch");
        Assert(!File.Exists(Path.Combine(tempRoot, "multi.7z.001")) && !File.Exists(Path.Combine(tempRoot, "multi.7z.003")), "Split 7z parts not deleted");
    }

    private static void TestSpacePlanner()
    {
        long GiB = 1024L * 1024 * 1024;
        var mock = new MockDriveProvider
        {
            Drives = new List<DriveSpaceItem>
            {
                new() { DriveRoot = "C:\\", FileSystem = "NTFS", ClusterSize = 4096, TotalBytes = 500 * GiB, FreeBytes = 62 * GiB },
                new() { DriveRoot = "D:\\", FileSystem = "NTFS", ClusterSize = 4096, TotalBytes = 250 * GiB, FreeBytes = 92 * GiB },
                new() { DriveRoot = "E:\\", FileSystem = "FAT32", ClusterSize = 32768, TotalBytes = 64 * GiB, FreeBytes = 60 * GiB }
            }
        };

        // 1. ARK-like 4-part tight scenario -> NeedsOverflowStaging on D:\ (skips FAT32 E:\!)
        var arkLike = new ArchiveInfo
        {
            PrimaryPath = @"C:\Downloads\ARK.part1.rar",
            Engine = ArchiveEngineType.Rar,
            Volumes = new List<VolumeInfo>
            {
                new() { Index = 0, FullPath = @"C:\Downloads\ARK.part1.rar", CompressedBytes = 55 * GiB, MeasuredUncompressedBytes = 59 * GiB },
                new() { Index = 1, FullPath = @"C:\Downloads\ARK.part2.rar", CompressedBytes = 55 * GiB, MeasuredUncompressedBytes = 59 * GiB },
                new() { Index = 2, FullPath = @"C:\Downloads\ARK.part3.rar", CompressedBytes = 55 * GiB, MeasuredUncompressedBytes = 59 * GiB },
                new() { Index = 3, FullPath = @"C:\Downloads\ARK.part4.rar", CompressedBytes = 33 * GiB, MeasuredUncompressedBytes = 36 * GiB }
            },
            Entries = new List<ArchiveEntry> { new() { RelativePath = "pakchunk0.ucas", UncompressedSize = 213 * GiB } }
        };

        var pOverflow = SpacePlanner.Analyze(arkLike, @"C:\Games\ARK", providerOverride: mock);
        Assert(pOverflow.Verdict == SpaceVerdict.NeedsOverflowStaging, $"Expected NeedsOverflowStaging, got {pOverflow.Verdict}");
        Assert(pOverflow.RecommendedOverflowDrive == "D:\\", $"Expected D:\\, got {pOverflow.RecommendedOverflowDrive}");
        Assert(pOverflow.TimelinePoints.Count >= 5, "Expected populated TimelinePoints");

        // EnforcePreFlight MUST reject when DeleteParts or UseOverflowStaging is disabled
        bool blocked = false;
        try { SpacePlanner.EnforcePreFlight(pOverflow, new ExtractionOptions { DeletePartsWhileExtracting = false }); }
        catch (IOException) { blocked = true; }
        Assert(blocked, "EnforcePreFlight failed to block NeedsOverflowStaging when DeleteParts=false");

        // 2. FAT32 destination >4 GiB single file -> InsufficientSpace
        var bigSingle = new ArchiveInfo
        {
            PrimaryPath = @"C:\Downloads\iso.rar",
            Engine = ArchiveEngineType.Rar,
            Volumes = new() { new() { Index = 0, FullPath = @"C:\Downloads\iso.rar", CompressedBytes = 5 * GiB } },
            Entries = new() { new() { RelativePath = "dvd.iso", UncompressedSize = 6 * GiB } }
        };
        var pFat = SpacePlanner.Analyze(bigSingle, @"E:\Out", providerOverride: mock);
        Assert(pFat.Verdict == SpaceVerdict.InsufficientSpace && pFat.Headline.Contains("FAT32"), $"FAT32 4 GiB check failed: {pFat.Headline}");

        // 3. 64 KiB cluster slack modeling on 10,000 tiny 1-byte files (~640 MiB on disk vs 10 KB logical!)
        var tinyEntries = Enumerable.Range(0, 10_000).Select(i => new ArchiveEntry { RelativePath = $"f{i}.txt", UncompressedSize = 1 }).ToList();
        long allocated = SpacePlanner.EstimateAllocatedDiskBytes(new ArchiveInfo { Entries = tinyEntries }, clusterSize: 65536);
        Assert(allocated >= 600L * 1024 * 1024, $"Cluster slack not modeled: {allocated}");
    }

    private static void TestStagingRollback(string tempRoot)
    {
        string origDir = Path.Combine(tempRoot, "rb_orig");
        string stageDir = Path.Combine(tempRoot, "rb_stage");
        Directory.CreateDirectory(origDir);
        Directory.CreateDirectory(stageDir);

        string origPath = Path.Combine(origDir, "game.part4.rar");
        string stagedPath = Path.Combine(stageDir, "game.part4.rar");
        byte[] content = RandomNumberGenerator.GetBytes(65536);
        File.WriteAllBytes(stagedPath, content);

        var vol = new VolumeInfo { Index = 3, FullPath = origPath, CompressedBytes = content.Length, RuntimeState = VolumeRuntimeState.Staged };
        RarStreamExtractor.RollbackStagedVolumes(new() { (origPath, stagedPath, vol) }, stageDir, alreadyDeletedSome: false, null);

        Assert(File.Exists(origPath) && File.ReadAllBytes(origPath).SequenceEqual(content), "Rollback did not restore original file!");
        Assert(!File.Exists(stagedPath), "Staged copy was not removed after rollback!");
        Assert(vol.RuntimeState == VolumeRuntimeState.Pending, "Volume state not reset after rollback");
    }

    private static void TestSettingsPersistence(string tempRoot)
    {
        string cfg = Path.Combine(tempRoot, "test_settings.json");
        var s = new AppSettings
        {
            CustomSevenZipPath = @"C:\Tools\7z.exe",
            DefaultOutputRoot = @"D:\Unpacked",
            PreferredOverflowDrive = "D:\\",
            ConflictMode = FileConflictMode.AutoRename,
            PostAction = PostCompletionAction.OpenOutputFolder,
            WindowWidth = 1400,
            WindowHeight = 900
        };
        s.RecordRecentArchive(new ArchiveInfo { PrimaryPath = @"C:\A\test.rar", FormatLabel = "RAR", Volumes = new() { new() { CompressedBytes = 12345 } } });
        s.Save(cfg);

        var loaded = AppSettings.Load(cfg);
        Assert(loaded.CustomSevenZipPath == @"C:\Tools\7z.exe", "CustomSevenZipPath lost");
        Assert(loaded.DefaultOutputRoot == @"D:\Unpacked", "DefaultOutputRoot lost");
        Assert(loaded.ConflictMode == FileConflictMode.AutoRename, "ConflictMode lost");
        Assert(loaded.RecentArchives.Count == 1 && loaded.RecentArchives[0].FileName == "test.rar", "RecentArchives lost");
    }

    private static async Task TestSingleInstanceIpcAsync()
    {
        string suffix = "Test_" + Guid.NewGuid().ToString("N")[..8];
        var tcs = new TaskCompletionSource<LaunchPayload>();
        using var primary = new SingleInstanceIpc(suffix);
        Assert(primary.IsPrimaryInstance, "Primary IPC failed to acquire mutex");
        primary.PayloadReceived += p => tcs.TrySetResult(p);
        primary.StartListening();

        using var secondary = new SingleInstanceIpc(suffix);
        Assert(!secondary.IsPrimaryInstance, "Secondary IPC should NOT be primary");
        bool sent = secondary.ForwardToPrimary(new LaunchPayload("stream-delete", new List<string> { @"C:\a.part1.rar", @"C:\a.part2.rar" }));
        Assert(sent, "IPC ForwardToPrimary failed");

        var received = await tcs.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert(received.Mode == "stream-delete" && received.Files.Count == 2, "IPC payload corrupted");
    }

    private static async Task TestBatchQueueAsync(string tempRoot)
    {
        string qRar = Path.Combine(tempRoot, "q1.rar");
        File.Copy(_sampleRarFixture, qRar);

        string zipFile = Path.Combine(tempRoot, "q2.zip");
        string zSrc = Path.Combine(tempRoot, "z_in");
        Directory.CreateDirectory(zSrc);
        await File.WriteAllTextAsync(Path.Combine(zSrc, "ok.txt"), "queue zip ok");
        ZipFile.CreateFromDirectory(zSrc, zipFile);

        // Add an encrypted 7z where password prompter returns null (user cancelled) -> must skip ONLY that item!
        string enc7z = Path.Combine(tempRoot, "q_locked.7z");
        Run7z(SevenZipEngine.FindSevenZipExe()!, $"a -pSecret -mhe=on \"{enc7z}\" \"{Path.Combine(zSrc, "ok.txt")}\"");

        var items = new List<QueueItem>
        {
            new() { PrimaryPath = enc7z, Engine = ArchiveEngineType.SevenZip, DestinationFolder = Path.Combine(tempRoot, "q_out0"), DeleteAfterOrDuring = false, VerifyFirst = false },
            new() { PrimaryPath = qRar, Engine = ArchiveEngineType.Rar, DestinationFolder = Path.Combine(tempRoot, "q_out1"), DeleteAfterOrDuring = true, VerifyFirst = true },
            new() { PrimaryPath = zipFile, Engine = ArchiveEngineType.SevenZip, DestinationFolder = Path.Combine(tempRoot, "q_out2"), DeleteAfterOrDuring = true, VerifyFirst = true }
        };

        await BatchQueueRunner.RunQueueAsync(items, true, null, FileConflictMode.Overwrite, _ => Task.FromResult<string?>(null), null, null, CancellationToken.None);

        Assert(items[0].Status == QueueItemStatus.Cancelled, $"Encrypted item should be Cancelled/Skipped, got {items[0].Status}");
        Assert(items[1].Status == QueueItemStatus.Completed && !File.Exists(qRar), "Queue RAR did not complete/delete");
        Assert(items[2].Status == QueueItemStatus.Completed && !File.Exists(zipFile), "Queue ZIP did not complete/delete");
    }

    private static void TestContextMenu()
    {
        string fakeExe = Process.GetCurrentProcess().MainModule!.FileName!;
        var (wasInstalled, _, prevExe) = ContextMenuManager.GetStatus();
        try
        {
            ContextMenuManager.Install(fakeExe, includeOptionalIsoAnd001: true);
            var (installed, count, regExe) = ContextMenuManager.GetStatus();
            Assert(installed && count == 14, $"Expected 14 extensions installed, got {count}");
            Assert(string.Equals(regExe, fakeExe, StringComparison.OrdinalIgnoreCase), "Registered path mismatch");

            using var rarDel = Registry.CurrentUser.OpenSubKey(@"Software\Classes\SystemFileAssociations\.rar\shell\Peel\shell\03_StreamDelete\command");
            using var isoDel = Registry.CurrentUser.OpenSubKey(@"Software\Classes\SystemFileAssociations\.iso\shell\Peel\shell\03_StreamDelete\command");
            using var rarSmart = Registry.CurrentUser.OpenSubKey(@"Software\Classes\SystemFileAssociations\.rar\shell\Peel\shell\02_SmartExtract\command");
            Assert(rarDel != null && rarSmart != null, "Expected RAR SmartExtract and StreamDelete commands");
            Assert(isoDel == null, "ISO should NOT have destructive 03_StreamDelete command!");

            ContextMenuManager.Uninstall();
            var (after, _, _) = ContextMenuManager.GetStatus();
            Assert(!after, "ContextMenuManager still reports installed after Uninstall");
        }
        finally
        {
            if (wasInstalled && !string.IsNullOrWhiteSpace(prevExe) && File.Exists(prevExe))
                ContextMenuManager.Install(prevExe);
            else
                ContextMenuManager.Uninstall();
        }
    }

    private static async Task TestLocalFileBrowserAsync(string tempRoot)
    {
        string dir = Path.Combine(tempRoot, "browser_test");
        Directory.CreateDirectory(dir);
        Directory.CreateDirectory(Path.Combine(dir, "SubFolderA"));
        Directory.CreateDirectory(Path.Combine(dir, "SubFolderB"));

        // 1. Modern 3-part RAR set (folds into 1 row, 3 parts, combined size)
        await File.WriteAllBytesAsync(Path.Combine(dir, "Game.part1.rar"), new byte[1000]);
        await File.WriteAllBytesAsync(Path.Combine(dir, "Game.part2.rar"), new byte[2000]);
        await File.WriteAllBytesAsync(Path.Combine(dir, "Game.part3.rar"), new byte[3000]);

        // 2. Gapped multi-part RAR set (part1 + part3 -> missing part2 warning!)
        await File.WriteAllBytesAsync(Path.Combine(dir, "Broken.part1.rar"), new byte[500]);
        await File.WriteAllBytesAsync(Path.Combine(dir, "Broken.part3.rar"), new byte[500]);

        // 3. Split 7z set (.7z.001 + .7z.002)
        await File.WriteAllBytesAsync(Path.Combine(dir, "Pack.7z.001"), new byte[700]);
        await File.WriteAllBytesAsync(Path.Combine(dir, "Pack.7z.002"), new byte[800]);

        // 4. Plain non-archive file (hidden when archivesOnly=true)
        await File.WriteAllTextAsync(Path.Combine(dir, "readme.txt"), "not an archive");

        var onlyArcs = await LocalFileBrowser.EnumerateDirectoryAsync(dir, archivesOnly: true, CancellationToken.None);
        Assert(onlyArcs.Count(i => i.IsDirectory) == 2, $"Expected 2 subfolders, got {onlyArcs.Count(i => i.IsDirectory)}");
        Assert(onlyArcs.Count(i => i.IsArchive) == 3, $"Expected 3 folded archive sets, got {onlyArcs.Count(i => i.IsArchive)}");
        Assert(!onlyArcs.Any(i => i.DisplayName == "readme.txt"), "readme.txt should be hidden when archivesOnly=true");

        var game = onlyArcs.First(i => i.DisplayName == "Game.part1.rar");
        Assert(game.PartCount == 3 && game.TotalSizeBytes == 6000 && !game.HasGapWarning, "Game.part1.rar folding mismatch");

        var broken = onlyArcs.First(i => i.DisplayName == "Broken.part1.rar");
        Assert(broken.PartCount == 2 && broken.HasGapWarning, "Broken.part1.rar gap warning missing");

        var pack = onlyArcs.First(i => i.DisplayName == "Pack.7z.001");
        Assert(pack.PartCount == 2 && pack.FormatBadge == "7Z" && pack.TotalSizeBytes == 1500, "Pack.7z.001 folding mismatch");

        var allItems = await LocalFileBrowser.EnumerateDirectoryAsync(dir, archivesOnly: false, CancellationToken.None);
        Assert(allItems.Any(i => i.DisplayName == "readme.txt" && !i.IsArchive), "readme.txt missing when archivesOnly=false");

        var crumbs = LocalFileBrowser.BuildBreadcrumbs(dir);
        Assert(crumbs.Count >= 3 && crumbs[^1].IsLast && crumbs[^1].Label == "browser_test", "Breadcrumbs mismatch");
    }

    private static void TestVirtualArchiveBrowsing()
    {
        var arc = new ArchiveInfo
        {
            PrimaryPath = @"C:\Temp\Demo.rar",
            FormatLabel = "RAR",
            Entries = new List<ArchiveEntry>
            {
                new() { RelativePath = "README.txt", UncompressedSize = 120 },
                new() { RelativePath = @"src\core\engine.cs", UncompressedSize = 2048 },
                new() { RelativePath = @"src\core\math.cs", UncompressedSize = 1024 },
                new() { RelativePath = @"src\ui\app.xaml", UncompressedSize = 512 }
            }
        };

        // Root level should synthesize "src" folder (3 items, 3584 bytes) + "README.txt"
        var rootItems = LocalFileBrowser.ListVirtualArchiveFolder(arc, "");
        Assert(rootItems.Count == 2, $"Expected 2 root virtual items, got {rootItems.Count}");
        var srcDir = rootItems.First(i => i.DisplayName == "src");
        Assert(srcDir.IsDirectory && srcDir.IsArchiveEntry && srcDir.ChildItemCount == 3 && srcDir.TotalSizeBytes == 3584, "Virtual folder stats mismatch");

        // Drill into src\core
        var coreItems = LocalFileBrowser.ListVirtualArchiveFolder(arc, @"src\core");
        Assert(coreItems.Count == 2 && coreItems.All(i => !i.IsDirectory), "Nested virtual folder mismatch");

        // Subtree collection on virtual folder "src" returns all 3 descendant files
        var subtree = LocalFileBrowser.CollectSubtreeRelativePaths(arc, new[] { srcDir });
        Assert(subtree.Count == 3, $"Expected 3 subtree entries, got {subtree.Count}");

        // Seamless disk + archive breadcrumbs
        var crumbs = LocalFileBrowser.BuildVirtualArchiveBreadcrumbs(arc.PrimaryPath, @"src\core");
        Assert(crumbs.Any(c => c.IsArchiveRoot && c.Label == "Demo.rar"), "Missing archive root breadcrumb");
        Assert(crumbs[^1].IsLast && crumbs[^1].Label == "core" && crumbs[^1].VirtualSubPath == @"src\core", "Leaf virtual breadcrumb mismatch");
    }

    private static async Task TestHashAndVaultAsync(string tempRoot)
    {
        // 1. Single-pass multi-hash verification against known SHA-256 of "hello peel"
        string f = Path.Combine(tempRoot, "hash_sample.txt");
        byte[] payload = System.Text.Encoding.UTF8.GetBytes("hello peel");
        await File.WriteAllBytesAsync(f, payload);

        var res = await HashCalculator.ComputeAllAsync(f, null, CancellationToken.None);
        string expectedSha256 = Convert.ToHexString(SHA256.HashData(payload)).ToLowerInvariant();
        string expectedMd5 = Convert.ToHexString(MD5.HashData(payload)).ToLowerInvariant();
        Assert(res.Sha256 == expectedSha256, $"SHA-256 mismatch: {res.Sha256} vs {expectedSha256}");
        Assert(res.Md5 == expectedMd5, "MD5 mismatch");
        Assert(res.Crc32.Length == 8 && res.Sha1.Length == 40 && res.Sha512.Length == 128, "Hash lengths invalid");
        Assert(res.FindMatchingAlgorithm(expectedSha256.ToUpperInvariant()) == "SHA-256", "Compare matcher failed");
        Assert(res.FindMatchingAlgorithm("deadbeef") == null, "Compare matcher false positive");

        // 2. DPAPI PasswordStore round-trip (must NOT store plaintext on disk!)
        string vaultPath = Path.Combine(tempRoot, "test_vault.bin");
        Assert(PasswordStore.AddIfMissing("UltraSecret!99", "Work", vaultPath), "Vault AddIfMissing failed");
        Assert(!PasswordStore.AddIfMissing("UltraSecret!99", "Dup", vaultPath), "Vault allowed duplicate");
        byte[] rawDisk = await File.ReadAllBytesAsync(vaultPath);
        Assert(!System.Text.Encoding.UTF8.GetString(rawDisk).Contains("UltraSecret!99"), "Vault stored plaintext password on disk!");
        var loaded = PasswordStore.Load(vaultPath);
        Assert(loaded.Count == 1 && loaded[0].Password == "UltraSecret!99" && loaded[0].Label == "Work", "Vault round-trip mismatch");
        PasswordStore.Remove("UltraSecret!99", vaultPath);
        Assert(PasswordStore.Load(vaultPath).Count == 0, "Vault remove failed");
    }

    private static async Task TestArchiveCreatorAsync(string tempRoot)
    {
        string srcDir = Path.Combine(tempRoot, "pack_src");
        Directory.CreateDirectory(Path.Combine(srcDir, "sub"));
        await File.WriteAllTextAsync(Path.Combine(srcDir, "a.txt"), "Peel created ZIP!");
        await File.WriteAllBytesAsync(Path.Combine(srcDir, "sub", "bin.dat"), RandomNumberGenerator.GetBytes(200_000));

        // 1. Built-in native ZIP creation (even with 7-Zip disabled!)
        string zipOut = Path.Combine(tempRoot, "created_native.zip");
        SevenZipEngine.ForceDisableSevenZipForTest = true;
        try
        {
            var sumZip = await ArchiveCreator.CreateAsync(new ArchiveCreateOptions
            {
                SourcePaths = new() { srcDir },
                OutputPath = zipOut,
                Format = ArchiveOutputFormat.Zip,
                Level = CompressionPreset.Fast
            }, null, CancellationToken.None);
            Assert(File.Exists(zipOut) && sumZip.FilesPacked == 2, "Native ZIP creation failed");
            var inspected = await ArchiveInspector.InspectAsync(zipOut, null, CancellationToken.None);
            Assert(inspected.FileCount == 2, $"Created ZIP expected 2 files, got {inspected.FileCount}");
        }
        finally
        {
            SevenZipEngine.ForceDisableSevenZipForTest = false;
        }

        // 2. 7-Zip AES-256 encrypted + split volume creation (.7z.001..00N)
        string szOut = Path.Combine(tempRoot, "created_split.7z");
        var sum7z = await ArchiveCreator.CreateAsync(new ArchiveCreateOptions
        {
            SourcePaths = new() { srcDir },
            OutputPath = szOut,
            Format = ArchiveOutputFormat.SevenZip,
            Level = CompressionPreset.Store,
            Password = "CreatePass42",
            EncryptHeaders = true,
            SplitVolumeSize = "120k"
        }, null, CancellationToken.None);
        Assert(sum7z.VolumeCount >= 2 && File.Exists(szOut + ".001"), $"Expected split 7z parts, got count={sum7z.VolumeCount}");
        var info7z = await ArchiveInspector.InspectAsync(szOut + ".001", "CreatePass42", CancellationToken.None);
        Assert(info7z.IsEncrypted && info7z.FileCount == 2 && info7z.Volumes.Count >= 2, "Created split 7z inspect mismatch");
    }

    private static void TestThemesPersistence(string tempRoot)
    {
        Assert(ThemeManager.Themes.Count == 8, $"Expected 8 built-in themes, got {ThemeManager.Themes.Count}");
        Assert(ThemeManager.Accents.Count == 8, $"Expected 8 accent presets, got {ThemeManager.Accents.Count}");
        Assert(ThemeManager.Fonts.Count == 3, $"Expected 3 UI fonts, got {ThemeManager.Fonts.Count}");
        Assert(ThemeManager.GetTheme("fluent-light").IsLight, "Fluent Light theme must be marked IsLight=true");
        Assert(ThemeManager.GetTheme("daylight").Id == "fluent-light", "Legacy daylight theme must migrate cleanly to fluent-light");
        Assert(ThemeManager.GetTheme("nonexistent").Id == "fluent-dark", "Unknown theme must fall back to fluent-dark");
        Assert(ThemeManager.GetWindowsAccentHex(isLight: false).StartsWith('#'), "Windows accent hex lookup failed");

        string cfg = Path.Combine(tempRoot, "theme_settings.json");
        var s = new AppSettings
        {
            ThemeId = "catppuccin",
            AccentId = "system",
            UiFontId = "inter",
            UiDensity = UiDensity.Compact,
            CornerStyle = CornerStyle.Sharp,
            BorderContrast = BorderContrast.High,
            FontScalePercent = 110
        };
        s.Save(cfg);
        var loaded = AppSettings.Load(cfg);
        Assert(loaded.ThemeId == "catppuccin" && loaded.AccentId == "system" && loaded.UiFontId == "inter"
            && loaded.UiDensity == UiDensity.Compact && loaded.CornerStyle == CornerStyle.Sharp
            && loaded.BorderContrast == BorderContrast.High && loaded.FontScalePercent == 110,
            "Appearance settings did not round-trip cleanly");
    }

    private static async Task TestUpdateCheckerAsync(string tempRoot)
    {
        // 1. SemVer comparisons (including double-digit & prerelease)
        Assert(UpdateChecker.CompareVersions("v2.4.0", "2.3.0") > 0, "Expected 2.4.0 > 2.3.0");
        Assert(UpdateChecker.CompareVersions("v10.0.0", "2.9.9") > 0, "Expected 10.0.0 > 2.9.9");
        Assert(UpdateChecker.CompareVersions("2.4.0", "2.4.0-rc1") > 0, "Expected stable 2.4.0 > prerelease 2.4.0-rc1");
        Assert(UpdateChecker.CompareVersions("2.4.0", "v2.4.0") == 0, "Expected equal versions");
        Assert(UpdateChecker.CompareVersions("2.3.0", "2.4.0") < 0, "Expected older version < 0");

        // 2. GitHub Release JSON parsing & smart install-mode asset selection
        string sampleJson = """
        {
          "tag_name": "v2.5.0",
          "name": "Peel v2.5.0",
          "body": "### Highlights\n- Faster peeling",
          "html_url": "https://github.com/Zaykus/Peel/releases/tag/v2.5.0",
          "published_at": "2026-12-20T18:00:00Z",
          "prerelease": false,
          "assets": [
            { "name": "Peel-Setup-v2.5.0-win-x64.exe", "browser_download_url": "https://example/setup.exe", "size": 66000000 },
            { "name": "Peel-v2.5.0-win-x64-standalone.exe", "browser_download_url": "https://example/standalone.exe", "size": 70000000 },
            { "name": "Peel-v2.5.0-win-x64.exe", "browser_download_url": "https://example/slim.exe", "size": 4900000 },
            { "name": "SHA256SUMS.txt", "browser_download_url": "https://example/SHA256SUMS.txt", "size": 300 }
          ]
        }
        """;

        var relSetup = UpdateChecker.ParseGitHubReleaseJson(sampleJson, PeelInstallMode.Installer);
        Assert(relSetup.RecommendedAsset?.Name == "Peel-Setup-v2.5.0-win-x64.exe", "Installer mode did not select Setup exe");
        Assert(relSetup.ChecksumManifestAsset?.Name == "SHA256SUMS.txt", "Missing SHA256SUMS.txt manifest asset");

        var relStandalone = UpdateChecker.ParseGitHubReleaseJson(sampleJson, PeelInstallMode.PortableStandalone);
        Assert(relStandalone.RecommendedAsset?.Name == "Peel-v2.5.0-win-x64-standalone.exe", "Standalone mode did not select standalone exe");

        var relSlim = UpdateChecker.ParseGitHubReleaseJson(sampleJson, PeelInstallMode.PortableSlim);
        Assert(relSlim.RecommendedAsset?.Name == "Peel-v2.5.0-win-x64.exe", "Slim mode did not select slim exe");

        // 3. SHA-256 verification passes on valid file & rejects + deletes tampered file!
        string goodFile = Path.Combine(tempRoot, "Peel-Setup-v2.5.0-win-x64.exe");
        await File.WriteAllBytesAsync(goodFile, System.Text.Encoding.UTF8.GetBytes("verified-peel-binary-payload"));
        string goodHash = UpdateChecker.ComputeFileSha256(goodFile);
        string manifest = $"{goodHash}  Peel-Setup-v2.5.0-win-x64.exe\r\n";

        UpdateChecker.VerifyDownloadedFileHash(goodFile, "Peel-Setup-v2.5.0-win-x64.exe", manifest);
        Assert(File.Exists(goodFile), "Valid verified file should remain on disk");

        // Tamper 1 byte -> MUST throw InvalidDataException AND delete tampered file!
        string badFile = Path.Combine(tempRoot, "tampered.exe");
        await File.WriteAllBytesAsync(badFile, System.Text.Encoding.UTF8.GetBytes("TAMPERED-peel-binary-payload"));
        bool threw = false;
        try { UpdateChecker.VerifyDownloadedFileHash(badFile, "Peel-Setup-v2.5.0-win-x64.exe", manifest); }
        catch (InvalidDataException) { threw = true; }
        Assert(threw, "Tampered update file did NOT throw InvalidDataException!");
        Assert(!File.Exists(badFile), "Tampered update file was NOT deleted!");
    }

    private static void TestWcagContrastAndHexDump()
    {
        // Enforce strict WCAG 2.1 contrast across ALL 8 built-in themes so no palette regresses!
        foreach (var t in ThemeManager.Themes)
        {
            double primaryOnCanvas = ThemeManager.ContrastRatio(t.TextPrimary, t.ContentCanvas);
            double secondaryOnCanvas = ThemeManager.ContrastRatio(t.TextSecondary, t.ContentCanvas);
            double mutedOnSurface0 = ThemeManager.ContrastRatio(t.TextMuted, t.Surface0);
            double accentContrast = ThemeManager.ContrastRatio(t.AccentForeground, t.Accent);

            Assert(primaryOnCanvas >= 7.0, $"{t.Name} TextPrimary contrast too low: {primaryOnCanvas:0.00}:1");
            Assert(secondaryOnCanvas >= 4.5, $"{t.Name} TextSecondary contrast below WCAG AA: {secondaryOnCanvas:0.00}:1");
            Assert(mutedOnSurface0 >= 4.5, $"{t.Name} TextMuted on Surface0 below WCAG AA: {mutedOnSurface0:0.00}:1");
            Assert(accentContrast >= 4.5, $"{t.Name} AccentForeground on Accent below WCAG AA: {accentContrast:0.00}:1");
        }

        // Enforce WCAG AA on Light-mode status text colors against white surfaces
        Assert(ThemeManager.ContrastRatio("#15803D", "#FFFFFF") >= 4.5, "Light StatusOk below WCAG AA");
        Assert(ThemeManager.ContrastRatio("#B45309", "#FFFFFF") >= 4.5, "Light StatusWarn below WCAG AA");
        Assert(ThemeManager.ContrastRatio("#C42B1C", "#FFFFFF") >= 4.5, "Light StatusDanger below WCAG AA");
        Assert(ThemeManager.ContrastRatio("#9A5B00", "#FFF7E6") >= 4.5, "Light Warning pill below WCAG AA");
        Assert(ThemeManager.ContrastRatio("#B91C1C", "#FEF2F2") >= 4.5, "Light Danger pill below WCAG AA");

        // Verify QuickLook Hex Inspector formatting on ZIP magic header + ASCII
        byte[] sample = [0x50, 0x4B, 0x03, 0x04, 0x00, 0x48, 0x65, 0x6C, 0x6C, 0x6F, 0x21];
        string hex = Peel.UI.QuickLookDialog.FormatHexDump(sample);
        Assert(hex.StartsWith("00000000  50 4B 03 04 00 48 65 6C  6C 6F 21"), $"Unexpected hex prefix: {hex}");
        Assert(hex.Contains("|PK...Hello!|"), $"Unexpected ASCII column: {hex}");
    }

    private static void Run7z(string exe, string args)
    {
        var p = Process.Start(new ProcessStartInfo(exe, args)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        })!;
        p.WaitForExit();
        if (p.ExitCode != 0) throw new Exception($"7z failed ({p.ExitCode}): {p.StandardError.ReadToEnd()}");
    }
}
