using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace RustCommandCenter.Services;

public sealed class RamCleanOptions
{
    public bool WorkingSets { get; set; } = true;
    public bool StandbyList { get; set; } = true;
    public bool LowPriorityStandby { get; set; } = false;
    public bool ModifiedPageList { get; set; } = false;

    public static RamCleanOptions Quick => new()
    {
        WorkingSets = true,
        StandbyList = false,
        LowPriorityStandby = true,
        ModifiedPageList = false
    };

    public static RamCleanOptions Deep => new()
    {
        WorkingSets = true,
        StandbyList = true,
        LowPriorityStandby = true,
        ModifiedPageList = true
    };
}

public sealed class RamCleanResult
{
    public bool Success { get; set; }
    public double BeforeUsedGb { get; set; }
    public double AfterUsedGb { get; set; }
    public double FreedMb { get; set; }
    public double BeforePercent { get; set; }
    public double AfterPercent { get; set; }
    public bool IsElevated { get; set; }
    public List<string> AppliedSteps { get; set; } = new();
    public string Summary { get; set; } = string.Empty;
}

public sealed class MemoryCleanerService
{
    private const int SystemMemoryListInformation = 80;

    private const int MemoryEmptyWorkingSets = 2;
    private const int MemoryFlushModifiedList = 3;
    private const int MemoryPurgeStandbyList = 4;
    private const int MemoryPurgeLowPriorityStandbyList = 5;

    private const uint TOKEN_ADJUST_PRIVILEGES = 0x0020;
    private const uint TOKEN_QUERY = 0x0008;
    private const uint SE_PRIVILEGE_ENABLED = 0x00000002;
    private const int TokenElevationClass = 20;

    private const uint PROCESS_SET_QUOTA = 0x0100;
    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

    private const string SeProfileSingleProcessPrivilege = "SeProfileSingleProcessPrivilege";
    private const string SeIncreaseQuotaPrivilege = "SeIncreaseQuotaPrivilege";

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MEMORYSTATUSEX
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

