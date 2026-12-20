using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Peel.Core;

/// <summary>
/// Ref-counted Windows sleep/standby inhibitor during active verify, stage, or extract operations.
/// </summary>
public sealed class ExecutionStateGuard : IDisposable
{
    private const uint ES_CONTINUOUS = 0x80000000;
    private const uint ES_SYSTEM_REQUIRED = 0x00000001;

    private static readonly object Sync = new();
    private static int _activeCount;
    private bool _disposed;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint SetThreadExecutionState(uint esFlags);

    private ExecutionStateGuard()
    {
        lock (Sync)
        {
            _activeCount++;
            SetThreadExecutionState(ES_CONTINUOUS | ES_SYSTEM_REQUIRED);
        }
    }

    public static ExecutionStateGuard Acquire() => new();

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        lock (Sync)
        {
            _activeCount = Math.Max(0, _activeCount - 1);
            if (_activeCount == 0)
                SetThreadExecutionState(ES_CONTINUOUS);
        }
    }
}

/// <summary>
/// Win32 Job Object configured with KILL_ON_JOB_CLOSE so child 7z.exe processes can never leak as zombies.
/// </summary>
public sealed class ChildProcessJob : IDisposable
{
    private const int JobObjectExtendedLimitInformation = 9;
    private const uint JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE = 0x00002000;

    [StructLayout(LayoutKind.Sequential)]
    private struct JOBOBJECT_BASIC_LIMIT_INFORMATION
    {
        public long PerProcessUserTimeLimit;
        public long PerJobUserTimeLimit;
        public uint LimitFlags;
        public nuint MinimumWorkingSetSize;
        public nuint MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public nuint Affinity;
        public uint PriorityClass;
        public uint SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IO_COUNTERS
    {
        public ulong ReadOperationCount;
        public ulong WriteOperationCount;
        public ulong OtherOperationCount;
        public ulong ReadTransferCount;
        public ulong WriteTransferCount;
        public ulong OtherTransferCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION
    {
        public JOBOBJECT_BASIC_LIMIT_INFORMATION BasicLimitInformation;
        public IO_COUNTERS IoInfo;
        public nuint ProcessMemoryLimit;
        public nuint JobMemoryLimit;
        public nuint PeakProcessMemoryUsed;
        public nuint PeakJobMemoryUsed;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateJobObjectW(IntPtr lpJobAttributes, string? lpName);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetInformationJobObject(IntPtr hJob, int infoClass, ref JOBOBJECT_EXTENDED_LIMIT_INFORMATION info, uint cbLength);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AssignProcessToJobObject(IntPtr hJob, IntPtr hProcess);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr hObject);

    private IntPtr _handle;

    public ChildProcessJob()
    {
        _handle = CreateJobObjectW(IntPtr.Zero, null);
        if (_handle != IntPtr.Zero)
        {
            var info = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION
            {
                BasicLimitInformation = new JOBOBJECT_BASIC_LIMIT_INFORMATION
                {
                    LimitFlags = JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
                }
            };
            SetInformationJobObject(_handle, JobObjectExtendedLimitInformation, ref info, (uint)Marshal.SizeOf<JOBOBJECT_EXTENDED_LIMIT_INFORMATION>());
        }
    }

    public void Attach(Process process)
    {
        if (_handle == IntPtr.Zero) return;
        try { AssignProcessToJobObject(_handle, process.Handle); } catch { }
    }

    public void Dispose()
    {
        if (_handle != IntPtr.Zero)
        {
            CloseHandle(_handle);
            _handle = IntPtr.Zero;
        }
    }
}

public static class DwmHelper
{
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWCP_ROUND = 2;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    public static void ApplyDarkRoundedWindow(Window window, bool? isDark = null)
    {
        try
        {
            IntPtr hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return;
            int dark = (isDark ?? ThemeManager.IsCurrentThemeDark) ? 1 : 0;
            DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
            int round = DWMWCP_ROUND;
            DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));
        }
        catch
        {
            // Safe no-op on Windows 10 builds that ignore DWMWA_WINDOW_CORNER_PREFERENCE
        }
    }
}

public static class PowerHelper
{
    [DllImport("powrprof.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetSuspendState(bool hibernate, bool forceCritical, bool disableWakeEvent);

    public static void SleepPc()
    {
        try { SetSuspendState(hibernate: false, forceCritical: false, disableWakeEvent: false); }
        catch { }
    }
}

public static class SafeFileOps
{
    public static void ClearReadOnlyIfExists(string path)
    {
        try
        {
            if (!File.Exists(path)) return;
            var attrs = File.GetAttributes(path);
            if ((attrs & (FileAttributes.ReadOnly | FileAttributes.Hidden | FileAttributes.System)) != 0)
            {
                File.SetAttributes(path, attrs & ~(FileAttributes.ReadOnly | FileAttributes.Hidden | FileAttributes.System));
            }
        }
        catch { }
    }

    public static void DeleteWithRetry(string path, CancellationToken ct, int maxAttempts = 20, int delayMs = 350)
    {
        if (!File.Exists(path)) return;
        ClearReadOnlyIfExists(path);

        for (int attempt = 1; attempt <= maxAttempts; attempt++)
        {
            try
            {
                File.Delete(path);
                return;
            }
            catch (Exception ex) when ((ex is IOException or UnauthorizedAccessException) && attempt < maxAttempts)
            {
                ClearReadOnlyIfExists(path);
                if (ct.WaitHandle.WaitOne(delayMs))
                    throw new OperationCanceledException(ct);
            }
        }

        // Final attempt throws exact error
        File.Delete(path);
    }

    /// <summary>
    /// Resolves target path according to conflict policy (Overwrite, Skip, AutoRename).
    /// Returns null if the file should be skipped.
    /// </summary>
    public static string? ResolveConflict(string targetPath, FileConflictMode mode)
    {
        if (!File.Exists(targetPath))
            return targetPath;

        if (mode == FileConflictMode.Skip)
            return null;

        if (mode == FileConflictMode.AutoRename)
        {
            string dir = Path.GetDirectoryName(targetPath) ?? "";
            string stem = Path.GetFileNameWithoutExtension(targetPath);
            string ext = Path.GetExtension(targetPath);
            for (int i = 1; i < 10_000; i++)
            {
                string candidate = Path.Combine(dir, $"{stem} ({i}){ext}");
                if (!File.Exists(candidate))
                    return candidate;
            }
        }

        // Overwrite: ensure existing file isn't read-only/hidden/system
        ClearReadOnlyIfExists(targetPath);
        return targetPath;
    }

    /// <summary>
    /// If Defender or Search Indexer holds FILE_SHARE_DELETE on a just-deleted volume, NTFS delays freeing clusters.
    /// Poll briefly so tight-space extractions don't race against delete-pending reclamation.
    /// </summary>
    public static long WaitForSpaceReclamation(string destPath, long freeBefore, long expectedFreedBytes, CancellationToken ct)
    {
        long freeAfter = SpacePlanner.GetDriveFreeBytes(destPath);
        if (expectedFreedBytes < 16L * 1024 * 1024 || freeAfter >= freeBefore + expectedFreedBytes / 2)
            return freeAfter;

        for (int i = 0; i < 10; i++)
        {
            if (ct.WaitHandle.WaitOne(250)) break;
            freeAfter = SpacePlanner.GetDriveFreeBytes(destPath);
            if (freeAfter >= freeBefore + expectedFreedBytes / 2)
                return freeAfter;
        }
        return freeAfter;
    }
}
