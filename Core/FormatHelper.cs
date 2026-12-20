using System.IO;
using System.Text.RegularExpressions;

namespace Peel.Core;

public static partial class FormatHelper
{
    public static readonly string[] SupportedExtensions =
    {
        ".rar", ".r00", ".zip", ".z01", ".7z", ".tar", ".gz", ".tgz", ".bz2", ".xz", ".iso", ".cab", ".wim", ".001"
    };

    private static readonly HashSet<string> ReservedWin32Names = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    };

    [GeneratedRegex(@"^(?<base>.+?)\.part(?<num>\d+)\.rar$", RegexOptions.IgnoreCase)]
    private static partial Regex ModernRarPartRegex();

    // Covers legacy RAR .r00-.r99, .s00-.s99, ... .z00-.z99
    [GeneratedRegex(@"^(?<base>.+?)\.(?<letter>[r-z])(?<num>\d{2})$", RegexOptions.IgnoreCase)]
    private static partial Regex LegacyRarPartRegex();

    // Generalized .001 / .0001 numeric splits (game.001, bundle.7z.001, disc.iso.001, backup.tar.gz.001)
    [GeneratedRegex(@"^(?<base>.+?)\.(?<num>\d{3,4})$", RegexOptions.IgnoreCase)]
    private static partial Regex SplitNumericRegex();

    [GeneratedRegex(@"^(?<base>.+?)\.z(?<num>\d{2,3})$", RegexOptions.IgnoreCase)]
    private static partial Regex SplitZipPartRegex();

    public static string FormatBytes(long bytes)
    {
        bool neg = bytes < 0;
        double val = Math.Abs((double)bytes);
        string[] units = { "B", "KiB", "MiB", "GiB", "TiB" };
        int idx = 0;
        while (val >= 1024.0 && idx < units.Length - 1)
        {
            val /= 1024.0;
            idx++;
        }
        string formatted = idx == 0 ? $"{val:0} {units[idx]}" : $"{val:0.00} {units[idx]}";
        return neg ? "-" + formatted : formatted;
    }

    public static string FormatSignedDelta(long deltaBytes)
    {
        if (deltaBytes == 0) return "±0 B";
        string sign = deltaBytes > 0 ? "+" : "-";
        return sign + FormatBytes(Math.Abs(deltaBytes));
    }

    public static string FormatSpeed(double bytesPerSec)
    {
        if (bytesPerSec <= 0) return "0 MiB/s";
        if (bytesPerSec >= 1024.0 * 1024.0 * 1024.0)
            return $"{bytesPerSec / (1024.0 * 1024.0 * 1024.0):0.00} GiB/s";
        if (bytesPerSec >= 1024.0 * 1024.0)
            return $"{bytesPerSec / (1024.0 * 1024.0):0.0} MiB/s";
        return $"{bytesPerSec / 1024.0:0.0} KiB/s";
    }

    public static string FormatEta(TimeSpan? eta)
    {
        if (eta is null || eta.Value < TimeSpan.Zero || eta.Value > TimeSpan.FromDays(7))
            return "--:--";
        var t = eta.Value;
        return t.TotalHours >= 1
            ? $"{(int)t.TotalHours}h {t.Minutes:D2}m {t.Seconds:D2}s"
            : $"{t.Minutes:D2}m {t.Seconds:D2}s";
    }

    public static bool IsRarPath(string path)
    {
        string fileName = Path.GetFileName(path);
        if (fileName.EndsWith(".rar", StringComparison.OrdinalIgnoreCase)) return true;
        var lm = LegacyRarPartRegex().Match(fileName);
        if (lm.Success)
        {
            // Distinguish .z01 (split ZIP) from legacy RAR (.r00-.y99, or .z00 only if matching .rar exists)
            char letter = char.ToLowerInvariant(lm.Groups["letter"].Value[0]);
            if (letter != 'z') return true;
            string dir = Path.GetDirectoryName(Path.GetFullPath(path)) ?? "";
            string baseName = lm.Groups["base"].Value;
            return File.Exists(Path.Combine(dir, baseName + ".rar")) && !File.Exists(Path.Combine(dir, baseName + ".zip"));
        }
        return false;
    }

    public static bool IsZipSinglePath(string path)
    {
        string fileName = Path.GetFileName(path);
        return fileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);
    }

    public static string GetSuggestedSubfolderName(string archivePath)
    {
        string fileName = Path.GetFileName(archivePath);

        var m1 = ModernRarPartRegex().Match(fileName);
        if (m1.Success) return SanitizeFolderName(m1.Groups["base"].Value);

        var m2 = LegacyRarPartRegex().Match(fileName);
        if (m2.Success) return SanitizeFolderName(m2.Groups["base"].Value);

        var m3 = SplitNumericRegex().Match(fileName);
        if (m3.Success)
        {
            string inner = m3.Groups["base"].Value;
            foreach (var ext in new[] { ".7z", ".zip", ".rar", ".tar.gz", ".tar.xz", ".tar.bz2", ".tar", ".iso" })
            {
                if (inner.EndsWith(ext, StringComparison.OrdinalIgnoreCase))
                    return SanitizeFolderName(inner[..^ext.Length]);
            }
            return SanitizeFolderName(inner);
        }

        var m4 = SplitZipPartRegex().Match(fileName);
        if (m4.Success) return SanitizeFolderName(m4.Groups["base"].Value);

        foreach (var comp in new[] { ".tar.gz", ".tar.xz", ".tar.bz2" })
        {
            if (fileName.EndsWith(comp, StringComparison.OrdinalIgnoreCase))
                return SanitizeFolderName(fileName[..^comp.Length]);
        }

        return SanitizeFolderName(Path.GetFileNameWithoutExtension(fileName));
    }

    private static string SanitizeFolderName(string name)
    {
        foreach (char c in Path.GetInvalidFileNameChars())
            name = name.Replace(c, '_');
        name = name.Trim().TrimEnd('.');
        if (string.IsNullOrWhiteSpace(name)) return "ExtractedArchive";
        if (ReservedWin32Names.Contains(name)) name += "_extracted";
        return name;
    }

    /// <summary>
    /// Smart Extract helper: returns true if we should create a subfolder (prevents desktop file bombs),
    /// or false if the entire archive already lives inside a single clean top-level folder (prevents Game\Game\ nesting).
    /// </summary>
    public static bool ShouldCreateSmartSubfolder(ArchiveInfo archive)
    {
        if (archive.Entries.Count == 0) return true;
        var topSegments = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool hasRootFile = false;

        foreach (var e in archive.Entries)
        {
            string norm = e.RelativePath.Replace('/', '\\').Trim('\\');
            if (string.IsNullOrEmpty(norm) || norm == ".") continue;
            int slash = norm.IndexOf('\\');
            if (slash < 0)
            {
                if (!e.IsDirectory) hasRootFile = true;
                topSegments.Add(norm);
            }
            else
            {
                topSegments.Add(norm[..slash]);
            }
            if (hasRootFile || topSegments.Count > 1) return true;
        }
        return hasRootFile || topSegments.Count != 1;
    }

    /// <summary>
    /// Resolves any part of a multi-part archive to Volume 1, returns all sibling volumes in order,
    /// and detects missing gaps or missing Part 1.
    /// </summary>
    public static (string PrimaryVolume, List<VolumeInfo> Volumes, string? SequenceWarning) DiscoverVolumeSet(string selectedPath)
    {
        string full = Path.GetFullPath(selectedPath);
        string dir = Path.GetDirectoryName(full) ?? "";
        string fileName = Path.GetFileName(full);

        if (!Directory.Exists(dir))
            return (full, new List<VolumeInfo> { MakeVol(0, full) }, null);

        // 1. Modern RAR: name.part1.rar, name.part01.rar, name.part001.rar
        var modernMatch = ModernRarPartRegex().Match(fileName);
        if (modernMatch.Success)
        {
            string baseName = modernMatch.Groups["base"].Value;
            var raw = new List<(string Path, long Num)>();
            foreach (var p in Directory.EnumerateFiles(dir, "*.rar", SearchOption.TopDirectoryOnly))
            {
                var m = ModernRarPartRegex().Match(Path.GetFileName(p));
                if (m.Success
                    && m.Groups["base"].Value.Equals(baseName, StringComparison.OrdinalIgnoreCase)
                    && long.TryParse(m.Groups["num"].Value, out long num))
                {
                    raw.Add((p, num));
                }
            }
            raw.Sort((a, b) => a.Num != b.Num ? a.Num.CompareTo(b.Num) : string.Compare(a.Path, b.Path, StringComparison.OrdinalIgnoreCase));

            if (raw.Count > 0)
            {
                string? warn = ValidateSequentialNumbers(raw.Select(x => x.Num).ToList(), expectedStart: 1, "part");
                var dedup = raw.GroupBy(x => x.Num).Select(g => g.First()).ToList();
                var vols = dedup.Select((m, idx) => MakeVol(idx, m.Path)).ToList();
                return (vols[0].FullPath, vols, warn);
            }
        }

        // 2. Split ZIP: name.zip + name.z01, name.z02, ...
        var zipPartMatch = SplitZipPartRegex().Match(fileName);
        if (zipPartMatch.Success || fileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            string baseName = zipPartMatch.Success
                ? zipPartMatch.Groups["base"].Value
                : Path.GetFileNameWithoutExtension(fileName);

            string mainZip = Path.Combine(dir, baseName + ".zip");
            var zParts = new List<(string Path, long Num)>();
            foreach (var p in Directory.EnumerateFiles(dir, "*", SearchOption.TopDirectoryOnly))
            {
                var m = SplitZipPartRegex().Match(Path.GetFileName(p));
                if (m.Success
                    && m.Groups["base"].Value.Equals(baseName, StringComparison.OrdinalIgnoreCase)
                    && long.TryParse(m.Groups["num"].Value, out long num))
                {
                    zParts.Add((p, num));
                }
            }
            zParts.Sort((a, b) => a.Num.CompareTo(b.Num));

            if (zParts.Count > 0 && File.Exists(mainZip))
            {
                string? warn = ValidateSequentialNumbers(zParts.Select(x => x.Num).ToList(), expectedStart: 1, "z");
                var vols = zParts.Select((m, idx) => MakeVol(idx, m.Path)).ToList();
                vols.Add(MakeVol(vols.Count, mainZip));
                return (mainZip, vols, warn);
            }
        }

        // 3. Legacy RAR: name.rar + name.r00..r99, .s00..s99, ... .z99
        var legacyMatch = LegacyRarPartRegex().Match(fileName);
        if (legacyMatch.Success || fileName.EndsWith(".rar", StringComparison.OrdinalIgnoreCase))
        {
            string baseName = legacyMatch.Success
                ? legacyMatch.Groups["base"].Value
                : Path.GetFileNameWithoutExtension(fileName);

            string mainRar = Path.Combine(dir, baseName + ".rar");
            var rParts = new List<(string Path, int Ordinal)>();
            foreach (var p in Directory.EnumerateFiles(dir, "*", SearchOption.TopDirectoryOnly))
            {
                var m = LegacyRarPartRegex().Match(Path.GetFileName(p));
                if (m.Success
                    && m.Groups["base"].Value.Equals(baseName, StringComparison.OrdinalIgnoreCase)
                    && int.TryParse(m.Groups["num"].Value, out int num))
                {
                    char letter = char.ToLowerInvariant(m.Groups["letter"].Value[0]);
                    int ord = (letter - 'r') * 100 + num;
                    rParts.Add((p, ord));
                }
            }
            rParts.Sort((a, b) => a.Ordinal.CompareTo(b.Ordinal));

            if (rParts.Count > 0)
            {
                string? warn = !File.Exists(mainRar)
                    ? $"Missing first volume '{baseName}.rar'."
                    : ValidateSequentialNumbers(rParts.Select(x => (long)x.Ordinal).ToList(), expectedStart: 0, "r");

                var vols = new List<VolumeInfo>();
                if (File.Exists(mainRar)) vols.Add(MakeVol(0, mainRar));
                for (int i = 0; i < rParts.Count; i++)
                    vols.Add(MakeVol(vols.Count, rParts[i].Path));
                return (vols[0].FullPath, vols, warn);
            }
        }

        // 4. Generalized numeric splits: name.7z.001, game.001, disc.iso.001, backup.0001
        var splitMatch = SplitNumericRegex().Match(fileName);
        if (splitMatch.Success)
        {
            string baseName = splitMatch.Groups["base"].Value;
            var parts = new List<(string Path, long Num)>();
            foreach (var p in Directory.EnumerateFiles(dir, "*", SearchOption.TopDirectoryOnly))
            {
                var m = SplitNumericRegex().Match(Path.GetFileName(p));
                if (m.Success
                    && m.Groups["base"].Value.Equals(baseName, StringComparison.OrdinalIgnoreCase)
                    && long.TryParse(m.Groups["num"].Value, out long num))
                {
                    parts.Add((p, num));
                }
            }
            parts.Sort((a, b) => a.Num.CompareTo(b.Num));

            if (parts.Count > 0)
            {
                string? warn = ValidateSequentialNumbers(parts.Select(x => x.Num).ToList(), expectedStart: 1, "split");
                var vols = parts.Select((m, idx) => MakeVol(idx, m.Path)).ToList();
                return (vols[0].FullPath, vols, warn);
            }
        }

        return (full, new List<VolumeInfo> { MakeVol(0, full) }, null);
    }

    private static string? ValidateSequentialNumbers(List<long> nums, long expectedStart, string label)
    {
        if (nums.Count == 0) return null;
        if (nums[0] != expectedStart)
            return $"Missing first volume ({label} {expectedStart}; sequence starts at {nums[0]}).";

        var missing = new List<long>();
        var dups = new List<long>();
        for (int i = 1; i < nums.Count; i++)
        {
            if (nums[i] == nums[i - 1]) dups.Add(nums[i]);
            else if (nums[i] > nums[i - 1] + 1)
            {
                for (long g = nums[i - 1] + 1; g < nums[i] && missing.Count < 5; g++)
                    missing.Add(g);
            }
        }

        if (missing.Count > 0)
            return $"Missing archive part(s): {string.Join(", ", missing.Select(n => $"{label}{n}"))}.";
        if (dups.Count > 0)
            return $"Duplicate archive part number(s) detected: {string.Join(", ", dups.Distinct())}.";
        return null;
    }

    private static VolumeInfo MakeVol(int index, string path)
    {
        var fi = new FileInfo(path);
        return new VolumeInfo
        {
            Index = index,
            FullPath = fi.FullName,
            CompressedBytes = fi.Exists ? fi.Length : 0
        };
    }

    /// <summary>
    /// Validates and resolves an archive relative path strictly inside destRoot.
    /// Blocks traversal, rooted paths, NTFS Alternate Data Streams (:), and sanitizes Win32 reserved names/trailing dots.
    /// </summary>
    public static string SafeCombineDest(string destRoot, string relativeArchivePath, bool isDirectory = false)
    {
        if (string.IsNullOrWhiteSpace(relativeArchivePath))
            throw new InvalidOperationException("Archive entry has an empty path.");

        string cleaned = relativeArchivePath.Replace('/', '\\').TrimStart('\\');
        if (Path.IsPathRooted(cleaned))
            throw new InvalidOperationException($"Blocked rooted archive entry: {relativeArchivePath}");

        string rootFull = Path.GetFullPath(destRoot).TrimEnd('\\');
        string rootPrefix = rootFull + "\\";

        // Allow harmless root "." directory entry
        if (cleaned is "." or ".\\")
        {
            if (isDirectory) return rootFull;
            throw new InvalidOperationException($"Blocked invalid file entry: {relativeArchivePath}");
        }

        var safeSegments = new List<string>();
        foreach (string rawSeg in cleaned.Split('\\', StringSplitOptions.RemoveEmptyEntries))
        {
            if (rawSeg == ".") continue;
            if (rawSeg == "..")
                throw new InvalidOperationException($"Blocked path traversal entry: {relativeArchivePath}");
            if (rawSeg.Contains(':'))
                throw new InvalidOperationException($"Blocked NTFS Alternate Data Stream entry: {relativeArchivePath}");

            string seg = rawSeg.TrimEnd(' ', '.');
            if (string.IsNullOrEmpty(seg))
                throw new InvalidOperationException($"Blocked invalid path segment in: {relativeArchivePath}");

            string stem = Path.GetFileNameWithoutExtension(seg);
            if (ReservedWin32Names.Contains(seg) || ReservedWin32Names.Contains(stem))
                seg = "_" + seg;

            safeSegments.Add(seg);
        }

        if (safeSegments.Count == 0)
        {
            if (isDirectory) return rootFull;
            throw new InvalidOperationException($"Blocked empty sanitized entry: {relativeArchivePath}");
        }

        string combined = Path.GetFullPath(Path.Combine(rootFull, Path.Combine(safeSegments.ToArray())));
        if (!combined.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase) && !combined.Equals(rootFull, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Blocked path traversal entry: {relativeArchivePath}");

        return combined;
    }

    public static string ToWinLongPath(string path)
    {
        string full = Path.GetFullPath(path);
        if (full.StartsWith(@"\\?\")) return full;
        if (full.StartsWith(@"\\")) return @"\\?\UNC\" + full[2..];
        return @"\\?\" + full;
    }
}