    [StructLayout(LayoutKind.Sequential)]
    private struct LUID
    {
        public uint LowPart;
        public int HighPart;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LUID_AND_ATTRIBUTES
    {
        public LUID Luid;
        public uint Attributes;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TOKEN_PRIVILEGES
    {
        public uint PrivilegeCount;
        public LUID_AND_ATTRIBUTES Privileges;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TOKEN_ELEVATION
    {
        public int TokenIsElevated;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, int dwProcessId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool OpenProcessToken(IntPtr processHandle, uint desiredAccess, out IntPtr tokenHandle);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool LookupPrivilegeValue(string? lpSystemName, string lpName, out LUID lpLuid);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool AdjustTokenPrivileges(
        IntPtr tokenHandle,
        bool disableAllPrivileges,
        ref TOKEN_PRIVILEGES newState,
        uint bufferLength,
        IntPtr previousState,
        IntPtr returnLength);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool GetTokenInformation(
        IntPtr tokenHandle,
        int tokenInformationClass,
        out TOKEN_ELEVATION tokenInformation,
        int tokenInformationLength,
        out int returnLength);

    [DllImport("ntdll.dll")]
    private static extern int NtSetSystemInformation(
        int systemInformationClass,
        ref int systemInformation,
        int systemInformationLength);

    [DllImport("psapi.dll", SetLastError = true)]
    private static extern bool EmptyWorkingSet(IntPtr hProcess);

    public bool IsCurrentProcessElevated()
    {
        IntPtr token = IntPtr.Zero;
        try
        {
            if (!OpenProcessToken(GetCurrentProcess(), TOKEN_QUERY, out token))
                return false;

            return GetTokenInformation(token, TokenElevationClass, out var elevation, Marshal.SizeOf<TOKEN_ELEVATION>(), out _)
                && elevation.TokenIsElevated != 0;
        }
        catch
        {
            return false;
        }
        finally
        {
            if (token != IntPtr.Zero)
                CloseHandle(token);
        }
    }

    public async Task<RamCleanResult> CleanAsync(RamCleanOptions? options = null, CancellationToken ct = default)
    {
        options ??= new RamCleanOptions();
        ct.ThrowIfCancellationRequested();

        var isElevated = IsCurrentProcessElevated();
        var before = ReadMemoryStats();
        var appliedSteps = new List<string>();

        await Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();

            TryEnablePrivilege(SeProfileSingleProcessPrivilege);
            TryEnablePrivilege(SeIncreaseQuotaPrivilege);

            if (options.WorkingSets)
            {
                bool ntOk = TryNtMemoryListCommand(MemoryEmptyWorkingSets);
                if (ntOk)
                {
                    appliedSteps.Add("Çalışma Kümeleri (NT)");
                }
                else
                {
                    int trimmedCount = TrimAccessibleUserWorkingSets(ct);
                    if (trimmedCount > 0)
                    {
                        appliedSteps.Add($"Çalışma Kümeleri ({trimmedCount} süreç)");
                    }
                }
            }

            if (options.ModifiedPageList && TryNtMemoryListCommand(MemoryFlushModifiedList))
            {
                appliedSteps.Add("Değiştirilmiş Sayfalar");
            }

            if (options.StandbyList && TryNtMemoryListCommand(MemoryPurgeStandbyList))
            {
                appliedSteps.Add("Bekleme Listesi");
            }

            if (options.LowPriorityStandby && TryNtMemoryListCommand(MemoryPurgeLowPriorityStandbyList))
            {
                appliedSteps.Add("Düşük Öncelikli Bekleme");
            }

            // If nothing succeeded (e.g. non-elevated user selected only Standby/Modified),
            // still run safe user-process working set trim as a fallback.
            if (appliedSteps.Count == 0 && !isElevated)
            {
                int trimmedCount = TrimAccessibleUserWorkingSets(ct);
                if (trimmedCount > 0)
                {
                    appliedSteps.Add($"Kullanıcı Çalışma Kümeleri ({trimmedCount} süreç)");
                }
            }
        }, ct).ConfigureAwait(false);

        // Give Windows memory manager a brief moment to update physical memory counters
        await Task.Delay(250, ct).ConfigureAwait(false);

        var after = ReadMemoryStats();
        double freedBytes = before.UsedBytes > after.UsedBytes ? before.UsedBytes - after.UsedBytes : 0d;
        double freedMb = freedBytes / (1024d * 1024d);

        var result = new RamCleanResult
        {
            Success = appliedSteps.Count > 0,
            BeforeUsedGb = before.UsedGb,
            AfterUsedGb = after.UsedGb,
            FreedMb = freedMb,
            BeforePercent = before.UsedPercent,
            AfterPercent = after.UsedPercent,
            IsElevated = isElevated,
            AppliedSteps = appliedSteps
        };

        result.Summary = result.Success
            ? $"RAM temizlendi: +{result.FreedMb:N0} MB kazanıldı ({result.BeforeUsedGb:0.0} → {result.AfterUsedGb:0.0} GB)"
            : "RAM temizliği için en az bir seçenek seçin veya uygulamayı yönetici olarak çalıştırın.";

        return result;
    }

    public static string? FindMemReductExecutable()
    {
        var candidates = new List<string>
        {
            @"C:\Program Files\Mem Reduct\memreduct.exe",
            @"C:\Program Files (x86)\Mem Reduct\memreduct.exe"
        };

        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!string.IsNullOrWhiteSpace(localAppData))
        {
            candidates.Add(Path.Combine(localAppData, "Programs", "Mem Reduct", "memreduct.exe"));
        }

        foreach (var path in candidates)
        {
            try
            {
                if (File.Exists(path))
                    return path;
            }
            catch
            {
                // Ignore inaccessible paths
            }
        }

        // Check Desktop shortcut ("Mem Reduct.lnk") on user & public desktop
        var desktopDirs = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory)
        };

        foreach (var dir in desktopDirs)
        {
            if (string.IsNullOrWhiteSpace(dir))
                continue;

            try
            {
                var lnkPath = Path.Combine(dir, "Mem Reduct.lnk");
                if (File.Exists(lnkPath))
                {
                    var target = ResolveShortcutTarget(lnkPath);
                    if (!string.IsNullOrWhiteSpace(target) && File.Exists(target))
                        return target;
                }
            }
            catch
            {
                // Ignore shortcut resolution errors
            }
        }

