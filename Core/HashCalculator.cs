using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;

namespace Peel.Core;

public sealed class FileHashResult
{
    public string FilePath { get; init; } = "";
    public string FileName => Path.GetFileName(FilePath);
    public long FileSizeBytes { get; init; }
    public TimeSpan Elapsed { get; init; }
    public string Crc32 { get; init; } = "";
    public string Md5 { get; init; } = "";
    public string Sha1 { get; init; } = "";
    public string Sha256 { get; init; } = "";
    public string Sha512 { get; init; } = "";

    public string? FindMatchingAlgorithm(string? expectedHash)
    {
        if (string.IsNullOrWhiteSpace(expectedHash)) return null;
        string clean = expectedHash.Trim().Replace(" ", "").Replace("-", "");
        if (clean.Equals(Crc32, StringComparison.OrdinalIgnoreCase)) return "CRC32";
        if (clean.Equals(Md5, StringComparison.OrdinalIgnoreCase)) return "MD5";
        if (clean.Equals(Sha1, StringComparison.OrdinalIgnoreCase)) return "SHA-1";
        if (clean.Equals(Sha256, StringComparison.OrdinalIgnoreCase)) return "SHA-256";
        if (clean.Equals(Sha512, StringComparison.OrdinalIgnoreCase)) return "SHA-512";
        return null;
    }
}

/// <summary>
/// Single-pass streaming multi-algorithm checksum calculator (CRC32, MD5, SHA-1, SHA-256, SHA-512).
/// Reads the file once sequentially at high throughput with live progress and cancellation.
/// </summary>
public static class HashCalculator
{
    private static readonly uint[] CrcTable = BuildCrc32Table();

    private static uint[] BuildCrc32Table()
    {
        var table = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            uint c = i;
            for (int k = 0; k < 8; k++)
                c = (c & 1) != 0 ? (0xEDB88320u ^ (c >> 1)) : (c >> 1);
            table[i] = c;
        }
        return table;
    }

    public static Task<FileHashResult> ComputeAllAsync(
        string filePath,
        IProgress<(double Percent, double SpeedBytesPerSec)>? progress,
        CancellationToken ct)
    {
        return Task.Run(() =>
        {
            string full = Path.GetFullPath(filePath);
            var fi = new FileInfo(full);
            long total = fi.Length;
            var sw = Stopwatch.StartNew();

            using var md5 = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
            using var sha1 = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
            using var sha256 = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            using var sha512 = IncrementalHash.CreateHash(HashAlgorithmName.SHA512);
            uint crc = 0xFFFFFFFFu;

            byte[] buf = new byte[256 * 1024];
            long readTotal = 0;
            long lastReportMs = 0;

            using (var fs = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, buf.Length, FileOptions.SequentialScan))
            {
                int r;
                while ((r = fs.Read(buf, 0, buf.Length)) > 0)
                {
                    ct.ThrowIfCancellationRequested();
                    for (int i = 0; i < r; i++)
                        crc = CrcTable[(crc ^ buf[i]) & 0xFF] ^ (crc >> 8);
                    md5.AppendData(buf, 0, r);
                    sha1.AppendData(buf, 0, r);
                    sha256.AppendData(buf, 0, r);
                    sha512.AppendData(buf, 0, r);
                    readTotal += r;

                    long ms = sw.ElapsedMilliseconds;
                    if (ms - lastReportMs >= 100)
                    {
                        double pct = total > 0 ? Math.Min(100.0, (double)readTotal / total * 100.0) : 100.0;
                        double speed = readTotal / Math.Max(0.001, sw.Elapsed.TotalSeconds);
                        progress?.Report((pct, speed));
                        lastReportMs = ms;
                    }
                }
            }

            crc ^= 0xFFFFFFFFu;
            sw.Stop();
            progress?.Report((100.0, readTotal / Math.Max(0.001, sw.Elapsed.TotalSeconds)));

            return new FileHashResult
            {
                FilePath = full,
                FileSizeBytes = total,
                Elapsed = sw.Elapsed,
                Crc32 = crc.ToString("X8"),
                Md5 = Convert.ToHexString(md5.GetHashAndReset()).ToLowerInvariant(),
                Sha1 = Convert.ToHexString(sha1.GetHashAndReset()).ToLowerInvariant(),
                Sha256 = Convert.ToHexString(sha256.GetHashAndReset()).ToLowerInvariant(),
                Sha512 = Convert.ToHexString(sha512.GetHashAndReset()).ToLowerInvariant()
            };
        }, ct);
    }
}
