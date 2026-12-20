using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Peel.Core;

internal static unsafe class UnrarNative
{
    public const int ERAR_SUCCESS = 0;
    public const int ERAR_END_ARCHIVE = 10;
    public const int ERAR_NO_MEMORY = 11;
    public const int ERAR_BAD_DATA = 12;
    public const int ERAR_BAD_ARCHIVE = 13;
    public const int ERAR_UNKNOWN_FORMAT = 14;
    public const int ERAR_EOPEN = 15;
    public const int ERAR_ECREATE = 16;
    public const int ERAR_ECLOSE = 17;
    public const int ERAR_EREAD = 18;
    public const int ERAR_EWRITE = 19;
    public const int ERAR_SMALL_BUF = 20;
    public const int ERAR_UNKNOWN = 21;
    public const int ERAR_MISSING_PASSWORD = 22;
    public const int ERAR_EREFERENCE = 23;
    public const int ERAR_BAD_PASSWORD = 24;
    public const int ERAR_LARGE_DICT = 25;

    public const uint RAR_OM_LIST = 0;
    public const uint RAR_OM_EXTRACT = 1;
    public const uint RAR_OM_LIST_INCSPLIT = 2;

    public const int RAR_SKIP = 0;
    public const int RAR_TEST = 1;
    public const int RAR_EXTRACT = 2;

    public const int RAR_VOL_ASK = 0;
    public const int RAR_VOL_NOTIFY = 1;

    public const uint RHDF_SPLITBEFORE = 0x01;
    public const uint RHDF_SPLITAFTER = 0x02;
    public const uint RHDF_ENCRYPTED = 0x04;
    public const uint RHDF_SOLID = 0x10;
    public const uint RHDF_DIRECTORY = 0x20;

    public const uint ROADF_VOLUME = 0x0001;
    public const uint ROADF_SOLID = 0x0008;
    public const uint ROADF_ENCHEADERS = 0x0080;
    public const uint ROADF_FIRSTVOLUME = 0x0100;

    public const uint UCM_CHANGEVOLUME = 0;
    public const uint UCM_PROCESSDATA = 1;
    public const uint UCM_NEEDPASSWORD = 2;
    public const uint UCM_CHANGEVOLUMEW = 3;
    public const uint UCM_NEEDPASSWORDW = 4;
    public const uint UCM_LARGEDICT = 5;

    public const uint REDIR_NONE = 0;
    public const uint REDIR_UNIX_SYMLINK = 1;
    public const uint REDIR_WIN_SYMLINK = 2;
    public const uint REDIR_WIN_JUNCTION = 3;
    public const uint REDIR_HARDLINK = 4;
    public const uint REDIR_FILE_COPY = 5;

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    public delegate int UnrarCallback(uint msg, nint userData, nint p1, nint p2);

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    public struct RAROpenArchiveDataEx
    {
        public IntPtr ArcName;
        public IntPtr ArcNameW;
        public uint OpenMode;
        public uint OpenResult;
        public IntPtr CmtBuf;
        public uint CmtBufSize;
        public uint CmtSize;
        public uint CmtState;
        public uint Flags;
        public IntPtr Callback;
        public nint UserData;
        public uint OpFlags;
        public IntPtr CmtBufW;
        public IntPtr MarkOfTheWeb;
        public uint MaxDiskWrite;
        public uint MaxAllocate;
        public uint MaxRuntime;
        public fixed uint Reserved[20];
    }

    // 100% blittable struct (fixed ushort instead of fixed char prevents ANSI charset marshaling truncation!)
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    public struct RARHeaderDataEx
    {
        public fixed byte ArcName[1024];
        public fixed ushort ArcNameW[1024];
        public fixed byte FileName[1024];
        public fixed ushort FileNameW[1024];
        public uint Flags;
        public uint PackSize;
        public uint PackSizeHigh;
        public uint UnpSize;
        public uint UnpSizeHigh;
        public uint HostOS;
        public uint FileCRC;
        public uint FileTime;
        public uint UnpVer;
        public uint Method;
        public uint FileAttr;
        public IntPtr CmtBuf;
        public uint CmtBufSize;
        public uint CmtSize;
        public uint CmtState;
        public uint DictSize;
        public uint HashType;
        public fixed byte Hash[32];
        public uint RedirType;
        public IntPtr RedirName;
        public uint RedirNameSize;
        public uint DirTarget;
        public uint MtimeLow;
        public uint MtimeHigh;
        public uint CtimeLow;
        public uint CtimeHigh;
        public uint AtimeLow;
        public uint AtimeHigh;
        public IntPtr ArcNameEx;
        public uint ArcNameExSize;
        public IntPtr FileNameEx;
        public uint FileNameExSize;
        public fixed uint Reserved[982];

        public readonly string GetFileNameW()
        {
            if (FileNameEx != IntPtr.Zero)
            {
                string? ex = Marshal.PtrToStringUni(FileNameEx);
                if (!string.IsNullOrEmpty(ex)) return ex;
            }
            fixed (ushort* ptr = FileNameW)
            {
                return Marshal.PtrToStringUni((IntPtr)ptr) ?? "";
            }
        }

        public readonly string GetRedirNameW()
        {
            return RedirName != IntPtr.Zero ? (Marshal.PtrToStringUni(RedirName) ?? "") : "";
        }

        public readonly bool IsUnknownUnpSize => UnpSize == uint.MaxValue && UnpSizeHigh == uint.MaxValue;
        public readonly long GetUnpSize64() => IsUnknownUnpSize ? 0 : ((long)UnpSize | ((long)UnpSizeHigh << 32));
        public readonly long GetPackSize64() => (long)PackSize | ((long)PackSizeHigh << 32);

        public readonly DateTime? GetMtimeUtc()
        {
            long ft = (long)MtimeLow | ((long)MtimeHigh << 32);
            if (ft <= 0) return null;
            try { return DateTime.FromFileTimeUtc(ft); }
            catch { return null; }
        }
    }

