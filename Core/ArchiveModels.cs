using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;

namespace Peel.Core;

public enum ArchiveEngineType
{
    Rar,
    SevenZip,
    NativeZip
}

public enum SpaceVerdict
{
    FitsNormally,
    NeedsStreamDelete,
    NeedsOverflowStaging,
    InsufficientSpace
}

public enum FileConflictMode
{
    Overwrite,
    Skip,
    AutoRename
}

public enum PostCompletionAction
{
    None,
    OpenOutputFolder,
    SleepPc
}

public enum VolumeRuntimeState
{
    Pending,
    Staged,
    Active,
    Deleted,
    Kept,
    Failed
}

public sealed class VolumeInfo : INotifyPropertyChanged
{
    private VolumeRuntimeState _runtimeState = VolumeRuntimeState.Pending;
    private string _runtimeNote = "";

    public int Index { get; init; }
    public string FullPath { get; init; } = "";
    public string FileName => Path.GetFileName(FullPath);
    public long CompressedBytes { get; init; }
    public long? MeasuredUncompressedBytes { get; set; }
    public string DriveRoot => (Path.GetPathRoot(FullPath) ?? "").ToUpperInvariant();

    public VolumeRuntimeState RuntimeState
    {
        get => _runtimeState;
        set
        {
            if (_runtimeState != value)
            {
                _runtimeState = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(StateLabel));
            }
        }
    }

    public string RuntimeNote
    {
        get => _runtimeNote;
        set
        {
            if (_runtimeNote != value)
            {
                _runtimeNote = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(StateLabel));
            }
        }
    }

    public string SizeText => FormatHelper.FormatBytes(CompressedBytes);

    public string StateLabel => RuntimeState switch
    {
        VolumeRuntimeState.Pending => string.IsNullOrEmpty(RuntimeNote) ? "Queued" : RuntimeNote,
        VolumeRuntimeState.Staged => string.IsNullOrEmpty(RuntimeNote) ? "Staged" : RuntimeNote,
        VolumeRuntimeState.Active => string.IsNullOrEmpty(RuntimeNote) ? "Peeling..." : RuntimeNote,
        VolumeRuntimeState.Deleted => $"Peeled (+{FormatHelper.FormatBytes(CompressedBytes)})",
        VolumeRuntimeState.Kept => "Done (kept)",
        VolumeRuntimeState.Failed => "Failed",
        _ => ""
    };

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public sealed class ArchiveEntry : INotifyPropertyChanged
{
    private bool _isSelected = true;

    public string RelativePath { get; init; } = "";
    public bool IsDirectory { get; init; }
    public long UncompressedSize { get; init; }
    public bool HasUnknownSize { get; init; }
    public long PackedSize { get; init; }
    public DateTime? ModifiedUtc { get; init; }
    public uint Crc32 { get; init; }
    public bool IsEncrypted { get; init; }
    public uint RedirType { get; init; }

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

    public void SetSelectedSilent(bool value)
    {
        _isSelected = value;
        OnPropertyChanged(nameof(IsSelected));
    }

    public string SizeDisplay => IsDirectory ? "—" : (HasUnknownSize ? "?" : FormatHelper.FormatBytes(UncompressedSize));
    public string PackedDisplay => IsDirectory ? "" : (PackedSize > 0 ? FormatHelper.FormatBytes(PackedSize) : "—");
    public string ModifiedDisplay => ModifiedUtc?.ToLocalTime().ToString("yyyy-MM-dd HH:mm") ?? "";
    public string CrcDisplay => IsDirectory || Crc32 == 0 ? "" : Crc32.ToString("X8");
    public string LockDisplay => IsEncrypted ? "Locked" : "";
    public string DirectoryPrefix
    {
        get
        {
            string norm = RelativePath.Replace('/', '\\');
            int idx = norm.LastIndexOf('\\');
            return idx >= 0 ? norm[..(idx + 1)] : "";
        }
    }
    public string FileNameOnly
    {
        get
        {
            string norm = RelativePath.Replace('/', '\\');
            int idx = norm.LastIndexOf('\\');
            return idx >= 0 ? norm[(idx + 1)..] : norm;
        }
    }
    public string TypeDisplay => IsDirectory
        ? "DIR"
        : (Path.GetExtension(RelativePath).TrimStart('.').ToUpperInvariant() is { Length: > 0 } ext ? ext : "FILE");

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public sealed class ArchiveInfo
{
    public string PrimaryPath { get; init; } = "";
    public ArchiveEngineType Engine { get; init; }
    public string FormatLabel { get; init; } = "";
    public bool IsMultiVolume => Volumes.Count > 1;
    public bool IsSolid { get; init; }
    public bool IsEncrypted { get; init; }
    public bool HasUnknownUncompressedSize { get; init; }
    public string? SequenceWarning { get; init; }
    public List<VolumeInfo> Volumes { get; init; } = new();
    public List<ArchiveEntry> Entries { get; init; } = new();

    public long TotalCompressedBytes => Volumes.Sum(v => v.CompressedBytes);
    public long TotalUncompressedBytes => Entries.Where(e => !e.IsDirectory).Sum(e => e.UncompressedSize);
    public int FileCount => Entries.Count(e => !e.IsDirectory);
    public int FolderCount => Entries.Count(e => e.IsDirectory);
    public ArchiveEntry? LargestFile => Entries.Where(e => !e.IsDirectory).OrderByDescending(e => e.UncompressedSize).FirstOrDefault();
    public string SuggestedFolderName => FormatHelper.GetSuggestedSubfolderName(PrimaryPath);
}

public sealed class DriveSpaceItem : INotifyPropertyChanged
{
    private long _totalBytes;
    private long _freeBytes;

    public string DriveRoot { get; init; } = "";
    public string Label { get; init; } = "";
    public string FileSystem { get; init; } = "NTFS";
    public long ClusterSize { get; init; } = 4096;

    public long TotalBytes
    {
        get => _totalBytes;
        set { _totalBytes = value; NotifyAll(); }
    }

    public long FreeBytes
    {
        get => _freeBytes;
        set { _freeBytes = value; NotifyAll(); }
    }

    public long UsedBytes => Math.Max(0, TotalBytes - FreeBytes);
    public double UsedPercent => TotalBytes > 0 ? Math.Clamp((double)UsedBytes / TotalBytes * 100.0, 0.0, 100.0) : 0.0;
    public string FullnessLevel => UsedPercent >= 92.0 ? "Critical" : (UsedPercent >= 80.0 ? "Warning" : "Normal");
    public string FreeOfTotalText => $"{FormatHelper.FormatBytes(FreeBytes)} / {FormatHelper.FormatBytes(TotalBytes)}";
    public string FreeBytesText => $"{FormatHelper.FormatBytes(FreeBytes)} free";
    public string DriveToolTip => $"{DriveRoot} ({FileSystem}) — {FreeOfTotalText} free · Click to browse";

    public event PropertyChangedEventHandler? PropertyChanged;
    private void NotifyAll()
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(TotalBytes)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(FreeBytes)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(UsedBytes)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(UsedPercent)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(FullnessLevel)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(FreeOfTotalText)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(FreeBytesText)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DriveToolTip)));
    }
}

