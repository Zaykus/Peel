using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Peel.Core;

public static class ContextMenuManager
{
    private const string MenuKeyName = "Peel";

    public static readonly string[] CoreArchiveExtensions =
    {
        ".rar", ".r00", ".zip", ".z01", ".7z", ".tar", ".gz", ".tgz", ".bz2", ".xz", ".cab", ".wim"
    };

    public static readonly string[] OptionalExtensions = { ".iso", ".001" };

    public static IEnumerable<string> AllExtensions => CoreArchiveExtensions.Concat(OptionalExtensions);

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(uint wEventId, uint uFlags, IntPtr dwItem1, IntPtr dwItem2);
    private const uint SHCNE_ASSOCCHANGED = 0x08000000;
    private const uint SHCNF_IDLIST = 0x0000;

    public static string GetCurrentExePath()
    {
        string? procPath = Environment.ProcessPath;
        if (!string.IsNullOrWhiteSpace(procPath) && File.Exists(procPath))
            return procPath;
        return Process.GetCurrentProcess().MainModule?.FileName ?? "";
    }

    public static (bool IsInstalled, int InstalledCount, string? RegisteredExePath) GetStatus()
    {
        int count = 0;
        string? firstExe = null;
        foreach (string ext in AllExtensions)
        {
            try
            {
                string probePath = $@"Software\Classes\SystemFileAssociations\{ext}\shell\{MenuKeyName}\shell\01_Open\command";
                using var key = Registry.CurrentUser.OpenSubKey(probePath, false);
                string? cmd = key?.GetValue(null) as string;
                if (!string.IsNullOrWhiteSpace(cmd))
                {
                    count++;
                    firstExe ??= ExtractExeFromCommand(cmd);
                }
            }
            catch { }
        }
        return (count > 0, count, firstExe);
    }

    public static void Install(string? exePathOverride = null, bool includeOptionalIsoAnd001 = false)
    {
        string exe = string.IsNullOrWhiteSpace(exePathOverride) ? GetCurrentExePath() : Path.GetFullPath(exePathOverride);
        if (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe))
            throw new FileNotFoundException("Cannot locate Peel executable for context menu registration.");

        // Clean any old registrations first so toggled optional extensions don't remain stale
        Uninstall(notifyShell: false);

        var targets = includeOptionalIsoAnd001 ? AllExtensions : CoreArchiveExtensions;
        foreach (string ext in targets)
        {
            string basePath = $@"Software\Classes\SystemFileAssociations\{ext}\shell\{MenuKeyName}";
            using var rootKey = Registry.CurrentUser.CreateSubKey(basePath)
                ?? throw new InvalidOperationException($"Failed to create registry key HKCU\\{basePath}");

            rootKey.SetValue("MUIVerb", "Peel");
            rootKey.SetValue("Icon", $"\"{exe}\",0");
            rootKey.SetValue("SubCommands", "");

            CreateSubCommand(basePath, "01_Open", "Open in Peel (Space Planner)", $"\"{exe}\" \"%1\"", exe);
            CreateSubCommand(basePath, "02_SmartExtract", "Smart Extract Here", $"\"{exe}\" --smart-extract \"%1\"", exe);

            // Only expose destructive Peel & Delete Parts on archive formats (never on disc images .iso!)
            if (!ext.Equals(".iso", StringComparison.OrdinalIgnoreCase))
                CreateSubCommand(basePath, "03_StreamDelete", "Peel && Delete Parts...", $"\"{exe}\" --stream-delete \"%1\"", exe);

            CreateSubCommand(basePath, "04_Verify", "Verify Integrity (CRC)", $"\"{exe}\" --verify \"%1\"", exe);
            CreateSubCommand(basePath, "05_Browse", "Explore Archive Contents", $"\"{exe}\" --browse \"%1\"", exe);
        }

        // Also register "Compress with Peel..." on folders (works in Windows Explorer & RustyFiles!)
        RegisterCompressVerb(@"Software\Classes\Directory\shell\PeelCompress", exe);

        NotifyShellChanged();
    }

    public static void Uninstall(bool notifyShell = true)
    {
        foreach (string ext in AllExtensions)
        {
            string basePath = $@"Software\Classes\SystemFileAssociations\{ext}\shell\{MenuKeyName}";
            try { Registry.CurrentUser.DeleteSubKeyTree(basePath, throwOnMissingSubKey: false); } catch { }
        }
        try { Registry.CurrentUser.DeleteSubKeyTree(@"Software\Classes\Directory\shell\PeelCompress", throwOnMissingSubKey: false); } catch { }
        if (notifyShell) NotifyShellChanged();
    }

    private static void RegisterCompressVerb(string regPath, string exe)
    {
        try
        {
            using var k = Registry.CurrentUser.CreateSubKey(regPath);
            if (k == null) return;
            k.SetValue(null, "Compress with Peel...");
            k.SetValue("Icon", $"\"{exe}\",0");
            using var cmd = k.CreateSubKey("command");
            cmd?.SetValue(null, $"\"{exe}\" --compress \"%1\"");
        }
        catch { }
    }

    private static void NotifyShellChanged()
    {
        try { SHChangeNotify(SHCNE_ASSOCCHANGED, SHCNF_IDLIST, IntPtr.Zero, IntPtr.Zero); } catch { }
    }

    private static void CreateSubCommand(string parentPath, string subName, string label, string command, string exeIcon)
    {
        using var subKey = Registry.CurrentUser.CreateSubKey($@"{parentPath}\shell\{subName}")!;
        subKey.SetValue("MUIVerb", label);
        subKey.SetValue("Icon", $"\"{exeIcon}\",0");
        using var cmdKey = subKey.CreateSubKey("command")!;
        cmdKey.SetValue(null, command);
    }

    private static string? ExtractExeFromCommand(string cmd)
    {
        cmd = cmd.Trim();
        if (cmd.StartsWith('"'))
        {
            int end = cmd.IndexOf('"', 1);
            if (end > 1) return cmd[1..end];
        }
        int sp = cmd.IndexOf(' ');
        return sp > 0 ? cmd[..sp] : cmd;
    }
}
