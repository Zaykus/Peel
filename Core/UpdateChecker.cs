using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Peel.Core;

public enum PeelInstallMode
{
    Installer,
    PortableStandalone,
    PortableSlim
}

public sealed class UpdateAssetInfo
{
    public string Name { get; init; } = "";
    public string DownloadUrl { get; init; } = "";
    public long SizeBytes { get; init; }
}

public sealed class UpdateReleaseInfo
{
    public string TagName { get; init; } = "";
    public string VersionText { get; init; } = "";
    public string Title { get; init; } = "";
    public string ReleaseNotes { get; init; } = "";
    public string HtmlUrl { get; init; } = "";
    public DateTimeOffset PublishedAt { get; init; }
    public bool IsPrerelease { get; init; }
    public List<UpdateAssetInfo> Assets { get; init; } = new();

    public UpdateAssetInfo? RecommendedAsset { get; set; }
    public UpdateAssetInfo? ChecksumManifestAsset { get; set; }
}

public sealed class UpdateCheckResult
{
    public bool IsUpdateAvailable { get; init; }
    public string CurrentVersion { get; init; } = "";
    public UpdateReleaseInfo? LatestRelease { get; init; }
    public PeelInstallMode InstallMode { get; init; }
    public string? ErrorMessage { get; init; }
}

/// <summary>
/// Detects new Peel releases from GitHub Releases, selects the matching binary (Setup Installer,
/// Portable Standalone, or Portable Slim), verifies SHA-256 against SHA256SUMS.txt, and applies updates safely.
/// </summary>
public static partial class UpdateChecker
{
    public const string RepoOwner = "Zaykus";
    public const string RepoName = "Peel";
    public const string LatestReleaseApiUrl = $"https://api.github.com/repos/{RepoOwner}/{RepoName}/releases/latest";
    public const string ReleasesPageUrl = $"https://github.com/{RepoOwner}/{RepoName}/releases";

    private static readonly HttpClient Http = CreateHttpClient();

    [GeneratedRegex(@"^v?(?<maj>\d+)\.(?<min>\d+)(?:\.(?<pat>\d+))?(?:-(?<pre>[0-9A-Za-z\.\-]+))?$")]
    private static partial Regex SemVerRegex();

    private static HttpClient CreateHttpClient()
    {
        var handler = new HttpClientHandler
        {
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
        };
        var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(25) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd($"Peel/{GetCurrentVersionString()}");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }

    public static string GetCurrentVersionString()
    {
        var asm = Assembly.GetExecutingAssembly();
        var infoVer = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(infoVer))
        {
            int plus = infoVer.IndexOf('+');
            string clean = plus > 0 ? infoVer[..plus] : infoVer;
            if (TryParseSemVer(clean, out _, out _, out _, out _))
                return clean.TrimStart('v', 'V');
        }
        return asm.GetName().Version?.ToString(3) ?? "2.4.0";
    }

    public static PeelInstallMode DetectInstallMode(string? exePathOverride = null)
    {
        try
        {
            string exe = string.IsNullOrWhiteSpace(exePathOverride) ? ContextMenuManager.GetCurrentExePath() : exePathOverride;
            if (!string.IsNullOrWhiteSpace(exe) && File.Exists(exe))
            {
                string? dir = Path.GetDirectoryName(exe);
                if (!string.IsNullOrEmpty(dir) && File.Exists(Path.Combine(dir, "unins000.exe")))
                    return PeelInstallMode.Installer;

                long len = new FileInfo(exe).Length;
                return len >= 20L * 1024 * 1024
                    ? PeelInstallMode.PortableStandalone
                    : PeelInstallMode.PortableSlim;
            }
        }
        catch { }
        return PeelInstallMode.PortableSlim;
    }

    public static string FormatInstallMode(PeelInstallMode mode) => mode switch
    {
        PeelInstallMode.Installer => "Installed via Windows Setup",
        PeelInstallMode.PortableStandalone => "Portable Standalone (Self-Contained)",
        _ => "Portable Slim (.NET 8 Runtime)"
    };

    public static bool TryParseSemVer(string? input, out int major, out int minor, out int patch, out string prerelease)
    {
        major = minor = patch = 0;
        prerelease = "";
        if (string.IsNullOrWhiteSpace(input)) return false;

        var m = SemVerRegex().Match(input.Trim());
        if (!m.Success) return false;

        major = int.Parse(m.Groups["maj"].Value);
        minor = int.Parse(m.Groups["min"].Value);
        patch = m.Groups["pat"].Success ? int.Parse(m.Groups["pat"].Value) : 0;
        prerelease = m.Groups["pre"].Success ? m.Groups["pre"].Value : "";
        return true;
    }

    /// <summary>
    /// Returns > 0 if candidate is strictly newer than current, 0 if equal, < 0 if older.
    /// Stable releases rank higher than pre-releases of the same version (2.4.0 > 2.4.0-rc1).
    /// </summary>
    public static int CompareVersions(string candidate, string current)
    {
        if (!TryParseSemVer(candidate, out int cMaj, out int cMin, out int cPat, out string cPre)) return 0;
        if (!TryParseSemVer(current, out int curMaj, out int curMin, out int curPat, out string curPre)) return 0;

        int cmp = cMaj.CompareTo(curMaj);
        if (cmp != 0) return cmp;
        cmp = cMin.CompareTo(curMin);
        if (cmp != 0) return cmp;
        cmp = cPat.CompareTo(curPat);
        if (cmp != 0) return cmp;

        bool cHasPre = !string.IsNullOrEmpty(cPre);
        bool curHasPre = !string.IsNullOrEmpty(curPre);
        if (!cHasPre && curHasPre) return 1;
        if (cHasPre && !curHasPre) return -1;
        return string.Compare(cPre, curPre, StringComparison.OrdinalIgnoreCase);
    }

    public static UpdateReleaseInfo ParseGitHubReleaseJson(string json, PeelInstallMode installMode)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        string tag = root.TryGetProperty("tag_name", out var t) ? (t.GetString() ?? "") : "";
        string name = root.TryGetProperty("name", out var n) ? (n.GetString() ?? tag) : tag;
        string body = root.TryGetProperty("body", out var b) ? (b.GetString() ?? "") : "";
        string htmlUrl = root.TryGetProperty("html_url", out var u) ? (u.GetString() ?? ReleasesPageUrl) : ReleasesPageUrl;
        bool pre = root.TryGetProperty("prerelease", out var pr) && pr.GetBoolean();
        DateTimeOffset published = root.TryGetProperty("published_at", out var pub) && pub.TryGetDateTimeOffset(out var dt)
            ? dt
            : DateTimeOffset.UtcNow;

        var assets = new List<UpdateAssetInfo>();
        if (root.TryGetProperty("assets", out var arr) && arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in arr.EnumerateArray())
            {
                string aName = item.TryGetProperty("name", out var an) ? (an.GetString() ?? "") : "";
                string aUrl = item.TryGetProperty("browser_download_url", out var au) ? (au.GetString() ?? "") : "";
                long aSize = item.TryGetProperty("size", out var asz) && asz.TryGetInt64(out long sv) ? sv : 0;
                if (!string.IsNullOrEmpty(aName) && !string.IsNullOrEmpty(aUrl))
                    assets.Add(new UpdateAssetInfo { Name = aName, DownloadUrl = aUrl, SizeBytes = aSize });
            }
        }

        var release = new UpdateReleaseInfo
        {
            TagName = tag,
            VersionText = tag.TrimStart('v', 'V'),
            Title = string.IsNullOrWhiteSpace(name) ? $"Peel {tag}" : name,
            ReleaseNotes = body,
            HtmlUrl = htmlUrl,
            PublishedAt = published,
            IsPrerelease = pre,
            Assets = assets
        };

        release.RecommendedAsset = SelectAssetForMode(assets, installMode);
        release.ChecksumManifestAsset = assets.FirstOrDefault(a =>
            a.Name.Equals("SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase));
        return release;
    }

    public static UpdateAssetInfo? SelectAssetForMode(List<UpdateAssetInfo> assets, PeelInstallMode mode)
    {
        UpdateAssetInfo? Find(Func<UpdateAssetInfo, bool> pred) => assets.FirstOrDefault(pred);

        var setup = Find(a => a.Name.Contains("Setup", StringComparison.OrdinalIgnoreCase) && a.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase));
        var standalone = Find(a => a.Name.Contains("standalone", StringComparison.OrdinalIgnoreCase) && a.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase));
        var slim = Find(a => a.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            && !a.Name.Contains("Setup", StringComparison.OrdinalIgnoreCase)
            && !a.Name.Contains("standalone", StringComparison.OrdinalIgnoreCase));

        return mode switch
        {
            PeelInstallMode.Installer => setup ?? standalone ?? slim,
            PeelInstallMode.PortableStandalone => standalone ?? setup ?? slim,
            _ => slim ?? standalone ?? setup
        };
    }

    public static async Task<UpdateCheckResult> CheckForUpdateAsync(CancellationToken ct, string? currentVersionOverride = null)
    {
        string currentVer = currentVersionOverride ?? GetCurrentVersionString();
        var mode = DetectInstallMode();

        try
        {
            using var resp = await Http.GetAsync(LatestReleaseApiUrl, ct).ConfigureAwait(false);
            if (resp.StatusCode == HttpStatusCode.NotFound)
            {
                return new UpdateCheckResult
                {
                    CurrentVersion = currentVer,
                    InstallMode = mode,
                    ErrorMessage = "No public GitHub Release found yet (if the repository is private, public update checks require making releases public)."
                };
            }
            if (resp.StatusCode == HttpStatusCode.Forbidden || (int)resp.StatusCode == 429)
            {
                return new UpdateCheckResult
                {
                    CurrentVersion = currentVer,
                    InstallMode = mode,
                    ErrorMessage = "GitHub API rate limit reached — please try again in a few minutes or open GitHub Releases."
                };
            }
            resp.EnsureSuccessStatusCode();

            string json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            var latest = ParseGitHubReleaseJson(json, mode);
            bool newer = CompareVersions(latest.VersionText, currentVer) > 0;

            return new UpdateCheckResult
            {
                IsUpdateAvailable = newer,
                CurrentVersion = currentVer,
                LatestRelease = latest,
                InstallMode = mode
            };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new UpdateCheckResult
            {
                CurrentVersion = currentVer,
                InstallMode = mode,
                ErrorMessage = $"Update check failed: {ex.Message}"
            };
        }
    }

    public static Dictionary<string, string> ParseSha256Manifest(string manifestText)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        using var reader = new StringReader(manifestText);
        string? line;
        while ((line = reader.ReadLine()) != null)
        {
            string trimmed = line.Trim();
            if (string.IsNullOrEmpty(trimmed) || trimmed.StartsWith('#')) continue;
            var parts = trimmed.Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 2 && parts[0].Length == 64)
            {
                string fileName = parts[1].Trim().TrimStart('*');
                map[fileName] = parts[0].ToLowerInvariant();
            }
        }
        return map;
    }

    public static string ComputeFileSha256(string filePath)
    {
        using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read, 256 * 1024, FileOptions.SequentialScan);
        return Convert.ToHexString(SHA256.HashData(fs)).ToLowerInvariant();
    }

    public static void VerifyDownloadedFileHash(string filePath, string assetFileName, string manifestText)
    {
        var hashes = ParseSha256Manifest(manifestText);
        if (!hashes.TryGetValue(assetFileName, out string? expected))
            throw new InvalidDataException($"SHA256SUMS.txt does not contain an entry for '{assetFileName}'.");

        string actual = ComputeFileSha256(filePath);
        if (!actual.Equals(expected, StringComparison.OrdinalIgnoreCase))
        {
            try { File.Delete(filePath); } catch { }
            throw new InvalidDataException(
                $"SHA-256 integrity mismatch for {assetFileName}!\nExpected: {expected}\nActual:   {actual}\nThe downloaded file was deleted for your safety.");
        }
    }

    public static async Task<string> DownloadAndVerifyUpdateAsync(
        UpdateReleaseInfo release,
        IProgress<(double Percent, string Status)>? progress,
        CancellationToken ct)
    {
        var asset = release.RecommendedAsset
            ?? throw new InvalidOperationException("No compatible Windows x64 asset was found in this release.");

        string stageDir = Path.Combine(Path.GetTempPath(), $"Peel_Update_{release.VersionText}_{Guid.NewGuid():N}"[..36]);
        Directory.CreateDirectory(stageDir);
        string destFile = Path.Combine(stageDir, asset.Name);

        progress?.Report((0, $"Downloading {asset.Name}..."));

        using (var dlClient = new HttpClient { Timeout = TimeSpan.FromMinutes(10) })
        {
            dlClient.DefaultRequestHeaders.UserAgent.ParseAdd($"Peel/{GetCurrentVersionString()}");

            using var resp = await dlClient.GetAsync(asset.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            resp.EnsureSuccessStatusCode();

            long total = resp.Content.Headers.ContentLength ?? asset.SizeBytes;
            long received = 0;
            var sw = Stopwatch.StartNew();
            long lastMs = 0;
            byte[] buf = new byte[128 * 1024];

            await using (var net = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
            await using (var fs = new FileStream(destFile, FileMode.Create, FileAccess.Write, FileShare.None, buf.Length, FileOptions.Asynchronous))
            {
                int r;
                while ((r = await net.ReadAsync(buf.AsMemory(0, buf.Length), ct).ConfigureAwait(false)) > 0)
                {
                    await fs.WriteAsync(buf.AsMemory(0, r), ct).ConfigureAwait(false);
                    received += r;

                    long ms = sw.ElapsedMilliseconds;
                    if (ms - lastMs >= 120)
                    {
                        double pct = total > 0 ? Math.Min(98.0, (double)received / total * 98.0) : 50.0;
                        double speed = received / Math.Max(0.001, sw.Elapsed.TotalSeconds);
                        progress?.Report((pct, $"Downloading {FormatHelper.FormatBytes(received)} / {FormatHelper.FormatBytes(total)} · {FormatHelper.FormatSpeed(speed)}"));
                        lastMs = ms;
                    }
                }
            }

            if (release.ChecksumManifestAsset != null)
            {
                progress?.Report((99, "Verifying SHA-256 checksum..."));
                string manifestText = await dlClient.GetStringAsync(release.ChecksumManifestAsset.DownloadUrl, ct).ConfigureAwait(false);
                VerifyDownloadedFileHash(destFile, asset.Name, manifestText);
            }
        }

        progress?.Report((100, "Verified SHA-256 — ready to install!"));
        return destFile;
    }

    /// <summary>
    /// Applies a downloaded, SHA-256-verified update and relaunches Peel automatically.
    /// Supports both Inno Setup Installer upgrades and Portable self-replacement.
    /// </summary>
    public static void LaunchUpdateHelperAndPrepareExit(string verifiedFilePath, PeelInstallMode mode)
    {
        string currentExe = ContextMenuManager.GetCurrentExePath();
        int pid = Environment.ProcessId;
        string scriptPath = Path.Combine(Path.GetDirectoryName(verifiedFilePath)!, "apply_peel_update.cmd");

        string script;
        if (mode == PeelInstallMode.Installer || Path.GetFileName(verifiedFilePath).Contains("Setup", StringComparison.OrdinalIgnoreCase))
        {
            script =
                "@echo off\r\n" +
                $"\"{verifiedFilePath}\" /SP- /SILENT /SUPPRESSMSGBOXES /CLOSEAPPLICATIONS\r\n" +
                $"if exist \"{currentExe}\" start \"\" \"{currentExe}\"\r\n" +
                "del \"%~f0\" >nul 2>&1\r\n";
        }
        else
        {
            string backupExe = currentExe + ".old";
            script =
                "@echo off\r\n" +
                ":waitloop\r\n" +
                $"tasklist /FI \"PID eq {pid}\" 2>NUL | find /I \"{pid}\" >NUL\r\n" +
                "if not errorlevel 1 (\r\n" +
                "  timeout /t 1 /nobreak >NUL\r\n" +
                "  goto waitloop\r\n" +
                ")\r\n" +
                $"if exist \"{backupExe}\" del /F /Q \"{backupExe}\" >NUL 2>&1\r\n" +
                $"move /Y \"{currentExe}\" \"{backupExe}\" >NUL 2>&1\r\n" +
                $"move /Y \"{verifiedFilePath}\" \"{currentExe}\" >NUL 2>&1\r\n" +
                $"if errorlevel 1 (\r\n" +
                $"  move /Y \"{backupExe}\" \"{currentExe}\" >NUL 2>&1\r\n" +
                ") else (\r\n" +
                $"  del /F /Q \"{backupExe}\" >NUL 2>&1\r\n" +
                ")\r\n" +
                $"start \"\" \"{currentExe}\"\r\n" +
                "del \"%~f0\" >NUL 2>&1\r\n";
        }

        File.WriteAllText(scriptPath, script, Encoding.ASCII);
        Process.Start(new ProcessStartInfo("cmd.exe", $"/C \"{scriptPath}\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden
        });
    }
}