public sealed class SpaceTimelinePoint
{
    public string Label { get; init; } = "";
    public long FreeBytes { get; init; }
    public double BarHeightFraction { get; init; }
    public bool IsLowest { get; init; }
    public bool IsBelowSafety { get; init; }
    public string FreeLabel => FormatHelper.FormatBytes(FreeBytes);
}

public sealed class SpacePlan
{
    public string DestinationDrive { get; init; } = "";
    public string SourceDrive { get; init; } = "";
    public bool SameDrive { get; init; }
    public long DestFreeNow { get; init; }
    public long TotalCompressedBytes { get; init; }
    public long TotalUncompressedBytes { get; init; }
    public long EstimatedDiskBytes { get; init; }
    public long SafetyMarginBytes { get; init; }

    public long FinalFreeIfKept { get; init; }
    public long FinalFreeIfDeleted { get; init; }
    public long MinFreeDuringStreamDelete { get; init; }

    public string? RecommendedOverflowDrive { get; init; }
    public List<VolumeInfo> VolumesToStage { get; init; } = new();
    public long MinFreeWithOverflowOnDest { get; init; }
    public long MinFreeWithOverflowOnStage { get; init; }

    public List<SpaceTimelinePoint> TimelinePoints { get; init; } = new();
    public SpaceVerdict Verdict { get; init; }
    public string Headline { get; init; } = "";
    public string Details { get; init; } = "";
    public bool UsesMeasuredVolumeSizes { get; init; }
    public bool HasUnknownUncompressedSize { get; init; }
}

public sealed class ExtractionOptions
{
    public string DestinationFolder { get; init; } = "";
    public bool VerifyBeforeDelete { get; init; } = true;
    public bool DeletePartsWhileExtracting { get; init; } = false;
    public bool UseOverflowStagingIfNeeded { get; init; } = true;
    public string? ExplicitOverflowDrive { get; init; }
    public string? Password { get; init; }
    public bool AutoSubfolder { get; init; } = true;
    public FileConflictMode ConflictMode { get; init; } = FileConflictMode.Overwrite;
    /// <summary>Optional test hook to override staging parent directory.</summary>
    public string? StagingParentOverride { get; init; }
}

