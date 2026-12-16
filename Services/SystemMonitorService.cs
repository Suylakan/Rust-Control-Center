using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text;

namespace RustCommandCenter.Services;

public enum ProcessSortField
{
    Cpu,
    Ram,
    Gpu,
    Name,
    Pid
}

public sealed class GpuInfo
{
    public string Name { get; set; } = string.Empty;
    public double UtilizationPercent { get; set; }
    public double VramUsedMb { get; set; }
    public double VramTotalMb { get; set; }
    public double TemperatureC { get; set; }
    public bool IsAvailable { get; set; }
    public string Source { get; set; } = "Windows";
}

public sealed class ProcessMetric
{
    public int Pid { get; set; }
    public string Name { get; set; } = string.Empty;
    public double CpuPercent { get; set; }
    public double RamMb { get; set; }
    public double GpuPercent { get; set; }
    public double GpuVramMb { get; set; }
    public string? ExecutablePath { get; set; }
}

public sealed class SystemSnapshot
{
    public double CpuPercent { get; set; }
    public int CpuCores { get; set; }
    public double RamUsedGb { get; set; }
    public double RamTotalGb { get; set; }
    public double RamPercent { get; set; }
    public double DiskFreeGb { get; set; }
    public double DiskTotalGb { get; set; }
    public double DiskUsedPercent { get; set; }
    public double NetworkDownKbps { get; set; }
    public double NetworkUpKbps { get; set; }
    public GpuInfo Gpu { get; set; } = new();
    public List<ProcessMetric> Processes { get; set; } = new();
}

public sealed class SystemMonitorService
{
    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
    private const int NvidiaSmiTimeoutMs = 1500;

    private readonly object _cpuLock = new();
    private ulong _prevIdle;
    private ulong _prevKernel;
    private ulong _prevUser;
    private bool _hasPrevCpu;

    private readonly object _procLock = new();
    private readonly Dictionary<int, (TimeSpan TotalProcessorTime, long TimestampTicks, string? ExePath)> _prevProcSamples = new();

    private readonly object _netLock = new();
    private long _prevNetBytesReceived;
    private long _prevNetBytesSent;
    private long _prevNetTimestampTicks;
    private bool _hasPrevNet;

    private readonly Lazy<string?> _nvidiaSmiPath;
    private string? _cachedFallbackGpuName;
    private bool _fallbackGpuQueried;

    public SystemMonitorService()
    {
        _nvidiaSmiPath = new Lazy<string?>(FindNvidiaSmiPath, LazyThreadSafetyMode.ExecutionAndPublication);
    }

    public bool IsNvidiaSmiAvailable => _nvidiaSmiPath.Value is not null;

    public string? NvidiaSmiPath => _nvidiaSmiPath.Value;

    [StructLayout(LayoutKind.Sequential)]
    private struct FILETIME
    {
        public uint dwLowDateTime;
        public uint dwHighDateTime;

        public ulong ToUInt64() => ((ulong)dwHighDateTime << 32) | dwLowDateTime;
    }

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

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DISPLAY_DEVICE
    {
        public int cb;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string DeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string DeviceString;
        public uint StateFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string DeviceID;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string DeviceKey;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemTimes(out FILETIME lpIdleTime, out FILETIME lpKernelTime, out FILETIME lpUserTime);

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, int dwProcessId);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool QueryFullProcessImageName(IntPtr hProcess, uint dwFlags, StringBuilder lpExeName, ref uint lpdwSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplayDevices(string? lpDevice, uint iDevNum, ref DISPLAY_DEVICE lpDisplayDevice, uint dwFlags);

    /// <summary>
    /// Collects a full system telemetry snapshot asynchronously without blocking the caller thread.
    /// </summary>
    public async Task<SystemSnapshot> CollectAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        var gpuTask = CollectGpuTelemetryAsync(ct);
        var hostTask = Task.Run(() => CollectHostAndProcesses(ct), ct);

        await Task.WhenAll(gpuTask, hostTask).ConfigureAwait(false);

        var (snapshot, processes) = hostTask.Result;
        var (gpuInfo, perProcessGpu) = gpuTask.Result;

        snapshot.Gpu = gpuInfo;

        if (perProcessGpu.Count > 0)
        {
            foreach (var proc in processes)
            {
                if (perProcessGpu.TryGetValue(proc.Pid, out var gpuUsage))
                {
                    proc.GpuPercent = gpuUsage.GpuPercent;
                    proc.GpuVramMb = gpuUsage.GpuVramMb;
                }
            }
        }

        snapshot.Processes = processes;
        return snapshot;
    }

