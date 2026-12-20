using System.Diagnostics;

namespace Peel.Core;

public static class BatchQueueRunner
{
    public static async Task<ExtractionSummary> RunQueueAsync(
        IReadOnlyList<QueueItem> items,
        bool useOverflowStaging,
        string? explicitOverflowDrive,
        FileConflictMode conflictMode,
        Func<string, Task<string?>>? passwordPrompter,
        Action<QueueItem, ProgressSnapshot>? onItemProgress,
        Action<string>? onLog,
        CancellationToken ct)
    {
        using var sleepGuard = ExecutionStateGuard.Acquire();
        var sw = Stopwatch.StartNew();

        int total = items.Count(i => i.Status is QueueItemStatus.Pending or QueueItemStatus.Failed or QueueItemStatus.Cancelled);
        int done = 0;
        int totalFiles = 0;
        int totalFolders = 0;
        long totalBytes = 0;
        long totalReclaimed = 0;
        int totalVolsDeleted = 0;
        string lastDest = "";

        foreach (var item in items)
        {
            if (item.Status == QueueItemStatus.Completed) continue;
            ct.ThrowIfCancellationRequested();

            done++;
            item.Status = QueueItemStatus.Running;
            item.ProgressPercent = 0;
            item.StatusMessage = "Inspecting...";
            onLog?.Invoke($"[Queue {done}/{total}] Starting: {item.FileName} → {item.DestinationFolder}");

            try
            {
                string? password = null;
                ArchiveInfo archive;
                try
                {
                    archive = await ArchiveInspector.InspectAsync(item.PrimaryPath, null, ct);
                }
                catch (UnauthorizedAccessException)
                {
                    if (passwordPrompter == null) throw;
                    password = await passwordPrompter(item.FileName);
                    if (string.IsNullOrEmpty(password))
                    {
                        item.Status = QueueItemStatus.Cancelled;
                        item.StatusMessage = "Skipped (no password)";
                        onLog?.Invoke($"[Queue {done}/{total}] Skipped {item.FileName} (password prompt cancelled).");
                        continue; // Don't abort remaining items in queue!
                    }
                    archive = await ArchiveInspector.InspectAsync(item.PrimaryPath, password, ct);
                }

                if (archive.IsEncrypted && string.IsNullOrEmpty(password) && passwordPrompter != null)
                {
                    password = await passwordPrompter(item.FileName);
                    if (string.IsNullOrEmpty(password))
                    {
                        item.Status = QueueItemStatus.Cancelled;
                        item.StatusMessage = "Skipped (no password)";
                        onLog?.Invoke($"[Queue {done}/{total}] Skipped {item.FileName} (password prompt cancelled).");
                        continue;
                    }
                }

                var opts = new ExtractionOptions
                {
                    DestinationFolder = item.DestinationFolder,
                    VerifyBeforeDelete = item.VerifyFirst,
                    DeletePartsWhileExtracting = item.DeleteAfterOrDuring,
                    UseOverflowStagingIfNeeded = useOverflowStaging,
                    ExplicitOverflowDrive = explicitOverflowDrive,
                    Password = password,
                    AutoSubfolder = false,
                    ConflictMode = conflictMode
                };

                var plan = SpacePlanner.Analyze(archive, item.DestinationFolder, explicitOverflowDrive);
                SpacePlanner.EnforcePreFlight(plan, opts);

                var progress = new Progress<ProgressSnapshot>(snap =>
                {
                    item.ProgressPercent = snap.Percent;
                    item.StatusMessage = snap.Phase;
                    onItemProgress?.Invoke(item, snap);
                });

                var summary = await ArchiveInspector.ExtractAsync(archive, opts, plan, progress, ct);

                totalFiles += summary.FilesExtracted;
                totalFolders += summary.FoldersCreated;
                totalBytes += summary.BytesWritten;
                totalReclaimed += summary.SpaceReclaimedBytes;
                totalVolsDeleted += summary.VolumesDeleted;
                lastDest = summary.DestinationFolder;

                item.ProgressPercent = 100;
                item.Status = QueueItemStatus.Completed;
                item.StatusMessage = "Completed";
                onLog?.Invoke($"[Queue {done}/{total}] Completed: {item.FileName}");
            }
            catch (OperationCanceledException)
            {
                item.Status = QueueItemStatus.Cancelled;
                item.StatusMessage = "Cancelled";
                onLog?.Invoke($"[Queue {done}/{total}] Cancelled: {item.FileName}");
                throw;
            }
            catch (Exception ex)
            {
                item.Status = QueueItemStatus.Failed;
                item.StatusMessage = $"Failed: {ex.Message}";
                onLog?.Invoke($"[Queue {done}/{total}] FAILED {item.FileName}: {ex.Message}");
            }
        }

        sw.Stop();
        return new ExtractionSummary
        {
            ArchiveName = $"Batch Queue ({done} item(s))",
            DestinationFolder = lastDest,
            FilesExtracted = totalFiles,
            FoldersCreated = totalFolders,
            BytesWritten = totalBytes,
            SpaceReclaimedBytes = totalReclaimed,
            VolumesDeleted = totalVolsDeleted,
            Elapsed = sw.Elapsed
        };
    }
}