public sealed class ExtractionSummary
{
    public string ArchiveName { get; init; } = "";
    public string DestinationFolder { get; init; } = "";
    public int FilesExtracted { get; init; }
    public int FoldersCreated { get; init; }
    public long BytesWritten { get; init; }
    public long SpaceReclaimedBytes { get; init; }
    public int VolumesDeleted { get; init; }
    public TimeSpan Elapsed { get; init; }
    public double AvgSpeedBytesPerSec => Elapsed.TotalSeconds > 0.001 ? BytesWritten / Elapsed.TotalSeconds : 0;
}

public sealed class ProgressSnapshot
{
    public int StepIndex { get; init; } // 0=Verify, 1=Stage, 2=Extract, 3=Done
    public string Phase { get; init; } = "";
    public double Percent { get; init; }
    public long BytesProcessed { get; init; }
    public long TotalBytes { get; init; }
    public long SpaceReclaimedBytes { get; init; }
    public double SpeedBytesPerSec { get; init; }
    public TimeSpan? Eta { get; init; }
    public string CurrentItem { get; init; } = "";
    public string CurrentVolume { get; init; } = "";
    public string? LogLine { get; init; }
}

public enum QueueItemStatus
{
    Pending,
    Running,
    Completed,
    Failed,
    Cancelled
}

public sealed class QueueItem : INotifyPropertyChanged
{
    private QueueItemStatus _status = QueueItemStatus.Pending;
    private double _progressPercent;
    private string _statusMessage = "Waiting";
    private string _destinationFolder = "";
    private bool _deleteAfterOrDuring;
    private bool _verifyFirst = true;

    public string PrimaryPath { get; init; } = "";
    public string FileName => Path.GetFileName(PrimaryPath);
    public ArchiveEngineType Engine { get; init; }
    public int VolumeCount { get; init; } = 1;
    public long CompressedBytes { get; init; }
    public long UncompressedBytes { get; init; }

    public string DestinationFolder
    {
        get => _destinationFolder;
        set { _destinationFolder = value; OnPropertyChanged(); }
    }

    public bool DeleteAfterOrDuring
    {
        get => _deleteAfterOrDuring;
        set { _deleteAfterOrDuring = value; OnPropertyChanged(); OnPropertyChanged(nameof(ModeDisplay)); }
    }

    public bool VerifyFirst
    {
        get => _verifyFirst;
        set { _verifyFirst = value; OnPropertyChanged(); }
    }

    public QueueItemStatus Status
    {
        get => _status;
        set { _status = value; OnPropertyChanged(); OnPropertyChanged(nameof(StatusDisplay)); }
    }

    public double ProgressPercent
    {
        get => _progressPercent;
        set { _progressPercent = value; OnPropertyChanged(); OnPropertyChanged(nameof(StatusDisplay)); }
    }

    public string StatusMessage
    {
        get => _statusMessage;
        set { _statusMessage = value; OnPropertyChanged(); OnPropertyChanged(nameof(StatusDisplay)); }
    }

    public string TypeDisplay => Engine switch
    {
        ArchiveEngineType.Rar => VolumeCount > 1 ? $"RAR ({VolumeCount} parts)" : "RAR",
        ArchiveEngineType.NativeZip => "ZIP (Built-in)",
        _ => VolumeCount > 1 ? $"Split ({VolumeCount} parts)" : Path.GetExtension(PrimaryPath).TrimStart('.').ToUpperInvariant()
    };

    public string ModeDisplay => !DeleteAfterOrDuring
        ? "Extract (Keep)"
        : (Engine == ArchiveEngineType.Rar && VolumeCount > 1 ? "Peel & Delete Parts" : "Extract & Delete");

    public string SizeDisplay => UncompressedBytes > 0
        ? $"{FormatHelper.FormatBytes(CompressedBytes)} → {FormatHelper.FormatBytes(UncompressedBytes)}"
        : FormatHelper.FormatBytes(CompressedBytes);

    public string StatusDisplay => Status == QueueItemStatus.Running
        ? $"{StatusMessage} ({ProgressPercent:0.0}%)"
        : StatusMessage;

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public sealed class RecentArchiveItem
{
    public string FullPath { get; set; } = "";
    public string FileName => Path.GetFileName(FullPath);
    public string DirectoryName => Path.GetDirectoryName(FullPath) ?? "";
    public long CompressedBytes { get; set; }
    public string FormatLabel { get; set; } = "";
    public DateTime LastOpenedUtc { get; set; } = DateTime.UtcNow;
    public string MetaText => $"{FormatLabel.ToUpperInvariant()} · {FormatHelper.FormatBytes(CompressedBytes)}";
}