    /// <summary>
    /// Sorts process metrics by the requested field and direction.
    /// </summary>
    public static List<ProcessMetric> SortProcesses(
        IEnumerable<ProcessMetric> list,
        ProcessSortField field,
        bool descending = true)
    {
        ArgumentNullException.ThrowIfNull(list);

        IOrderedEnumerable<ProcessMetric> ordered = field switch
        {
            ProcessSortField.Cpu => descending
                ? list.OrderByDescending(p => p.CpuPercent).ThenByDescending(p => p.RamMb)
                : list.OrderBy(p => p.CpuPercent).ThenBy(p => p.RamMb),

            ProcessSortField.Ram => descending
                ? list.OrderByDescending(p => p.RamMb).ThenByDescending(p => p.CpuPercent)
                : list.OrderBy(p => p.RamMb).ThenBy(p => p.CpuPercent),

            ProcessSortField.Gpu => descending
                ? list.OrderByDescending(p => p.GpuPercent).ThenByDescending(p => p.GpuVramMb).ThenByDescending(p => p.RamMb)
                : list.OrderBy(p => p.GpuPercent).ThenBy(p => p.GpuVramMb).ThenBy(p => p.RamMb),

            ProcessSortField.Name => descending
                ? list.OrderByDescending(p => p.Name, StringComparer.OrdinalIgnoreCase).ThenBy(p => p.Pid)
                : list.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ThenBy(p => p.Pid),

            ProcessSortField.Pid => descending
                ? list.OrderByDescending(p => p.Pid)
                : list.OrderBy(p => p.Pid),

            _ => list.OrderByDescending(p => p.CpuPercent)
        };

        return ordered.ToList();
    }

    public static (bool Success, string Message) TerminateProcess(int pid)
    {
        try
        {
            using var proc = Process.GetProcessById(pid);
            var name = proc.ProcessName;
            proc.Kill(entireProcessTree: false);
            return (true, $"'{name}' (PID {pid}) sonlandırıldı.");
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 5)
        {
            return (false, $"PID {pid} sonlandırılamadı: Erişim reddedildi (yönetici yetkisi gerekebilir).");
        }
        catch (UnauthorizedAccessException)
        {
            return (false, $"PID {pid} sonlandırılamadı: Erişim reddedildi (yönetici yetkisi gerekebilir).");
        }
        catch (Exception ex)
        {
            return (false, $"PID {pid} sonlandırılamadı: {ex.Message}");
        }
    }

    /// <summary>
    /// Legacy synchronous snapshot helper kept for compatibility while UI migrates to CollectAsync.
    /// </summary>
    public RustCommandCenter.Models.SystemSnapshot CaptureSnapshot()
    {
        var (snap, procs) = CollectHostAndProcesses(CancellationToken.None);

        var legacy = new RustCommandCenter.Models.SystemSnapshot
        {
            CpuPercent = snap.CpuPercent,
            LogicalCores = snap.CpuCores,
            RamUsedGb = snap.RamUsedGb,
            RamTotalGb = snap.RamTotalGb,
            RamPercent = snap.RamPercent,
            DiskFreeGb = snap.DiskFreeGb,
            DiskTotalGb = snap.DiskTotalGb,
            DiskUsedGb = Math.Max(0, snap.DiskTotalGb - snap.DiskFreeGb),
            DiskUsedPercent = snap.DiskUsedPercent,
            TopProcesses = procs
                .OrderByDescending(x => x.RamMb)
                .Take(20)
                .Select(x => new RustCommandCenter.Models.ProcessInfoItem
                {
                    Name = x.Name,
                    Pid = x.Pid,
                    RamMb = x.RamMb
                })
                .ToList()
        };

        return legacy;
    }

