using System.IO;

namespace Peel.Core;

public interface IDriveSpaceProvider
{
    List<DriveSpaceItem> GetAvailableDrives();
    long GetFreeBytesForPath(string path);
    long GetClusterSizeForPath(string path);
    string GetFileSystemForPath(string path);
}

public sealed unsafe class WindowsDriveSpaceProvider : IDriveSpaceProvider
{
    public static readonly WindowsDriveSpaceProvider Instance = new();

    public List<DriveSpaceItem> GetAvailableDrives()
    {
        var list = new List<DriveSpaceItem>();
        foreach (var d in DriveInfo.GetDrives())
        {
            try
            {
                if (!d.IsReady) continue;
                if (d.DriveType != DriveType.Fixed && d.DriveType != DriveType.Removable) continue;
                if (d.TotalSize <= 0) continue;

                string root = d.Name.ToUpperInvariant();
                list.Add(new DriveSpaceItem
                {
                    DriveRoot = root,
                    Label = d.VolumeLabel,
                    FileSystem = d.DriveFormat,
                    ClusterSize = GetClusterSizeForPath(root),
                    TotalBytes = d.TotalSize,
                    FreeBytes = d.AvailableFreeSpace
                });
            }
            catch { }
        }
        return list;
    }

    public long GetFreeBytesForPath(string path)
    {
        try
        {
            string probe = ResolveExistingDirectoryOrRoot(path);
            if (UnrarNative.GetDiskFreeSpaceExW(probe, out ulong freeAvail, out _, out _))
                return (long)Math.Min(freeAvail, (ulong)long.MaxValue);

            string? root = Path.GetPathRoot(Path.GetFullPath(path));
            if (!string.IsNullOrEmpty(root))
            {
                var di = new DriveInfo(root);
                return di.IsReady ? di.AvailableFreeSpace : 0;
            }
        }
        catch { }
        return 0;
    }

    public long GetClusterSizeForPath(string path)
    {
        try
        {
            string root = Path.GetPathRoot(Path.GetFullPath(path)) ?? "C:\\";
            if (UnrarNative.GetDiskFreeSpaceW(root, out uint spc, out uint bps, out _, out _) && spc > 0 && bps > 0)
                return (long)spc * bps;
        }
        catch { }
        return 4096;
    }

    public string GetFileSystemForPath(string path)
    {
        try
        {
            string root = Path.GetPathRoot(Path.GetFullPath(path)) ?? "C:\\";
            char* fsBuf = stackalloc char[64];
            if (UnrarNative.GetVolumeInformationW(root, null, 0, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, fsBuf, 64))
            {
                string fs = new string(fsBuf);
                if (!string.IsNullOrWhiteSpace(fs)) return fs.ToUpperInvariant();
            }
        }
        catch { }
        return "NTFS";
    }

    private static string ResolveExistingDirectoryOrRoot(string path)
    {
        string full = Path.GetFullPath(path);
        string? cur = full;
        while (!string.IsNullOrEmpty(cur))
        {
            if (Directory.Exists(cur)) return cur;
            cur = Path.GetDirectoryName(cur);
        }
        return Path.GetPathRoot(full) ?? full;
    }
}

public static class SpacePlanner
{
    public const long Fat32MaxFileBytes = 4_294_967_295L; // 4 GiB - 1

    public static IDriveSpaceProvider Provider { get; set; } = WindowsDriveSpaceProvider.Instance;

    public static List<DriveSpaceItem> GetFixedDrives() => Provider.GetAvailableDrives();
    public static long GetDriveFreeBytes(string pathOrDrive) => Provider.GetFreeBytesForPath(pathOrDrive);

