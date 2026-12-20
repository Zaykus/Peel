using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace Peel.Core;

public enum ArchiveOutputFormat
{
    Zip,     // Built-in .NET (or 7-Zip if password/split requested)
    SevenZip,// 7-Zip LZMA2 (.7z, supports AES-256 + encrypted filenames + volume splitting)
    TarGz,   // 7-Zip (.tar.gz)
    Tar      // 7-Zip (.tar)
}

public enum CompressionPreset
{
    Store = 0,
    Fast = 1,
    Normal = 2,
    Maximum = 3,
    Ultra = 4
}

public sealed class ArchiveCreateOptions
{
    public List<string> SourcePaths { get; init; } = new();
    public string OutputPath { get; init; } = "";
    public ArchiveOutputFormat Format { get; init; } = ArchiveOutputFormat.Zip;
    public CompressionPreset Level { get; init; } = CompressionPreset.Normal;
    public string? Password { get; init; }
    public bool EncryptHeaders { get; init; } = true;
    public string? SplitVolumeSize { get; init; } // e.g., "100m", "700m", "2g", "4g", or null
    public bool DeleteSourcesAfterSuccess { get; init; }
}

public sealed class ArchiveCreateSummary
{
    public string OutputPath { get; init; } = "";
    public int FilesPacked { get; init; }
    public long InputBytes { get; init; }
    public long OutputBytes { get; init; }
    public int VolumeCount { get; init; } = 1;
    public TimeSpan Elapsed { get; init; }
}

