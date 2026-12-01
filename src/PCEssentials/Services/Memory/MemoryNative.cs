using System.Runtime.InteropServices;

namespace PCEssentials.Services.Memory;

/// Page file and system cache usage, in bytes. The cache's total is its peak size, as Mem Reduct shows it.
public readonly record struct MemoryUsage(ulong PageFileUsed, ulong PageFileTotal, ulong CacheUsed, ulong CachePeak);

/// The Windows calls behind the memory cleaner. Cleaning goes through NtSetSystemInformation, the same native
/// API Mem Reduct and RAMMap use; it needs administrator rights and two privileges switched on first.
internal static class MemoryNative
{
    // SYSTEM_INFORMATION_CLASS values.
    private const int SystemPageFileInformation = 18, SystemFileCacheInformation = 21, SystemMemoryListInformation = 80,
        SystemCombinePhysicalMemoryInformation = 130, SystemRegistryReconciliationInformation = 155;
    // SYSTEM_MEMORY_LIST_COMMAND values.
    private const int MemoryEmptyWorkingSets = 2, MemoryFlushModifiedList = 3, MemoryPurgeStandbyList = 4, MemoryPurgeLowPriorityStandbyList = 5;

    private const int StatusInfoLengthMismatch = unchecked((int)0xC0000004);

