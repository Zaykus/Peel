using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace Peel.Core;

public enum PreferredFileManager
{
    Auto = 0,          // Uses RustyFiles when installed, otherwise Windows Explorer
    RustyFiles = 1,
    WindowsExplorer = 2
}

public enum ArchiveDoubleClickAction
{
    ExploreInside = 0, // Opens archive like a virtual folder directly inside Browse PC
    OpenPlanner = 1    // Opens archive directly in Extract & Space Planner
}

/// <summary>
/// Optional companion integration with RustyFiles (MIT-licensed open-source file manager: github.com/gelenmedya/rustyfiles)
/// and Windows Explorer. Auto-detects RustyFiles & DirectLook without hard dependencies.
/// </summary>
public static class FileManagerIntegration
{
    public static string? CustomRustyFilesPath { get; set; }

    public static string? FindRustyFilesExe()
    {
        if (!string.IsNullOrWhiteSpace(CustomRustyFilesPath) && File.Exists(CustomRustyFilesPath))
            return CustomRustyFilesPath;

        string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string[] candidates =
        {
            Path.Combine(localApp, "RustyFiles", "current", "rustyfiles.exe"),
            Path.Combine(localApp, "RustyFiles", "rustyfiles.exe"),
            Path.Combine(localApp, "Programs", "RustyFiles", "rustyfiles.exe"),
            @"C:\Program Files\RustyFiles\rustyfiles.exe",
            @"C:\Program Files (x86)\RustyFiles\rustyfiles.exe"
        };

        foreach (string c in candidates)
            if (File.Exists(c)) return c;

        return null;
    }

    public static string? FindDirectLookExe()
    {
        string? rf = FindRustyFilesExe();
        if (rf != null)
        {
            string dir = Path.GetDirectoryName(rf) ?? "";
            string dl1 = Path.Combine(dir, "directlook.exe");
            if (File.Exists(dl1)) return dl1;
            string dl2 = Path.Combine(dir, "current", "directlook.exe");
            if (File.Exists(dl2)) return dl2;
        }
        return null;
    }

    public static bool ShouldUseRustyFiles(PreferredFileManager pref) => pref switch
    {
        PreferredFileManager.WindowsExplorer => false,
        PreferredFileManager.RustyFiles => FindRustyFilesExe() != null,
        _ => FindRustyFilesExe() != null
    };

    public static string ActiveFileManagerLabel(PreferredFileManager pref) =>
        ShouldUseRustyFiles(pref) ? "RustyFiles" : "Windows Explorer";

    public static void OpenFolder(string folderPath, PreferredFileManager pref)
    {
        if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath)) return;

        if (ShouldUseRustyFiles(pref))
        {
            string? rf = FindRustyFilesExe();
            if (rf != null)
            {
                try
                {
                    var psi = new ProcessStartInfo(rf) { UseShellExecute = true };
                    psi.ArgumentList.Add(Path.GetFullPath(folderPath));
                    Process.Start(psi);
                    return;
                }
                catch { }
            }
        }

        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{Path.GetFullPath(folderPath)}\"") { UseShellExecute = true });
    }

    public static void RevealItem(string path, PreferredFileManager pref)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        if (Directory.Exists(path))
        {
            OpenFolder(path, pref);
            return;
        }
        if (!File.Exists(path)) return;

        if (ShouldUseRustyFiles(pref))
        {
            string? parent = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(parent) && Directory.Exists(parent))
            {
                OpenFolder(parent, pref);
                return;
            }
        }

        Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{Path.GetFullPath(path)}\"") { UseShellExecute = true });
    }

    public static bool TryOpenWithDirectLook(string filePath)
    {
        string? dl = FindDirectLookExe();
        if (dl == null || !File.Exists(filePath)) return false;
        try
        {
            var psi = new ProcessStartInfo(dl) { UseShellExecute = true };
            psi.ArgumentList.Add(Path.GetFullPath(filePath));
            Process.Start(psi);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Safely reads recent folders from RustyFiles' folder_history.json (read-only, fault-tolerant)
    /// so users can jump to their recent RustyFiles locations right inside Peel's Browse PC.
    /// </summary>
    public static List<string> ReadRustyFilesRecentFolders(int maxCount = 6)
    {
        var result = new List<string>();
        try
        {
            string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string histFile = Path.Combine(localApp, "RustyFiles", "folder_history.json");
            if (!File.Exists(histFile)) return result;

            using var doc = JsonDocument.Parse(File.ReadAllText(histFile));
            void Collect(JsonElement el)
            {
                if (result.Count >= maxCount) return;
                if (el.ValueKind == JsonValueKind.String)
                {
                    string? s = el.GetString();
                    if (!string.IsNullOrWhiteSpace(s) && s.Length >= 3 && s[1] == ':' && Directory.Exists(s)
                        && !result.Contains(s, StringComparer.OrdinalIgnoreCase))
                    {
                        result.Add(s);
                    }
                }
                else if (el.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in el.EnumerateArray()) Collect(item);
                }
                else if (el.ValueKind == JsonValueKind.Object)
                {
                    if (el.TryGetProperty("path", out var p)) Collect(p);
                    else
                    {
                        foreach (var prop in el.EnumerateObject())
                        {
                            if (prop.Name.Length >= 3 && prop.Name[1] == ':' && Directory.Exists(prop.Name)
                                && !result.Contains(prop.Name, StringComparer.OrdinalIgnoreCase))
                                result.Add(prop.Name);
                            Collect(prop.Value);
                        }
                    }
                }
            }
            Collect(doc.RootElement);
        }
        catch { }
        return result;
    }
}
