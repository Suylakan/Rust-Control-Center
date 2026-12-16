using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace RustCommandCenter.Services;

public sealed class LockingProcessInfo
{
    public int Pid { get; set; }
    public string ProcessName { get; set; } = string.Empty;
    public string AppType { get; set; } = string.Empty;
    public string? ExecutablePath { get; set; }
}

public sealed class FileLocksmithService
{
    private const int ErrorSuccess = 0;
    private const int ErrorMoreData = 234;
    private const int CchRmSessionKey = 32;
    private const int CchRmMaxAppName = 255;
    private const int CchRmMaxSvcName = 63;
    private const int MaxFolderFiles = 200;

    [StructLayout(LayoutKind.Sequential)]
    private struct RM_UNIQUE_PROCESS
    {
        public int dwProcessId;
        public FILETIME ProcessStartTime;
    }

    private enum RM_APP_TYPE
    {
        RmUnknownApp = 0,
        RmMainWindow = 1,
        RmOtherWindow = 2,
        RmService = 3,
        RmExplorer = 4,
        RmConsole = 5,
        RmCritical = 1000
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct RM_PROCESS_INFO
    {
        public RM_UNIQUE_PROCESS Process;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = CchRmMaxAppName + 1)]
        public string strAppName;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = CchRmMaxSvcName + 1)]
        public string strServiceShortName;

        public RM_APP_TYPE ApplicationType;
        public uint AppStatus;
        public uint TSSessionId;

        [MarshalAs(UnmanagedType.Bool)]
        public bool bRestartable;
    }

    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    private static extern int RmStartSession(
        out uint pSessionHandle,
        int dwSessionFlags,
        [Out] char[] strSessionKey);

    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    private static extern int RmRegisterResources(
        uint pSessionHandle,
        uint nFiles,
        string[] rgsFileNames,
        uint nApplications,
        [In] RM_UNIQUE_PROCESS[]? rgApplications,
        uint nServices,
        string[]? rgsServiceNames);

    [DllImport("rstrtmgr.dll")]
    private static extern int RmGetList(
        uint dwSessionHandle,
        out uint pnProcInfoNeeded,
        ref uint pnProcInfo,
        [In, Out] RM_PROCESS_INFO[]? rgAffectedApps,
        ref uint lpdwRebootReasons);

    [DllImport("rstrtmgr.dll")]
    private static extern int RmEndSession(uint pSessionHandle);

    public Task<List<LockingProcessInfo>> FindLockingProcessesAsync(string path, CancellationToken ct = default)
    {
        return Task.Run(() => FindLockingProcessesCore(path, ct), ct);
    }

    public (bool Ok, string Msg) KillLockingProcess(int pid)
    {
        if (pid <= 0)
            return (false, "Geçersiz işlem kimliği (PID).");

        if (pid == Environment.ProcessId)
            return (false, "Rust Command Center kendi işlemini sonlandıramaz.");

        try
        {
            using var process = Process.GetProcessById(pid);
            var processName = process.ProcessName;

            if (process.HasExited)
                return (true, $"İşlem zaten sonlanmış: {processName} (PID {pid}).");

            process.Kill(entireProcessTree: false);
            var exited = process.WaitForExit(3000);

            return exited
                ? (true, $"İşlem sonlandırıldı: {processName} (PID {pid}).")
                : (true, $"Sonlandırma sinyali gönderildi: {processName} (PID {pid}).");
        }
        catch (ArgumentException)
        {
            return (true, $"İşlem (PID {pid}) artık çalışmıyor.");
        }
        catch (Win32Exception ex)
        {
            return (false, $"İşlem (PID {pid}) sonlandırılamadı (Yönetici izni gerekebilir): {ex.Message}");
        }
        catch (InvalidOperationException)
        {
            return (true, $"İşlem (PID {pid}) zaten sonlandı.");
        }
        catch (Exception ex)
        {
            return (false, $"İşlem (PID {pid}) sonlandırılırken hata oluştu: {ex.Message}");
        }
    }

    private static List<LockingProcessInfo> FindLockingProcessesCore(string path, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        if (string.IsNullOrWhiteSpace(path))
            return new List<LockingProcessInfo>();

        var targetFiles = CollectTargetFiles(path.Trim(), ct);
        if (targetFiles.Length == 0)
            return new List<LockingProcessInfo>();

        var sessionKey = new char[CchRmSessionKey + 1];
        var startResult = RmStartSession(out var sessionHandle, 0, sessionKey);
        if (startResult != ErrorSuccess)
            throw new Win32Exception(startResult, $"Restart Manager oturumu başlatılamadı (Hata kodu: {startResult}).");

        try
        {
            ct.ThrowIfCancellationRequested();

            var registerResult = RmRegisterResources(
                sessionHandle,
                (uint)targetFiles.Length,
                targetFiles,
                0,
                null,
                0,
                null);

            if (registerResult != ErrorSuccess)
                throw new Win32Exception(registerResult, $"Kaynaklar kaydedilemedi (Hata kodu: {registerResult}).");

            uint procInfoNeeded = 0;
            uint procInfoCount = 0;
            uint rebootReasons = 0;
            RM_PROCESS_INFO[]? processInfos = null;

            for (var attempt = 0; attempt < 3; attempt++)
            {
                ct.ThrowIfCancellationRequested();

                var listResult = RmGetList(
                    sessionHandle,
                    out procInfoNeeded,
                    ref procInfoCount,
                    processInfos,
                    ref rebootReasons);

                if (listResult == ErrorMoreData)
                {
                    if (procInfoNeeded == 0)
                        return new List<LockingProcessInfo>();

                    procInfoCount = procInfoNeeded;
                    processInfos = new RM_PROCESS_INFO[procInfoCount];
                    continue;
                }

                if (listResult != ErrorSuccess)
                    throw new Win32Exception(listResult, $"Kilitleyen işlemler alınamadı (Hata kodu: {listResult}).");

                break;
            }

            if (processInfos is null || procInfoCount == 0)
                return new List<LockingProcessInfo>();

            var seenPids = new HashSet<int>();
            var results = new List<LockingProcessInfo>((int)procInfoCount);

            for (var i = 0; i < procInfoCount; i++)
            {
                ct.ThrowIfCancellationRequested();

                var info = processInfos[i];
                var pid = info.Process.dwProcessId;
                if (pid <= 0 || !seenPids.Add(pid))
                    continue;

                var (resolvedName, exePath) = TryResolveProcessMetadata(pid, info.strAppName);

                results.Add(new LockingProcessInfo
                {
                    Pid = pid,
                    ProcessName = resolvedName,
                    AppType = FormatAppType(info.ApplicationType),
                    ExecutablePath = exePath
                });
            }

            results.Sort((a, b) =>
            {
                var cmp = StringComparer.OrdinalIgnoreCase.Compare(a.ProcessName, b.ProcessName);
                return cmp != 0 ? cmp : a.Pid.CompareTo(b.Pid);
            });

            return results;
        }
        finally
        {
            _ = RmEndSession(sessionHandle);
        }
    }

    private static string[] CollectTargetFiles(string path, CancellationToken ct)
    {
        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(path);
        }
        catch
        {
            return Array.Empty<string>();
        }

        if (File.Exists(fullPath))
            return new[] { fullPath };

        if (!Directory.Exists(fullPath))
            return Array.Empty<string>();

        var files = new List<string>(Math.Min(MaxFolderFiles, 64));
        var queue = new Queue<string>();
        queue.Enqueue(fullPath);

        while (queue.Count > 0 && files.Count < MaxFolderFiles)
        {
            ct.ThrowIfCancellationRequested();
            var currentDir = queue.Dequeue();

            try
            {
                foreach (var file in Directory.EnumerateFiles(currentDir))
                {
                    ct.ThrowIfCancellationRequested();
                    files.Add(file);
                    if (files.Count >= MaxFolderFiles)
                        break;
                }
            }
            catch (UnauthorizedAccessException)
            {
                // Skip protected directories
            }
            catch (DirectoryNotFoundException)
            {
                // Directory vanished during scan
            }
            catch (PathTooLongException)
            {
                // Skip overly long paths
            }
            catch (IOException)
            {
                // Skip inaccessible directories
            }

            if (files.Count >= MaxFolderFiles)
                break;

            try
            {
                foreach (var subDir in Directory.EnumerateDirectories(currentDir))
                {
                    ct.ThrowIfCancellationRequested();
                    queue.Enqueue(subDir);
                }
            }
            catch (UnauthorizedAccessException)
            {
                // Skip protected directories
            }
            catch (DirectoryNotFoundException)
            {
                // Directory vanished during scan
            }
            catch (PathTooLongException)
            {
                // Skip overly long paths
            }
            catch (IOException)
            {
                // Skip inaccessible directories
            }
        }

        return files.ToArray();
    }

    private static (string ProcessName, string? ExecutablePath) TryResolveProcessMetadata(int pid, string? rmAppName)
    {
        var fallbackName = string.IsNullOrWhiteSpace(rmAppName) ? $"PID {pid}" : rmAppName.Trim();
        string? exePath = null;

        try
        {
            using var proc = Process.GetProcessById(pid);
            if (!string.IsNullOrWhiteSpace(proc.ProcessName) && string.IsNullOrWhiteSpace(rmAppName))
            {
                fallbackName = proc.ProcessName;
            }

            try
            {
                exePath = proc.MainModule?.FileName;
            }
            catch
            {
                // Elevated or protected system processes may deny MainModule access
            }
        }
        catch
        {
            // Process may have exited or denied access
        }

        return (fallbackName, exePath);
    }

    private static string FormatAppType(RM_APP_TYPE appType)
    {
        return appType switch
        {
            RM_APP_TYPE.RmMainWindow => "Uygulama",
            RM_APP_TYPE.RmOtherWindow => "Pencere",
            RM_APP_TYPE.RmService => "Windows Hizmeti",
            RM_APP_TYPE.RmExplorer => "Dosya Gezgini",
            RM_APP_TYPE.RmConsole => "Konsol",
            RM_APP_TYPE.RmCritical => "Kritik Sistem",
            _ => "Bilinmiyor"
        };
    }
}