    [StructLayout(LayoutKind.Sequential)]
    private struct SYSTEM_FILECACHE_INFORMATION
    {
        public nuint CurrentSize, PeakSize;
        public uint PageFaultCount;
        public nuint MinimumWorkingSet, MaximumWorkingSet, CurrentSizeIncludingTransitionInPages, PeakSizeIncludingTransitionInPages;
        public uint TransitionRePurposeCount, Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORY_COMBINE_INFORMATION_EX
    {
        public IntPtr Handle;
        public nuint PagesCombined;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength, dwMemoryLoad;
        public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LUID { public uint LowPart; public int HighPart; }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct TOKEN_PRIVILEGES { public uint PrivilegeCount; public LUID Luid; public uint Attributes; }

    [DllImport("ntdll.dll")] private static extern int NtQuerySystemInformation(int infoClass, IntPtr info, int length, out int returned);
    [DllImport("ntdll.dll")] private static extern int NtQuerySystemInformation(int infoClass, ref SYSTEM_FILECACHE_INFORMATION info, int length, IntPtr returned);
    [DllImport("ntdll.dll")] private static extern int NtSetSystemInformation(int infoClass, ref int command, int length);
    [DllImport("ntdll.dll")] private static extern int NtSetSystemInformation(int infoClass, ref MEMORY_COMBINE_INFORMATION_EX info, int length);
    [DllImport("ntdll.dll")] private static extern int NtSetSystemInformation(int infoClass, IntPtr info, int length);

    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool SetSystemFileCacheSize(nuint minimum, nuint maximum, uint flags);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX status);
    [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool CloseHandle(IntPtr handle);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)] private static extern bool LookupPrivilegeValue(string? system, string name, out LUID luid);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool AdjustTokenPrivileges(IntPtr token, bool disableAll, ref TOKEN_PRIVILEGES state, int length, IntPtr previous, IntPtr returned);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)] private static extern IntPtr FindFirstVolumeW(char[] name, int length);
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)] private static extern bool FindNextVolumeW(IntPtr find, char[] name, int length);
    [DllImport("kernel32.dll")] private static extern bool FindVolumeClose(IntPtr find);
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateFileW(string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool FlushFileBuffers(IntPtr file);

    private static readonly IntPtr InvalidHandle = new(-1);

    /// Physical memory in use right now, in bytes. Read directly so a clean can be measured before and after.
    public static ulong PhysicalUsedBytes()
    {
        var status = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        return GlobalMemoryStatusEx(ref status) ? status.ullTotalPhys - status.ullAvailPhys : 0;
    }

    /// Page file and system cache usage. Needs no special rights.
    public static MemoryUsage ReadUsage()
    {
        ulong cacheUsed = 0, cachePeak = 0;
        var cache = new SYSTEM_FILECACHE_INFORMATION();
        if (NtQuerySystemInformation(SystemFileCacheInformation, ref cache, Marshal.SizeOf<SYSTEM_FILECACHE_INFORMATION>(), IntPtr.Zero) >= 0)
        {
            cacheUsed = cache.CurrentSize;
            cachePeak = cache.PeakSize;
        }
        var (pageUsed, pageTotal) = ReadPageFiles();
        return new MemoryUsage(pageUsed, pageTotal, cacheUsed, cachePeak);
    }

    /// Adds up every page file. Each entry is a SYSTEM_PAGEFILE_INFORMATION: NextEntryOffset, TotalSize,
    /// TotalInUse and PeakUsage as 32-bit values counted in pages, then the file's name.
    private static (ulong Used, ulong Total) ReadPageFiles()
    {
        var length = 0x200;
        for (var attempt = 0; attempt < 6; attempt++)
        {
            var buffer = Marshal.AllocHGlobal(length);
            try
            {
                var status = NtQuerySystemInformation(SystemPageFileInformation, buffer, length, out var returned);
                if (status == StatusInfoLengthMismatch) { length *= 2; continue; }
                if (status < 0 || returned < 16) return (0, 0);
                ulong used = 0, total = 0, page = (ulong)Environment.SystemPageSize;
                var offset = 0;
                while (offset + 16 <= returned)
                {
                    var next = Marshal.ReadInt32(buffer, offset);
                    total += (uint)Marshal.ReadInt32(buffer, offset + 4) * page;
                    used += (uint)Marshal.ReadInt32(buffer, offset + 8) * page;
                    if (next <= 0) break;
                    offset += next;
                }
                return (used, total);
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
        return (0, 0);
    }

    /// Switches on the two privileges the cleaning calls check. False when the token doesn't hold them, which
    /// is the case whenever the process isn't elevated.
    public static bool EnablePrivileges()
    {
        const uint TokenAdjustPrivileges = 0x20, TokenQuery = 0x8, PrivilegeEnabled = 0x2;
        const int NotAllAssigned = 1300;
        if (!OpenProcessToken(GetCurrentProcess(), TokenAdjustPrivileges | TokenQuery, out var token)) return false;
        try
        {
            var all = true;
            foreach (var name in new[] { "SeProfileSingleProcessPrivilege", "SeIncreaseQuotaPrivilege" })
            {
                if (!LookupPrivilegeValue(null, name, out var luid)) { all = false; continue; }
                var state = new TOKEN_PRIVILEGES { PrivilegeCount = 1, Luid = luid, Attributes = PrivilegeEnabled };
                // AdjustTokenPrivileges succeeds even when it granted nothing; the last error tells the two apart.
                if (!AdjustTokenPrivileges(token, false, ref state, 0, IntPtr.Zero, IntPtr.Zero) || Marshal.GetLastWin32Error() == NotAllAssigned)
                    all = false;
            }
            return all;
        }
        finally { CloseHandle(token); }
    }

    /// Cleans one area and returns its NTSTATUS (or an HRESULT for the two Win32 calls): negative means it failed.
    public static int Clean(MemoryRegion region)
    {
        switch (region)
        {
            case MemoryRegion.WorkingSet: return MemoryList(MemoryEmptyWorkingSets);
            case MemoryRegion.ModifiedPageList: return MemoryList(MemoryFlushModifiedList);
            case MemoryRegion.StandbyList: return MemoryList(MemoryPurgeStandbyList);
            case MemoryRegion.StandbyListLowPriority: return MemoryList(MemoryPurgeLowPriorityStandbyList);
            case MemoryRegion.SystemFileCache:
                // The documented way to flush the cache: (SIZE_T)-1 for both sizes and no flags, which sets no
                // lasting minimum or maximum. It is the Win32 wrapper over SystemFileCacheInformationEx.
                return SetSystemFileCacheSize(nuint.MaxValue, nuint.MaxValue, 0) ? 0 : Win32Failure();
            case MemoryRegion.ModifiedFileCache: return FlushVolumes();
            case MemoryRegion.RegistryCache: return NtSetSystemInformation(SystemRegistryReconciliationInformation, IntPtr.Zero, 0);
            case MemoryRegion.CombineMemoryLists:
                var combine = new MEMORY_COMBINE_INFORMATION_EX();
                return NtSetSystemInformation(SystemCombinePhysicalMemoryInformation, ref combine, Marshal.SizeOf<MEMORY_COMBINE_INFORMATION_EX>());
            default: return 0;
        }
    }

    private static int MemoryList(int command) => NtSetSystemInformation(SystemMemoryListInformation, ref command, sizeof(int));

    /// Writes every volume's cached file data to disk, which is what frees the modified file cache. A volume
    /// that can't be opened for writing (a DVD drive, an empty card reader) is skipped.
    private static int FlushVolumes()
    {
        const uint GenericWrite = 0x40000000, ShareReadWrite = 0x3, OpenExisting = 3;
        var name = new char[260];
        var find = FindFirstVolumeW(name, name.Length);
        if (find == InvalidHandle) return Win32Failure();
        int flushed = 0, failure = AccessDenied;
        try
        {
            do
            {
                // "\\?\Volume{guid}\": without the last backslash the path names the volume itself.
                var path = new string(name, 0, Math.Max(0, Array.IndexOf(name, '\0'))).TrimEnd('\\');
                var volume = CreateFileW(path, GenericWrite, ShareReadWrite, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
                if (volume == InvalidHandle) { failure = Win32Failure(); continue; }
                if (FlushFileBuffers(volume)) flushed++;
                else failure = Win32Failure();
                CloseHandle(volume);
            }
            while (FindNextVolumeW(find, name, name.Length));
        }
        finally { FindVolumeClose(find); }
        return flushed > 0 ? 0 : failure;
    }

    private const int AccessDenied = unchecked((int)0x80070005);

    /// The last Win32 error as a (negative) HRESULT.
    private static int Win32Failure() => unchecked((int)(0x80070000 | ((uint)Marshal.GetLastWin32Error() & 0xFFFF)));
}