/// <summary>
/// Creates .zip (built-in native fallback + 7-Zip AES/split), .7z (LZMA2 + AES-256 + split volumes),
/// .tar, and .tar.gz archives with live progress, cancellation, and Win32 Job Object safety.
/// </summary>
public static class ArchiveCreator
{
    public static async Task<ArchiveCreateSummary> CreateAsync(
        ArchiveCreateOptions options,
        IProgress<ProgressSnapshot>? progress,
        CancellationToken ct)
    {
        if (options.SourcePaths.Count == 0)
            throw new ArgumentException("At least one source file or folder is required.");
        if (string.IsNullOrWhiteSpace(options.OutputPath))
            throw new ArgumentException("Output archive path is required.");

        var validSources = options.SourcePaths.Where(p => File.Exists(p) || Directory.Exists(p)).Select(Path.GetFullPath).ToList();
        if (validSources.Count == 0)
            throw new FileNotFoundException("None of the selected source files or folders exist.");

        string outPath = Path.GetFullPath(options.OutputPath);
        string? outDir = Path.GetDirectoryName(outPath);
        if (!string.IsNullOrEmpty(outDir)) Directory.CreateDirectory(outDir);

        bool needsSevenZip = options.Format != ArchiveOutputFormat.Zip
            || !string.IsNullOrEmpty(options.Password)
            || !string.IsNullOrWhiteSpace(options.SplitVolumeSize);

        string? szExe = SevenZipEngine.FindSevenZipExe();
        if (needsSevenZip && szExe == null)
        {
            throw new FileNotFoundException(
                "7-Zip (7z.exe) is required for .7z, .tar, password encryption, or volume splitting. " +
                "For standard .zip archives without password/splitting, Peel uses its built-in engine.");
        }

        ArchiveCreateSummary summary;
        if (!needsSevenZip)
            summary = await CreateNativeZipAsync(validSources, outPath, options.Level, progress, ct);
        else
            summary = await CreateWithSevenZipAsync(szExe!, validSources, outPath, options, progress, ct);

        if (options.DeleteSourcesAfterSuccess)
        {
            foreach (string src in validSources)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    if (File.Exists(src)) SafeFileOps.DeleteWithRetry(src, ct);
                    else if (Directory.Exists(src)) Directory.Delete(src, recursive: true);
                }
                catch (Exception ex)
                {
                    progress?.Report(new ProgressSnapshot
                    {
                        StepIndex = 3,
                        Phase = "Cleanup Warning",
                        Percent = 100,
                        LogLine = $"Could not delete source {Path.GetFileName(src)}: {ex.Message}"
                    });
                }
            }
        }

        return summary;
    }

    private static Task<ArchiveCreateSummary> CreateNativeZipAsync(
        List<string> sources,
        string outPath,
        CompressionPreset preset,
        IProgress<ProgressSnapshot>? progress,
        CancellationToken ct)
    {
        return Task.Run(() =>
        {
            using var guard = ExecutionStateGuard.Acquire();
            var sw = Stopwatch.StartNew();

            var filePlan = new List<(string FullPath, string EntryName, long Length)>();
            foreach (string src in sources)
            {
                ct.ThrowIfCancellationRequested();
                if (File.Exists(src))
                {
                    var fi = new FileInfo(src);
                    filePlan.Add((src, fi.Name, fi.Length));
                }
                else if (Directory.Exists(src))
                {
                    string rootName = Path.GetFileName(src.TrimEnd('\\'));
                    foreach (string f in Directory.EnumerateFiles(src, "*", SearchOption.AllDirectories))
                    {
                        ct.ThrowIfCancellationRequested();
                        string rel = Path.GetRelativePath(src, f);
                        string entryName = string.IsNullOrEmpty(rootName) ? rel : Path.Combine(rootName, rel);
                        filePlan.Add((f, entryName.Replace('\\', '/'), new FileInfo(f).Length));
                    }
                }
            }

            long totalInput = Math.Max(1, filePlan.Sum(f => f.Length));
            var compLevel = preset switch
            {
                CompressionPreset.Store => CompressionLevel.NoCompression,
                CompressionPreset.Fast => CompressionLevel.Fastest,
                CompressionPreset.Ultra or CompressionPreset.Maximum => CompressionLevel.SmallestSize,
                _ => CompressionLevel.Optimal
            };

            string tempZip = outPath + $".peel_tmp_{Guid.NewGuid():N}";
            long processed = 0;
            long lastReportMs = 0;
            byte[] buf = new byte[256 * 1024];

            try
            {
                using (var archive = ZipFile.Open(tempZip, ZipArchiveMode.Create))
                {
                    foreach (var item in filePlan)
                    {
                        ct.ThrowIfCancellationRequested();
                        var entry = archive.CreateEntry(item.EntryName, compLevel);
                        entry.LastWriteTime = File.GetLastWriteTime(item.FullPath);

                        using var dst = entry.Open();
                        using var src = new FileStream(item.FullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, buf.Length, FileOptions.SequentialScan);
                        int r;
                        while ((r = src.Read(buf, 0, buf.Length)) > 0)
                        {
                            ct.ThrowIfCancellationRequested();
                            dst.Write(buf, 0, r);
                            processed += r;

                            if (sw.ElapsedMilliseconds - lastReportMs >= 150)
                            {
                                progress?.Report(new ProgressSnapshot
                                {
                                    StepIndex = 2,
                                    Phase = "Creating ZIP Archive",
                                    Percent = Math.Min(100.0, (double)processed / totalInput * 100.0),
                                    BytesProcessed = processed,
                                    TotalBytes = totalInput,
                                    SpeedBytesPerSec = processed / Math.Max(0.001, sw.Elapsed.TotalSeconds),
                                    CurrentItem = Path.GetFileName(item.FullPath)
                                });
                                lastReportMs = sw.ElapsedMilliseconds;
                            }
                        }
                    }
                }

                if (File.Exists(outPath)) File.Delete(outPath);
                File.Move(tempZip, outPath);
            }
            catch
            {
                try { if (File.Exists(tempZip)) File.Delete(tempZip); } catch { }
                throw;
            }

            sw.Stop();
            long outSize = File.Exists(outPath) ? new FileInfo(outPath).Length : 0;
            progress?.Report(new ProgressSnapshot
            {
                StepIndex = 3,
                Phase = "Archive Created",
                Percent = 100,
                BytesProcessed = processed,
                TotalBytes = totalInput,
                LogLine = $"Created {Path.GetFileName(outPath)} ({filePlan.Count:N0} files, {FormatHelper.FormatBytes(outSize)}) in {sw.Elapsed.TotalSeconds:0.1}s."
            });

            return new ArchiveCreateSummary
            {
                OutputPath = outPath,
                FilesPacked = filePlan.Count,
                InputBytes = processed,
                OutputBytes = outSize,
                VolumeCount = 1,
                Elapsed = sw.Elapsed
            };
        }, ct);
    }

    private static async Task<ArchiveCreateSummary> CreateWithSevenZipAsync(
        string szExe,
        List<string> sources,
        string outPath,
        ArchiveCreateOptions options,
        IProgress<ProgressSnapshot>? progress,
        CancellationToken ct)
    {
        using var guard = ExecutionStateGuard.Acquire();
        var sw = Stopwatch.StartNew();

        int mx = options.Level switch
        {
            CompressionPreset.Store => 0,
            CompressionPreset.Fast => 1,
            CompressionPreset.Normal => 5,
            CompressionPreset.Maximum => 7,
            CompressionPreset.Ultra => 9,
            _ => 5
        };

        string listFile = Path.Combine(Path.GetTempPath(), $"peel_create_{Guid.NewGuid():N}.txt");
        try
        {
            await File.WriteAllLinesAsync(listFile, sources, new UTF8Encoding(false), ct);

            // For .tar.gz we create intermediate .tar then gzip it (or let 7z pipe; 2-step is clean and 100% reliable)
            if (options.Format == ArchiveOutputFormat.TarGz)
            {
                string tmpTar = outPath + $".{Guid.NewGuid():N}.tar";
                try
                {
                    var tarArgs = new List<string> { "a", "-ttar", "-y", "-sccUTF-8", "-scsUTF-8", tmpTar, $"@{listFile}" };
                    await Run7zCreateProcessAsync(szExe, tarArgs, "Building TAR Stage", progress, ct);

                    var gzArgs = new List<string> { "a", "-tgzip", $"-mx={mx}", "-y", "-sccUTF-8", outPath, tmpTar };
                    await Run7zCreateProcessAsync(szExe, gzArgs, "Compressing GZIP Archive", progress, ct);
                }
                finally
                {
                    try { if (File.Exists(tmpTar)) File.Delete(tmpTar); } catch { }
                }
            }
            else
            {
                string typeSwitch = options.Format switch
                {
                    ArchiveOutputFormat.SevenZip => "-t7z",
                    ArchiveOutputFormat.Tar => "-ttar",
                    _ => "-tzip"
                };

                var args = new List<string> { "a", typeSwitch, $"-mx={mx}", "-mmt=on", "-y", "-bsp1", "-bso0", "-sccUTF-8", "-scsUTF-8" };
                if (!string.IsNullOrEmpty(options.Password))
                {
                    args.Add($"-p{options.Password}");
                    if (options.Format == ArchiveOutputFormat.SevenZip && options.EncryptHeaders)
                        args.Add("-mhe=on");
                    if (options.Format == ArchiveOutputFormat.Zip)
                        args.Add("-mem=AES256");
                }
                if (!string.IsNullOrWhiteSpace(options.SplitVolumeSize))
                    args.Add($"-v{options.SplitVolumeSize.Trim()}");

                args.Add(outPath);
                args.Add($"@{listFile}");

                await Run7zCreateProcessAsync(szExe, args, $"Creating {options.Format} Archive", progress, ct);
            }

            sw.Stop();

            // Discover resulting file(s) (handles split volumes like Archive.7z.001..00N)
            string checkPath = File.Exists(outPath) ? outPath : (File.Exists(outPath + ".001") ? outPath + ".001" : outPath);
            var (primary, vols, _) = File.Exists(checkPath)
                ? FormatHelper.DiscoverVolumeSet(checkPath)
                : (outPath, new List<VolumeInfo>(), null);

            long outBytes = vols.Count > 0 ? vols.Sum(v => v.CompressedBytes) : (File.Exists(outPath) ? new FileInfo(outPath).Length : 0);
            progress?.Report(new ProgressSnapshot
            {
                StepIndex = 3,
                Phase = "Archive Created",
                Percent = 100,
                LogLine = $"Created {Path.GetFileName(primary)} ({Math.Max(1, vols.Count)} part(s), {FormatHelper.FormatBytes(outBytes)}) in {sw.Elapsed.TotalSeconds:0.1}s."
            });

            return new ArchiveCreateSummary
            {
                OutputPath = primary,
                FilesPacked = sources.Count,
                OutputBytes = outBytes,
                VolumeCount = Math.Max(1, vols.Count),
                Elapsed = sw.Elapsed
            };
        }
        finally
        {
            try { if (File.Exists(listFile)) File.Delete(listFile); } catch { }
        }
    }

    private static async Task Run7zCreateProcessAsync(
        string exe,
        List<string> args,
        string phase,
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
        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start 7z.exe");
        job.Attach(proc);
        proc.StandardInput.Close();

        using var reg = ct.Register(() => { try { if (!proc.HasExited) proc.Kill(true); } catch { } });
        var errSb = new StringBuilder();
        try
        {
            var errTask = Task.Run(async () =>
            {
                string? line;
                while ((line = await proc.StandardError.ReadLineAsync(ct)) != null)
                    errSb.AppendLine(line);
            }, ct);

            char[] buf = new char[512];
            var cur = new StringBuilder();
            int read;
            while ((read = await proc.StandardOutput.ReadAsync(buf.AsMemory(0, buf.Length), ct)) > 0)
            {
                for (int i = 0; i < read; i++)
                {
                    char c = buf[i];
                    if (c is '\r' or '\n')
                    {
                        string text = cur.ToString().Trim();
                        cur.Clear();
                        if (text.Length >= 2 && text.Contains('%'))
                        {
                            int idx = text.IndexOf('%');
                            if (idx > 0 && int.TryParse(text[..idx].Trim(), out int pct))
                            {
                                progress?.Report(new ProgressSnapshot
                                {
                                    StepIndex = 2,
                                    Phase = phase,
                                    Percent = Math.Clamp(pct, 0, 100),
                                    CurrentItem = text.Length > idx + 2 ? text[(idx + 1)..].Trim() : ""
                                });
                            }
                        }
                    }
                    else cur.Append(c);
                }
            }

            await proc.WaitForExitAsync(ct);
            await errTask;

            if (proc.ExitCode != 0)
                throw new InvalidOperationException($"7-Zip archive creation failed (exit {proc.ExitCode}): {errSb.ToString().Trim()}");
        }
        finally
        {
            try { if (!proc.HasExited) proc.Kill(true); } catch { }
        }
    }
}