        return null;
    }

    private static (double UsedBytes, double UsedGb, double UsedPercent) ReadMemoryStats()
    {
        var mem = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        if (!GlobalMemoryStatusEx(ref mem) || mem.ullTotalPhys == 0)
            return (0d, 0d, 0d);

        double total = mem.ullTotalPhys;
        double avail = mem.ullAvailPhys;
        double used = Math.Max(0d, total - avail);
        double usedGb = used / (1024d * 1024d * 1024d);
        double usedPercent = Math.Clamp((used / total) * 100d, 0d, 100d);

        return (used, usedGb, usedPercent);
    }

    private static bool TryEnablePrivilege(string privilegeName)
    {
        IntPtr token = IntPtr.Zero;
        try
        {
            if (!OpenProcessToken(GetCurrentProcess(), TOKEN_ADJUST_PRIVILEGES | TOKEN_QUERY, out token))
                return false;

            if (!LookupPrivilegeValue(null, privilegeName, out var luid))
                return false;

            var tp = new TOKEN_PRIVILEGES
            {
                PrivilegeCount = 1,
                Privileges = new LUID_AND_ATTRIBUTES
                {
                    Luid = luid,
                    Attributes = SE_PRIVILEGE_ENABLED
                }
            };

            if (!AdjustTokenPrivileges(token, false, ref tp, (uint)Marshal.SizeOf<TOKEN_PRIVILEGES>(), IntPtr.Zero, IntPtr.Zero))
                return false;

            // ERROR_NOT_ALL_ASSIGNED (1300) means the privilege was not held by the token
            return Marshal.GetLastWin32Error() == 0;
        }
        catch
        {
            return false;
        }
        finally
        {
            if (token != IntPtr.Zero)
                CloseHandle(token);
        }
    }

    private static bool TryNtMemoryListCommand(int command)
    {
        try
        {
            int cmd = command;
            int status = NtSetSystemInformation(SystemMemoryListInformation, ref cmd, sizeof(int));
            return status >= 0;
        }
        catch
        {
            return false;
        }
    }

    private static int TrimAccessibleUserWorkingSets(CancellationToken ct)
    {
        int trimmed = 0;

        try
        {
            if (EmptyWorkingSet(GetCurrentProcess()))
                trimmed++;
        }
        catch
        {
            // Ignore
        }

        Process[] processes;
        try
        {
            processes = Process.GetProcesses();
        }
        catch
        {
            return trimmed;
        }

        int currentPid = Environment.ProcessId;
        foreach (var proc in processes)
        {
            IntPtr hProc = IntPtr.Zero;
            try
            {
                if (ct.IsCancellationRequested)
                    break;

                int pid = proc.Id;
                if (pid <= 4 || pid == currentPid)
                    continue;

                hProc = OpenProcess(PROCESS_SET_QUOTA | PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
                if (hProc != IntPtr.Zero && EmptyWorkingSet(hProc))
                {
                    trimmed++;
                }
            }
            catch
            {
                // System/protected or exited processes are safely skipped
            }
            finally
            {
                if (hProc != IntPtr.Zero)
                    CloseHandle(hProc);
                proc.Dispose();
            }
        }

        return trimmed;
    }

    private static string? ResolveShortcutTarget(string shortcutPath)
    {
        IShellLinkW? link = null;
        try
        {
            link = (IShellLinkW)new ShellLinkCoClass();
            ((IPersistFile)link).Load(shortcutPath, 0);

            var sb = new StringBuilder(1024);
            link.GetPath(sb, sb.Capacity, IntPtr.Zero, 0);
            var target = sb.ToString().Trim();
            return string.IsNullOrWhiteSpace(target) ? null : target;
        }
        catch
        {
            return null;
        }
        finally
        {
            if (link is not null && Marshal.IsComObject(link))
            {
                Marshal.ReleaseComObject(link);
            }
        }
    }

    [ComImport]
    [Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLinkCoClass
    {
    }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("000214F9-0000-0000-C000-000000000046")]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cchMaxPath, IntPtr pfd, uint fFlags);
        void GetIDList(out IntPtr ppidl);
        void SetIDList(IntPtr pidl);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, int cchMaxName);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cchMaxPath);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cchMaxPath);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
        void GetHotkey(out short pwHotkey);
        void SetHotkey(short wHotkey);
        void GetShowCmd(out int piShowCmd);
        void SetShowCmd(int iShowCmd);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconPath, int cchIconPath, out int piIcon);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, uint dwReserved);
        void Resolve(IntPtr hwnd, uint fFlags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
    }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("0000010b-0000-0000-C000-000000000046")]
    private interface IPersistFile
    {
        void GetClassID(out Guid pClassID);
        [PreserveSig]
        int IsDirty();
        void Load([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, uint dwMode);
        void Save([MarshalAs(UnmanagedType.LPWStr)] string? pszFileName, [MarshalAs(UnmanagedType.Bool)] bool fRemember);
        void SaveCompleted([MarshalAs(UnmanagedType.LPWStr)] string? pszFileName);
        void GetCurFile([MarshalAs(UnmanagedType.LPWStr)] out string ppszFileName);
    }
}