    private (SystemSnapshot Snapshot, List<ProcessMetric> Processes) CollectHostAndProcesses(CancellationToken ct)
    {
        var snapshot = new SystemSnapshot
        {
            CpuCores = Environment.ProcessorCount,
            CpuPercent = SampleTotalCpuPercent()
        };

        // RAM via GlobalMemoryStatusEx
        var mem = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        if (GlobalMemoryStatusEx(ref mem))
        {
            var totalBytes = (double)mem.ullTotalPhys;
            var availBytes = (double)mem.ullAvailPhys;
            var usedBytes = Math.Max(0, totalBytes - availBytes);

            snapshot.RamTotalGb = totalBytes / (1024d * 1024d * 1024d);
            snapshot.RamUsedGb = usedBytes / (1024d * 1024d * 1024d);
            snapshot.RamPercent = totalBytes > 0 ? Math.Clamp((usedBytes / totalBytes) * 100d, 0d, 100d) : 0d;
        }

        // System Disk (typically C:\)
        try
        {
            var root = Path.GetPathRoot(Environment.SystemDirectory);
            var driveName = string.IsNullOrWhiteSpace(root) ? "C" : root;
            var drive = new DriveInfo(driveName);
            if (drive.IsReady)
            {
                var total = (double)drive.TotalSize;
                var free = (double)drive.AvailableFreeSpace;
                var used = Math.Max(0, total - free);

                snapshot.DiskTotalGb = total / (1024d * 1024d * 1024d);
                snapshot.DiskFreeGb = free / (1024d * 1024d * 1024d);
                snapshot.DiskUsedPercent = total > 0 ? Math.Clamp((used / total) * 100d, 0d, 100d) : 0d;
            }
        }
        catch
        {
            // Ignore transient drive access errors
        }

        // Network Down/Up Speed (KB/s)
        var (downKbps, upKbps) = SampleNetworkSpeedKbps();
        snapshot.NetworkDownKbps = downKbps;
        snapshot.NetworkUpKbps = upKbps;

        // Per-process metrics
        var processes = SampleProcesses(ct);
        return (snapshot, processes);
    }

    public static string FormatNetworkSpeed(double kbps)
    {
        var safe = Math.Max(0d, kbps);
        return safe >= 1024d
            ? $"{safe / 1024d:0.0} MB/s"
            : $"{safe:0.0} KB/s";
    }

    private (double DownKbps, double UpKbps) SampleNetworkSpeedKbps()
    {
        long totalReceived = 0;
        long totalSent = 0;

        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up ||
                    ni.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                    ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel)
                {
                    continue;
                }

