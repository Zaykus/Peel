using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace Peel.Core;

public static partial class SevenZipEngine
{
    public static string? CustomSevenZipPath { get; set; }

    /// <summary>Test hook to simulate a machine without 7-Zip installed (verifies native ZIP fallback).</summary>
    public static bool ForceDisableSevenZipForTest { get; set; }

    [GeneratedRegex(@"^\s*(\d{1,3})%")]
    private static partial Regex ProgressPercentRegex();

    public static string? FindSevenZipExe()
    {
        if (ForceDisableSevenZipForTest) return null;

        if (!string.IsNullOrWhiteSpace(CustomSevenZipPath) && File.Exists(CustomSevenZipPath))
            return CustomSevenZipPath;

        string[] candidates =
        {
            @"C:\Program Files\7-Zip\7z.exe",
            @"C:\Program Files (x86)\7-Zip\7z.exe",
            Path.Combine(AppContext.BaseDirectory, "7z.exe")
        };

        foreach (var c in candidates)
            if (File.Exists(c)) return c;

        string? pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (!string.IsNullOrEmpty(pathEnv))
        {
            foreach (var dir in pathEnv.Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                try
                {
                    string p = Path.Combine(dir.Trim(), "7z.exe");
                    if (File.Exists(p)) return p;
                }
                catch { }
            }
        }
        return null;
    }

    // ==================== BUILT-IN NATIVE .ZIP FALLBACK ====================