    private static readonly object InitLock = new();
    private static IntPtr _dllHandle = IntPtr.Zero;
    private static string? _extractedDllPath;

    private delegate IntPtr OpenArchiveExDelegate(ref RAROpenArchiveDataEx data);
    private delegate int CloseArchiveDelegate(IntPtr handle);
    private delegate int ReadHeaderExDelegate(IntPtr handle, ref RARHeaderDataEx header);
    private delegate int ProcessFileWDelegate(IntPtr handle, int operation, [MarshalAs(UnmanagedType.LPWStr)] string? destPath, [MarshalAs(UnmanagedType.LPWStr)] string? destName);
    private delegate int GetDllVersionDelegate();

    private static OpenArchiveExDelegate? _openArchiveEx;
    private static CloseArchiveDelegate? _closeArchive;
    private static ReadHeaderExDelegate? _readHeaderEx;
    private static ProcessFileWDelegate? _processFileW;
    private static GetDllVersionDelegate? _getDllVersion;

    /// <summary>
    /// Extracts embedded UnRAR64.dll into a content-addressed directory (%LOCALAPPDATA%\Peel\bin\<sha256-12>\UnRAR64.dll)
    /// using a PID+GUID unique temp file so simultaneous multi-instance launches can never collide or load stale DLLs.
    /// </summary>
    public static string EnsureLoaded()
    {
        lock (InitLock)
        {
            if (_dllHandle != IntPtr.Zero && _extractedDllPath != null)
                return _extractedDllPath;

            if (sizeof(RAROpenArchiveDataEx) != 176)
                throw new InvalidOperationException($"Unexpected RAROpenArchiveDataEx size: {sizeof(RAROpenArchiveDataEx)}");
            if (sizeof(RARHeaderDataEx) != 10244)
                throw new InvalidOperationException($"Unexpected RARHeaderDataEx size: {sizeof(RARHeaderDataEx)}");

            using var stream = Assembly.GetExecutingAssembly()
                .GetManifestResourceStream("Peel.Assets.UnRAR64.dll")
                ?? throw new FileNotFoundException("Embedded UnRAR64.dll resource not found.");

            byte[] dllBytes;
            using (var ms = new MemoryStream())
            {
                stream.CopyTo(ms);
                dllBytes = ms.ToArray();
            }

            string hash12 = Convert.ToHexString(SHA256.HashData(dllBytes))[..12].ToLowerInvariant();
            string binRoot = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Peel", "bin");
            string versionDir = Path.Combine(binRoot, hash12);
            Directory.CreateDirectory(versionDir);
            string dllPath = Path.Combine(versionDir, "UnRAR64.dll");

            if (!File.Exists(dllPath) || new FileInfo(dllPath).Length != dllBytes.Length)
            {
                string tmpPath = Path.Combine(versionDir, $"UnRAR64.{Environment.ProcessId}.{Guid.NewGuid():N}.tmp");
                try
                {
                    File.WriteAllBytes(tmpPath, dllBytes);
                    File.Move(tmpPath, dllPath, overwrite: false);
                }
                catch (IOException)
                {
                    // Another concurrent instance atomically placed the identical content-addressed DLL first
                    if (File.Exists(tmpPath)) { try { File.Delete(tmpPath); } catch { } }
                    if (!File.Exists(dllPath)) throw;
                }
            }

            // Best-effort cleanup of older hash subdirectories
            try
            {
                foreach (var dir in Directory.EnumerateDirectories(binRoot))
                {
                    if (!Path.GetFileName(dir).Equals(hash12, StringComparison.OrdinalIgnoreCase))
                    {
                        try { Directory.Delete(dir, recursive: true); } catch { }
                    }
                }
            }
            catch { }

            _dllHandle = NativeLibrary.Load(dllPath);
            _openArchiveEx = Marshal.GetDelegateForFunctionPointer<OpenArchiveExDelegate>(
                NativeLibrary.GetExport(_dllHandle, "RAROpenArchiveEx"));
            _closeArchive = Marshal.GetDelegateForFunctionPointer<CloseArchiveDelegate>(
                NativeLibrary.GetExport(_dllHandle, "RARCloseArchive"));
            _readHeaderEx = Marshal.GetDelegateForFunctionPointer<ReadHeaderExDelegate>(
                NativeLibrary.GetExport(_dllHandle, "RARReadHeaderEx"));
            _processFileW = Marshal.GetDelegateForFunctionPointer<ProcessFileWDelegate>(
                NativeLibrary.GetExport(_dllHandle, "RARProcessFileW"));
            _getDllVersion = Marshal.GetDelegateForFunctionPointer<GetDllVersionDelegate>(
                NativeLibrary.GetExport(_dllHandle, "RARGetDllVersion"));

            _extractedDllPath = dllPath;
            return dllPath;
        }
    }

