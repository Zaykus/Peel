using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace Peel.Core;

public sealed class SavedPasswordEntry
{
    public string Label { get; set; } = "";
    public string Password { get; set; } = "";
    public string MaskedDisplay => string.IsNullOrEmpty(Label)
        ? new string('•', Math.Clamp(Password.Length, 4, 12))
        : $"{Label}  ({new string('•', Math.Clamp(Password.Length, 4, 10))})";
}

/// <summary>
/// Zero-dependency Windows DPAPI (CryptProtectData / CurrentUser) encrypted password vault.
/// Stores frequently used archive passwords encrypted to the current Windows user account only.
/// </summary>
public static class PasswordStore
{
    private const uint CRYPTPROTECT_UI_FORBIDDEN = 0x1;

    [StructLayout(LayoutKind.Sequential)]
    private struct DATA_BLOB
    {
        public int cbData;
        public IntPtr pbData;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptProtectData(
        ref DATA_BLOB pDataIn,
        string? szDataDescr,
        IntPtr pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        uint dwFlags,
        out DATA_BLOB pDataOut);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptUnprotectData(
        ref DATA_BLOB pDataIn,
        IntPtr ppszDataDescr,
        IntPtr pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        uint dwFlags,
        out DATA_BLOB pDataOut);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr hMem);

    public static string GetVaultFilePath()
    {
        string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Peel");
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, "vault.bin");
    }

    public static List<SavedPasswordEntry> Load(string? pathOverride = null)
    {
        string path = pathOverride ?? GetVaultFilePath();
        if (!File.Exists(path)) return new List<SavedPasswordEntry>();

        try
        {
            byte[] encrypted = File.ReadAllBytes(path);
            if (encrypted.Length == 0) return new List<SavedPasswordEntry>();
            byte[] plain = Unprotect(encrypted);
            string json = Encoding.UTF8.GetString(plain);
            return JsonSerializer.Deserialize<List<SavedPasswordEntry>>(json) ?? new List<SavedPasswordEntry>();
        }
        catch
        {
            return new List<SavedPasswordEntry>();
        }
    }

    public static void Save(List<SavedPasswordEntry> entries, string? pathOverride = null)
    {
        string path = pathOverride ?? GetVaultFilePath();
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        string json = JsonSerializer.Serialize(entries);
        byte[] plain = Encoding.UTF8.GetBytes(json);
        byte[] encrypted = Protect(plain);

        string tmp = path + $".{Environment.ProcessId}.tmp";
        File.WriteAllBytes(tmp, encrypted);
        File.Move(tmp, path, overwrite: true);
    }

    public static bool AddIfMissing(string password, string label = "", string? pathOverride = null)
    {
        if (string.IsNullOrEmpty(password)) return false;
        var list = Load(pathOverride);
        if (list.Any(e => e.Password == password)) return false;
        list.Insert(0, new SavedPasswordEntry { Label = label.Trim(), Password = password });
        if (list.Count > 50) list.RemoveRange(50, list.Count - 50);
        Save(list, pathOverride);
        return true;
    }

    public static void Remove(string password, string? pathOverride = null)
    {
        var list = Load(pathOverride);
        if (list.RemoveAll(e => e.Password == password) > 0)
            Save(list, pathOverride);
    }

    private static byte[] Protect(byte[] plain)
    {
        var inBlob = new DATA_BLOB { cbData = plain.Length, pbData = Marshal.AllocHGlobal(plain.Length) };
        try
        {
            Marshal.Copy(plain, 0, inBlob.pbData, plain.Length);
            if (!CryptProtectData(ref inBlob, "PeelVault", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, CRYPTPROTECT_UI_FORBIDDEN, out var outBlob))
                throw new InvalidOperationException($"DPAPI CryptProtectData failed (Win32 {Marshal.GetLastWin32Error()})");
            try
            {
                byte[] res = new byte[outBlob.cbData];
                Marshal.Copy(outBlob.pbData, res, 0, outBlob.cbData);
                return res;
            }
            finally { LocalFree(outBlob.pbData); }
        }
        finally { Marshal.FreeHGlobal(inBlob.pbData); }
    }

    private static byte[] Unprotect(byte[] encrypted)
    {
        var inBlob = new DATA_BLOB { cbData = encrypted.Length, pbData = Marshal.AllocHGlobal(encrypted.Length) };
        try
        {
            Marshal.Copy(encrypted, 0, inBlob.pbData, encrypted.Length);
            if (!CryptUnprotectData(ref inBlob, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, CRYPTPROTECT_UI_FORBIDDEN, out var outBlob))
                throw new InvalidOperationException($"DPAPI CryptUnprotectData failed (Win32 {Marshal.GetLastWin32Error()})");
            try
            {
                byte[] res = new byte[outBlob.cbData];
                Marshal.Copy(outBlob.pbData, res, 0, outBlob.cbData);
                return res;
            }
            finally { LocalFree(outBlob.pbData); }
        }
        finally { Marshal.FreeHGlobal(inBlob.pbData); }
    }
}
