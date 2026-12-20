using System.IO;

namespace Peel.Core;

public static class ArchiveInspector
{
    public static Task<ArchiveInfo> InspectAsync(string selectedPath, string? password, CancellationToken ct)
    {
        if (FormatHelper.IsRarPath(selectedPath))
            return RarStreamExtractor.InspectAsync(selectedPath, password, ct);
        return SevenZipEngine.InspectAsync(selectedPath, password, ct);
    }

    public static Task VerifyAsync(ArchiveInfo archive, string? password, IProgress<ProgressSnapshot>? progress, CancellationToken ct)
    {
        return archive.Engine == ArchiveEngineType.Rar
            ? RarStreamExtractor.VerifyAndProfileAsync(archive, password, progress, ct)
            : SevenZipEngine.VerifyAsync(archive, password, progress, ct);
    }

    public static Task<ExtractionSummary> ExtractAsync(
        ArchiveInfo archive,
        ExtractionOptions options,
        SpacePlan? plan,
        IProgress<ProgressSnapshot>? progress,
        CancellationToken ct)
    {
        return archive.Engine == ArchiveEngineType.Rar
            ? RarStreamExtractor.ExtractStreamAndDeleteAsync(archive, options, progress, ct)
            : SevenZipEngine.ExtractAsync(archive, options, plan, progress, ct);
    }

    public static Task<ExtractionSummary> ExtractSelectedAsync(
        ArchiveInfo archive,
        IEnumerable<string> relativePaths,
        string destFolder,
        string? password,
        FileConflictMode conflictMode,
        IProgress<ProgressSnapshot>? progress,
        CancellationToken ct)
    {
        return archive.Engine == ArchiveEngineType.Rar
            ? RarStreamExtractor.ExtractSelectedAsync(archive, relativePaths, destFolder, password, conflictMode, progress, ct)
            : SevenZipEngine.ExtractSelectedAsync(archive, relativePaths, destFolder, password, conflictMode, progress, ct);
    }

    /// <summary>
    /// Extracts a single file into a temp preview folder and returns its full path for quick inspection.
    /// </summary>
    public static async Task<string> ExtractSingleForPreviewAsync(
        ArchiveInfo archive,
        string relativePath,
        string? password,
        CancellationToken ct)
    {
        string previewDir = Path.Combine(Path.GetTempPath(), "Peel_Preview", Guid.NewGuid().ToString("N")[..10]);
        Directory.CreateDirectory(previewDir);
        await ExtractSelectedAsync(archive, new[] { relativePath }, previewDir, password, FileConflictMode.Overwrite, null, ct);
        string expected = FormatHelper.SafeCombineDest(previewDir, relativePath, isDirectory: false);
        if (!File.Exists(expected))
            throw new FileNotFoundException($"Preview file could not be extracted: {relativePath}");
        return expected;
    }
}