    /// <summary>
    /// Enforces pre-flight contract so engines NEVER proceed into guaranteed ERROR_DISK_FULL mid-delete.
    /// </summary>
    public static void EnforcePreFlight(SpacePlan plan, ExtractionOptions options)
    {
        if (plan.Verdict == SpaceVerdict.InsufficientSpace)
            throw new IOException($"Insufficient disk space: {plan.Headline}");

        if (plan.Verdict == SpaceVerdict.NeedsStreamDelete && !options.DeletePartsWhileExtracting)
            throw new IOException($"Destination {plan.DestinationDrive} requires 'Delete Parts On The Fly' to fit ({plan.Headline}).");

        if (plan.Verdict == SpaceVerdict.NeedsOverflowStaging)
        {
            if (!options.DeletePartsWhileExtracting)
                throw new IOException($"Destination {plan.DestinationDrive} requires 'Delete Parts On The Fly' + overflow staging ({plan.Headline}).");
            if (!options.UseOverflowStagingIfNeeded || string.IsNullOrWhiteSpace(plan.RecommendedOverflowDrive))
                throw new IOException($"Destination {plan.DestinationDrive} requires overflow staging onto another drive ({plan.Headline}).");
        }
    }

    public static SpacePlan Analyze(
        ArchiveInfo archive,
        string destinationFolder,
        string? explicitOverflowDrive = null,
        IDriveSpaceProvider? providerOverride = null)
    {
        var prov = providerOverride ?? Provider;
        string destFull = Path.GetFullPath(destinationFolder);
        string destDrive = (Path.GetPathRoot(destFull) ?? "C:\\").ToUpperInvariant();
        string srcDrive = (Path.GetPathRoot(Path.GetFullPath(archive.PrimaryPath)) ?? destDrive).ToUpperInvariant();
        bool sameDrive = destDrive.Equals(srcDrive, StringComparison.OrdinalIgnoreCase);

        long destFreeNow = prov.GetFreeBytesForPath(destFull);
        long clusterSize = Math.Max(4096, prov.GetClusterSizeForPath(destFull));
        string destFs = prov.GetFileSystemForPath(destFull);

        long totalCompressed = archive.TotalCompressedBytes;
        long totalLogicalUnp = archive.TotalUncompressedBytes;

        // Calculate realistic on-disk footprint including NTFS/exFAT cluster slack + ~$MFT metadata (2 KiB/entry)
        long totalDiskNeeded = EstimateAllocatedDiskBytes(archive, clusterSize);

        // Check FAT32 4 GiB - 1 single-file hard limit on destination
        var largest = archive.LargestFile;
        if (destFs.Equals("FAT32", StringComparison.OrdinalIgnoreCase) && largest != null && largest.UncompressedSize > Fat32MaxFileBytes)
        {
            return new SpacePlan
            {
                DestinationDrive = destDrive,
                SourceDrive = srcDrive,
                SameDrive = sameDrive,
                DestFreeNow = destFreeNow,
                TotalCompressedBytes = totalCompressed,
                TotalUncompressedBytes = totalLogicalUnp,
                EstimatedDiskBytes = totalDiskNeeded,
                FinalFreeIfKept = destFreeNow - totalDiskNeeded,
                FinalFreeIfDeleted = destFreeNow - totalDiskNeeded,
                MinFreeDuringStreamDelete = destFreeNow - totalDiskNeeded,
                Verdict = SpaceVerdict.InsufficientSpace,
                HasUnknownUncompressedSize = archive.HasUnknownUncompressedSize,
                Headline = $"FAT32 limit on {destDrive}: '{Path.GetFileName(largest.RelativePath)}' ({FormatHelper.FormatBytes(largest.UncompressedSize)}) exceeds 4 GiB",
                Details = $"Destination {destDrive} is formatted as FAT32, which cannot store files larger than 4 GiB. Extract to an NTFS or exFAT drive instead."
            };
        }

        // Properly scaled safety cushion (never inverted!): min(2 GiB, max(16 MiB, 5% of disk footprint))
        long safetyMargin = Math.Min(2L * 1024 * 1024 * 1024, Math.Max(16L * 1024 * 1024, totalDiskNeeded / 20));
        if (totalDiskNeeded < 256L * 1024 * 1024)
            safetyMargin = Math.Min(safetyMargin, Math.Max(2L * 1024 * 1024, totalDiskNeeded / 5));

        long volumesOnDestBytes = archive.Volumes
            .Where(v => v.DriveRoot.Equals(destDrive, StringComparison.OrdinalIgnoreCase))
            .Sum(v => v.CompressedBytes);

        long finalFreeIfKept = destFreeNow - totalDiskNeeded;
        long finalFreeIfDeleted = destFreeNow + volumesOnDestBytes - totalDiskNeeded;

        bool usesMeasured = archive.Volumes.Count > 0 && archive.Volumes.All(v => v.MeasuredUncompressedBytes.HasValue);
        long[] volDiskOut = EstimateVolumeDiskBytes(archive, totalDiskNeeded, usesMeasured);

        var (minFreeInPlace, inPlaceTimeline) = SimulateDestDrive(
            archive,
            destDrive,
            destFreeNow,
            volDiskOut,
            stagedIndices: new HashSet<int>(),
            canDeleteDuringExtraction: archive.Engine == ArchiveEngineType.Rar,
            safetyMargin);

        // 1. Fits comfortably keeping archives (unless uncompressed size is completely unknown on huge compressed stream)
        if (finalFreeIfKept >= safetyMargin && !archive.HasUnknownUncompressedSize)
        {
            return new SpacePlan
            {
                DestinationDrive = destDrive,
                SourceDrive = srcDrive,
                SameDrive = sameDrive,
                DestFreeNow = destFreeNow,
                TotalCompressedBytes = totalCompressed,
                TotalUncompressedBytes = totalLogicalUnp,
                EstimatedDiskBytes = totalDiskNeeded,
                SafetyMarginBytes = safetyMargin,
                FinalFreeIfKept = finalFreeIfKept,
                FinalFreeIfDeleted = finalFreeIfDeleted,
                MinFreeDuringStreamDelete = minFreeInPlace,
                TimelinePoints = inPlaceTimeline,
                Verdict = SpaceVerdict.FitsNormally,
                UsesMeasuredVolumeSizes = usesMeasured,
                Headline = $"Fits comfortably on {destDrive} ({FormatHelper.FormatBytes(finalFreeIfKept)} left even if archives are kept)",
                Details = $"{destDrive} has {FormatHelper.FormatBytes(destFreeNow)} free for ~{FormatHelper.FormatBytes(totalDiskNeeded)} on disk (including {clusterSize / 1024} KiB cluster slack). Deleting archives is optional and would reclaim {FormatHelper.FormatBytes(volumesOnDestBytes)}."
            };
        }

        // 2. Impossible even after deleting all archive parts on destDrive
        if (finalFreeIfDeleted < safetyMargin && finalFreeIfDeleted < 0)
        {
            long shortfall = -finalFreeIfDeleted + safetyMargin;
            return new SpacePlan
            {
                DestinationDrive = destDrive,
                SourceDrive = srcDrive,
                SameDrive = sameDrive,
                DestFreeNow = destFreeNow,
                TotalCompressedBytes = totalCompressed,
                TotalUncompressedBytes = totalLogicalUnp,
                EstimatedDiskBytes = totalDiskNeeded,
                SafetyMarginBytes = safetyMargin,
                FinalFreeIfKept = finalFreeIfKept,
                FinalFreeIfDeleted = finalFreeIfDeleted,
                MinFreeDuringStreamDelete = minFreeInPlace,
                TimelinePoints = inPlaceTimeline,
                Verdict = SpaceVerdict.InsufficientSpace,
                UsesMeasuredVolumeSizes = usesMeasured,
                HasUnknownUncompressedSize = archive.HasUnknownUncompressedSize,
                Headline = $"Not enough space on {destDrive} — free at least {FormatHelper.FormatBytes(shortfall)} more",
                Details = $"Even after peeling all archive parts on {destDrive} ({FormatHelper.FormatBytes(volumesOnDestBytes)}), extracting ~{FormatHelper.FormatBytes(totalDiskNeeded)} exceeds drive capacity by {FormatHelper.FormatBytes(-finalFreeIfDeleted)}."
            };
        }

        // 3. Fits in-place with RAR volume-by-volume stream deletion (no overflow drive needed)
        if (archive.Engine == ArchiveEngineType.Rar && minFreeInPlace >= safetyMargin && finalFreeIfDeleted >= safetyMargin)
        {
            return new SpacePlan
            {
                DestinationDrive = destDrive,
                SourceDrive = srcDrive,
                SameDrive = sameDrive,
                DestFreeNow = destFreeNow,
                TotalCompressedBytes = totalCompressed,
                TotalUncompressedBytes = totalLogicalUnp,
                EstimatedDiskBytes = totalDiskNeeded,
                SafetyMarginBytes = safetyMargin,
                FinalFreeIfKept = finalFreeIfKept,
                FinalFreeIfDeleted = finalFreeIfDeleted,
                MinFreeDuringStreamDelete = minFreeInPlace,
                TimelinePoints = inPlaceTimeline,
                Verdict = SpaceVerdict.NeedsStreamDelete,
                UsesMeasuredVolumeSizes = usesMeasured,
                Headline = $"Peel-in-place fits on {destDrive} (lowest free point: {FormatHelper.FormatBytes(minFreeInPlace)})",
                Details = $"Keeping the archive would fall short by {FormatHelper.FormatBytes(Math.Max(0, -finalFreeIfKept))}, but deleting each RAR volume as it finishes keeps {destDrive} at >= {FormatHelper.FormatBytes(minFreeInPlace)} free and ends at {FormatHelper.FormatBytes(finalFreeIfDeleted)} free."
            };
        }

        // 4. Overflow staging only helps if finalFreeIfDeleted itself has enough margin
        if (finalFreeIfDeleted >= safetyMargin && volumesOnDestBytes > 0)
        {
            var candidateDrives = prov.GetAvailableDrives()
                .Where(d => !d.DriveRoot.Equals(destDrive, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(d => d.FreeBytes)
                .ToList();

            if (!string.IsNullOrWhiteSpace(explicitOverflowDrive))
            {
                string norm = explicitOverflowDrive.Trim().ToUpperInvariant();
                if (!norm.EndsWith('\\')) norm += "\\";
                candidateDrives = candidateDrives
                    .Where(d => d.DriveRoot.Equals(norm, StringComparison.OrdinalIgnoreCase))
                    .ToList();
            }

            foreach (var cand in candidateDrives)
            {
                bool candIsFat32 = cand.FileSystem.Equals("FAT32", StringComparison.OrdinalIgnoreCase);

                var destVolIndices = archive.Volumes
                    .Select((v, idx) => (v, idx))
                    .Where(x => x.v.DriveRoot.Equals(destDrive, StringComparison.OrdinalIgnoreCase))
                    .OrderByDescending(x => x.idx)
                    .ToList();

                var stagedSet = new HashSet<int>();
                var stagedList = new List<VolumeInfo>();
                long stagedBytes = 0;

                foreach (var (vol, idx) in destVolIndices)
                {
                    if (candIsFat32 && vol.CompressedBytes > Fat32MaxFileBytes)
                        continue; // Cannot stage >4 GiB file onto FAT32; check smaller volumes

                    if (cand.FreeBytes - (stagedBytes + vol.CompressedBytes) < safetyMargin)
                        continue; // Keep scanning smaller volumes instead of breaking prematurely!

                    stagedSet.Add(idx);
                    stagedList.Add(vol);
                    stagedBytes += vol.CompressedBytes;

                    // Non-RAR (7z/zip): must stage ALL dest volumes together since 7z opens them in one directory
                    if (archive.Engine != ArchiveEngineType.Rar && stagedList.Count < destVolIndices.Count)
                        continue;

                    var (simDestMin, stageTimeline) = SimulateDestDrive(
                        archive,
                        destDrive,
                        destFreeNow + stagedBytes,
                        volDiskOut,
                        stagedSet,
                        canDeleteDuringExtraction: archive.Engine == ArchiveEngineType.Rar,
                        safetyMargin);

                    if (simDestMin >= safetyMargin)
                    {
                        stagedList.Reverse();
                        long stageMinFree = cand.FreeBytes - stagedBytes;
                        string stagedNames = string.Join(", ", stagedList.Select(v => v.FileName));
                        return new SpacePlan
                        {
                            DestinationDrive = destDrive,
                            SourceDrive = srcDrive,
                            SameDrive = sameDrive,
                            DestFreeNow = destFreeNow,
                            TotalCompressedBytes = totalCompressed,
                            TotalUncompressedBytes = totalLogicalUnp,
                            EstimatedDiskBytes = totalDiskNeeded,
                            SafetyMarginBytes = safetyMargin,
                            FinalFreeIfKept = finalFreeIfKept,
                            FinalFreeIfDeleted = finalFreeIfDeleted,
                            MinFreeDuringStreamDelete = minFreeInPlace,
                            RecommendedOverflowDrive = cand.DriveRoot,
                            VolumesToStage = stagedList,
                            MinFreeWithOverflowOnDest = simDestMin,
                            MinFreeWithOverflowOnStage = stageMinFree,
                            TimelinePoints = stageTimeline,
                            Verdict = SpaceVerdict.NeedsOverflowStaging,
                            UsesMeasuredVolumeSizes = usesMeasured,
                            Headline = $"Stage {stagedList.Count} part(s) ({FormatHelper.FormatBytes(stagedBytes)}) onto {cand.DriveRoot} — guarantees >= {FormatHelper.FormatBytes(simDestMin)} free on {destDrive}",
                            Details = $"Temporarily moving [{stagedNames}] to {cand.DriveRoot} (keeping {FormatHelper.FormatBytes(stageMinFree)} free on {cand.DriveRoot}) lifts {destDrive} to {FormatHelper.FormatBytes(destFreeNow + stagedBytes)} before extraction begins. Final free on {destDrive}: {FormatHelper.FormatBytes(finalFreeIfDeleted)}."
                        };
                    }
                }
            }
        }

        // 5. Clear actionable error message distinguishing final-space shortage vs peak-headroom shortage
        bool finalTooTight = finalFreeIfDeleted < safetyMargin;
        long needed = finalTooTight
            ? Math.Max(0, safetyMargin - finalFreeIfDeleted)
            : Math.Max(0, safetyMargin - minFreeInPlace);

        return new SpacePlan
        {
            DestinationDrive = destDrive,
            SourceDrive = srcDrive,
            SameDrive = sameDrive,
            DestFreeNow = destFreeNow,
            TotalCompressedBytes = totalCompressed,
            TotalUncompressedBytes = totalLogicalUnp,
            EstimatedDiskBytes = totalDiskNeeded,
            SafetyMarginBytes = safetyMargin,
            FinalFreeIfKept = finalFreeIfKept,
            FinalFreeIfDeleted = finalFreeIfDeleted,
            MinFreeDuringStreamDelete = minFreeInPlace,
            TimelinePoints = inPlaceTimeline,
            Verdict = SpaceVerdict.InsufficientSpace,
            UsesMeasuredVolumeSizes = usesMeasured,
            HasUnknownUncompressedSize = archive.HasUnknownUncompressedSize,
            Headline = finalTooTight
                ? $"Final free space on {destDrive} below safety margin — free ~{FormatHelper.FormatBytes(needed)} more"
                : $"Need ~{FormatHelper.FormatBytes(needed)} temporary headroom on {destDrive} (or a secondary drive)",
            Details = finalTooTight
                ? $"Even after deleting all archive parts, {destDrive} would have only {FormatHelper.FormatBytes(finalFreeIfDeleted)} left (below {FormatHelper.FormatBytes(safetyMargin)} safety buffer). Free up space on {destDrive} or deselect large files in Archive Explorer."
                : $"Final free space after deletion would be {FormatHelper.FormatBytes(finalFreeIfDeleted)}, but peak extraction dips to {FormatHelper.FormatBytes(minFreeInPlace)} and no other NTFS/exFAT drive has enough space to stage trailing parts."
        };
    }

    public static long EstimateAllocatedDiskBytes(ArchiveInfo archive, long clusterSize)
    {
        long total = 0;
        long entries = 0;
        foreach (var e in archive.Entries)
        {
            entries++;
            if (e.IsDirectory || e.UncompressedSize <= 0) continue;
            long rem = e.UncompressedSize % clusterSize;
            total += rem == 0 ? e.UncompressedSize : e.UncompressedSize + (clusterSize - rem);
        }
        // Account for ~$MFT records & directory index blocks (~2 KiB per entry)
        total += entries * 2048L;
        return Math.Max(total, archive.TotalUncompressedBytes);
    }

    private static long[] EstimateVolumeDiskBytes(ArchiveInfo archive, long totalDiskNeeded, bool usesMeasured)
    {
        int n = archive.Volumes.Count;
        var arr = new long[n];
        if (n == 0) return arr;

        double overheadScale = archive.TotalUncompressedBytes > 0
            ? Math.Max(1.0, (double)totalDiskNeeded / archive.TotalUncompressedBytes)
            : 1.0;

        if (usesMeasured)
        {
            for (int i = 0; i < n; i++)
                arr[i] = (long)Math.Ceiling(archive.Volumes[i].MeasuredUncompressedBytes!.Value * overheadScale);
            return arr;
        }

        long totalComp = Math.Max(1, archive.TotalCompressedBytes);
        for (int i = 0; i < n; i++)
        {
            double frac = (double)archive.Volumes[i].CompressedBytes / totalComp;
            // +8% conservative compression-skew cushion before exact CRC profile
            arr[i] = (long)Math.Ceiling(totalDiskNeeded * frac * (n > 1 ? 1.08 : 1.0));
        }
        return arr;
    }

    private static (long MinFree, List<SpaceTimelinePoint> Timeline) SimulateDestDrive(
        ArchiveInfo archive,
        string destDrive,
        long startDestFree,
        long[] volDiskOut,
        HashSet<int> stagedIndices,
        bool canDeleteDuringExtraction,
        long safetyMargin)
    {
        var rawPoints = new List<(string Label, long Free)> { ("Start", startDestFree) };
        long free = startDestFree;
        long minFree = free;

        if (!canDeleteDuringExtraction)
        {
            free -= volDiskOut.Sum();
            minFree = Math.Min(minFree, free);
            rawPoints.Add(("Peak", free));

            long reclaim = archive.Volumes
                .Select((v, idx) => (v, idx))
                .Where(x => x.v.DriveRoot.Equals(destDrive, StringComparison.OrdinalIgnoreCase) && !stagedIndices.Contains(x.idx))
                .Sum(x => x.v.CompressedBytes);
            rawPoints.Add(("After Del", free + reclaim));
        }
        else
        {
            for (int i = 0; i < archive.Volumes.Count; i++)
            {
                free -= volDiskOut[i];
                if (free < minFree) minFree = free;
                rawPoints.Add(($"P{i + 1} Dip", free));

                bool isOnDest = archive.Volumes[i].DriveRoot.Equals(destDrive, StringComparison.OrdinalIgnoreCase)
                    && !stagedIndices.Contains(i);
                if (isOnDest)
                    free += archive.Volumes[i].CompressedBytes;
            }
            rawPoints.Add(("Final", free));
        }

        // Collapse timeline to at most 8 clean bars if archive has 20+ volumes
        if (rawPoints.Count > 8)
        {
            var lowest = rawPoints.OrderBy(p => p.Free).First();
            rawPoints = new List<(string, long)>
            {
                rawPoints[0],
                rawPoints[rawPoints.Count / 3],
                lowest,
                rawPoints[rawPoints.Count * 2 / 3],
                rawPoints[^1]
            };
        }

        long maxVal = Math.Max(1, rawPoints.Max(p => Math.Max(0, p.Free)));
        var points = rawPoints.Select(p => new SpaceTimelinePoint
        {
            Label = p.Label,
            FreeBytes = p.Free,
            BarHeightFraction = p.Free <= 0 ? 0.06 : Math.Clamp((double)p.Free / maxVal, 0.12, 1.0),
            IsLowest = p.Free == minFree,
            IsBelowSafety = p.Free < safetyMargin
        }).ToList();

        return (minFree, points);
    }
}
