using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace Peel.Core;

public static class RarStreamExtractor
{
    private const int ExtendedNameChars = 32768;
    private const uint MaxWriteChunkBytes = 8 * 1024 * 1024; // 8 MiB safe Win32 WriteFile slices

    public static Task<ArchiveInfo> InspectAsync(string selectedPath, string? password, CancellationToken ct)
    {
        return Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            UnrarNative.EnsureLoaded();
            var (primary, volumes, seqWarning) = FormatHelper.DiscoverVolumeSet(selectedPath);

            var entries = new List<ArchiveEntry>();
            bool isSolid = false;
            bool isEncrypted = false;
            bool hasUnknownSize = false;
            bool passwordRequested = false;

            UnrarNative.UnrarCallback cb = (msg, userData, p1, p2) =>
            {
                if (ct.IsCancellationRequested) return -1;
                if (msg == UnrarNative.UCM_NEEDPASSWORDW)
                {
                    passwordRequested = true;
                    isEncrypted = true;
                    if (string.IsNullOrEmpty(password)) return -1;
                    WriteUnicodeBuffer(p1, password, (int)p2);
                    return 1;
                }
                if (msg == UnrarNative.UCM_CHANGEVOLUMEW)
                    return p2 == UnrarNative.RAR_VOL_NOTIFY ? 1 : -1;
                if (msg == UnrarNative.UCM_LARGEDICT)
                    return HandleLargeDict((long)p1);
                return 0;
            };

            IntPtr arcNamePtr = Marshal.StringToHGlobalUni(primary);
            IntPtr fileNameExBuf = Marshal.AllocHGlobal(ExtendedNameChars * 2);
            IntPtr redirNameBuf = Marshal.AllocHGlobal(ExtendedNameChars * 2);
            IntPtr handle = IntPtr.Zero;

            try
            {
                var openData = new UnrarNative.RAROpenArchiveDataEx
                {
                    ArcNameW = arcNamePtr,
                    OpenMode = UnrarNative.RAR_OM_LIST,
                    Callback = Marshal.GetFunctionPointerForDelegate(cb)
                };

                handle = UnrarNative.RAROpenArchiveEx(ref openData);
                if (handle == IntPtr.Zero || openData.OpenResult != UnrarNative.ERAR_SUCCESS)
                {
                    if (passwordRequested || openData.OpenResult is UnrarNative.ERAR_MISSING_PASSWORD or UnrarNative.ERAR_BAD_PASSWORD)
                        throw new UnauthorizedAccessException("RAR archive has encrypted headers and requires a password.");
                    throw new InvalidOperationException($"Failed to open RAR archive: {UnrarNative.DescribeError((int)openData.OpenResult)}");
                }

                isSolid = (openData.Flags & UnrarNative.ROADF_SOLID) != 0;
                if ((openData.Flags & UnrarNative.ROADF_ENCHEADERS) != 0) isEncrypted = true;

                // Validate first-volume flag if this is a multi-volume RAR
                if ((openData.Flags & UnrarNative.ROADF_VOLUME) != 0
                    && (openData.Flags & UnrarNative.ROADF_FIRSTVOLUME) == 0
                    && string.IsNullOrEmpty(seqWarning))
                {
                    seqWarning = $"'{Path.GetFileName(primary)}' is not Volume 1 of this RAR set (Part 1 may be missing).";
                }

                while (true)
                {
                    ct.ThrowIfCancellationRequested();
                    var hdr = PrepareHeader(fileNameExBuf, redirNameBuf);
                    int res = UnrarNative.RARReadHeaderEx(handle, ref hdr);
                    if (res == UnrarNative.ERAR_END_ARCHIVE) break;
                    if (res != UnrarNative.ERAR_SUCCESS)
                        throw new InvalidOperationException($"Error reading RAR header: {UnrarNative.DescribeError(res)}");

                    bool enc = (hdr.Flags & UnrarNative.RHDF_ENCRYPTED) != 0;
                    if (enc) isEncrypted = true;
                    if (hdr.IsUnknownUnpSize) hasUnknownSize = true;

                    entries.Add(new ArchiveEntry
                    {
                        RelativePath = hdr.GetFileNameW(),
                        IsDirectory = (hdr.Flags & UnrarNative.RHDF_DIRECTORY) != 0,
                        UncompressedSize = hdr.GetUnpSize64(),
                        HasUnknownSize = hdr.IsUnknownUnpSize,
                        PackedSize = hdr.GetPackSize64(),
                        Crc32 = hdr.FileCRC,
                        IsEncrypted = enc,
                        RedirType = hdr.RedirType,
                        ModifiedUtc = hdr.GetMtimeUtc()
                    });

                    int pres = UnrarNative.RARProcessFileW(handle, UnrarNative.RAR_SKIP, null, null);
                    if (pres != UnrarNative.ERAR_SUCCESS)
                        throw new InvalidOperationException($"Error listing RAR archive: {UnrarNative.DescribeError(pres)}");
                }
            }
            finally
            {
                if (handle != IntPtr.Zero) UnrarNative.RARCloseArchive(handle);
                Marshal.FreeHGlobal(arcNamePtr);
                Marshal.FreeHGlobal(fileNameExBuf);
                Marshal.FreeHGlobal(redirNameBuf);
                GC.KeepAlive(cb);
            }

            return new ArchiveInfo
            {
                PrimaryPath = primary,
                Engine = ArchiveEngineType.Rar,
                FormatLabel = volumes.Count > 1 ? $"RAR ({volumes.Count} parts)" : "RAR",
                IsSolid = isSolid,
                IsEncrypted = isEncrypted,
                HasUnknownUncompressedSize = hasUnknownSize,
                SequenceWarning = seqWarning,
                Volumes = volumes,
                Entries = entries
            };
        }, ct);
    }

    /// <summary>
    /// Full read-only CRC32 integrity check that also accumulates exact uncompressed bytes per volume.
    /// </summary>
    public static Task VerifyAndProfileAsync(
        ArchiveInfo archive,
        string? password,
        IProgress<ProgressSnapshot>? progress,
        CancellationToken ct)
    {
        return Task.Run(() =>
        {
            using var sleepGuard = ExecutionStateGuard.Acquire();
            UnrarNative.EnsureLoaded();

            long totalExpected = Math.Max(1, archive.TotalUncompressedBytes);
            long totalRead = 0;
            long currentVolBytes = 0;
            string currentVolName = Path.GetFileName(archive.PrimaryPath);

            var volMeasured = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            var sw = Stopwatch.StartNew();
            long lastLogMs = 0;
            bool passwordFailed = false;

            progress?.Report(new ProgressSnapshot
            {
                StepIndex = 0,
                Phase = "Verifying Integrity (CRC32)",
                Percent = 0,
                TotalBytes = archive.TotalUncompressedBytes,
                CurrentVolume = currentVolName,
                LogLine = $"Starting read-only CRC32 verification across {archive.Volumes.Count} volume(s)..."
            });

            UnrarNative.UnrarCallback cb = (msg, userData, p1, p2) =>
            {
                if (ct.IsCancellationRequested) return -1;

                if (msg == UnrarNative.UCM_PROCESSDATA)
                {
                    long chunk = (long)p2;
                    totalRead += chunk;
                    currentVolBytes += chunk;

                    long nowMs = sw.ElapsedMilliseconds;
                    if (nowMs - lastLogMs >= 200)
                    {
                        double speed = totalRead / Math.Max(0.001, sw.Elapsed.TotalSeconds);
                        double pct = Math.Min(100.0, (double)totalRead / totalExpected * 100.0);
                        TimeSpan? eta = speed > 0 && totalExpected > totalRead
                            ? TimeSpan.FromSeconds((totalExpected - totalRead) / speed)
                            : null;
                        progress?.Report(new ProgressSnapshot
                        {
                            StepIndex = 0,
                            Phase = "Verifying Integrity (CRC32)",
                            Percent = pct,
                            BytesProcessed = totalRead,
                            TotalBytes = archive.TotalUncompressedBytes,
                            SpeedBytesPerSec = speed,
                            Eta = eta,
                            CurrentVolume = currentVolName
                        });
                        lastLogMs = nowMs;
                    }
                    return 1;
                }
                if (msg == UnrarNative.UCM_CHANGEVOLUMEW)
                {
                    string nextPath = Marshal.PtrToStringUni(p1) ?? "";
                    if (p2 == UnrarNative.RAR_VOL_NOTIFY)
                    {
                        volMeasured[currentVolName] = volMeasured.GetValueOrDefault(currentVolName) + currentVolBytes;
                        progress?.Report(new ProgressSnapshot
                        {
                            StepIndex = 0,
                            Phase = "Verifying Integrity (CRC32)",
                            Percent = Math.Min(100.0, (double)totalRead / totalExpected * 100.0),
                            BytesProcessed = totalRead,
                            TotalBytes = archive.TotalUncompressedBytes,
                            CurrentVolume = Path.GetFileName(nextPath),
                            LogLine = $"Verified {currentVolName} ({FormatHelper.FormatBytes(currentVolBytes)} uncompressed) → {Path.GetFileName(nextPath)}"
                        });
                        currentVolName = Path.GetFileName(nextPath);
                        currentVolBytes = 0;
                        return 1;
                    }
                    return -1;
                }
                if (msg == UnrarNative.UCM_NEEDPASSWORDW)
                {
                    if (string.IsNullOrEmpty(password)) { passwordFailed = true; return -1; }
                    WriteUnicodeBuffer(p1, password, (int)p2);
                    return 1;
                }
                if (msg == UnrarNative.UCM_LARGEDICT)
                    return HandleLargeDict((long)p1);
                return 0;
            };

            IntPtr arcNamePtr = Marshal.StringToHGlobalUni(archive.PrimaryPath);
            IntPtr fileNameExBuf = Marshal.AllocHGlobal(ExtendedNameChars * 2);
            IntPtr redirNameBuf = Marshal.AllocHGlobal(ExtendedNameChars * 2);
            IntPtr handle = IntPtr.Zero;
            try
            {
                var openData = new UnrarNative.RAROpenArchiveDataEx
                {
                    ArcNameW = arcNamePtr,
                    OpenMode = UnrarNative.RAR_OM_EXTRACT,
                    Callback = Marshal.GetFunctionPointerForDelegate(cb)
                };

                handle = UnrarNative.RAROpenArchiveEx(ref openData);
                if (handle == IntPtr.Zero || openData.OpenResult != UnrarNative.ERAR_SUCCESS)
                {
                    if (passwordFailed || openData.OpenResult is UnrarNative.ERAR_BAD_PASSWORD or UnrarNative.ERAR_MISSING_PASSWORD)
                        throw new UnauthorizedAccessException("Incorrect or missing RAR password.");
                    throw new InvalidOperationException($"Failed to open RAR for verification: {UnrarNative.DescribeError((int)openData.OpenResult)}");
                }

                int filesOk = 0;
                while (true)
                {
                    ct.ThrowIfCancellationRequested();
                    var hdr = PrepareHeader(fileNameExBuf, redirNameBuf);
                    int res = UnrarNative.RARReadHeaderEx(handle, ref hdr);
                    if (res == UnrarNative.ERAR_END_ARCHIVE) break;
                    if (res != UnrarNative.ERAR_SUCCESS)
                        throw new InvalidOperationException($"RARReadHeaderEx failed: {UnrarNative.DescribeError(res)}");

                    bool isDir = (hdr.Flags & UnrarNative.RHDF_DIRECTORY) != 0;
                    int op = (isDir || hdr.RedirType != UnrarNative.REDIR_NONE) ? UnrarNative.RAR_SKIP : UnrarNative.RAR_TEST;
                    int pres = UnrarNative.RARProcessFileW(handle, op, null, null);
                    if (ct.IsCancellationRequested) throw new OperationCanceledException(ct);
                    if (pres != UnrarNative.ERAR_SUCCESS)
                    {
                        if (passwordFailed || pres is UnrarNative.ERAR_BAD_PASSWORD or UnrarNative.ERAR_MISSING_PASSWORD)
                            throw new UnauthorizedAccessException("Incorrect or missing RAR password.");
                        throw new InvalidOperationException($"CRC verification FAILED on '{hdr.GetFileNameW()}': {UnrarNative.DescribeError(pres)}");
                    }
                    if (!isDir) filesOk++;
                }

                volMeasured[currentVolName] = volMeasured.GetValueOrDefault(currentVolName) + currentVolBytes;
                foreach (var v in archive.Volumes)
                {
                    v.MeasuredUncompressedBytes = volMeasured.GetValueOrDefault(v.FileName, 0);
                }

                double avgSpeed = totalRead / Math.Max(0.001, sw.Elapsed.TotalSeconds);
                progress?.Report(new ProgressSnapshot
                {
                    StepIndex = 0,
                    Phase = "Verification Passed",
                    Percent = 100,
                    BytesProcessed = totalRead,
                    TotalBytes = archive.TotalUncompressedBytes,
                    SpeedBytesPerSec = avgSpeed,
                    LogLine = $"Integrity PASSED: {filesOk:N0} file(s), {FormatHelper.FormatBytes(totalRead)} verified at {FormatHelper.FormatSpeed(avgSpeed)} (0 errors)."
                });
            }
            finally
            {
                if (handle != IntPtr.Zero) UnrarNative.RARCloseArchive(handle);
                Marshal.FreeHGlobal(arcNamePtr);
                Marshal.FreeHGlobal(fileNameExBuf);
                Marshal.FreeHGlobal(redirNameBuf);
                GC.KeepAlive(cb);
            }
        }, ct);
    }

    /// <summary>
    /// Full stream-extraction with zero file pre-allocation, staging rollback journal, sleep guard,
    /// RAR5 redirection/reference support, and immediate volume deletion once unlocked.
    /// </summary>
    public static async Task<ExtractionSummary> ExtractStreamAndDeleteAsync(
        ArchiveInfo archive,
        ExtractionOptions options,
        IProgress<ProgressSnapshot>? progress,
        CancellationToken ct)
    {
        using var sleepGuard = ExecutionStateGuard.Acquire();
        UnrarNative.EnsureLoaded();
        var totalSw = Stopwatch.StartNew();

        // Guard: never destructively delete parts of an incomplete volume sequence
        if (options.DeletePartsWhileExtracting && !string.IsNullOrEmpty(archive.SequenceWarning))
            throw new InvalidOperationException($"Refusing to delete archive parts because the volume sequence looks incomplete: {archive.SequenceWarning}");

        string destRoot = Path.GetFullPath(options.DestinationFolder);
        Directory.CreateDirectory(destRoot);

        foreach (var v in archive.Volumes)
        {
            v.RuntimeState = VolumeRuntimeState.Pending;
            v.RuntimeNote = "";
        }

        // Step 1: Pre-extraction read-only CRC32 verify (skip redundant pass when keeping archives -> 2x faster!)
        if (options.VerifyBeforeDelete && options.DeletePartsWhileExtracting)
        {
            await VerifyAndProfileAsync(archive, options.Password, progress, ct);
        }

        // Re-compute and strictly enforce SpacePlanner pre-flight contract
        var plan = SpacePlanner.Analyze(archive, destRoot, options.ExplicitOverflowDrive);
        SpacePlanner.EnforcePreFlight(plan, options);

        var volMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var volObjMap = new Dictionary<string, VolumeInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (var v in archive.Volumes)
        {
            volMap[v.FileName] = v.FullPath;
            volObjMap[v.FileName] = v;
        }

        string? stagingDir = null;
        var stagedJournal = new List<(string OriginalPath, string StagedPath, VolumeInfo Vol)>();
        bool anyVolumeIrreversiblyDeleted = false;

        try
        {
            // Step 2: Stage trailing volume(s) to overflow drive if planned (with rollback journal!)
            if (options.UseOverflowStagingIfNeeded
                && options.DeletePartsWhileExtracting
                && plan.Verdict == SpaceVerdict.NeedsOverflowStaging
                && !string.IsNullOrWhiteSpace(plan.RecommendedOverflowDrive)
                && plan.VolumesToStage.Count > 0)
            {
                string stageParent = !string.IsNullOrWhiteSpace(options.StagingParentOverride)
                    ? options.StagingParentOverride
                    : plan.RecommendedOverflowDrive;
                stagingDir = Path.Combine(stageParent, $"_Peel_Stage_{Guid.NewGuid():N}"[..24]);
                Directory.CreateDirectory(stagingDir);

                long totalStageBytes = plan.VolumesToStage.Sum(v => v.CompressedBytes);
                long stagedSoFar = 0;

                progress?.Report(new ProgressSnapshot
                {
                    StepIndex = 1,
                    Phase = "Staging Trailing Part(s) to Overflow Drive",
                    Percent = 0,
                    TotalBytes = totalStageBytes,
                    LogLine = $"Staging {plan.VolumesToStage.Count} part(s) ({FormatHelper.FormatBytes(totalStageBytes)}) → {stagingDir}"
                });

                foreach (var vol in plan.VolumesToStage)
                {
                    string stagedDst = Path.Combine(stagingDir, vol.FileName);
                    await SevenZipEngine.CopyFileDoubleBufferedAsync(
                        vol.FullPath, stagedDst, totalStageBytes, stagedSoFar,
                        stepIndex: 1, "Staging Trailing Part(s)", progress, ct);
                    stagedSoFar += vol.CompressedBytes;

                    long dstLen = new FileInfo(stagedDst).Length;
                    if (dstLen != vol.CompressedBytes)
                    {
                        try { File.Delete(stagedDst); } catch { }
                        throw new IOException($"Staged volume size mismatch for {vol.FileName}: expected {vol.CompressedBytes}, got {dstLen}.");
                    }

                    SafeFileOps.DeleteWithRetry(vol.FullPath, ct);
                    stagedJournal.Add((vol.FullPath, stagedDst, vol));
                    volMap[vol.FileName] = stagedDst;
                    vol.RuntimeState = VolumeRuntimeState.Staged;
                    vol.RuntimeNote = $"Staged ({plan.RecommendedOverflowDrive})";

                    progress?.Report(new ProgressSnapshot
                    {
                        StepIndex = 1,
                        Phase = "Staging Trailing Part(s) to Overflow Drive",
                        Percent = Math.Min(100.0, (double)stagedSoFar / Math.Max(1, totalStageBytes) * 100.0),
                        LogLine = $"Staged {vol.FileName} → {plan.RecommendedOverflowDrive} ({plan.DestinationDrive} now has {FormatHelper.FormatBytes(SpacePlanner.GetDriveFreeBytes(destRoot))} free)"
                    });
                }
            }

            // Step 3: Stream-extract with UnRAR64.dll + direct 64-bit Win32 sequential WriteFile
            return await Task.Run(() =>
            {
                string part1Path = volMap[archive.Volumes[0].FileName];
                string currentVol = part1Path;
                if (volObjMap.TryGetValue(Path.GetFileName(part1Path), out var v0))
                    v0.RuntimeState = VolumeRuntimeState.Active;

                string? pendingDeleteVol = null;
                string? pendingNewVol = null;
                var deletedVols = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                IntPtr currentFileHandle = IntPtr.Zero;
                string currentFilePath = "";
                long currentFileWritten = 0;
                long totalWritten = 0;
                long spaceReclaimed = 0;
                int volumesDeleted = 0;
                long totalExpected = Math.Max(1, archive.TotalUncompressedBytes);
                string? callbackError = null;
                bool passwordFailed = false;

                var sw = Stopwatch.StartNew();
                long lastReportMs = 0;
                string destDrive = plan.DestinationDrive;

                bool TryDeleteVolume(string volPath)
                {
                    string norm = Path.GetFullPath(volPath);
                    if (deletedVols.Contains(norm)) return true;
                    if (!File.Exists(norm)) { deletedVols.Add(norm); return true; }

                    long size = new FileInfo(norm).Length;
                    long freeBefore = SpacePlanner.GetDriveFreeBytes(destRoot);
                    string vName = Path.GetFileName(norm);

                    try
                    {
                        SafeFileOps.DeleteWithRetry(norm, ct);
                        deletedVols.Add(norm);
                        anyVolumeIrreversiblyDeleted = true;
                        volumesDeleted++;
                        spaceReclaimed += size;

                        long freeAfter = norm.StartsWith(destDrive, StringComparison.OrdinalIgnoreCase)
                            ? SafeFileOps.WaitForSpaceReclamation(destRoot, freeBefore, size, ct)
                            : SpacePlanner.GetDriveFreeBytes(destRoot);

                        if (volObjMap.TryGetValue(vName, out var vi))
                            vi.RuntimeState = VolumeRuntimeState.Deleted;

                        progress?.Report(new ProgressSnapshot
                        {
                            StepIndex = 2,
                            Phase = "Peeling & Extracting",
                            Percent = Math.Min(100.0, (double)totalWritten / totalExpected * 100.0),
                            BytesProcessed = totalWritten,
                            TotalBytes = archive.TotalUncompressedBytes,
                            SpaceReclaimedBytes = spaceReclaimed,
                            CurrentVolume = Path.GetFileName(currentVol),
                            LogLine = $"[PEELED] {vName} ({FormatHelper.FormatBytes(size)}) | {destDrive} free: {FormatHelper.FormatBytes(freeBefore)} → {FormatHelper.FormatBytes(freeAfter)}"
                        });
                        return true;
                    }
                    catch (OperationCanceledException)
                    {
                        return false;
                    }
                    catch (Exception ex)
                    {
                        callbackError = $"Failed to delete finished volume '{norm}': {ex.Message}";
                        if (volObjMap.TryGetValue(vName, out var vi)) vi.RuntimeState = VolumeRuntimeState.Failed;
                        return false;
                    }
                }

                UnrarNative.UnrarCallback cb = (msg, userData, p1, p2) =>
                {
                    if (ct.IsCancellationRequested) return -1;

                    if (msg == UnrarNative.UCM_PROCESSDATA)
                    {
                        if (pendingDeleteVol != null)
                        {
                            string oldV = pendingDeleteVol;
                            string? newV = pendingNewVol;
                            pendingDeleteVol = null;
                            pendingNewVol = null;
                            if (newV != null) currentVol = newV;
                            if (volObjMap.TryGetValue(Path.GetFileName(currentVol), out var vCur))
                                vCur.RuntimeState = VolumeRuntimeState.Active;
                            if (options.DeletePartsWhileExtracting && !TryDeleteVolume(oldV))
                                return -1;
                        }

                        long chunkLen = (long)p2;
                        if (currentFileHandle != IntPtr.Zero && chunkLen > 0)
                        {
                            long offset = 0;
                            while (offset < chunkLen)
                            {
                                if (ct.IsCancellationRequested) return -1;
                                uint toWrite = (uint)Math.Min(chunkLen - offset, MaxWriteChunkBytes);
                                // Safe 64-bit native pointer arithmetic (no 32-bit int overflow!)
                                IntPtr slicePtr = (IntPtr)(p1 + (nint)offset);
                                bool ok = UnrarNative.WriteFile(currentFileHandle, slicePtr, toWrite, out uint written, IntPtr.Zero);
                                if (!ok || written == 0)
                                {
                                    int err = Marshal.GetLastWin32Error();
                                    callbackError = $"WriteFile failed on '{currentFilePath}' (Win32 error {err}, {destDrive} free: {FormatHelper.FormatBytes(SpacePlanner.GetDriveFreeBytes(destRoot))})";
                                    return -1;
                                }
                                offset += written;
                            }
                        }

                        currentFileWritten += chunkLen;
                        totalWritten += chunkLen;

                        long nowMs = sw.ElapsedMilliseconds;
                        if (nowMs - lastReportMs >= 200)
                        {
                            double speed = totalWritten / Math.Max(0.001, sw.Elapsed.TotalSeconds);
                            double pct = Math.Min(100.0, (double)totalWritten / totalExpected * 100.0);
                            TimeSpan? eta = speed > 0 && totalExpected > totalWritten
                                ? TimeSpan.FromSeconds((totalExpected - totalWritten) / speed)
                                : null;

                            progress?.Report(new ProgressSnapshot
                            {
                                StepIndex = 2,
                                Phase = options.DeletePartsWhileExtracting ? "Peeling & Extracting" : "Extracting",
                                Percent = pct,
                                BytesProcessed = totalWritten,
                                TotalBytes = archive.TotalUncompressedBytes,
                                SpaceReclaimedBytes = spaceReclaimed,
                                SpeedBytesPerSec = speed,
                                Eta = eta,
                                CurrentItem = Path.GetFileName(currentFilePath),
                                CurrentVolume = Path.GetFileName(currentVol)
                            });
                            lastReportMs = nowMs;
                        }
                        return 1;
                    }

                    if (msg == UnrarNative.UCM_CHANGEVOLUMEW)
                    {
                        string reqPath = Marshal.PtrToStringUni(p1) ?? "";
                        string reqBase = Path.GetFileName(reqPath);

                        if (p2 == UnrarNative.RAR_VOL_ASK)
                        {
                            if (volMap.TryGetValue(reqBase, out string? mapped) && File.Exists(mapped))
                            {
                                WriteUnicodeBuffer(p1, mapped, 1024);
                                pendingDeleteVol = currentVol;
                                pendingNewVol = mapped;
                                progress?.Report(new ProgressSnapshot
                                {
                                    StepIndex = 2,
                                    Phase = "Peeling & Extracting",
                                    Percent = Math.Min(100.0, (double)totalWritten / totalExpected * 100.0),
                                    SpaceReclaimedBytes = spaceReclaimed,
                                    CurrentVolume = reqBase,
                                    LogLine = $"Redirecting {reqBase} → {mapped}"
                                });
                                return 1;
                            }
                            callbackError = $"Required RAR volume missing: {reqPath}";
                            return -1;
                        }

                        if (p2 == UnrarNative.RAR_VOL_NOTIFY)
                        {
                            string oldVol = pendingDeleteVol ?? currentVol;
                            pendingDeleteVol = null;
                            pendingNewVol = null;
                            currentVol = Path.GetFullPath(reqPath);

                            if (!string.Equals(Path.GetFullPath(oldVol), currentVol, StringComparison.OrdinalIgnoreCase))
                            {
                                if (options.DeletePartsWhileExtracting)
                                {
                                    if (!TryDeleteVolume(oldVol)) return -1;
                                }
                                else if (volObjMap.TryGetValue(Path.GetFileName(oldVol), out var vDone))
                                {
                                    vDone.RuntimeState = VolumeRuntimeState.Kept;
                                }
                            }
                            if (volObjMap.TryGetValue(Path.GetFileName(currentVol), out var vNext))
                                vNext.RuntimeState = VolumeRuntimeState.Active;
                            return 1;
                        }
                    }

                    if (msg == UnrarNative.UCM_NEEDPASSWORDW)
                    {
                        if (string.IsNullOrEmpty(options.Password)) { passwordFailed = true; return -1; }
                        WriteUnicodeBuffer(p1, options.Password, (int)p2);
                        return 1;
                    }

                    if (msg == UnrarNative.UCM_LARGEDICT)
                        return HandleLargeDict((long)p1);

                    return 0;
                };

                progress?.Report(new ProgressSnapshot
                {
                    StepIndex = 2,
                    Phase = options.DeletePartsWhileExtracting ? "Peeling & Extracting" : "Extracting",
                    Percent = 0,
                    TotalBytes = archive.TotalUncompressedBytes,
                    CurrentVolume = Path.GetFileName(part1Path),
                    LogLine = $"Extracting to {destRoot} ({destDrive} free: {FormatHelper.FormatBytes(SpacePlanner.GetDriveFreeBytes(destRoot))})"
                });

                IntPtr arcNamePtr = Marshal.StringToHGlobalUni(part1Path);
                IntPtr fileNameExBuf = Marshal.AllocHGlobal(ExtendedNameChars * 2);
                IntPtr redirNameBuf = Marshal.AllocHGlobal(ExtendedNameChars * 2);
                IntPtr handle = IntPtr.Zero;
                int filesExtracted = 0;
                int dirsCreated = 0;
                var dirTimestamps = new List<(string Path, UnrarNative.FILETIME Mtime)>();

                try
                {
                    var openData = new UnrarNative.RAROpenArchiveDataEx
                    {
                        ArcNameW = arcNamePtr,
                        OpenMode = UnrarNative.RAR_OM_EXTRACT,
                        Callback = Marshal.GetFunctionPointerForDelegate(cb)
                    };

                    handle = UnrarNative.RAROpenArchiveEx(ref openData);
                    if (handle == IntPtr.Zero || openData.OpenResult != UnrarNative.ERAR_SUCCESS)
                    {
                        if (passwordFailed || openData.OpenResult is UnrarNative.ERAR_BAD_PASSWORD or UnrarNative.ERAR_MISSING_PASSWORD)
                            throw new UnauthorizedAccessException("Incorrect or missing RAR password.");
                        throw new InvalidOperationException($"Failed to open RAR archive: {UnrarNative.DescribeError((int)openData.OpenResult)}");
                    }

                    while (true)
                    {
                        ct.ThrowIfCancellationRequested();
                        var hdr = PrepareHeader(fileNameExBuf, redirNameBuf);
                        int res = UnrarNative.RARReadHeaderEx(handle, ref hdr);
                        if (res == UnrarNative.ERAR_END_ARCHIVE) break;
                        if (res != UnrarNative.ERAR_SUCCESS)
                            throw new InvalidOperationException($"RARReadHeaderEx failed: {UnrarNative.DescribeError(res)}");

                        string relPath = hdr.GetFileNameW();
                        bool isDir = (hdr.Flags & UnrarNative.RHDF_DIRECTORY) != 0;
                        string rawTargetPath = FormatHelper.SafeCombineDest(destRoot, relPath, isDir);
                        long expectedSize = hdr.GetUnpSize64();
                        bool unknownSize = hdr.IsUnknownUnpSize;

                        // Handle RAR5 Redirection entries (-oi deduplicated copies, hardlinks, symlinks)
                        if (hdr.RedirType != UnrarNative.REDIR_NONE)
                        {
                            string redirRaw = hdr.GetRedirNameW();
                            int rpres = UnrarNative.RARProcessFileW(handle, UnrarNative.RAR_SKIP, null, null);
                            if (rpres != UnrarNative.ERAR_SUCCESS)
                                throw new InvalidOperationException($"Redirection skip failed on '{relPath}': {UnrarNative.DescribeError(rpres)}");

                            HandleRedirectionEntry(destRoot, rawTargetPath, hdr.RedirType, redirRaw, hdr.DirTarget != 0, options.ConflictMode);
                            filesExtracted++;
                            continue;
                        }

                        if (isDir)
                        {
                            Directory.CreateDirectory(rawTargetPath);
                            int pres = UnrarNative.RARProcessFileW(handle, UnrarNative.RAR_SKIP, null, null);
                            if (pres != UnrarNative.ERAR_SUCCESS)
                                throw new InvalidOperationException($"Directory skip failed on '{relPath}': {UnrarNative.DescribeError(pres)}");
                            if (hdr.MtimeLow != 0 || hdr.MtimeHigh != 0)
                                dirTimestamps.Add((rawTargetPath, new UnrarNative.FILETIME { dwLowDateTime = hdr.MtimeLow, dwHighDateTime = hdr.MtimeHigh }));
                            dirsCreated++;
                        }
                        else
                        {
                            string? targetPath = SafeFileOps.ResolveConflict(rawTargetPath, options.ConflictMode);
                            if (targetPath == null)
                            {
                                int spres = UnrarNative.RARProcessFileW(handle, UnrarNative.RAR_SKIP, null, null);
                                if (spres != UnrarNative.ERAR_SUCCESS)
                                    throw new InvalidOperationException($"Skip failed on '{relPath}': {UnrarNative.DescribeError(spres)}");
                                continue;
                            }

                            string? parentDir = Path.GetDirectoryName(targetPath);
                            if (!string.IsNullOrEmpty(parentDir))
                                Directory.CreateDirectory(parentDir);

                            currentFileHandle = UnrarNative.CreateFileW(
                                FormatHelper.ToWinLongPath(targetPath),
                                UnrarNative.GENERIC_WRITE,
                                UnrarNative.FILE_SHARE_READ,
                                IntPtr.Zero,
                                UnrarNative.CREATE_ALWAYS,
                                UnrarNative.FILE_ATTRIBUTE_NORMAL | UnrarNative.FILE_FLAG_SEQUENTIAL_SCAN,
                                IntPtr.Zero);

                            if (currentFileHandle == UnrarNative.INVALID_HANDLE_VALUE)
                            {
                                int err = Marshal.GetLastWin32Error();
                                currentFileHandle = IntPtr.Zero;
                                throw new IOException($"CreateFileW failed for '{targetPath}' (Win32 error {err})");
                            }

                            currentFilePath = targetPath;
                            currentFileWritten = 0;

                            if (expectedSize >= 500L * 1024 * 1024)
                            {
                                progress?.Report(new ProgressSnapshot
                                {
                                    StepIndex = 2,
                                    Phase = options.DeletePartsWhileExtracting ? "Peeling & Extracting" : "Extracting",
                                    Percent = Math.Min(100.0, (double)totalWritten / totalExpected * 100.0),
                                    BytesProcessed = totalWritten,
                                    TotalBytes = archive.TotalUncompressedBytes,
                                    SpaceReclaimedBytes = spaceReclaimed,
                                    CurrentItem = Path.GetFileName(targetPath),
                                    CurrentVolume = Path.GetFileName(currentVol),
                                    LogLine = $"Streaming large file: {relPath} ({FormatHelper.FormatBytes(expectedSize)})"
                                });
                            }

                            int pres = UnrarNative.RARProcessFileW(handle, UnrarNative.RAR_TEST, null, null);

                            if (pres == UnrarNative.ERAR_SUCCESS && (hdr.MtimeLow != 0 || hdr.MtimeHigh != 0))
                            {
                                var ft = new UnrarNative.FILETIME { dwLowDateTime = hdr.MtimeLow, dwHighDateTime = hdr.MtimeHigh };
                                UnrarNative.SetFileTime(currentFileHandle, IntPtr.Zero, IntPtr.Zero, ref ft);
                            }

                            UnrarNative.CloseHandle(currentFileHandle);
                            currentFileHandle = IntPtr.Zero;

                            bool failed = ct.IsCancellationRequested || callbackError != null || pres != UnrarNative.ERAR_SUCCESS
                                || (!unknownSize && currentFileWritten != expectedSize);

                            if (failed)
                            {
                                // Clean up partial/corrupt output file so we don't strand GiBs of garbage on disk
                                try { if (File.Exists(targetPath)) File.Delete(targetPath); } catch { }

                                if (ct.IsCancellationRequested) throw new OperationCanceledException(ct);
                                if (callbackError != null) throw new IOException(callbackError);
                                if (pres != UnrarNative.ERAR_SUCCESS)
                                {
                                    if (passwordFailed || pres is UnrarNative.ERAR_BAD_PASSWORD or UnrarNative.ERAR_MISSING_PASSWORD)
                                        throw new UnauthorizedAccessException("Incorrect or missing RAR password.");
                                    throw new InvalidOperationException($"Extraction/CRC failed on '{relPath}': {UnrarNative.DescribeError(pres)}");
                                }
                                throw new IOException($"Extracted size mismatch on '{relPath}': wrote {currentFileWritten}, expected {expectedSize}.");
                            }

                            filesExtracted++;
                        }
                    }

                    // Restore directory timestamps bottom-up
                    for (int i = dirTimestamps.Count - 1; i >= 0; i--)
                    {
                        var (dPath, ft) = dirTimestamps[i];
                        IntPtr dh = UnrarNative.CreateFileW(
                            FormatHelper.ToWinLongPath(dPath),
                            UnrarNative.FILE_WRITE_ATTRIBUTES,
                            UnrarNative.FILE_SHARE_READ | UnrarNative.FILE_SHARE_WRITE,
                            IntPtr.Zero, UnrarNative.OPEN_EXISTING, UnrarNative.FILE_FLAG_BACKUP_SEMANTICS, IntPtr.Zero);
                        if (dh != UnrarNative.INVALID_HANDLE_VALUE)
                        {
                            UnrarNative.SetFileTime(dh, IntPtr.Zero, IntPtr.Zero, ref ft);
                            UnrarNative.CloseHandle(dh);
                        }
                    }
                }
                finally
                {
                    if (currentFileHandle != IntPtr.Zero)
                    {
                        UnrarNative.CloseHandle(currentFileHandle);
                        currentFileHandle = IntPtr.Zero;
                    }
                    if (handle != IntPtr.Zero) UnrarNative.RARCloseArchive(handle);
                    Marshal.FreeHGlobal(arcNamePtr);
                    Marshal.FreeHGlobal(fileNameExBuf);
                    Marshal.FreeHGlobal(redirNameBuf);
                    GC.KeepAlive(cb);
                }

                // Archive is closed and 100% verified — delete final volume if requested
                if (options.DeletePartsWhileExtracting)
                {
                    if (!TryDeleteVolume(currentVol))
                        throw new IOException(callbackError ?? $"Failed to delete final volume '{currentVol}'.");
                }
                else if (volObjMap.TryGetValue(Path.GetFileName(currentVol), out var vFinal))
                {
                    vFinal.RuntimeState = VolumeRuntimeState.Kept;
                }

                totalSw.Stop();
                double avgSpeed = totalWritten / Math.Max(0.001, totalSw.Elapsed.TotalSeconds);
                progress?.Report(new ProgressSnapshot
                {
                    StepIndex = 3,
                    Phase = "Completed",
                    Percent = 100,
                    BytesProcessed = totalWritten,
                    TotalBytes = archive.TotalUncompressedBytes,
                    SpaceReclaimedBytes = spaceReclaimed,
                    SpeedBytesPerSec = avgSpeed,
                    LogLine = $"SUCCESS: {filesExtracted:N0} files, {dirsCreated:N0} folders ({FormatHelper.FormatBytes(totalWritten)}) in {totalSw.Elapsed.TotalSeconds:0.1}s ({FormatHelper.FormatSpeed(avgSpeed)} avg). Reclaimed {FormatHelper.FormatBytes(spaceReclaimed)}."
                });

                return new ExtractionSummary
                {
                    ArchiveName = Path.GetFileName(archive.PrimaryPath),
                    DestinationFolder = destRoot,
                    FilesExtracted = filesExtracted,
                    FoldersCreated = dirsCreated,
                    BytesWritten = totalWritten,
                    SpaceReclaimedBytes = spaceReclaimed,
                    VolumesDeleted = volumesDeleted,
                    Elapsed = totalSw.Elapsed
                };
            }, ct);
        }
        catch
        {
            // ROLLBACK JOURNAL: restore any staged volumes that were NOT deleted so nothing is ever stranded!
            if (stagedJournal.Count > 0)
            {
                RollbackStagedVolumes(stagedJournal, stagingDir, anyVolumeIrreversiblyDeleted, progress);
            }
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

    public static void RollbackStagedVolumes(
        List<(string OriginalPath, string StagedPath, VolumeInfo Vol)> journal,
        string? stagingDir,
        bool alreadyDeletedSome,
        IProgress<ProgressSnapshot>? progress)
    {
        var unrecovered = new List<(string Original, string Staged)>();
        foreach (var (orig, staged, vol) in journal)
        {
            if (!File.Exists(staged)) continue;
            try
            {
                long sz = new FileInfo(staged).Length;
                long origFree = SpacePlanner.GetDriveFreeBytes(orig);
                if (!alreadyDeletedSome && origFree > sz + 32L * 1024 * 1024)
                {
                    File.Copy(staged, orig, overwrite: true);
                    if (new FileInfo(orig).Length == sz)
                    {
                        File.Delete(staged);
                        vol.RuntimeState = VolumeRuntimeState.Pending;
                        progress?.Report(new ProgressSnapshot { LogLine = $"[ROLLBACK] Restored {Path.GetFileName(orig)} back to original folder." });
                        continue;
                    }
                }
                unrecovered.Add((orig, staged));
            }
            catch
            {
                unrecovered.Add((orig, staged));
            }
        }

        if (unrecovered.Count > 0 && stagingDir != null && Directory.Exists(stagingDir))
        {
            try
            {
                string manifest = Path.Combine(stagingDir, "_Peel_recovery.json");
                File.WriteAllText(manifest, JsonSerializer.Serialize(
                    unrecovered.Select(u => new { u.Original, u.Staged }),
                    new JsonSerializerOptions { WriteIndented = true }));
                progress?.Report(new ProgressSnapshot
                {
                    LogLine = $"[RECOVERY NOTE] {unrecovered.Count} staged volume(s) remain intact in: {stagingDir} (see _Peel_recovery.json)"
                });
            }
            catch { }
        }
    }

    /// <summary>
    /// Extracts ONLY the selected relative paths from a RAR archive (never deletes archive volumes).
    /// Handles solid archives cleanly (checks RAR_SKIP return codes and emits scanning progress).
    /// </summary>
    public static Task<ExtractionSummary> ExtractSelectedAsync(
        ArchiveInfo archive,
        IEnumerable<string> selectedPaths,
        string destRoot,
        string? password,
        FileConflictMode conflictMode,
        IProgress<ProgressSnapshot>? progress,
        CancellationToken ct)
    {
        return Task.Run(() =>
        {
            using var sleepGuard = ExecutionStateGuard.Acquire();
            UnrarNative.EnsureLoaded();
            Directory.CreateDirectory(destRoot);

            var wanted = new HashSet<string>(
                selectedPaths.Select(p => p.Replace('/', '\\').TrimStart('\\')),
                StringComparer.OrdinalIgnoreCase);

            long totalExpected = archive.Entries
                .Where(e => !e.IsDirectory && wanted.Contains(e.RelativePath.Replace('/', '\\').TrimStart('\\')))
                .Sum(e => e.UncompressedSize);

            IntPtr currentFileHandle = IntPtr.Zero;
            long totalWritten = 0;
            long solidSkipped = 0;
            string? callbackError = null;
            bool passwordFailed = false;
            var sw = Stopwatch.StartNew();
            long lastReportMs = 0;

            UnrarNative.UnrarCallback cb = (msg, userData, p1, p2) =>
            {
                if (ct.IsCancellationRequested) return -1;
                if (msg == UnrarNative.UCM_PROCESSDATA)
                {
                    long chunkLen = (long)p2;
                    if (currentFileHandle != IntPtr.Zero && chunkLen > 0)
                    {
                        long offset = 0;
                        while (offset < chunkLen)
                        {
                            if (ct.IsCancellationRequested) return -1;
                            uint toWrite = (uint)Math.Min(chunkLen - offset, MaxWriteChunkBytes);
                            IntPtr slicePtr = (IntPtr)(p1 + (nint)offset);
                            bool ok = UnrarNative.WriteFile(currentFileHandle, slicePtr, toWrite, out uint written, IntPtr.Zero);
                            if (!ok || written == 0)
                            {
                                callbackError = $"WriteFile failed (Win32 error {Marshal.GetLastWin32Error()})";
                                return -1;
                            }
                            offset += written;
                        }
                        totalWritten += chunkLen;
                    }
                    else
                    {
                        solidSkipped += chunkLen;
                    }

                    long nowMs = sw.ElapsedMilliseconds;
                    if (nowMs - lastReportMs >= 200)
                    {
                        double pct = totalExpected > 0 ? Math.Min(100.0, (double)totalWritten / totalExpected * 100.0) : 0;
                        string phase = currentFileHandle != IntPtr.Zero
                            ? "Extracting Selected Files"
                            : $"Scanning Solid Block ({FormatHelper.FormatBytes(solidSkipped)})";
                        progress?.Report(new ProgressSnapshot
                        {
                            StepIndex = 2,
                            Phase = phase,
                            Percent = pct,
                            BytesProcessed = totalWritten,
                            TotalBytes = totalExpected,
                            SpeedBytesPerSec = (totalWritten + solidSkipped) / Math.Max(0.001, sw.Elapsed.TotalSeconds)
                        });
                        lastReportMs = nowMs;
                    }
                    return 1;
                }
                if (msg == UnrarNative.UCM_NEEDPASSWORDW)
                {
                    if (string.IsNullOrEmpty(password)) { passwordFailed = true; return -1; }
                    WriteUnicodeBuffer(p1, password, (int)p2);
                    return 1;
                }
                if (msg == UnrarNative.UCM_CHANGEVOLUMEW)
                    return p2 == UnrarNative.RAR_VOL_NOTIFY ? 1 : -1;
                if (msg == UnrarNative.UCM_LARGEDICT)
                    return HandleLargeDict((long)p1);
                return 0;
            };

            IntPtr arcNamePtr = Marshal.StringToHGlobalUni(archive.PrimaryPath);
            IntPtr fileNameExBuf = Marshal.AllocHGlobal(ExtendedNameChars * 2);
            IntPtr redirNameBuf = Marshal.AllocHGlobal(ExtendedNameChars * 2);
            IntPtr handle = IntPtr.Zero;
            int extracted = 0;

            try
            {
                var openData = new UnrarNative.RAROpenArchiveDataEx
                {
                    ArcNameW = arcNamePtr,
                    OpenMode = UnrarNative.RAR_OM_EXTRACT,
                    Callback = Marshal.GetFunctionPointerForDelegate(cb)
                };
                handle = UnrarNative.RAROpenArchiveEx(ref openData);
                if (handle == IntPtr.Zero || openData.OpenResult != UnrarNative.ERAR_SUCCESS)
                    throw new InvalidOperationException($"Failed to open RAR: {UnrarNative.DescribeError((int)openData.OpenResult)}");

                while (true)
                {
                    ct.ThrowIfCancellationRequested();
                    var hdr = PrepareHeader(fileNameExBuf, redirNameBuf);
                    int res = UnrarNative.RARReadHeaderEx(handle, ref hdr);
                    if (res == UnrarNative.ERAR_END_ARCHIVE) break;
                    if (res != UnrarNative.ERAR_SUCCESS)
                        throw new InvalidOperationException($"RARReadHeaderEx error: {UnrarNative.DescribeError(res)}");

                    string rel = hdr.GetFileNameW().Replace('/', '\\').TrimStart('\\');
                    bool isDir = (hdr.Flags & UnrarNative.RHDF_DIRECTORY) != 0;

                    if (!wanted.Contains(rel))
                    {
                        int skipRes = UnrarNative.RARProcessFileW(handle, UnrarNative.RAR_SKIP, null, null);
                        if (ct.IsCancellationRequested) throw new OperationCanceledException(ct);
                        if (skipRes != UnrarNative.ERAR_SUCCESS)
                        {
                            if (passwordFailed || skipRes is UnrarNative.ERAR_BAD_PASSWORD or UnrarNative.ERAR_MISSING_PASSWORD)
                                throw new UnauthorizedAccessException("Incorrect or missing RAR password.");
                            throw new InvalidOperationException($"Error scanning past '{rel}': {UnrarNative.DescribeError(skipRes)}");
                        }
                        continue;
                    }

                    string rawTarget = FormatHelper.SafeCombineDest(destRoot, rel, isDir);
                    if (isDir)
                    {
                        Directory.CreateDirectory(rawTarget);
                        int dirRes = UnrarNative.RARProcessFileW(handle, UnrarNative.RAR_SKIP, null, null);
                        if (dirRes != UnrarNative.ERAR_SUCCESS)
                            throw new InvalidOperationException($"Directory skip error on '{rel}': {UnrarNative.DescribeError(dirRes)}");
                    }
                    else
                    {
                        string? targetPath = SafeFileOps.ResolveConflict(rawTarget, conflictMode);
                        if (targetPath == null)
                        {
                            UnrarNative.RARProcessFileW(handle, UnrarNative.RAR_SKIP, null, null);
                            continue;
                        }

                        string? parent = Path.GetDirectoryName(targetPath);
                        if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);

                        currentFileHandle = UnrarNative.CreateFileW(
                            FormatHelper.ToWinLongPath(targetPath),
                            UnrarNative.GENERIC_WRITE,
                            UnrarNative.FILE_SHARE_READ,
                            IntPtr.Zero,
                            UnrarNative.CREATE_ALWAYS,
                            UnrarNative.FILE_ATTRIBUTE_NORMAL | UnrarNative.FILE_FLAG_SEQUENTIAL_SCAN,
                            IntPtr.Zero);
                        if (currentFileHandle == UnrarNative.INVALID_HANDLE_VALUE)
                        {
                            int err = Marshal.GetLastWin32Error();
                            currentFileHandle = IntPtr.Zero;
                            throw new IOException($"CreateFileW failed for '{targetPath}' (Win32 error {err})");
                        }

                        int pres = UnrarNative.RARProcessFileW(handle, UnrarNative.RAR_TEST, null, null);
                        if (pres == UnrarNative.ERAR_SUCCESS && (hdr.MtimeLow != 0 || hdr.MtimeHigh != 0))
                        {
                            var ft = new UnrarNative.FILETIME { dwLowDateTime = hdr.MtimeLow, dwHighDateTime = hdr.MtimeHigh };
                            UnrarNative.SetFileTime(currentFileHandle, IntPtr.Zero, IntPtr.Zero, ref ft);
                        }
                        UnrarNative.CloseHandle(currentFileHandle);
                        currentFileHandle = IntPtr.Zero;

                        if (ct.IsCancellationRequested || callbackError != null || pres != UnrarNative.ERAR_SUCCESS)
                        {
                            try { if (File.Exists(targetPath)) File.Delete(targetPath); } catch { }
                            if (ct.IsCancellationRequested) throw new OperationCanceledException(ct);
                            if (callbackError != null) throw new IOException(callbackError);
                            if (passwordFailed || pres is UnrarNative.ERAR_BAD_PASSWORD or UnrarNative.ERAR_MISSING_PASSWORD)
                                throw new UnauthorizedAccessException("Incorrect or missing RAR password.");
                            throw new InvalidOperationException($"Failed to extract '{rel}': {UnrarNative.DescribeError(pres)}");
                        }
                        extracted++;
                    }
                }

                sw.Stop();
                progress?.Report(new ProgressSnapshot
                {
                    StepIndex = 3,
                    Phase = "Completed",
                    Percent = 100,
                    BytesProcessed = totalWritten,
                    TotalBytes = totalExpected,
                    LogLine = $"Extracted {extracted:N0} selected file(s) ({FormatHelper.FormatBytes(totalWritten)}) to {destRoot}."
                });

                return new ExtractionSummary
                {
                    ArchiveName = Path.GetFileName(archive.PrimaryPath),
                    DestinationFolder = destRoot,
                    FilesExtracted = extracted,
                    BytesWritten = totalWritten,
                    Elapsed = sw.Elapsed
                };
            }
            finally
            {
                if (currentFileHandle != IntPtr.Zero) UnrarNative.CloseHandle(currentFileHandle);
                if (handle != IntPtr.Zero) UnrarNative.RARCloseArchive(handle);
                Marshal.FreeHGlobal(arcNamePtr);
                Marshal.FreeHGlobal(fileNameExBuf);
                Marshal.FreeHGlobal(redirNameBuf);
                GC.KeepAlive(cb);
            }
        }, ct);
    }

    private static UnrarNative.RARHeaderDataEx PrepareHeader(IntPtr fileNameExBuf, IntPtr redirNameBuf)
    {
        Marshal.WriteInt16(fileNameExBuf, 0);
        Marshal.WriteInt16(redirNameBuf, 0);
        return new UnrarNative.RARHeaderDataEx
        {
            FileNameEx = fileNameExBuf,
            FileNameExSize = ExtendedNameChars,
            RedirName = redirNameBuf,
            RedirNameSize = ExtendedNameChars
        };
    }

    private static int HandleLargeDict(long dictKb)
    {
        ulong dictBytes = (ulong)Math.Max(0, dictKb) * 1024UL;
        ulong avail = UnrarNative.GetAvailableMemoryBytes();
        // Allow large RAR 7 dictionaries safely up to 75% of available physical RAM
        return dictBytes <= (avail * 3 / 4) ? 1 : -1;
    }

    private static void HandleRedirectionEntry(
        string destRoot,
        string targetPath,
        uint redirType,
        string redirRaw,
        bool isDirTarget,
        FileConflictMode conflictMode)
    {
        if (string.IsNullOrWhiteSpace(redirRaw)) return;

        // Strip Win32 junction prefixes if present
        string cleaned = redirRaw;
        if (cleaned.StartsWith(@"\??\", StringComparison.Ordinal)) cleaned = cleaned[4..];
        string safeSrc = FormatHelper.SafeCombineDest(destRoot, cleaned, isDirTarget);

        string? parent = Path.GetDirectoryName(targetPath);
        if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);

        if (redirType == UnrarNative.REDIR_FILE_COPY)
        {
            string? resolvedDst = SafeFileOps.ResolveConflict(targetPath, conflictMode);
            if (resolvedDst != null && File.Exists(safeSrc))
                File.Copy(safeSrc, resolvedDst, overwrite: true);
        }
        else if (redirType == UnrarNative.REDIR_HARDLINK)
        {
            string? resolvedDst = SafeFileOps.ResolveConflict(targetPath, conflictMode);
            if (resolvedDst != null && File.Exists(safeSrc))
            {
                if (File.Exists(resolvedDst)) File.Delete(resolvedDst);
                if (!UnrarNative.CreateHardLinkW(resolvedDst, safeSrc, IntPtr.Zero))
                    File.Copy(safeSrc, resolvedDst, overwrite: true);
            }
        }
        else if (redirType is UnrarNative.REDIR_UNIX_SYMLINK or UnrarNative.REDIR_WIN_SYMLINK or UnrarNative.REDIR_WIN_JUNCTION)
        {
            // Confined strictly inside destRoot: attempt symlink, fall back to copy if unprivileged
            try
            {
                if (isDirTarget)
                {
                    if (!Directory.Exists(targetPath))
                        Directory.CreateSymbolicLink(targetPath, safeSrc);
                }
                else
                {
                    string? resolvedDst = SafeFileOps.ResolveConflict(targetPath, conflictMode);
                    if (resolvedDst != null)
                    {
                        if (File.Exists(resolvedDst)) File.Delete(resolvedDst);
                        try { File.CreateSymbolicLink(resolvedDst, safeSrc); }
                        catch when (File.Exists(safeSrc)) { File.Copy(safeSrc, resolvedDst, overwrite: true); }
                    }
                }
            }
            catch { }
        }
    }

    private static void WriteUnicodeBuffer(nint destPtr, string text, int maxChars)
    {
        if (maxChars <= 1) return;
        string trimmed = text.Length >= maxChars ? text[..(maxChars - 1)] : text;
        byte[] bytes = Encoding.Unicode.GetBytes(trimmed + "\0");
        Marshal.Copy(bytes, 0, destPtr, bytes.Length);
    }
}
