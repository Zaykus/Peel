using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace Peel.Core;

public sealed class QuickPlaceItem : INotifyPropertyChanged
{
    private bool _isActive;

    public string Id { get; init; } = "";
    public string Label { get; init; } = "";
    public string TargetPath { get; init; } = ""; // "__DETECTED__", "__RECENT__", or real directory path
    public bool IsSpecial => TargetPath.StartsWith("__", StringComparison.Ordinal);
    public bool IsDetected => TargetPath == "__DETECTED__";

    public bool IsActive
    {
        get => _isActive;
        set
        {
            if (_isActive != value)
            {
                _isActive = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsActive)));
            }
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}

public sealed class BreadcrumbSegment
{
    public string Label { get; init; } = "";
    public string FullPath { get; init; } = "";
    public bool IsLast { get; init; }
    public bool IsArchiveRoot { get; init; }
    public bool IsInsideArchive { get; init; }
    public string VirtualSubPath { get; init; } = "";
}

public sealed class LocalBrowserItem : INotifyPropertyChanged
{
    private bool _isSelected;

    public string PrimaryPath { get; init; } = "";
    public string DisplayName { get; init; } = "";
    public string LocationHint { get; init; } = "";
    public bool IsDirectory { get; init; }
    public bool IsArchive { get; init; }
    public bool IsArchiveEntry { get; init; }
    public string VirtualRelativePath { get; init; } = "";
    public string FormatBadge { get; init; } = "";
    public int PartCount { get; init; } = 1;
    public int ChildItemCount { get; init; }
    public string? SequenceWarning { get; init; }
    public long TotalSizeBytes { get; init; }
    public DateTime ModifiedUtc { get; init; }

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected != value)
            {
                _isSelected = value;
                OnPropertyChanged();
            }
        }
    }

    public bool HasPartBadge => PartCount > 1 || !string.IsNullOrEmpty(SequenceWarning) || (IsArchiveEntry && IsDirectory && ChildItemCount > 0);
    public bool HasGapWarning => !string.IsNullOrEmpty(SequenceWarning);
    public bool HasLocationHint => !string.IsNullOrEmpty(LocationHint);
    public bool CanSelect => true;
    public bool IsPlainFile => !IsDirectory && !IsArchive;
    public string PartBadgeText
    {
        get
        {
            if (!string.IsNullOrEmpty(SequenceWarning)) return $"{PartCount} parts · gap";
            if (PartCount > 1) return $"{PartCount} parts";
            if (IsArchiveEntry && IsDirectory && ChildItemCount > 0) return $"{ChildItemCount:N0} items";
            return "";
        }
    }

    public string SizeDisplay => (IsDirectory && TotalSizeBytes == 0) ? "—" : FormatHelper.FormatBytes(TotalSizeBytes);

    public string ModifiedDisplay
    {
        get
        {
            if (ModifiedUtc == DateTime.MinValue) return "";
            var local = ModifiedUtc.ToLocalTime();
            var today = DateTime.Now.Date;
            if (local.Date == today) return $"Today {local:HH:mm}";
            if (local.Date == today.AddDays(-1)) return $"Yesterday {local:HH:mm}";
            return local.ToString("yyyy-MM-dd HH:mm");
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public static partial class LocalFileBrowser
{
    private static readonly HashSet<string> SkippedSystemFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        "$Recycle.Bin", "System Volume Information", "Recovery", "Config.Msi", "MSOCache", "PerfLogs"
    };

    private static readonly HashSet<string> ArchiveSingleExts = new(StringComparer.OrdinalIgnoreCase)
    {
        ".rar", ".zip", ".7z", ".tar", ".gz", ".tgz", ".bz2", ".xz", ".iso", ".cab", ".wim"
    };

    [GeneratedRegex(@"^(?<base>.+?)\.part(?<num>\d+)\.rar$", RegexOptions.IgnoreCase)]
    private static partial Regex ModernRarRegex();

    [GeneratedRegex(@"^(?<base>.+?)\.(?<letter>[r-z])(?<num>\d{2})$", RegexOptions.IgnoreCase)]
    private static partial Regex LegacyRarRegex();

    [GeneratedRegex(@"^(?<base>.+?)\.z(?<num>\d{2,3})$", RegexOptions.IgnoreCase)]
    private static partial Regex SplitZipRegex();

    [GeneratedRegex(@"^(?<base>.+?)\.(?<num>\d{3,4})$", RegexOptions.IgnoreCase)]
    private static partial Regex SplitNumericRegex();

    public static List<QuickPlaceItem> GetQuickAccessPlaces()
    {
        var list = new List<QuickPlaceItem>
        {
            new() { Id = "detected", Label = "Detected", TargetPath = "__DETECTED__" }
        };

        string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string downloads = Path.Combine(userProfile, "Downloads");
        string compressed = Path.Combine(downloads, "Compressed");
        string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);

        if (Directory.Exists(downloads))
            list.Add(new() { Id = "downloads", Label = "Downloads", TargetPath = downloads });
        if (Directory.Exists(compressed))
            list.Add(new() { Id = "compressed", Label = "Compressed", TargetPath = compressed });
        if (Directory.Exists(desktop))
            list.Add(new() { Id = "desktop", Label = "Desktop", TargetPath = desktop });
        if (Directory.Exists(docs))
            list.Add(new() { Id = "documents", Label = "Documents", TargetPath = docs });

        foreach (var d in SpacePlanner.GetFixedDrives())
        {
            list.Add(new() { Id = "drive_" + d.DriveRoot, Label = d.DriveRoot.TrimEnd('\\'), TargetPath = d.DriveRoot });
        }

        list.Add(new() { Id = "recent", Label = "Recent", TargetPath = "__RECENT__" });
        return list;
    }

    public static List<BreadcrumbSegment> BuildBreadcrumbs(string path)
    {
        var result = new List<BreadcrumbSegment>();
        if (path == "__DETECTED__")
        {
            result.Add(new() { Label = "Detected Archives", FullPath = "__DETECTED__", IsLast = true });
            return result;
        }
        if (path == "__RECENT__")
        {
            result.Add(new() { Label = "Recent Archives", FullPath = "__RECENT__", IsLast = true });
            return result;
        }

        try
        {
            string full = Path.GetFullPath(path).TrimEnd('\\');
            string? root = Path.GetPathRoot(full);
            if (string.IsNullOrEmpty(root)) return result;

            result.Add(new() { Label = root.TrimEnd('\\'), FullPath = root, IsLast = false });
            string rest = full.Length > root.Length ? full[root.Length..].TrimStart('\\') : "";
            string cur = root;
            foreach (var seg in rest.Split('\\', StringSplitOptions.RemoveEmptyEntries))
            {
                cur = Path.Combine(cur, seg);
                result.Add(new() { Label = seg, FullPath = cur, IsLast = false });
            }
            if (result.Count > 0)
            {
                var last = result[^1];
                result[^1] = new BreadcrumbSegment { Label = last.Label, FullPath = last.FullPath, IsLast = true };
            }
        }
        catch { }
        return result;
    }

    /// <summary>
    /// Scans high-signal folders (Downloads, Downloads\Compressed, Desktop, Documents, D:\Downloads)
    /// and returns all auto-detected archives (folded into 1 row per multi-part set), newest first.
    /// </summary>
    public static Task<List<LocalBrowserItem>> ScanDetectedArchivesAsync(CancellationToken ct)
    {
        return Task.Run(() =>
        {
            string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var candidateDirs = new List<string>
            {
                Path.Combine(userProfile, "Downloads", "Compressed"),
                Path.Combine(userProfile, "Downloads"),
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                @"D:\Downloads"
            };

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var detected = new List<LocalBrowserItem>();

            foreach (string dir in candidateDirs.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                ct.ThrowIfCancellationRequested();
                if (!Directory.Exists(dir)) continue;

                var items = EnumerateDirectoryInternal(dir, includeFolders: false, archivesOnly: true, ct);
                foreach (var item in items)
                {
                    if (!seen.Add(item.PrimaryPath)) continue;
                    detected.Add(new LocalBrowserItem
                    {
                        PrimaryPath = item.PrimaryPath,
                        DisplayName = item.DisplayName,
                        LocationHint = ShortenLocation(dir, userProfile),
                        IsDirectory = false,
                        IsArchive = true,
                        FormatBadge = item.FormatBadge,
                        PartCount = item.PartCount,
                        SequenceWarning = item.SequenceWarning,
                        TotalSizeBytes = item.TotalSizeBytes,
                        ModifiedUtc = item.ModifiedUtc
                    });
                }
            }

            return detected.OrderByDescending(i => i.ModifiedUtc).ToList();
        }, ct);
    }

    /// <summary>
    /// Builds seamless explorer breadcrumbs that continue right into an archive's virtual folders:
    /// e.g. C: › Temp › PeelDemo › Archive.rar › Examples › C#
    /// </summary>
    public static List<BreadcrumbSegment> BuildVirtualArchiveBreadcrumbs(string archivePrimaryPath, string virtualSubPath)
    {
        string parentDir = Path.GetDirectoryName(archivePrimaryPath) ?? "";
        var crumbs = new List<BreadcrumbSegment>();
        if (!string.IsNullOrEmpty(parentDir))
        {
            foreach (var c in BuildBreadcrumbs(parentDir))
            {
                crumbs.Add(new BreadcrumbSegment
                {
                    Label = c.Label,
                    FullPath = c.FullPath,
                    IsLast = false,
                    IsInsideArchive = false
                });
            }
        }

        string normSub = NormalizeVirtualPath(virtualSubPath);
        string[] subParts = string.IsNullOrEmpty(normSub)
            ? Array.Empty<string>()
            : normSub.Split('\\', StringSplitOptions.RemoveEmptyEntries);

        crumbs.Add(new BreadcrumbSegment
        {
            Label = Path.GetFileName(archivePrimaryPath),
            FullPath = archivePrimaryPath,
            IsArchiveRoot = true,
            IsInsideArchive = true,
            VirtualSubPath = "",
            IsLast = subParts.Length == 0
        });

        string acc = "";
        for (int i = 0; i < subParts.Length; i++)
        {
            acc = string.IsNullOrEmpty(acc) ? subParts[i] : $"{acc}\\{subParts[i]}";
            crumbs.Add(new BreadcrumbSegment
            {
                Label = subParts[i],
                FullPath = archivePrimaryPath,
                IsInsideArchive = true,
                VirtualSubPath = acc,
                IsLast = i == subParts.Length - 1
            });
        }

        return crumbs;
    }

    /// <summary>
    /// Lists immediate virtual folders and files inside an inspected archive at the given virtual subpath.
    /// Synthesizes folder nodes automatically even if the archive format omitted explicit directory entries.
    /// </summary>
    public static List<LocalBrowserItem> ListVirtualArchiveFolder(ArchiveInfo archive, string virtualSubPath)
    {
        string prefix = NormalizeVirtualPath(virtualSubPath);
        string prefixSlash = string.IsNullOrEmpty(prefix) ? "" : prefix + "\\";

        var folderStats = new Dictionary<string, (int Count, long Bytes, DateTime LatestUtc)>(StringComparer.OrdinalIgnoreCase);
        var directFiles = new List<LocalBrowserItem>();

        foreach (var entry in archive.Entries)
        {
            string norm = NormalizeVirtualPath(entry.RelativePath);
            if (string.IsNullOrEmpty(norm)) continue;

            if (!string.IsNullOrEmpty(prefixSlash))
            {
                if (!norm.StartsWith(prefixSlash, StringComparison.OrdinalIgnoreCase)) continue;
                norm = norm[prefixSlash.Length..];
                if (string.IsNullOrEmpty(norm)) continue;
            }

            int slash = norm.IndexOf('\\');
            if (slash >= 0)
            {
                string childDir = norm[..slash];
                if (!folderStats.TryGetValue(childDir, out var cur))
                    cur = (0, 0, DateTime.MinValue);

                int addCount = entry.IsDirectory ? 0 : 1;
                long addBytes = entry.IsDirectory ? 0 : entry.UncompressedSize;
                DateTime latest = entry.ModifiedUtc.HasValue && entry.ModifiedUtc.Value > cur.LatestUtc
                    ? entry.ModifiedUtc.Value
                    : cur.LatestUtc;
                folderStats[childDir] = (cur.Count + addCount, cur.Bytes + addBytes, latest);
            }
            else if (entry.IsDirectory)
            {
                if (!folderStats.ContainsKey(norm))
                    folderStats[norm] = (0, 0, entry.ModifiedUtc ?? DateTime.MinValue);
            }
            else
            {
                string fullRel = string.IsNullOrEmpty(prefix) ? norm : $"{prefix}\\{norm}";
                directFiles.Add(new LocalBrowserItem
                {
                    PrimaryPath = archive.PrimaryPath,
                    DisplayName = norm,
                    IsDirectory = false,
                    IsArchive = false,
                    IsArchiveEntry = true,
                    VirtualRelativePath = fullRel,
                    FormatBadge = entry.TypeDisplay,
                    TotalSizeBytes = entry.UncompressedSize,
                    ModifiedUtc = entry.ModifiedUtc ?? DateTime.MinValue
                });
            }
        }

        var results = new List<LocalBrowserItem>(folderStats.Count + directFiles.Count);
        foreach (var kv in folderStats.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase))
        {
            string fullRel = string.IsNullOrEmpty(prefix) ? kv.Key : $"{prefix}\\{kv.Key}";
            results.Add(new LocalBrowserItem
            {
                PrimaryPath = archive.PrimaryPath,
                DisplayName = kv.Key,
                IsDirectory = true,
                IsArchive = false,
                IsArchiveEntry = true,
                VirtualRelativePath = fullRel,
                FormatBadge = "FOLDER",
                ChildItemCount = kv.Value.Count,
                TotalSizeBytes = kv.Value.Bytes,
                ModifiedUtc = kv.Value.LatestUtc
            });
        }

        directFiles.Sort((a, b) => string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase));
        results.AddRange(directFiles);
        return results;
    }

    public static List<string> CollectSubtreeRelativePaths(ArchiveInfo archive, IEnumerable<LocalBrowserItem> selectedItems)
    {
        var output = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in selectedItems)
        {
            if (!item.IsArchiveEntry || string.IsNullOrEmpty(item.VirtualRelativePath)) continue;
            string target = NormalizeVirtualPath(item.VirtualRelativePath);
            if (!item.IsDirectory)
            {
                output.Add(target);
            }
            else
            {
                string prefix = target + "\\";
                foreach (var entry in archive.Entries)
                {
                    string norm = NormalizeVirtualPath(entry.RelativePath);
                    if (norm.Equals(target, StringComparison.OrdinalIgnoreCase)
                        || norm.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    {
                        output.Add(entry.RelativePath);
                    }
                }
            }
        }
        return output.ToList();
    }

    public static string NormalizeVirtualPath(string? p) =>
        string.IsNullOrWhiteSpace(p) ? "" : p.Replace('/', '\\').Trim('\\');

    public static List<LocalBrowserItem> BuildRecentBrowserItems(IEnumerable<RecentArchiveItem> recents)
    {
        var items = new List<LocalBrowserItem>();
        string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        foreach (var r in recents)
        {
            if (!File.Exists(r.FullPath)) continue;
            var (primary, vols, warn) = FormatHelper.DiscoverVolumeSet(r.FullPath);
            string dir = Path.GetDirectoryName(primary) ?? "";
            string ext = Path.GetExtension(primary).TrimStart('.').ToUpperInvariant();
            string fmt = string.IsNullOrEmpty(ext) ? "ARC" : ext;
            if (r.FormatLabel.Contains("RAR", StringComparison.OrdinalIgnoreCase)) fmt = "RAR";
            else if (r.FormatLabel.Contains("ZIP", StringComparison.OrdinalIgnoreCase)) fmt = "ZIP";
            else if (r.FormatLabel.Contains("7Z", StringComparison.OrdinalIgnoreCase)) fmt = "7Z";

            items.Add(new LocalBrowserItem
            {
                PrimaryPath = primary,
                DisplayName = Path.GetFileName(primary),
                LocationHint = ShortenLocation(dir, userProfile),
                IsDirectory = false,
                IsArchive = true,
                FormatBadge = fmt,
                PartCount = Math.Max(1, vols.Count),
                SequenceWarning = warn,
                TotalSizeBytes = vols.Count > 0 ? vols.Sum(v => v.CompressedBytes) : r.CompressedBytes,
                ModifiedUtc = r.LastOpenedUtc
            });
        }
        return items;
    }

    public static Task<List<LocalBrowserItem>> EnumerateDirectoryAsync(string dirPath, bool archivesOnly, CancellationToken ct)
    {
        return Task.Run(() => EnumerateDirectoryInternal(dirPath, includeFolders: true, archivesOnly: archivesOnly, ct), ct);
    }

    /// <summary>
    /// Single-pass O(N) enumeration & multi-part volume folding (never re-scans the folder per file!).
    /// </summary>
    private static List<LocalBrowserItem> EnumerateDirectoryInternal(string dirPath, bool includeFolders, bool archivesOnly, CancellationToken ct)
    {
        var results = new List<LocalBrowserItem>();
        if (!Directory.Exists(dirPath)) return results;

        var di = new DirectoryInfo(dirPath);

        // 1. Subdirectories first
        if (includeFolders)
        {
            try
            {
                var dirs = new List<DirectoryInfo>();
                foreach (var sub in di.EnumerateDirectories())
                {
                    ct.ThrowIfCancellationRequested();
                    if (SkippedSystemFolders.Contains(sub.Name)) continue;
                    try
                    {
                        if ((sub.Attributes & (FileAttributes.System | FileAttributes.Hidden)) == (FileAttributes.System | FileAttributes.Hidden))
                            continue;
                    }
                    catch { continue; }
                    dirs.Add(sub);
                }
                dirs.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
                foreach (var sub in dirs)
                {
                    results.Add(new LocalBrowserItem
                    {
                        PrimaryPath = sub.FullName,
                        DisplayName = sub.Name,
                        IsDirectory = true,
                        IsArchive = false,
                        FormatBadge = "FOLDER",
                        ModifiedUtc = SafeMtime(sub)
                    });
                }
            }
            catch { }
        }

        // 2. Single-pass file collection & volume folding
        var allFiles = new List<FileInfo>();
        try
        {
            foreach (var f in di.EnumerateFiles())
            {
                ct.ThrowIfCancellationRequested();
                allFiles.Add(f);
            }
        }
        catch { return results; }

        var byFileName = new Dictionary<string, FileInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in allFiles) byFileName[f.Name] = f;

        var modernRarGroups = new Dictionary<string, List<(FileInfo File, long Num)>>(StringComparer.OrdinalIgnoreCase);
        var legacyRarGroups = new Dictionary<string, List<(FileInfo File, int Ord)>>(StringComparer.OrdinalIgnoreCase);
        var splitZipGroups = new Dictionary<string, List<(FileInfo File, long Num)>>(StringComparer.OrdinalIgnoreCase);
        var splitNumGroups = new Dictionary<string, List<(FileInfo File, long Num)>>(StringComparer.OrdinalIgnoreCase);
        var consumed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var f in allFiles)
        {
            var m1 = ModernRarRegex().Match(f.Name);
            if (m1.Success && long.TryParse(m1.Groups["num"].Value, out long n1))
            {
                string key = m1.Groups["base"].Value;
                if (!modernRarGroups.TryGetValue(key, out var g)) modernRarGroups[key] = g = new();
                g.Add((f, n1));
                consumed.Add(f.Name);
                continue;
            }

            var m2 = SplitZipRegex().Match(f.Name);
            if (m2.Success && long.TryParse(m2.Groups["num"].Value, out long n2))
            {
                string key = m2.Groups["base"].Value;
                if (byFileName.ContainsKey(key + ".zip"))
                {
                    if (!splitZipGroups.TryGetValue(key, out var g)) splitZipGroups[key] = g = new();
                    g.Add((f, n2));
                    consumed.Add(f.Name);
                    continue;
                }
            }

            var m3 = LegacyRarRegex().Match(f.Name);
            if (m3.Success && int.TryParse(m3.Groups["num"].Value, out int n3))
            {
                string key = m3.Groups["base"].Value;
                char letter = char.ToLowerInvariant(m3.Groups["letter"].Value[0]);
                int ord = (letter - 'r') * 100 + n3;
                if (!legacyRarGroups.TryGetValue(key, out var g)) legacyRarGroups[key] = g = new();
                g.Add((f, ord));
                consumed.Add(f.Name);
                continue;
            }

            var m4 = SplitNumericRegex().Match(f.Name);
            if (m4.Success && long.TryParse(m4.Groups["num"].Value, out long n4))
            {
                string key = m4.Groups["base"].Value;
                if (!splitNumGroups.TryGetValue(key, out var g)) splitNumGroups[key] = g = new();
                g.Add((f, n4));
                consumed.Add(f.Name);
            }
        }

        var fileItems = new List<LocalBrowserItem>();

        // Emit folded Modern RAR sets
        foreach (var (baseName, list) in modernRarGroups)
        {
            list.Sort((a, b) => a.Num.CompareTo(b.Num));
            string? gap = CheckSeq(list.Select(x => x.Num).ToList(), 1);
            fileItems.Add(new LocalBrowserItem
            {
                PrimaryPath = list[0].File.FullName,
                DisplayName = list[0].File.Name,
                IsArchive = true,
                FormatBadge = "RAR",
                PartCount = list.Count,
                SequenceWarning = gap,
                TotalSizeBytes = list.Sum(x => SafeLength(x.File)),
                ModifiedUtc = list.Max(x => SafeMtime(x.File))
            });
        }

        // Emit folded Legacy RAR sets (.rar + .r00..s99)
        foreach (var (baseName, list) in legacyRarGroups)
        {
            list.Sort((a, b) => a.Ord.CompareTo(b.Ord));
            bool hasMain = byFileName.TryGetValue(baseName + ".rar", out var mainFile);
            if (hasMain && mainFile != null) consumed.Add(mainFile.Name);
            string? gap = !hasMain ? "Missing .rar" : CheckSeq(list.Select(x => (long)x.Ord).ToList(), 0);
            long total = list.Sum(x => SafeLength(x.File)) + (mainFile != null ? SafeLength(mainFile) : 0);
            fileItems.Add(new LocalBrowserItem
            {
                PrimaryPath = mainFile?.FullName ?? list[0].File.FullName,
                DisplayName = mainFile?.Name ?? list[0].File.Name,
                IsArchive = true,
                FormatBadge = "RAR",
                PartCount = list.Count + (hasMain ? 1 : 0),
                SequenceWarning = gap,
                TotalSizeBytes = total,
                ModifiedUtc = list.Max(x => SafeMtime(x.File))
            });
        }

        // Emit folded Split ZIP sets (.zip + .z01..)
        foreach (var (baseName, list) in splitZipGroups)
        {
            list.Sort((a, b) => a.Num.CompareTo(b.Num));
            var mainZip = byFileName[baseName + ".zip"];
            consumed.Add(mainZip.Name);
            string? gap = CheckSeq(list.Select(x => x.Num).ToList(), 1);
            fileItems.Add(new LocalBrowserItem
            {
                PrimaryPath = mainZip.FullName,
                DisplayName = mainZip.Name,
                IsArchive = true,
                FormatBadge = "ZIP",
                PartCount = list.Count + 1,
                SequenceWarning = gap,
                TotalSizeBytes = list.Sum(x => SafeLength(x.File)) + SafeLength(mainZip),
                ModifiedUtc = SafeMtime(mainZip)
            });
        }

        // Emit folded Split Numeric sets (.7z.001, .iso.001, .001)
        foreach (var (baseName, list) in splitNumGroups)
        {
            list.Sort((a, b) => a.Num.CompareTo(b.Num));
            string? gap = CheckSeq(list.Select(x => x.Num).ToList(), 1);
            string fmt = baseName.EndsWith(".7z", StringComparison.OrdinalIgnoreCase) ? "7Z"
                : baseName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ? "ZIP"
                : baseName.EndsWith(".iso", StringComparison.OrdinalIgnoreCase) ? "ISO"
                : "SPLIT";
            fileItems.Add(new LocalBrowserItem
            {
                PrimaryPath = list[0].File.FullName,
                DisplayName = list[0].File.Name,
                IsArchive = true,
                FormatBadge = fmt,
                PartCount = list.Count,
                SequenceWarning = gap,
                TotalSizeBytes = list.Sum(x => SafeLength(x.File)),
                ModifiedUtc = list.Max(x => SafeMtime(x.File))
            });
        }

        // Emit remaining single files
        foreach (var f in allFiles)
        {
            if (consumed.Contains(f.Name)) continue;
            string ext = f.Extension;
            bool isArc = ArchiveSingleExts.Contains(ext);
            if (archivesOnly && !isArc) continue;

            string fmt = string.IsNullOrEmpty(ext) ? "FILE" : ext.TrimStart('.').ToUpperInvariant();
            fileItems.Add(new LocalBrowserItem
            {
                PrimaryPath = f.FullName,
                DisplayName = f.Name,
                IsArchive = isArc,
                FormatBadge = fmt,
                PartCount = 1,
                TotalSizeBytes = SafeLength(f),
                ModifiedUtc = SafeMtime(f)
            });
        }

        // Archives first, then alphabetically (or newest-first for archive-heavy folders)
        fileItems.Sort((a, b) =>
        {
            if (a.IsArchive != b.IsArchive) return a.IsArchive ? -1 : 1;
            return b.ModifiedUtc.CompareTo(a.ModifiedUtc);
        });

        results.AddRange(fileItems);
        return results;
    }

    private static string? CheckSeq(List<long> nums, long start)
    {
        if (nums.Count == 0) return null;
        if (nums[0] != start) return $"Starts at {nums[0]}";
        for (int i = 1; i < nums.Count; i++)
        {
            if (nums[i] > nums[i - 1] + 1) return "Missing part";
        }
        return null;
    }

    private static long SafeLength(FileInfo f) { try { return f.Length; } catch { return 0; } }
    private static DateTime SafeMtime(FileSystemInfo f) { try { return f.LastWriteTimeUtc; } catch { return DateTime.MinValue; } }

    private static string ShortenLocation(string dir, string userProfile)
    {
        if (dir.StartsWith(userProfile, StringComparison.OrdinalIgnoreCase))
            return dir[userProfile.Length..].TrimStart('\\');
        return dir;
    }
}
