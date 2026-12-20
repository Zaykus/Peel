using System.IO;
using System.Text.Json;

namespace Peel.Core;

public sealed class AppSettings
{
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    public string? CustomSevenZipPath { get; set; }
    public string? CustomRustyFilesPath { get; set; }
    public PreferredFileManager PreferredFileManager { get; set; } = PreferredFileManager.Auto;
    public ArchiveDoubleClickAction ArchiveDoubleClickAction { get; set; } = ArchiveDoubleClickAction.ExploreInside;
    public bool AutoTryPasswordVault { get; set; } = true;

    // Appearance & Theme Studio
    public string ThemeId { get; set; } = "fluent-dark";
    public string AccentId { get; set; } = "default";
    public string UiFontId { get; set; } = "calsans";
    public UiDensity UiDensity { get; set; } = UiDensity.Comfortable;
    public CornerStyle CornerStyle { get; set; } = CornerStyle.Rounded;
    public BorderContrast BorderContrast { get; set; } = BorderContrast.Standard;
    public int FontScalePercent { get; set; } = 100;

    // Auto-Updater
    public bool AutoCheckUpdates { get; set; } = true;
    public string? SkippedUpdateVersion { get; set; }
    public DateTime? LastUpdateCheckUtc { get; set; }
    public string DefaultOutputRoot { get; set; } = GetSensibleDefaultOutputRoot();
    public string? PreferredOverflowDrive { get; set; }
    public bool CreateSubfolder { get; set; } = true;
    public FileConflictMode ConflictMode { get; set; } = FileConflictMode.Overwrite;
    public PostCompletionAction PostAction { get; set; } = PostCompletionAction.None;
    public bool ConsoleVisible { get; set; }

    public double WindowWidth { get; set; } = 1220;
    public double WindowHeight { get; set; } = 810;
    public double? WindowLeft { get; set; }
    public double? WindowTop { get; set; }
    public bool WindowMaximized { get; set; }

    public List<RecentArchiveItem> RecentArchives { get; set; } = new();

    public static string GetSensibleDefaultOutputRoot()
    {
        string downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        if (Directory.Exists(downloads)) return downloads;
        return Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
    }

    public static string GetSettingsFilePath()
    {
        // Portable mode: if Peel.settings.json sits beside Peel.exe, use it
        try
        {
            string? exeDir = Path.GetDirectoryName(Environment.ProcessPath);
            if (!string.IsNullOrWhiteSpace(exeDir))
            {
                string portable = Path.Combine(exeDir, "Peel.settings.json");
                if (File.Exists(portable)) return portable;
            }
        }
        catch { }

        string appDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Peel");
        Directory.CreateDirectory(appDir);
        return Path.Combine(appDir, "settings.json");
    }

    public static AppSettings Load(string? pathOverride = null)
    {
        string path = pathOverride ?? GetSettingsFilePath();
        try
        {
            if (File.Exists(path))
            {
                string json = File.ReadAllText(path);
                var loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOpts);
                if (loaded != null)
                {
                    if (string.IsNullOrWhiteSpace(loaded.DefaultOutputRoot))
                        loaded.DefaultOutputRoot = GetSensibleDefaultOutputRoot();
                    loaded.RecentArchives ??= new();
                    return loaded;
                }
            }
        }
        catch { }
        return new AppSettings();
    }

    public void Save(string? pathOverride = null)
    {
        string path = pathOverride ?? GetSettingsFilePath();
        try
        {
            string? dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string tmp = path + $".{Environment.ProcessId}.tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, JsonOpts));
            File.Move(tmp, path, overwrite: true);
        }
        catch { }
    }

    public void RecordRecentArchive(ArchiveInfo info)
    {
        RecentArchives.RemoveAll(r => r.FullPath.Equals(info.PrimaryPath, StringComparison.OrdinalIgnoreCase));
        RecentArchives.Insert(0, new RecentArchiveItem
        {
            FullPath = info.PrimaryPath,
            CompressedBytes = info.TotalCompressedBytes,
            FormatLabel = info.FormatLabel.ToUpperInvariant(),
            LastOpenedUtc = DateTime.UtcNow
        });
        if (RecentArchives.Count > 6)
            RecentArchives.RemoveRange(6, RecentArchives.Count - 6);
    }
}