    public static IntPtr RAROpenArchiveEx(ref RAROpenArchiveDataEx data) { EnsureLoaded(); return _openArchiveEx!(ref data); }
    public static int RARCloseArchive(IntPtr handle) { EnsureLoaded(); return _closeArchive!(handle); }
    public static int RARReadHeaderEx(IntPtr handle, ref RARHeaderDataEx header) { EnsureLoaded(); return _readHeaderEx!(handle, ref header); }
    public static int RARProcessFileW(IntPtr handle, int operation, string? destPath, string? destName) { EnsureLoaded(); return _processFileW!(handle, operation, destPath, destName); }
    public static int RARGetDllVersion() { EnsureLoaded(); return _getDllVersion!(); }

    public static string DescribeError(int code) => code switch
    {
        ERAR_SUCCESS => "Success",
        ERAR_END_ARCHIVE => "End of archive",
        ERAR_NO_MEMORY => "Not enough memory",
        ERAR_BAD_DATA => "CRC / checksum error (corrupted data or wrong password)",
        ERAR_BAD_ARCHIVE => "Not a valid RAR archive",
        ERAR_UNKNOWN_FORMAT => "Unknown archive format",
        ERAR_EOPEN => "Cannot open volume",
        ERAR_ECREATE => "Cannot create file",
        ERAR_ECLOSE => "Cannot close file",
        ERAR_EREAD => "Read error",
        ERAR_EWRITE => "Write error (check disk space)",
        ERAR_MISSING_PASSWORD => "Password required",
        ERAR_EREFERENCE => "Missing deduplicated reference source file (-oi)",
        ERAR_BAD_PASSWORD => "Incorrect password",
        ERAR_LARGE_DICT => "Dictionary size exceeds available memory threshold",
        _ => $"UnRAR error code {code}"
    };

    // Win32 native sequential file I/O & volume queries
    public const uint GENERIC_WRITE = 0x40000000;
    public const uint FILE_WRITE_ATTRIBUTES = 0x0100;
    public const uint FILE_SHARE_READ = 0x00000001;
    public const uint FILE_SHARE_WRITE = 0x00000002;
    public const uint CREATE_ALWAYS = 2;
    public const uint OPEN_EXISTING = 3;
    public const uint FILE_ATTRIBUTE_NORMAL = 0x80;
    public const uint FILE_FLAG_SEQUENTIAL_SCAN = 0x08000000;
    public const uint FILE_FLAG_BACKUP_SEMANTICS = 0x02000000;
    public static readonly IntPtr INVALID_HANDLE_VALUE = new(-1);

    [StructLayout(LayoutKind.Sequential)]
    public struct FILETIME
    {
        public uint dwLowDateTime;
        public uint dwHighDateTime;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    public static ulong GetAvailableMemoryBytes()
    {
        var ms = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        return GlobalMemoryStatusEx(ref ms) ? ms.ullAvailPhys : 4UL * 1024 * 1024 * 1024;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    public static extern IntPtr CreateFileW(
        string lpFileName, uint dwDesiredAccess, uint dwShareMode,
        IntPtr lpSecurityAttributes, uint dwCreationDisposition,
        uint dwFlagsAndAttributes, IntPtr hTemplateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool WriteFile(
        IntPtr hFile, IntPtr lpBuffer, uint nNumberOfBytesToWrite,
        out uint lpNumberOfBytesWritten, IntPtr lpOverlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetFileTime(
        IntPtr hFile, IntPtr lpCreationTime, IntPtr lpLastAccessTime, ref FILETIME lpLastWriteTime);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool CloseHandle(IntPtr hObject);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool CreateHardLinkW(string lpFileName, string lpExistingFileName, IntPtr lpSecurityAttributes);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetDiskFreeSpaceExW(
        string lpDirectoryName,
        out ulong lpFreeBytesAvailableToCaller,
        out ulong lpTotalNumberOfBytes,
        out ulong lpTotalNumberOfFreeBytes);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetDiskFreeSpaceW(
        string lpRootPathName,
        out uint lpSectorsPerCluster,
        out uint lpBytesPerSector,
        out uint lpNumberOfFreeClusters,
        out uint lpTotalNumberOfClusters);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetVolumeInformationW(
        string lpRootPathName,
        char* lpVolumeNameBuffer, int nVolumeNameSize,
        IntPtr lpVolumeSerialNumber, IntPtr lpMaximumComponentLength, IntPtr lpFileSystemFlags,
        char* lpFileSystemNameBuffer, int nFileSystemNameSize);
}