    public static Task<ArchiveInfo> InspectNativeZipAsync(string selectedPath, CancellationToken ct)
    {
        return Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            var (primary, volumes, warn) = FormatHelper.DiscoverVolumeSet(selectedPath);
            var entries = new List<ArchiveEntry>();

            using var zip = ZipFile.OpenRead(primary);
            foreach (var e in zip.Entries)
            {
                ct.ThrowIfCancellationRequested();
                bool isDir = e.FullName.EndsWith('/') || e.FullName.EndsWith('\\');
                entries.Add(new ArchiveEntry
                {
                    RelativePath = e.FullName.Replace('/', '\\').TrimEnd('\\'),
                    IsDirectory = isDir,
                    UncompressedSize = isDir ? 0 : e.Length,
                    PackedSize = isDir ? 0 : e.CompressedLength,
                    Crc32 = e.Crc32,
                    ModifiedUtc = e.LastWriteTime.UtcDateTime
                });
            }

            return new ArchiveInfo
            {
                PrimaryPath = primary,
                Engine = ArchiveEngineType.NativeZip,
                FormatLabel = "ZIP (Built-in)",
                SequenceWarning = warn,
                Volumes = volumes,
                Entries = entries
            };
        }, ct);
    }

    public static Task VerifyNativeZipAsync(ArchiveInfo archive, IProgress<ProgressSnapshot>? progress, CancellationToken ct)
    {
        return Task.Run(() =>
        {
            using var guard = ExecutionStateGuard.Acquire();
            var sw = Stopwatch.StartNew();
            long totalExpected = Math.Max(1, archive.TotalUncompressedBytes);
            long totalRead = 0;
            byte[] buf = new byte[256 * 1024];

            using var zip = ZipFile.OpenRead(archive.PrimaryPath);
            int filesOk = 0;
            foreach (var entry in zip.Entries)
            {
                ct.ThrowIfCancellationRequested();
                if (entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\')) continue;
                using var s = entry.Open();
                int r;
                while ((r = s.Read(buf, 0, buf.Length)) > 0)
                {
                    ct.ThrowIfCancellationRequested();
                    totalRead += r;
                }
                filesOk++;
            }

            progress?.Report(new ProgressSnapshot
            {
                StepIndex = 0,
                Phase = "Verification Passed",
                Percent = 100,
                BytesProcessed = totalRead,
                TotalBytes = archive.TotalUncompressedBytes,
                LogLine = $"Built-in ZIP integrity PASSED: {filesOk:N0} file(s), {FormatHelper.FormatBytes(totalRead)} verified."
            });
        }, ct);
    }

    public static async Task<ExtractionSummary> ExtractNativeZipAsync(
        ArchiveInfo archive,
        ExtractionOptions options,
        IEnumerable<string>? onlySelectedPaths,
        IProgress<ProgressSnapshot>? progress,
        CancellationToken ct)
    {
        using var guard = ExecutionStateGuard.Acquire();
        var sw = Stopwatch.StartNew();
        string destDir = Path.GetFullPath(options.DestinationFolder);
        Directory.CreateDirectory(destDir);

        HashSet<string>? filter = onlySelectedPaths != null
            ? new HashSet<string>(onlySelectedPaths.Select(p => p.Replace('/', '\\').Trim('\\')), StringComparer.OrdinalIgnoreCase)
            : null;

        if (filter == null)
        {
            if (options.VerifyBeforeDelete && options.DeletePartsWhileExtracting)
                await VerifyNativeZipAsync(archive, progress, ct);
            var plan = SpacePlanner.Analyze(archive, destDir, options.ExplicitOverflowDrive);
            SpacePlanner.EnforcePreFlight(plan, options);
        }

        int filesExtracted = 0;
        int dirsCreated = 0;
        long totalWritten = 0;
        long expectedTotal = Math.Max(1, archive.TotalUncompressedBytes);
        long lastReportMs = 0;

        await Task.Run(() =>
        {
            byte[] buf = new byte[256 * 1024];
            using var zip = ZipFile.OpenRead(archive.PrimaryPath);
            foreach (var entry in zip.Entries)
            {
                ct.ThrowIfCancellationRequested();
                bool isDir = entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\');
                string rel = entry.FullName.Replace('/', '\\').Trim('\\');
                if (string.IsNullOrEmpty(rel)) continue;
                if (filter != null && !filter.Contains(rel)) continue;

                string rawTarget = FormatHelper.SafeCombineDest(destDir, rel, isDir);
                if (isDir)
                {
                    Directory.CreateDirectory(rawTarget);
                    dirsCreated++;
                    continue;
                }

                string? targetPath = SafeFileOps.ResolveConflict(rawTarget, options.ConflictMode);
                if (targetPath == null) continue;

                string? parent = Path.GetDirectoryName(targetPath);
                if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);

                try
                {
                    using var src = entry.Open();
                    using var dst = new FileStream(FormatHelper.ToWinLongPath(targetPath), FileMode.Create, FileAccess.Write, FileShare.Read, 256 * 1024, FileOptions.SequentialScan);
                    int r;
                    while ((r = src.Read(buf, 0, buf.Length)) > 0)
                    {
                        ct.ThrowIfCancellationRequested();
                        dst.Write(buf, 0, r);
                        totalWritten += r;
                        if (sw.ElapsedMilliseconds - lastReportMs >= 150)
                        {
                            progress?.Report(new ProgressSnapshot
                            {
                                StepIndex = 2,
                                Phase = "Extracting (Built-in ZIP)",
                                Percent = Math.Min(100.0, (double)totalWritten / expectedTotal * 100.0),
                                BytesProcessed = totalWritten,
                                TotalBytes = archive.TotalUncompressedBytes,
                                SpeedBytesPerSec = totalWritten / Math.Max(0.001, sw.Elapsed.TotalSeconds),
                                CurrentItem = Path.GetFileName(targetPath)
                            });
                            lastReportMs = sw.ElapsedMilliseconds;
                        }
                    }
                    File.SetLastWriteTimeUtc(targetPath, entry.LastWriteTime.UtcDateTime);
                    filesExtracted++;
                }
                catch
                {
                    try { if (File.Exists(targetPath)) File.Delete(targetPath); } catch { }
                    throw;
                }
            }
        }, ct);

        long reclaimed = 0;
        int deleted = 0;
        if (filter == null && options.DeletePartsWhileExtracting)
        {
            long sz = new FileInfo(archive.PrimaryPath).Length;
            SafeFileOps.DeleteWithRetry(archive.PrimaryPath, ct);
            reclaimed = sz;
            deleted = 1;
            progress?.Report(new ProgressSnapshot
            {
                StepIndex = 3,
                Phase = "Completed",
                Percent = 100,
                SpaceReclaimedBytes = reclaimed,
                LogLine = $"[PEELED] {Path.GetFileName(archive.PrimaryPath)} ({FormatHelper.FormatBytes(sz)})"
            });
        }

        sw.Stop();
        return new ExtractionSummary
        {
            ArchiveName = Path.GetFileName(archive.PrimaryPath),
            DestinationFolder = destDir,
            FilesExtracted = filesExtracted,
            FoldersCreated = dirsCreated,
            BytesWritten = totalWritten,
            SpaceReclaimedBytes = reclaimed,
            VolumesDeleted = deleted,
            Elapsed = sw.Elapsed
        };
    }

    // ==================== 7-ZIP CLI ENGINE ====================

    public static async Task<ArchiveInfo> InspectAsync(string selectedPath, string? password, CancellationToken ct)
    {
        var (primary, volumes, seqWarn) = FormatHelper.DiscoverVolumeSet(selectedPath);

        string? exe = FindSevenZipExe();
        if (exe == null)
        {
            if (volumes.Count == 1 && FormatHelper.IsZipSinglePath(primary))
                return await InspectNativeZipAsync(primary, ct);
            throw new FileNotFoundException("7-Zip (7z.exe) was not found. Install 7-Zip or configure its path in Tools & Settings.");
        }

        var args = new List<string> { "l", "-slt", "-sccUTF-8" };
        args.Add(!string.IsNullOrEmpty(password) ? $"-p{password}" : "-p");
        args.Add(primary);

        var (exitCode, stdout, stderr) = await RunCaptureAsync(exe, args, ct);
        if (exitCode != 0)
        {
            string combined = (stderr + "\n" + stdout).Trim();
            if (IsPasswordError(combined))
                throw new UnauthorizedAccessException("Archive is password-protected or password is incorrect.");
            throw new InvalidOperationException($"7-Zip failed to list archive (exit {exitCode}): {FirstErrorLine(combined)}");
        }

        string formatLabel = Path.GetExtension(primary).TrimStart('.').ToUpperInvariant();
        bool isSolid = false;
        bool isEncrypted = false;
        bool hasUnknownSize = false;
        var entries = new List<ArchiveEntry>();

        bool inEntries = false;
        var cur = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        void FlushEntry()
        {
            if (cur.Count == 0) return;
            if (!cur.TryGetValue("Path", out var path) || string.IsNullOrWhiteSpace(path))
            {
                cur.Clear();
                return;
            }

            bool isDir = (cur.TryGetValue("Folder", out var f) && f == "+")
                || (cur.TryGetValue("Attributes", out var attr) && attr.Contains('D'));

            bool missingSize = !isDir && (!cur.TryGetValue("Size", out var sStr) || string.IsNullOrWhiteSpace(sStr) || !long.TryParse(sStr, out _));
            if (missingSize) hasUnknownSize = true;
            long size = cur.TryGetValue("Size", out var s) && long.TryParse(s, out var sv) ? sv : 0;
            long packed = cur.TryGetValue("Packed Size", out var ps) && long.TryParse(ps, out var pv) ? pv : 0;
            uint crc = cur.TryGetValue("CRC", out var cs) && uint.TryParse(cs, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var cv) ? cv : 0;
            bool enc = cur.TryGetValue("Encrypted", out var es) && es == "+";
            if (enc) isEncrypted = true;

            DateTime? mod = null;
            if (cur.TryGetValue("Modified", out var ms) && DateTime.TryParse(ms, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var dt))
                mod = dt.ToUniversalTime();

            entries.Add(new ArchiveEntry
            {
                RelativePath = path,
                IsDirectory = isDir,
                UncompressedSize = size,
                HasUnknownSize = missingSize,
                PackedSize = packed,
                Crc32 = crc,
                IsEncrypted = enc,
                ModifiedUtc = mod
            });
            cur.Clear();
        }

        using (var reader = new StringReader(stdout))
        {
            string? line;
            while ((line = reader.ReadLine()) != null)
            {
                if (!inEntries)
                {
                    if (line.StartsWith("Type = ", StringComparison.Ordinal))
                        formatLabel = line[7..].Trim();
                    else if (line.StartsWith("Solid = +", StringComparison.Ordinal))
                        isSolid = true;
                    else if (line.StartsWith("Encrypted = +", StringComparison.Ordinal))
                        isEncrypted = true;
                    else if (line == "----------")
                        inEntries = true;
                    continue;
                }

                if (string.IsNullOrWhiteSpace(line))
                {
                    FlushEntry();
                    continue;
                }

                int eq = line.IndexOf(" = ", StringComparison.Ordinal);
                if (eq > 0) cur[line[..eq]] = line[(eq + 3)..];
            }
            FlushEntry();
        }

        return new ArchiveInfo
        {
            PrimaryPath = primary,
            Engine = ArchiveEngineType.SevenZip,
            FormatLabel = volumes.Count > 1 ? $"{formatLabel} ({volumes.Count} parts)" : formatLabel,
            IsSolid = isSolid,
            IsEncrypted = isEncrypted,
            HasUnknownUncompressedSize = hasUnknownSize,
            SequenceWarning = seqWarn,
            Volumes = volumes,
            Entries = entries
        };
    }

    public static async Task VerifyAsync(
        ArchiveInfo archive,
        string? password,
        IProgress<ProgressSnapshot>? progress,
        CancellationToken ct)
    {
        if (archive.Engine == ArchiveEngineType.NativeZip)
        {
            await VerifyNativeZipAsync(archive, progress, ct);
            return;
        }

        using var guard = ExecutionStateGuard.Acquire();
        string exe = FindSevenZipExe() ?? throw new FileNotFoundException("7-Zip (7z.exe) was not found.");

        var args = new List<string> { "t", "-bsp1", "-bso0", "-sccUTF-8", "-y" };
        args.Add(!string.IsNullOrEmpty(password) ? $"-p{password}" : "-p");
        args.Add(archive.PrimaryPath);

        progress?.Report(new ProgressSnapshot
        {
            StepIndex = 0,
            Phase = "Verifying Integrity (7-Zip)",
            Percent = 0,
            TotalBytes = archive.TotalUncompressedBytes,
            LogLine = $"Running 7-Zip integrity test on {Path.GetFileName(archive.PrimaryPath)}..."
        });

        var (code, errText) = await RunWithProgressAsync(exe, args, stepIndex: 0, "Verifying Integrity (7-Zip)", archive.TotalUncompressedBytes, progress, ct);
        if (code != 0)
        {
            if (IsPasswordError(errText))
                throw new UnauthorizedAccessException("Incorrect or missing archive password.");
            throw new InvalidOperationException($"7-Zip integrity verification failed (exit {code}): {FirstErrorLine(errText)}");
        }

        progress?.Report(new ProgressSnapshot
        {
            StepIndex = 0,
            Phase = "Verified OK",
            Percent = 100,
            BytesProcessed = archive.TotalUncompressedBytes,
            TotalBytes = archive.TotalUncompressedBytes,
            LogLine = "7-Zip integrity check PASSED (0 errors)."
        });
    }

    public static async Task<ExtractionSummary> ExtractAsync(
        ArchiveInfo archive,
        ExtractionOptions options,
        SpacePlan? plan,
        IProgress<ProgressSnapshot>? progress,
        CancellationToken ct)
    {
        if (archive.Engine == ArchiveEngineType.NativeZip)
            return await ExtractNativeZipAsync(archive, options, null, progress, ct);

        using var guard = ExecutionStateGuard.Acquire();
        var sw = Stopwatch.StartNew();
        string exe = FindSevenZipExe() ?? throw new FileNotFoundException("7-Zip (7z.exe) was not found.");

        if (options.DeletePartsWhileExtracting && !string.IsNullOrEmpty(archive.SequenceWarning))
            throw new InvalidOperationException($"Refusing to delete parts because the archive sequence is incomplete: {archive.SequenceWarning}");

        string destDir = Path.GetFullPath(options.DestinationFolder);
        Directory.CreateDirectory(destDir);

        // Pre-validate archive entries against path traversal / ADS before invoking 7z.exe
        foreach (var e in archive.Entries)
            FormatHelper.SafeCombineDest(destDir, e.RelativePath, e.IsDirectory);

        // Only run pre-verify when deleting archives (2x faster in Keep mode!)
        if (options.VerifyBeforeDelete && options.DeletePartsWhileExtracting)
            await VerifyAsync(archive, options.Password, progress, ct);

        // Always recompute & strictly enforce pre-flight plan
        var effectivePlan = SpacePlanner.Analyze(archive, destDir, options.ExplicitOverflowDrive);
        SpacePlanner.EnforcePreFlight(effectivePlan, options);

        string effectivePrimary = archive.PrimaryPath;
        var stagedJournal = new List<(string OriginalPath, string StagedPath, VolumeInfo Vol)>();
        string? stagingDir = null;

        try
        {
            if (options.UseOverflowStagingIfNeeded
                && options.DeletePartsWhileExtracting
                && effectivePlan.Verdict == SpaceVerdict.NeedsOverflowStaging
                && !string.IsNullOrWhiteSpace(effectivePlan.RecommendedOverflowDrive)
                && effectivePlan.VolumesToStage.Count == archive.Volumes.Count)
            {
                string stageParent = !string.IsNullOrWhiteSpace(options.StagingParentOverride)
                    ? options.StagingParentOverride
                    : effectivePlan.RecommendedOverflowDrive;
                stagingDir = Path.Combine(stageParent, $"_Peel_Stage_{Guid.NewGuid():N}"[..24]);
                Directory.CreateDirectory(stagingDir);

                long totalStage = effectivePlan.VolumesToStage.Sum(v => v.CompressedBytes);
                long copiedSoFar = 0;

                foreach (var vol in effectivePlan.VolumesToStage)
                {
                    string dst = Path.Combine(stagingDir, vol.FileName);
                    await CopyFileDoubleBufferedAsync(vol.FullPath, dst, totalStage, copiedSoFar, stepIndex: 1, "Staging Archive to Overflow Drive", progress, ct);
                    copiedSoFar += vol.CompressedBytes;
                    if (new FileInfo(dst).Length != vol.CompressedBytes)
                    {
                        try { File.Delete(dst); } catch { }
                        throw new IOException($"Staged file size mismatch for {vol.FileName}");
                    }
                    SafeFileOps.DeleteWithRetry(vol.FullPath, ct);
                    stagedJournal.Add((vol.FullPath, dst, vol));
                    vol.RuntimeState = VolumeRuntimeState.Staged;
                    if (vol.FullPath.Equals(archive.PrimaryPath, StringComparison.OrdinalIgnoreCase))
                        effectivePrimary = dst;
                }
            }

            string conflictSwitch = options.ConflictMode switch
            {
                FileConflictMode.Skip => "-aos",
                FileConflictMode.AutoRename => "-aou",
                _ => "-aoa"
            };

            var args = new List<string> { "x", "-y", conflictSwitch, "-bsp1", "-bso0", "-sccUTF-8", $"-o{destDir}" };
            args.Add(!string.IsNullOrEmpty(options.Password) ? $"-p{options.Password}" : "-p");
            args.Add(effectivePrimary);

            progress?.Report(new ProgressSnapshot
            {
                StepIndex = 2,
                Phase = "Extracting (7-Zip)",
                Percent = 0,
                TotalBytes = archive.TotalUncompressedBytes,
                LogLine = $"Extracting {Path.GetFileName(effectivePrimary)} → {destDir}"
            });

            var (code, errText) = await RunWithProgressAsync(exe, args, stepIndex: 2, "Extracting (7-Zip)", archive.TotalUncompressedBytes, progress, ct);
            if (code != 0)
            {
                if (IsPasswordError(errText))
                    throw new UnauthorizedAccessException("Incorrect or missing archive password.");
                throw new InvalidOperationException($"7-Zip extraction failed (exit {code}): {FirstErrorLine(errText)}");
            }

            long reclaimed = 0;
            int deletedCount = 0;
            if (options.DeletePartsWhileExtracting)
            {
                var toDelete = stagedJournal.Count > 0
                    ? stagedJournal.Select(j => j.StagedPath).ToList()
                    : archive.Volumes.Select(v => v.FullPath).ToList();

                foreach (var p in toDelete)
                {
                    if (File.Exists(p))
                    {
                        long sz = new FileInfo(p).Length;
                        SafeFileOps.DeleteWithRetry(p, ct);
                        reclaimed += sz;
                        deletedCount++;
                        progress?.Report(new ProgressSnapshot
                        {
                            StepIndex = 3,
                            Phase = "Cleaning Up Archives",
                            Percent = 100,
                            SpaceReclaimedBytes = reclaimed,
                            LogLine = $"[PEELED] {Path.GetFileName(p)} ({FormatHelper.FormatBytes(sz)})"
                        });
                    }
                }
                foreach (var v in archive.Volumes) v.RuntimeState = VolumeRuntimeState.Deleted;
            }
            else
            {
                foreach (var v in archive.Volumes) v.RuntimeState = VolumeRuntimeState.Kept;
            }

            sw.Stop();
            return new ExtractionSummary
            {
                ArchiveName = Path.GetFileName(archive.PrimaryPath),
                DestinationFolder = destDir,
                FilesExtracted = archive.FileCount,
                FoldersCreated = archive.FolderCount,
                BytesWritten = archive.TotalUncompressedBytes,
                SpaceReclaimedBytes = reclaimed,
                VolumesDeleted = deletedCount,
                Elapsed = sw.Elapsed
            };
        }
        catch
        {
            if (stagedJournal.Count > 0)
                RarStreamExtractor.RollbackStagedVolumes(stagedJournal, stagingDir, alreadyDeletedSome: false, progress);
            throw;
        }
        finally
        {
            if (stagingDir != null && Directory.Exists(stagingDir))
            {
                try
                {
                    if (!Directory.EnumerateFileSystemEntries(stagingDir).Any())
                        Directory.Delete(stagingDir);
                }
                catch { }
            }
        }
    }

    public static async Task<ExtractionSummary> ExtractSelectedAsync(
        ArchiveInfo archive,
        IEnumerable<string> relativePaths,
        string destFolder,
        string? password,
        FileConflictMode conflictMode,
        IProgress<ProgressSnapshot>? progress,
        CancellationToken ct)
    {
        if (archive.Engine == ArchiveEngineType.NativeZip)
        {
            var opts = new ExtractionOptions { DestinationFolder = destFolder, ConflictMode = conflictMode };
            return await ExtractNativeZipAsync(archive, opts, relativePaths, progress, ct);
        }

        using var guard = ExecutionStateGuard.Acquire();
        var sw = Stopwatch.StartNew();
        string exe = FindSevenZipExe() ?? throw new FileNotFoundException("7-Zip (7z.exe) was not found.");

        Directory.CreateDirectory(destFolder);
        string listFile = Path.Combine(Path.GetTempPath(), $"peel_sel_{Guid.NewGuid():N}.txt");
        try
        {
            var selected = relativePaths.Where(p => !string.IsNullOrWhiteSpace(p)).ToList();
            foreach (var rel in selected)
                FormatHelper.SafeCombineDest(destFolder, rel, isDirectory: true);

            await File.WriteAllLinesAsync(listFile, selected, new UTF8Encoding(false), ct);

            string conflictSwitch = conflictMode switch
            {
                FileConflictMode.Skip => "-aos",
                FileConflictMode.AutoRename => "-aou",
                _ => "-aoa"
            };

            var args = new List<string> { "x", "-y", conflictSwitch, "-bsp1", "-bso0", "-sccUTF-8", "-scsUTF-8", $"-o{destFolder}" };
            args.Add(!string.IsNullOrEmpty(password) ? $"-p{password}" : "-p");
            args.Add(archive.PrimaryPath);
            args.Add($"@{listFile}");

            progress?.Report(new ProgressSnapshot
            {
                StepIndex = 2,
                Phase = "Extracting Selected Files",
                Percent = 0,
                LogLine = $"Extracting {selected.Count:N0} selected item(s) → {destFolder}"
            });

            var (code, errText) = await RunWithProgressAsync(exe, args, stepIndex: 2, "Extracting Selected Files", 0, progress, ct);
            if (code != 0)
            {
                if (IsPasswordError(errText))
                    throw new UnauthorizedAccessException("Incorrect or missing archive password.");
                throw new InvalidOperationException($"7-Zip selective extraction failed (exit {code}): {FirstErrorLine(errText)}");
            }

            sw.Stop();
            return new ExtractionSummary
            {
                ArchiveName = Path.GetFileName(archive.PrimaryPath),
                DestinationFolder = destFolder,
                FilesExtracted = selected.Count,
                Elapsed = sw.Elapsed
            };
        }
        finally
        {
            if (File.Exists(listFile)) { try { File.Delete(listFile); } catch { } }
        }
    }

    /// <summary>
    /// Double-buffered async file copy (two 8 MiB ping-pong buffers + pre-sized destination + partial cleanup on failure).
    /// </summary>
    internal static async Task CopyFileDoubleBufferedAsync(
        string src,
        string dst,
        long totalBatchBytes,
        long batchBytesBefore,
        int stepIndex,
        string phase,
        IProgress<ProgressSnapshot>? progress,
        CancellationToken ct)
    {
        const int bufferSize = 8 * 1024 * 1024; // 8 MiB
        var sw = Stopwatch.StartNew();
        long lastReportMs = 0;
        long copied = 0;
        long fileLen = new FileInfo(src).Length;

        try
        {
            await using var srcFs = new FileStream(src, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize, FileOptions.SequentialScan | FileOptions.Asynchronous);
            await using var dstFs = new FileStream(dst, FileMode.Create, FileAccess.Write, FileShare.None, bufferSize, FileOptions.SequentialScan | FileOptions.Asynchronous);
            dstFs.SetLength(fileLen);

            byte[] bufA = new byte[bufferSize];
            byte[] bufB = new byte[bufferSize];

            int bytesRead = await srcFs.ReadAsync(bufA.AsMemory(0, bufferSize), ct);
            while (bytesRead > 0)
            {
                var writeTask = dstFs.WriteAsync(bufA.AsMemory(0, bytesRead), ct).AsTask();
                var nextReadTask = srcFs.ReadAsync(bufB.AsMemory(0, bufferSize), ct).AsTask();

                await Task.WhenAll(writeTask, nextReadTask);
                copied += bytesRead;
                bytesRead = nextReadTask.Result;
                (bufA, bufB) = (bufB, bufA);

                long nowMs = sw.ElapsedMilliseconds;
                if (nowMs - lastReportMs >= 200)
                {
                    double secs = Math.Max(0.001, sw.Elapsed.TotalSeconds);
                    double speed = copied / secs;
                    long doneTotal = batchBytesBefore + copied;
                    double pct = totalBatchBytes > 0 ? Math.Min(100.0, (double)doneTotal / totalBatchBytes * 100.0) : 0;
                    TimeSpan? eta = speed > 0 && totalBatchBytes > doneTotal
                        ? TimeSpan.FromSeconds((totalBatchBytes - doneTotal) / speed)
                        : null;

                    progress?.Report(new ProgressSnapshot
                    {
                        StepIndex = stepIndex,
                        Phase = phase,
                        Percent = pct,
                        BytesProcessed = doneTotal,
                        TotalBytes = totalBatchBytes,
                        SpeedBytesPerSec = speed,
                        Eta = eta,
                        CurrentItem = Path.GetFileName(src)
                    });
                    lastReportMs = nowMs;
                }
            }
            await dstFs.FlushAsync(ct);
        }
        catch
        {
            // Never leave an incomplete half-copied file on the overflow drive!
            try { if (File.Exists(dst)) File.Delete(dst); } catch { }
            throw;
        }
    }

    private static async Task<(int ExitCode, string Stdout, string Stderr)> RunCaptureAsync(string exe, List<string> args, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        foreach (var a in args) psi.ArgumentList.Add(a);

        using var job = new ChildProcessJob();
        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to launch 7z.exe");
        job.Attach(proc);
        proc.StandardInput.Close(); // Prevent any interactive prompt hang

        using var reg = ct.Register(() => { try { if (!proc.HasExited) proc.Kill(true); } catch { } });
        try
        {
            var outTask = proc.StandardOutput.ReadToEndAsync(ct);
            var errTask = proc.StandardError.ReadToEndAsync(ct);
            await proc.WaitForExitAsync(ct);
            return (proc.ExitCode, await outTask, await errTask);
        }
        finally
        {
            try { if (!proc.HasExited) proc.Kill(true); } catch { }
        }
    }

    private static async Task<(int ExitCode, string Stderr)> RunWithProgressAsync(
        string exe,
        List<string> args,
        int stepIndex,
        string phase,
        long totalBytes,
        IProgress<ProgressSnapshot>? progress,
        CancellationToken ct)
    {
        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        foreach (var a in args) psi.ArgumentList.Add(a);

        using var job = new ChildProcessJob();
        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to launch 7z.exe");
        job.Attach(proc);
        proc.StandardInput.Close();

        using var reg = ct.Register(() => { try { if (!proc.HasExited) proc.Kill(true); } catch { } });

        var sw = Stopwatch.StartNew();
        long lastReportMs = 0;
        var errSb = new StringBuilder();

        try
        {
            var errTask = Task.Run(async () =>
            {
                string? line;
                while ((line = await proc.StandardError.ReadLineAsync(ct)) != null)
                {
                    if (!string.IsNullOrWhiteSpace(line)) errSb.AppendLine(line);
                }
            }, ct);

            var buf = new char[256];
            var token = new StringBuilder();
            int read;
            while ((read = await proc.StandardOutput.ReadAsync(buf.AsMemory(0, buf.Length), ct)) > 0)
            {
                for (int i = 0; i < read; i++)
                {
                    char ch = buf[i];
                    if (ch == '\r' || ch == '\n')
                    {
                        string s = token.ToString().Trim();
                        token.Clear();
                        if (s.Length > 0)
                        {
                            var m = ProgressPercentRegex().Match(s);
                            if (m.Success && int.TryParse(m.Groups[1].Value, out int pct))
                            {
                                long nowMs = sw.ElapsedMilliseconds;
                                if (pct >= 100 || nowMs - lastReportMs >= 150)
                                {
                                    long approxBytes = totalBytes > 0 ? (long)(totalBytes * (pct / 100.0)) : 0;
                                    double speed = approxBytes > 0 ? approxBytes / Math.Max(0.1, sw.Elapsed.TotalSeconds) : 0;
                                    TimeSpan? eta = speed > 0 && pct > 0 && pct < 100
                                        ? TimeSpan.FromSeconds((totalBytes - approxBytes) / speed)
                                        : null;
                                    progress?.Report(new ProgressSnapshot
                                    {
                                        StepIndex = stepIndex,
                                        Phase = phase,
                                        Percent = pct,
                                        BytesProcessed = approxBytes,
                                        TotalBytes = totalBytes,
                                        SpeedBytesPerSec = speed,
                                        Eta = eta,
                                        CurrentItem = s
                                    });
                                    lastReportMs = nowMs;
                                }
                            }
                        }
                    }
                    else if (ch != '\b') token.Append(ch);
                }
            }

            await errTask;
            await proc.WaitForExitAsync(ct);

            string errText = errSb.ToString().Trim();
            if (proc.ExitCode != 0 && errText.Length > 0)
                progress?.Report(new ProgressSnapshot { StepIndex = stepIndex, Phase = phase, LogLine = $"7-Zip error: {FirstErrorLine(errText)}" });

            return (proc.ExitCode, errText);
        }
        finally
        {
            try { if (!proc.HasExited) proc.Kill(true); } catch { }
        }
    }

    private static bool IsPasswordError(string text) =>
        text.Contains("Wrong password", StringComparison.OrdinalIgnoreCase)
        || text.Contains("Can not open encrypted archive", StringComparison.OrdinalIgnoreCase)
        || text.Contains("Enter password", StringComparison.OrdinalIgnoreCase);

    private static string FirstErrorLine(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "Unknown error";
        foreach (var line in text.Split('\n'))
        {
            var t = line.Trim();
            if (t.StartsWith("ERROR:", StringComparison.OrdinalIgnoreCase)
                || t.Contains("Wrong password", StringComparison.OrdinalIgnoreCase)
                || t.Contains("Cannot", StringComparison.OrdinalIgnoreCase))
                return t;
        }
        return text.Length > 300 ? text[..300] : text;
    }
}