                try
                {
                    var stats = ni.GetIPv4Statistics();
                    totalReceived += stats.BytesReceived;
                    totalSent += stats.BytesSent;
                }
                catch
                {
                    // Skip virtual or transient adapters that do not expose IPv4 stats
                }
            }
        }
        catch
        {
            return (0d, 0d);
        }

        var nowTicks = Stopwatch.GetTimestamp();

        lock (_netLock)
        {
            if (!_hasPrevNet)
            {
                _prevNetBytesReceived = totalReceived;
                _prevNetBytesSent = totalSent;
                _prevNetTimestampTicks = nowTicks;
                _hasPrevNet = true;
                return (0d, 0d);
            }

            var elapsedSeconds = (nowTicks - _prevNetTimestampTicks) / (double)Stopwatch.Frequency;
            var downDelta = totalReceived >= _prevNetBytesReceived ? totalReceived - _prevNetBytesReceived : 0L;
            var upDelta = totalSent >= _prevNetBytesSent ? totalSent - _prevNetBytesSent : 0L;

            _prevNetBytesReceived = totalReceived;
            _prevNetBytesSent = totalSent;
            _prevNetTimestampTicks = nowTicks;

            if (elapsedSeconds <= 0.05)
                return (0d, 0d);

            var downKbps = (downDelta / 1024d) / elapsedSeconds;
            var upKbps = (upDelta / 1024d) / elapsedSeconds;
            return (downKbps, upKbps);
        }
    }

    private List<ProcessMetric> SampleProcesses(CancellationToken ct)
    {
        var allProcesses = Process.GetProcesses();
        var results = new List<ProcessMetric>(allProcesses.Length);
        var activePids = new HashSet<int>(allProcesses.Length);
        var coreCount = Math.Max(1, Environment.ProcessorCount);
        var tickFreq = (double)Stopwatch.Frequency;

        lock (_procLock)
        {
            foreach (var p in allProcesses)
            {
                try
                {
                    if (ct.IsCancellationRequested)
                        break;

                    var pid = p.Id;
                    activePids.Add(pid);

                    var name = p.ProcessName;
                    var ramMb = p.WorkingSet64 / (1024d * 1024d);
                    var nowTicks = Stopwatch.GetTimestamp();

                    double cpuPercent = 0d;
                    string? exePath = null;

                    if (_prevProcSamples.TryGetValue(pid, out var prev))
                    {
                        exePath = prev.ExePath;
                    }
                    else
                    {
                        exePath = TryQueryProcessImagePath(pid);
                    }

                    try
                    {
                        var totalCpu = p.TotalProcessorTime;
                        if (prev.TimestampTicks > 0)
                        {
                            var elapsedSeconds = (nowTicks - prev.TimestampTicks) / tickFreq;
                            if (elapsedSeconds > 0.001)
                            {
                                var cpuDeltaSeconds = (totalCpu - prev.TotalProcessorTime).TotalSeconds;
                                if (cpuDeltaSeconds > 0)
                                {
                                    cpuPercent = Math.Clamp((cpuDeltaSeconds / (elapsedSeconds * coreCount)) * 100d, 0d, 100d);
                                }
                            }
                        }

                        _prevProcSamples[pid] = (totalCpu, nowTicks, exePath);
                    }
                    catch
                    {
                        // Protected/system processes disallow TotalProcessorTime access
                        _prevProcSamples[pid] = (TimeSpan.Zero, 0, exePath);
                    }

                    results.Add(new ProcessMetric
                    {
                        Pid = pid,
                        Name = name,
                        CpuPercent = cpuPercent,
                        RamMb = ramMb,
                        ExecutablePath = exePath
                    });
                }
                catch
                {
                    // Process exited during enumeration or is inaccessible
                }
                finally
                {
                    p.Dispose();
                }
            }

            // Prune exited PIDs so cache stays bounded
            if (_prevProcSamples.Count > activePids.Count)
            {
                var stale = new List<int>();
                foreach (var key in _prevProcSamples.Keys)
                {
                    if (!activePids.Contains(key))
                        stale.Add(key);
                }

                foreach (var key in stale)
                    _prevProcSamples.Remove(key);
            }
        }

        return results;
    }

    private double SampleTotalCpuPercent()
    {
        if (!GetSystemTimes(out var idleFt, out var kernelFt, out var userFt))
            return 0d;

        var idle = idleFt.ToUInt64();
        var kernel = kernelFt.ToUInt64();
        var user = userFt.ToUInt64();

        lock (_cpuLock)
        {
            if (!_hasPrevCpu)
            {
                _prevIdle = idle;
                _prevKernel = kernel;
                _prevUser = user;
                _hasPrevCpu = true;
                return 0d;
            }

            var idleDelta = idle >= _prevIdle ? idle - _prevIdle : 0;
            var kernelDelta = kernel >= _prevKernel ? kernel - _prevKernel : 0;
            var userDelta = user >= _prevUser ? user - _prevUser : 0;

            _prevIdle = idle;
            _prevKernel = kernel;
            _prevUser = user;

            var total = kernelDelta + userDelta;
            if (total == 0)
                return 0d;

            var busy = total > idleDelta ? total - idleDelta : 0;
            return Math.Clamp((double)busy / total * 100d, 0d, 100d);
        }
    }

    private async Task<(GpuInfo Gpu, Dictionary<int, (double GpuPercent, double GpuVramMb)> PerProcessGpu)> CollectGpuTelemetryAsync(CancellationToken ct)
    {
        var smiPath = _nvidiaSmiPath.Value;
        var perProc = new Dictionary<int, (double GpuPercent, double GpuVramMb)>();

        if (smiPath is not null)
        {
            var gpuQueryTask = RunProcessWithTimeoutAsync(
                smiPath,
                "--query-gpu=name,utilization.gpu,memory.used,memory.total,temperature.gpu --format=csv,noheader,nounits",
                NvidiaSmiTimeoutMs,
                ct);

            var pmonTask = RunProcessWithTimeoutAsync(
                smiPath,
                "pmon -c 1 -s um",
                NvidiaSmiTimeoutMs,
                ct);

            await Task.WhenAll(gpuQueryTask, pmonTask).ConfigureAwait(false);

            var gpuOutput = gpuQueryTask.Result;
            var pmonOutput = pmonTask.Result;

            if (!string.IsNullOrWhiteSpace(pmonOutput))
            {
                ParseNvidiaPmonOutput(pmonOutput, perProc);
            }

            if (!string.IsNullOrWhiteSpace(gpuOutput) && TryParseNvidiaGpuQuery(gpuOutput, out var nvidiaGpu))
            {
                return (nvidiaGpu, perProc);
            }
        }

        var fallbackName = await GetFallbackGpuNameAsync(ct).ConfigureAwait(false);
        return (new GpuInfo
        {
            Name = fallbackName,
            UtilizationPercent = 0d,
            VramUsedMb = 0d,
            VramTotalMb = 0d,
            TemperatureC = 0d,
            IsAvailable = false,
            Source = "Windows"
        }, perProc);
    }

    private static bool TryParseNvidiaGpuQuery(string output, out GpuInfo gpu)
    {
        gpu = new GpuInfo();

        using var reader = new StringReader(output);
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            if (string.IsNullOrWhiteSpace(line))
                continue;

            var parts = line.Split(',');
            if (parts.Length < 5)
                continue;

            var name = parts[0].Trim();
            if (string.IsNullOrEmpty(name))
                continue;

            gpu = new GpuInfo
            {
                Name = name,
                UtilizationPercent = Math.Clamp(ParseNvidiaDouble(parts[1]), 0d, 100d),
                VramUsedMb = Math.Max(0d, ParseNvidiaDouble(parts[2])),
                VramTotalMb = Math.Max(0d, ParseNvidiaDouble(parts[3])),
                TemperatureC = Math.Max(0d, ParseNvidiaDouble(parts[4])),
                IsAvailable = true,
                Source = "NVIDIA"
            };
            return true;
        }

        return false;
    }

    private static void ParseNvidiaPmonOutput(
        string output,
        Dictionary<int, (double GpuPercent, double GpuVramMb)> target)
    {
        int pidCol = 1;
        int smCol = 3;
        int fbCol = 9;
        bool headerParsed = false;

        using var reader = new StringReader(output);
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            var trimmed = line.Trim();
            if (string.IsNullOrEmpty(trimmed))
                continue;

            if (trimmed.StartsWith('#'))
            {
                if (!headerParsed)
                {
                    var headerTokens = trimmed.TrimStart('#')
                        .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

                    for (int i = 0; i < headerTokens.Length; i++)
                    {
                        var col = headerTokens[i].ToLowerInvariant();
                        if (col == "pid") pidCol = i;
                        else if (col == "sm") smCol = i;
                        else if (col == "fb") fbCol = i;
                    }

                    headerParsed = true;
                }

                continue;
            }

            var tokens = trimmed.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length <= pidCol)
                continue;

            if (!int.TryParse(tokens[pidCol], NumberStyles.Integer, CultureInfo.InvariantCulture, out var pid) || pid <= 0)
                continue;

            var sm = smCol < tokens.Length ? Math.Clamp(ParseNvidiaDouble(tokens[smCol]), 0d, 100d) : 0d;
            var fb = fbCol < tokens.Length ? Math.Max(0d, ParseNvidiaDouble(tokens[fbCol])) : 0d;

            if (target.TryGetValue(pid, out var existing))
            {
                target[pid] = (
                    Math.Clamp(existing.GpuPercent + sm, 0d, 100d),
                    existing.GpuVramMb + fb);
            }
            else
            {
                target[pid] = (sm, fb);
            }
        }
    }

    private static double ParseNvidiaDouble(string raw)
    {
        var s = raw.Trim();
        if (string.IsNullOrEmpty(s) ||
            s == "-" ||
            s.Equals("N/A", StringComparison.OrdinalIgnoreCase) ||
            s.Contains("N/A", StringComparison.OrdinalIgnoreCase) ||
            s.Contains("Not Supported", StringComparison.OrdinalIgnoreCase))
        {
            return 0d;
        }

        return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var val) && !double.IsNaN(val) && !double.IsInfinity(val)
            ? val
            : 0d;
    }

    private async Task<string> GetFallbackGpuNameAsync(CancellationToken ct)
    {
        if (_fallbackGpuQueried)
            return _cachedFallbackGpuName ?? "Bilinmeyen GPU";

        string? detected = null;

        // Primary fallback: Win32_VideoController via PowerShell CIM (cached once)
        var cimOut = await RunProcessWithTimeoutAsync(
            "powershell.exe",
            "-NoProfile -NonInteractive -Command \"(Get-CimInstance Win32_VideoController | Select-Object -First 1 -ExpandProperty Name)\"",
            NvidiaSmiTimeoutMs,
            ct).ConfigureAwait(false);

        if (!string.IsNullOrWhiteSpace(cimOut))
        {
            detected = cimOut.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim();
        }

        // Fast Win32 fallback if PowerShell is unavailable or timed out
        if (string.IsNullOrWhiteSpace(detected))
        {
            detected = TryGetDisplayDeviceName();
        }

        _cachedFallbackGpuName = string.IsNullOrWhiteSpace(detected) ? "GPU Algılanamadı" : detected;
        _fallbackGpuQueried = true;
        return _cachedFallbackGpuName;
    }

    private static string? TryGetDisplayDeviceName()
    {
        try
        {
            var device = new DISPLAY_DEVICE { cb = Marshal.SizeOf<DISPLAY_DEVICE>() };
            if (EnumDisplayDevices(null, 0, ref device, 0) && !string.IsNullOrWhiteSpace(device.DeviceString))
            {
                return device.DeviceString.Trim();
            }
        }
        catch
        {
            // Ignore display enumeration errors
        }

        return null;
    }

    private static string? TryQueryProcessImagePath(int pid)
    {
        if (pid <= 4)
            return null;

        IntPtr handle = IntPtr.Zero;
        try
        {
            handle = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (handle == IntPtr.Zero)
                return null;

            uint capacity = 1024;
            var sb = new StringBuilder((int)capacity);
            return QueryFullProcessImageName(handle, 0, sb, ref capacity)
                ? sb.ToString(0, (int)capacity)
                : null;
        }
        catch
        {
            return null;
        }
        finally
        {
            if (handle != IntPtr.Zero)
                CloseHandle(handle);
        }
    }

    private static string? FindNvidiaSmiPath()
    {
        const string sys32Path = @"C:\Windows\System32\nvidia-smi.exe";
        if (File.Exists(sys32Path))
            return sys32Path;

        const string programFilesPath = @"C:\Program Files\NVIDIA Corporation\NVSMI\nvidia-smi.exe";
        if (File.Exists(programFilesPath))
            return programFilesPath;

        var pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (!string.IsNullOrWhiteSpace(pathEnv))
        {
            foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                try
                {
                    var candidate = Path.Combine(dir.Trim(), "nvidia-smi.exe");
                    if (File.Exists(candidate))
                        return candidate;
                }
                catch
                {
                    // Ignore malformed PATH entries
                }
            }
        }

        return null;
    }

    private static async Task<string?> RunProcessWithTimeoutAsync(
        string fileName,
        string arguments,
        int timeoutMs,
        CancellationToken ct)
    {
        using var proc = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8
            }
        };

        try
        {
            if (!proc.Start())
                return null;

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(timeoutMs);

            var readTask = proc.StandardOutput.ReadToEndAsync(timeoutCts.Token);
            await proc.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
            var output = await readTask.ConfigureAwait(false);

            return proc.ExitCode == 0 ? output : null;
        }
        catch
        {
            try
            {
                if (!proc.HasExited)
                    proc.Kill(entireProcessTree: true);
            }
            catch
            {
                // Best-effort cleanup
            }

            return null;
        }
    }
}
