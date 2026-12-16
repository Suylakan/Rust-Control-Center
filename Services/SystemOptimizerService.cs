using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace RustCommandCenter.Services;

public sealed class PowerPlanInfo
{
    public string Guid { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public bool IsActive { get; set; }
}

public sealed class StartupAppInfo
{
    public string Name { get; set; } = string.Empty;
    public string Command { get; set; } = string.Empty;
    public bool IsEnabled { get; set; } = true;
}

public sealed class ListeningPortInfo
{
    public string Protocol { get; set; } = "TCP";
    public string LocalAddress { get; set; } = string.Empty;
    public int Port { get; set; }
    public int Pid { get; set; }
    public string ProcessName { get; set; } = string.Empty;
}

public sealed class CleanupCategoryInfo
{
    public string Name { get; set; } = string.Empty;
    public string Path { get; set; } = string.Empty;
    public double SizeMb { get; set; }
    public int FileCount { get; set; }
}

public sealed class CleanupScanResult
{
    public double TempMb { get; set; }
    public double WindowsTempMb { get; set; }
    public double CrashDumpsMb { get; set; }
    public double WerMb { get; set; }
    public double NpmCacheMb { get; set; }
    public double TotalMb { get; set; }
    public int TotalFiles { get; set; }
    public List<CleanupCategoryInfo> Categories { get; set; } = new();
}

public sealed class DeepCleanTarget
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string PathOrTool { get; set; } = string.Empty;
    public double SizeMb { get; set; }
    public bool IsSelected { get; set; }
    public bool RequiresAdmin { get; set; }
    public string Description { get; set; } = string.Empty;
}

public sealed class LocalAiStatus
{
    public bool LmStudioInstalled { get; set; }
    public string? LmStudioPath { get; set; }
    public bool LmStudioRunning { get; set; }
    public List<string> LmStudioModels { get; set; } = new();

    public bool OllamaInstalled { get; set; }
    public string? OllamaPath { get; set; }
    public bool OllamaRunning { get; set; }
    public List<string> OllamaModels { get; set; } = new();
}

public sealed class HardwareHealthSummary
{
    public string BatteryStatus { get; set; } = string.Empty;
    public int BatteryPercent { get; set; }
    public string PowerSource { get; set; } = string.Empty;
    public string SsdHealth { get; set; } = string.Empty;
    public string ActiveAdapter { get; set; } = string.Empty;
    public string LocalIp { get; set; } = string.Empty;
    public string DnsServers { get; set; } = string.Empty;
    public long PingCloudflareMs { get; set; } = -1;
    public long PingGoogleMs { get; set; } = -1;
}

public sealed class SystemOptimizerService
{
    private const string RunSubKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string StartupApprovedRunSubKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    private const int LocalAiPingTimeoutMs = 800;

    private static readonly Regex PowerPlanRegex = new(
        @"([0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})\s+\(([^)]+)\)\s*(\*)?",
        RegexOptions.Compiled);

    private static readonly HttpClient SharedHttpClient = new();

    // -------------------------------------------------------------------------
    // Power Plans
    // -------------------------------------------------------------------------

    public List<PowerPlanInfo> GetPowerPlans()
    {
        var plans = new List<PowerPlanInfo>();

        var result = RunProcessSync("powercfg.exe", "/list", timeoutMs: 5000);
        if (!result.Success || string.IsNullOrWhiteSpace(result.StdOut))
            return plans;

        using var reader = new StringReader(result.StdOut);
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            var match = PowerPlanRegex.Match(line);
            if (!match.Success)
                continue;

            plans.Add(new PowerPlanInfo
            {
                Guid = match.Groups[1].Value.Trim(),
                Name = match.Groups[2].Value.Trim(),
                IsActive = match.Groups[3].Success
            });
        }

        return plans;
    }

    public async Task<(bool Ok, string Msg)> SetPowerPlanAsync(string guid, CancellationToken ct = default)
    {
        if (!Guid.TryParse(guid?.Trim(), out var parsedGuid))
            return (false, "Geçersiz güç planı GUID değeri.");

        var normalizedGuid = parsedGuid.ToString("D");
        var result = await RunProcessAsync("powercfg.exe", $"/setactive {normalizedGuid}", timeoutMs: 5000, ct)
            .ConfigureAwait(false);

        if (result.Success)
            return (true, $"Güç planı etkinleştirildi ({normalizedGuid}).");

        if (!ElevationService.IsAdministrator())
        {
            var elevated = await ElevationService
                .RunElevatedProcessAsync("powercfg.exe", $"/setactive {normalizedGuid}", ct)
                .ConfigureAwait(false);

            if (elevated.Ok)
                return (true, $"Güç planı yönetici izniyle etkinleştirildi ({normalizedGuid}).");

            if (elevated.Cancelled)
                return (false, "Güç planı değiştirme iptal edildi (yönetici izni reddedildi).");

            return (false, $"Güç planı değiştirilemedi: {elevated.Output}");
        }

        var err = string.IsNullOrWhiteSpace(result.StdErr) ? result.StdOut : result.StdErr;
        return (false, string.IsNullOrWhiteSpace(err)
            ? $"Güç planı değiştirilemedi (çıkış kodu {result.ExitCode})."
            : $"Güç planı değiştirilemedi: {err.Trim()}");
    }

    // -------------------------------------------------------------------------
    // Startup Apps (HKCU Run + StartupApproved\Run)
    // -------------------------------------------------------------------------

    public List<StartupAppInfo> GetStartupApps()
    {
        var apps = new List<StartupAppInfo>();

        try
        {
            using var runKey = Registry.CurrentUser.OpenSubKey(RunSubKeyPath, writable: false);
            if (runKey is null)
                return apps;

            using var approvedKey = Registry.CurrentUser.OpenSubKey(StartupApprovedRunSubKeyPath, writable: false);

            foreach (var name in runKey.GetValueNames())
            {
                if (string.IsNullOrWhiteSpace(name))
                    continue;

                var command = runKey.GetValue(name)?.ToString() ?? string.Empty;
                var isEnabled = true;

                if (approvedKey?.GetValue(name) is byte[] approvedBytes && approvedBytes.Length > 0)
                {
                    // Windows StartupApproved binary format: even first byte (e.g. 0x02, 0x06) = enabled,
                    // odd first byte (e.g. 0x03, 0x07) = disabled.
                    isEnabled = (approvedBytes[0] & 0x01) == 0;
                }

                apps.Add(new StartupAppInfo
                {
                    Name = name,
                    Command = command,
                    IsEnabled = isEnabled
                });
            }

            apps.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        }
        catch
        {
            // Return whatever was collected safely
        }

        return apps;
    }

    public (bool Ok, string Msg) SetStartupAppEnabled(string name, bool enabled)
    {
        if (string.IsNullOrWhiteSpace(name))
            return (false, "Başlangıç uygulaması adı boş olamaz.");

        try
        {
            using var approvedKey = Registry.CurrentUser.CreateSubKey(StartupApprovedRunSubKeyPath, writable: true);
            if (approvedKey is null)
                return (false, "StartupApproved kayıt defteri anahtarı açılamadı.");

            // Standard 12-byte StartupApproved value: 0x02 = enabled, 0x03 = disabled
            var value = new byte[12];
            value[0] = enabled ? (byte)0x02 : (byte)0x03;

            approvedKey.SetValue(name, value, RegistryValueKind.Binary);
            return (true, enabled
                ? $"'{name}' başlangıçta etkinleştirildi."
                : $"'{name}' başlangıçta devre dışı bırakıldı.");
        }
        catch (Exception ex)
        {
            return (false, $"'{name}' başlangıç durumu güncellenemedi: {ex.Message}");
        }
    }

    // -------------------------------------------------------------------------
    // Listening TCP Ports
    // -------------------------------------------------------------------------

    public async Task<List<ListeningPortInfo>> GetListeningPortsAsync(CancellationToken ct = default)
    {
        var result = await RunProcessAsync("netstat.exe", "-ano -p tcp", timeoutMs: 8000, ct)
            .ConfigureAwait(false);

        if (!result.Success || string.IsNullOrWhiteSpace(result.StdOut))
            return new List<ListeningPortInfo>();

        return await Task.Run(() => ParseNetstatListeningPorts(result.StdOut, ct), ct)
            .ConfigureAwait(false);
    }

    private static List<ListeningPortInfo> ParseNetstatListeningPorts(string output, CancellationToken ct)
    {
        var ports = new List<ListeningPortInfo>();
        var pidNameCache = new Dictionary<int, string>();

        using var reader = new StringReader(output);
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            if (ct.IsCancellationRequested)
                break;

            var trimmed = line.Trim();
            if (string.IsNullOrEmpty(trimmed) || !trimmed.StartsWith("TCP", StringComparison.OrdinalIgnoreCase))
                continue;

            var tokens = trimmed.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length < 5)
                continue;

            var state = tokens[3];
            if (!state.Equals("LISTENING", StringComparison.OrdinalIgnoreCase))
                continue;

            var localEndpoint = tokens[1];
            var lastColon = localEndpoint.LastIndexOf(':');
            if (lastColon <= 0 || lastColon >= localEndpoint.Length - 1)
                continue;

            var address = localEndpoint[..lastColon];
            var portText = localEndpoint[(lastColon + 1)..];

            if (!int.TryParse(portText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var port))
                continue;

            if (!int.TryParse(tokens[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out var pid))
                continue;

            var procName = ResolveProcessName(pid, pidNameCache);

            ports.Add(new ListeningPortInfo
            {
                Protocol = "TCP",
                LocalAddress = address,
                Port = port,
                Pid = pid,
                ProcessName = procName
            });
        }

        ports.Sort((a, b) =>
        {
            var cmp = a.Port.CompareTo(b.Port);
            if (cmp != 0) return cmp;
            cmp = string.Compare(a.LocalAddress, b.LocalAddress, StringComparison.OrdinalIgnoreCase);
            return cmp != 0 ? cmp : a.Pid.CompareTo(b.Pid);
        });

        return ports;
    }

    private static string ResolveProcessName(int pid, Dictionary<int, string> cache)
    {
        if (cache.TryGetValue(pid, out var cached))
            return cached;

        string name;
        if (pid == 0)
        {
            name = "System Idle";
        }
        else if (pid == 4)
        {
            name = "System";
        }
        else
        {
            try
            {
                using var proc = Process.GetProcessById(pid);
                name = proc.ProcessName;
            }
            catch
            {
                name = "Bilinmiyor";
            }
        }

        cache[pid] = name;
        return name;
    }

    // -------------------------------------------------------------------------
    // Cleanup & Maintenance
    // -------------------------------------------------------------------------

    public Task<CleanupScanResult> ScanCleanableAsync(CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            var targets = GetCleanableTargets();
            var scan = new CleanupScanResult();

            foreach (var target in targets)
            {
                ct.ThrowIfCancellationRequested();

                long bytes = 0;
                int files = 0;
                foreach (var dir in target.Paths)
                {
                    var (dirBytes, dirFiles) = MeasureDirectorySafe(dir, ct);
                    bytes += dirBytes;
                    files += dirFiles;
                }

                var mb = bytes / (1024d * 1024d);
                scan.TotalFiles += files;
                scan.Categories.Add(new CleanupCategoryInfo
                {
                    Name = target.DisplayName,
                    Path = string.Join("; ", target.Paths),
                    SizeMb = Math.Round(mb, 2),
                    FileCount = files
                });

                switch (target.Key)
                {
                    case "temp":
                        scan.TempMb = Math.Round(mb, 2);
                        break;
                    case "win-temp":
                        scan.WindowsTempMb = Math.Round(mb, 2);
                        break;
                    case "crashdumps":
                        scan.CrashDumpsMb = Math.Round(mb, 2);
                        break;
                    case "wer":
                        scan.WerMb = Math.Round(mb, 2);
                        break;
                    case "npm-cache":
                        scan.NpmCacheMb = Math.Round(mb, 2);
                        break;
                }
            }

            scan.TotalMb = Math.Round(
                scan.TempMb + scan.WindowsTempMb + scan.CrashDumpsMb + scan.WerMb + scan.NpmCacheMb,
                2);

            return scan;
        }, ct);
    }

    public async Task<string> RunQuickCleanAsync(CancellationToken ct = default)
    {
        var (freedBytes, deletedFiles, skippedFiles) = await Task.Run(() =>
        {
            long totalFreed = 0;
            int totalDeleted = 0;
            int totalSkipped = 0;

            foreach (var target in GetCleanableTargets())
            {
                ct.ThrowIfCancellationRequested();

                foreach (var dir in target.Paths)
                {
                    var (freed, deleted, skipped) = CleanDirectorySafe(dir, ct);
                    totalFreed += freed;
                    totalDeleted += deleted;
                    totalSkipped += skipped;
                }
            }

            return (totalFreed, totalDeleted, totalSkipped);
        }, ct).ConfigureAwait(false);

        string dnsStatus;
        if (!ElevationService.IsAdministrator())
        {
            var elevatedDns = await ElevationService
                .RunElevatedProcessAsync("ipconfig.exe", "/flushdns", ct)
                .ConfigureAwait(false);
            dnsStatus = elevatedDns.Ok
                ? "DNS önbelleği yönetici izniyle temizlendi"
                : elevatedDns.Cancelled
                    ? "DNS temizleme iptal edildi (yönetici izni reddedildi)"
                    : "DNS temizleme atlandı";
        }
        else
        {
            var dnsResult = await RunProcessAsync("ipconfig.exe", "/flushdns", timeoutMs: 5000, ct)
                .ConfigureAwait(false);
            dnsStatus = dnsResult.Success ? "DNS önbelleği temizlendi" : "DNS temizleme atlandı";
        }

        var freedMb = freedBytes / (1024d * 1024d);
        return $"Temizlik tamamlandı: {freedMb:N1} MB boşaltıldı ({deletedFiles} dosya silindi, {skippedFiles} kilitli dosya atlandı). {dnsStatus}.";
    }

    public async Task<string> RunSsdTrimAsync(CancellationToken ct = default)
    {
        const string trimArgs = "-NoProfile -NonInteractive -Command \"Optimize-Volume -DriveLetter C -ReTrim\"";

        if (!ElevationService.IsAdministrator())
        {
            var elevated = await ElevationService
                .RunElevatedProcessAsync("powershell.exe", trimArgs, ct)
                .ConfigureAwait(false);

            if (elevated.Ok)
                return "C: sürücüsü için SSD TRIM (Optimize-Volume -ReTrim) yönetici izniyle başarıyla tamamlandı.";

            if (elevated.Cancelled)
                return "SSD TRIM iptal edildi (yönetici izni reddedildi).";

            return $"SSD TRIM hatası: {elevated.Output}";
        }

        var result = await RunProcessAsync(
            "powershell.exe",
            trimArgs,
            timeoutMs: 60000,
            ct).ConfigureAwait(false);

        if (result.Success)
            return "C: sürücüsü için SSD TRIM (Optimize-Volume -ReTrim) başarıyla tamamlandı.";

        var err = string.IsNullOrWhiteSpace(result.StdErr) ? result.StdOut : result.StdErr;
        return string.IsNullOrWhiteSpace(err)
            ? $"SSD TRIM başarısız oldu (çıkış kodu {result.ExitCode}). Yönetici yetkisi gerekebilir."
            : $"SSD TRIM hatası: {err.Trim()}";
    }

    // -------------------------------------------------------------------------
    // Deep System Cleanup (Admin-Protected Safe Caches & Official DISM)
    // -------------------------------------------------------------------------

    public Task<List<DeepCleanTarget>> ScanDeepCleanTargetsAsync(CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            var definitions = GetDeepCleanDefinitions();
            var results = new List<DeepCleanTarget>(definitions.Count);

            foreach (var def in definitions)
            {
                ct.ThrowIfCancellationRequested();

                long totalBytes = 0;
                foreach (var dir in def.ScanPaths)
                {
                    var (dirBytes, _) = MeasureDirectorySafe(dir, ct);
                    totalBytes += dirBytes;
                }

                results.Add(new DeepCleanTarget
                {
                    Id = def.Id,
                    Name = def.Name,
                    PathOrTool = def.PathOrTool,
                    SizeMb = Math.Round(totalBytes / (1024d * 1024d), 2),
                    IsSelected = def.DefaultSelected,
                    RequiresAdmin = def.RequiresAdmin,
                    Description = def.Description
                });
            }

            return results;
        }, ct);
    }

    public async Task<(bool Ok, string Summary)> RunDeepCleanAsync(
        IEnumerable<string> selectedIds,
        CancellationToken ct = default)
    {
        var requested = new HashSet<string>(
            selectedIds?.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim()) ?? Array.Empty<string>(),
            StringComparer.OrdinalIgnoreCase);

        var definitions = GetDeepCleanDefinitions();
        var activeDefs = definitions.Where(d => requested.Contains(d.Id)).ToList();

        if (activeDefs.Count == 0)
            return (false, "Derin temizlik için en az bir hedef seçin.");

        var beforeFreeBytes = GetSystemDriveFreeBytes();
        long localFreedBytes = 0;
        int localDeletedFiles = 0;

        // 1. Clean non-admin user-scoped targets directly in-process so we always target the active user profile
        var shaderDef = activeDefs.FirstOrDefault(d => d.Id.Equals("shadercache", StringComparison.OrdinalIgnoreCase));
        if (shaderDef is not null)
        {
            var (freed, deleted) = await Task.Run(() =>
            {
                long f = 0;
                int del = 0;
                foreach (var dir in shaderDef.ScanPaths)
                {
                    ct.ThrowIfCancellationRequested();
                    var (dirFreed, dirDel, _) = CleanDirectorySafe(dir, ct);
                    f += dirFreed;
                    del += dirDel;
                }
                return (f, del);
            }, ct).ConfigureAwait(false);

            localFreedBytes += freed;
            localDeletedFiles += deleted;
        }

        // 2. Run admin-protected targets via official PowerShell / DISM commands
        var adminDefs = activeDefs.Where(d => d.RequiresAdmin).ToList();
        var usedElevation = false;

        if (adminDefs.Count > 0)
        {
            var scriptContent = BuildDeepCleanPowerShellScript(adminDefs);
            var tempScriptPath = Path.Combine(Path.GetTempPath(), $"rcc_deepclean_{Guid.NewGuid():N}.ps1");

            try
            {
                await File.WriteAllTextAsync(tempScriptPath, scriptContent, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true), ct)
                    .ConfigureAwait(false);

                var psArgs = $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"{tempScriptPath}\"";

                if (!ElevationService.IsAdministrator())
                {
                    usedElevation = true;
                    var elevated = await ElevationService
                        .RunElevatedProcessAsync("powershell.exe", psArgs, ct)
                        .ConfigureAwait(false);

                    if (elevated.Cancelled)
                        return (false, "Derin sistem temizliği iptal edildi (yönetici izni reddedildi).");

                    if (!elevated.Ok)
                        return (false, $"Derin temizlik yönetici işlemi başarısız oldu: {elevated.Output}");
                }
                else
                {
                    var includesWinSxs = adminDefs.Any(d => d.Id.Equals("winsxs", StringComparison.OrdinalIgnoreCase));
                    var timeoutMs = includesWinSxs ? 600_000 : 120_000;

                    var result = await RunProcessAsync("powershell.exe", psArgs, timeoutMs, ct)
                        .ConfigureAwait(false);

                    if (!result.Success)
                    {
                        var err = string.IsNullOrWhiteSpace(result.StdErr) ? result.StdOut : result.StdErr;
                        return (false, string.IsNullOrWhiteSpace(err)
                            ? $"Derin temizlik başarısız oldu (çıkış kodu {result.ExitCode})."
                            : $"Derin temizlik hatası: {err.Trim()}");
                    }
                }
            }
            finally
            {
                try
                {
                    if (File.Exists(tempScriptPath))
                        File.Delete(tempScriptPath);
                }
                catch
                {
                    // Best-effort temp script cleanup
                }
            }
        }

        var afterFreeBytes = GetSystemDriveFreeBytes();
        var driveFreedMb = (beforeFreeBytes > 0 && afterFreeBytes > beforeFreeBytes)
            ? (afterFreeBytes - beforeFreeBytes) / (1024d * 1024d)
            : 0d;
        var localFreedMb = localFreedBytes / (1024d * 1024d);
        var reportedFreedMb = Math.Max(driveFreedMb, localFreedMb);

        var targetNames = string.Join(", ", activeDefs.Select(d => d.Name));
        var modeSuffix = usedElevation ? " (Yönetici izniyle)" : string.Empty;
        var fileNote = adminDefs.Count == 0 && localDeletedFiles > 0
            ? $" ({localDeletedFiles:N0} dosya silindi)"
            : string.Empty;

        return (true, $"Derin temizlik tamamlandı{modeSuffix}: C: sürücüsünde ~{reportedFreedMb:N1} MB boşaltıldı{fileNote}. Hedefler: {targetNames}.");
    }

    private sealed record DeepCleanDefinition(
        string Id,
        string Name,
        string PathOrTool,
        string[] ScanPaths,
        bool DefaultSelected,
        bool RequiresAdmin,
        string Description);

    private static List<DeepCleanDefinition> GetDeepCleanDefinitions()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);

        return new List<DeepCleanDefinition>
        {
            new(
                "winupdate",
                "Windows Update Önbelleği",
                @"C:\Windows\SoftwareDistribution\Download",
                new[] { @"C:\Windows\SoftwareDistribution\Download" },
                DefaultSelected: true,
                RequiresAdmin: true,
                Description: "wuauserv güvenli durdurulup eski güncelleme paketleri temizlenir ve servis yeniden başlatılır."),
            new(
                "deliveryopt",
                "Teslim İyileştirme Önbelleği",
                @"DeliveryOptimization\Cache + Delete-DeliveryOptimizationCache",
                new[] { @"C:\Windows\ServiceProfiles\NetworkService\AppData\Local\Microsoft\Windows\DeliveryOptimization\Cache" },
                DefaultSelected: true,
                RequiresAdmin: true,
                Description: "Resmi Delete-DeliveryOptimizationCache cmdlet'i ile Windows P2P güncelleme önbelleğini temizler."),
            new(
                "syslogs",
                "Windows Log, WER & Minidump",
                @"C:\Windows\Logs\CBS; DISM; Minidump; ProgramData\WER",
                new[]
                {
                    @"C:\Windows\Logs\CBS",
                    @"C:\Windows\Logs\DISM",
                    @"C:\Windows\Minidump",
                    Path.Combine(programData, "Microsoft", "Windows", "WER")
                },
                DefaultSelected: true,
                RequiresAdmin: true,
                Description: "CBS/DISM günlük dosyaları, kilitlenme minidump kayıtları ve sistem WER hata raporlarını temizler."),
            new(
                "prefetch",
                "Windows Prefetch Önbelleği",
                @"C:\Windows\Prefetch",
                new[] { @"C:\Windows\Prefetch" },
                DefaultSelected: true,
                RequiresAdmin: true,
                Description: "Eski uygulama ön yükleme (.pf) kayıtlarını temizler; Windows gerekince otomatik yeniden oluşturur."),
            new(
                "shadercache",
                "DirectX & NVIDIA Shader Önbelleği",
                @"%LOCALAPPDATA%\D3DSCache; NVIDIA\DXCache; NVIDIA\GLCache",
                new[]
                {
                    Path.Combine(localAppData, "D3DSCache"),
                    Path.Combine(localAppData, "NVIDIA", "DXCache"),
                    Path.Combine(localAppData, "NVIDIA", "GLCache")
                },
                DefaultSelected: true,
                RequiresAdmin: false,
                Description: "DirectX ve NVIDIA derlenmiş gölgelendirici (shader) önbelleklerini temizler (Yönetici gerekmez)."),
            new(
                "winsxs",
                "WinSxS Bileşen Deposu (Resmi DISM)",
                "DISM /Online /Cleanup-Image /StartComponentCleanup",
                Array.Empty<string>(),
                DefaultSelected: false,
                RequiresAdmin: true,
                Description: "Resmi DISM aracıyla eski Windows bileşen sürümlerini güvenle temizler (1–5 dk sürebilir).")
        };
    }

    private static string BuildDeepCleanPowerShellScript(List<DeepCleanDefinition> adminDefs)
    {
        var sb = new StringBuilder();
        sb.AppendLine("$ErrorActionPreference = 'SilentlyContinue'");
        sb.AppendLine("function Clear-SafeFolder([string]$FolderPath) {");
        sb.AppendLine("    if (-not (Test-Path -LiteralPath $FolderPath)) { return }");
        sb.AppendLine("    Get-ChildItem -LiteralPath $FolderPath -Force -ErrorAction SilentlyContinue | ForEach-Object {");
        sb.AppendLine("        try { Remove-Item -LiteralPath $_.FullName -Recurse -Force -ErrorAction SilentlyContinue } catch { }");
        sb.AppendLine("    }");
        sb.AppendLine("}");
        sb.AppendLine();

        foreach (var def in adminDefs)
        {
            switch (def.Id.ToLowerInvariant())
            {
                case "winupdate":
                    sb.AppendLine("# Windows Update Cache (safe service stop -> clean -> restart)");
                    sb.AppendLine("$wuSvc = Get-Service -Name 'wuauserv' -ErrorAction SilentlyContinue");
                    sb.AppendLine("$wuWasRunning = ($null -ne $wuSvc -and $wuSvc.Status -eq 'Running')");
                    sb.AppendLine("try {");
                    sb.AppendLine("    if ($wuWasRunning) { Stop-Service -Name 'wuauserv' -Force -ErrorAction SilentlyContinue }");
                    sb.AppendLine("    Clear-SafeFolder 'C:\\Windows\\SoftwareDistribution\\Download'");
                    sb.AppendLine("} finally {");
                    sb.AppendLine("    if ($wuWasRunning) { Start-Service -Name 'wuauserv' -ErrorAction SilentlyContinue }");
                    sb.AppendLine("}");
                    sb.AppendLine();
                    break;

                case "deliveryopt":
                    sb.AppendLine("# Delivery Optimization Cache (official cmdlet)");
                    sb.AppendLine("if (Get-Command 'Delete-DeliveryOptimizationCache' -ErrorAction SilentlyContinue) {");
                    sb.AppendLine("    Delete-DeliveryOptimizationCache -Force -ErrorAction SilentlyContinue");
                    sb.AppendLine("}");
                    sb.AppendLine();
                    break;

                case "syslogs":
                    sb.AppendLine("# Windows Logs, WER & Minidump");
                    sb.AppendLine("Clear-SafeFolder 'C:\\Windows\\Logs\\CBS'");
                    sb.AppendLine("Clear-SafeFolder 'C:\\Windows\\Logs\\DISM'");
                    sb.AppendLine("Clear-SafeFolder 'C:\\Windows\\Minidump'");
                    sb.AppendLine("Clear-SafeFolder 'C:\\ProgramData\\Microsoft\\Windows\\WER'");
                    sb.AppendLine();
                    break;

                case "prefetch":
                    sb.AppendLine("# Windows Prefetch Cache");
                    sb.AppendLine("Clear-SafeFolder 'C:\\Windows\\Prefetch'");
                    sb.AppendLine();
                    break;

                case "winsxs":
                    sb.AppendLine("# WinSxS Component Store (official DISM)");
                    sb.AppendLine("& dism.exe /Online /Cleanup-Image /StartComponentCleanup | Out-Null");
                    sb.AppendLine();
                    break;
            }
        }

        sb.AppendLine("exit 0");
        return sb.ToString();
    }

    private static long GetSystemDriveFreeBytes()
    {
        try
        {
            var drive = new DriveInfo("C");
            return drive.IsReady ? drive.AvailableFreeSpace : 0;
        }
        catch
        {
            return 0;
        }
    }

    // -------------------------------------------------------------------------
    // Local AI Detection (LM Studio & Ollama)
    // -------------------------------------------------------------------------

    public async Task<LocalAiStatus> CheckLocalAiAsync(CancellationToken ct = default)
    {
        var status = new LocalAiStatus();

        status.LmStudioPath = FindLmStudioExecutable();
        status.LmStudioInstalled = status.LmStudioPath is not null;

        status.OllamaPath = FindOllamaExecutable();
        status.OllamaInstalled = status.OllamaPath is not null;

        var lmStudioPingTask = PingLmStudioAsync(ct);
        var ollamaPingTask = PingOllamaAsync(ct);

        await Task.WhenAll(lmStudioPingTask, ollamaPingTask).ConfigureAwait(false);

        var (lmRunning, lmModels) = lmStudioPingTask.Result;
        status.LmStudioRunning = lmRunning;
        status.LmStudioModels = lmModels;

        var (ollamaRunning, ollamaModels) = ollamaPingTask.Result;
        status.OllamaRunning = ollamaRunning;
        status.OllamaModels = ollamaModels;

        return status;
    }

    // -------------------------------------------------------------------------
    // Hardware, Battery & Network Quick Health
    // -------------------------------------------------------------------------

    public async Task<HardwareHealthSummary> GetHardwareHealthAsync(CancellationToken ct = default)
    {
        var summary = new HardwareHealthSummary();

        // 1. Battery & Power (instant, zero WMI lag)
        try
        {
            var power = System.Windows.Forms.SystemInformation.PowerStatus;
            var hasNoBattery = (power.BatteryChargeStatus & System.Windows.Forms.BatteryChargeStatus.NoSystemBattery) != 0;

            if (hasNoBattery)
            {
                summary.BatteryPercent = 0;
                summary.PowerSource = "Prizde";
                summary.BatteryStatus = "Pil Yok (Masaüstü)";
            }
            else
            {
                summary.BatteryPercent = Math.Clamp((int)Math.Round(power.BatteryLifePercent * 100f), 0, 100);
                summary.PowerSource = power.PowerLineStatus switch
                {
                    System.Windows.Forms.PowerLineStatus.Online => "Prizde",
                    System.Windows.Forms.PowerLineStatus.Offline => "Pilde",
                    _ => "Bilinmiyor"
                };

                if ((power.BatteryChargeStatus & System.Windows.Forms.BatteryChargeStatus.Charging) != 0)
                    summary.BatteryStatus = "Şarj Oluyor";
                else if (power.PowerLineStatus == System.Windows.Forms.PowerLineStatus.Online && summary.BatteryPercent >= 99)
                    summary.BatteryStatus = "Tam Dolu";
                else if ((power.BatteryChargeStatus & System.Windows.Forms.BatteryChargeStatus.Critical) != 0)
                    summary.BatteryStatus = "Kritik";
                else if ((power.BatteryChargeStatus & System.Windows.Forms.BatteryChargeStatus.Low) != 0)
                    summary.BatteryStatus = "Düşük";
                else
                    summary.BatteryStatus = "Normal";
            }
        }
        catch
        {
            summary.BatteryPercent = 0;
            summary.PowerSource = "Bilinmiyor";
            summary.BatteryStatus = "Okunamadı";
        }

        // 2. SSD C: quick health/format/volume label + free GB
        try
        {
            var drive = new DriveInfo("C");
            if (drive.IsReady)
            {
                var freeGb = drive.AvailableFreeSpace / (1024d * 1024d * 1024d);
                var totalGb = drive.TotalSize / (1024d * 1024d * 1024d);
                var label = string.IsNullOrWhiteSpace(drive.VolumeLabel) ? "Sistem" : drive.VolumeLabel.Trim();
                summary.SsdHealth = $"{label} ({drive.DriveFormat}) • {freeGb:N1} / {totalGb:N0} GB boş";
            }
            else
            {
                summary.SsdHealth = "C: sürücüsü hazır değil";
            }
        }
        catch
        {
            summary.SsdHealth = "C: bilgisi okunamadı";
        }

        // 3. Active network adapter (Up, non-loopback) + IPv4 + DNS
        try
        {
            var candidates = NetworkInterface.GetAllNetworkInterfaces()
                .Where(nic =>
                    nic.OperationalStatus == OperationalStatus.Up &&
                    nic.NetworkInterfaceType != NetworkInterfaceType.Loopback &&
                    nic.NetworkInterfaceType != NetworkInterfaceType.Tunnel)
                .Select(nic =>
                {
                    var ipProps = nic.GetIPProperties();
                    var ipv4 = ipProps.UnicastAddresses
                        .FirstOrDefault(a => a.Address.AddressFamily == AddressFamily.InterNetwork)?.Address.ToString();
                    var hasGateway = ipProps.GatewayAddresses
                        .Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(System.Net.IPAddress.Any));
                    var dns = ipProps.DnsAddresses
                        .Where(d => d.AddressFamily == AddressFamily.InterNetwork)
                        .Select(d => d.ToString())
                        .Distinct()
                        .Take(2)
                        .ToList();
                    var desc = $"{nic.Name} {nic.Description}";
                    var isVirtual = desc.Contains("vEthernet", StringComparison.OrdinalIgnoreCase)
                                    || desc.Contains("Virtual", StringComparison.OrdinalIgnoreCase)
                                    || desc.Contains("Hyper-V", StringComparison.OrdinalIgnoreCase)
                                    || desc.Contains("WSL", StringComparison.OrdinalIgnoreCase)
                                    || desc.Contains("VMware", StringComparison.OrdinalIgnoreCase);

                    return new { Nic = nic, Ipv4 = ipv4, HasGateway = hasGateway, Dns = dns, IsVirtual = isVirtual };
                })
                .Where(x => !string.IsNullOrWhiteSpace(x.Ipv4))
                .OrderByDescending(x => x.HasGateway)
                .ThenBy(x => x.IsVirtual)
                .ThenByDescending(x =>
                    x.Nic.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ||
                    x.Nic.NetworkInterfaceType == NetworkInterfaceType.Ethernet)
                .ThenByDescending(x => x.Nic.Speed)
                .ToList();

            var active = candidates.FirstOrDefault();
            if (active is not null)
            {
                summary.ActiveAdapter = active.Nic.Name;
                summary.LocalIp = active.Ipv4!;
                summary.DnsServers = active.Dns.Count > 0 ? string.Join(", ", active.Dns) : "Otomatik";
            }
            else
            {
                summary.ActiveAdapter = "Bağlı değil";
                summary.LocalIp = "-";
                summary.DnsServers = "-";
            }
        }
        catch
        {
            summary.ActiveAdapter = "Okunamadı";
            summary.LocalIp = "-";
            summary.DnsServers = "-";
        }

        // 4. Fast parallel Ping to 1.1.1.1 and 8.8.8.8 (1000ms timeout)
        var cfPingTask = PingHostAsync("1.1.1.1", ct);
        var googlePingTask = PingHostAsync("8.8.8.8", ct);
        await Task.WhenAll(cfPingTask, googlePingTask).ConfigureAwait(false);

        summary.PingCloudflareMs = cfPingTask.Result;
        summary.PingGoogleMs = googlePingTask.Result;

        return summary;
    }

    private static async Task<long> PingHostAsync(string host, CancellationToken ct)
    {
        try
        {
            using var ping = new Ping();
            var reply = await ping
                .SendPingAsync(host, TimeSpan.FromMilliseconds(1000), null, null, ct)
                .ConfigureAwait(false);
            return reply.Status == IPStatus.Success ? reply.RoundtripTime : -1;
        }
        catch
        {
            return -1;
        }
    }

    private static async Task<(bool Running, List<string> Models)> PingLmStudioAsync(CancellationToken ct)
    {
        var models = new List<string>();
        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(LocalAiPingTimeoutMs);

            using var response = await SharedHttpClient
                .GetAsync("http://127.0.0.1:1234/v1/models", timeoutCts.Token)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
                return (false, models);

            var json = await response.Content.ReadAsStringAsync(timeoutCts.Token).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("data", out var dataEl) && dataEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in dataEl.EnumerateArray())
                {
                    if (item.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String)
                    {
                        var id = idEl.GetString();
                        if (!string.IsNullOrWhiteSpace(id))
                            models.Add(id);
                    }
                }
            }

            return (true, models);
        }
        catch
        {
            return (false, models);
        }
    }

    private static async Task<(bool Running, List<string> Models)> PingOllamaAsync(CancellationToken ct)
    {
        var models = new List<string>();
        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(LocalAiPingTimeoutMs);

            using var response = await SharedHttpClient
                .GetAsync("http://127.0.0.1:11434/api/tags", timeoutCts.Token)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
                return (false, models);

            var json = await response.Content.ReadAsStringAsync(timeoutCts.Token).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("models", out var modelsEl) && modelsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in modelsEl.EnumerateArray())
                {
                    if (item.TryGetProperty("name", out var nameEl) && nameEl.ValueKind == JsonValueKind.String)
                    {
                        var name = nameEl.GetString();
                        if (!string.IsNullOrWhiteSpace(name))
                            models.Add(name);
                    }
                }
            }

            return (true, models);
        }
        catch
        {
            return (false, models);
        }
    }

    public static string? FindLmStudioExecutable()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);

        var candidates = new[]
        {
            Path.Combine(localAppData, "Programs", "LM Studio", "LM Studio.exe"),
            Path.Combine(localAppData, "LM-Studio", "LM Studio.exe"),
            Path.Combine(programFiles, "LM Studio", "LM Studio.exe")
        };

        foreach (var path in candidates)
        {
            if (File.Exists(path))
                return path;
        }

        return FindInPath("LM Studio.exe");
    }

    private static string? FindOllamaExecutable()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);

        var candidates = new[]
        {
            Path.Combine(localAppData, "Programs", "Ollama", "ollama.exe"),
            Path.Combine(programFiles, "Ollama", "ollama.exe")
        };

        foreach (var path in candidates)
        {
            if (File.Exists(path))
                return path;
        }

        return FindInPath("ollama.exe");
    }

    private static string? FindInPath(string executableName)
    {
        var pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(pathEnv))
            return null;

        foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var candidate = Path.Combine(dir.Trim(), executableName);
                if (File.Exists(candidate))
                    return candidate;
            }
            catch
            {
                // Ignore malformed PATH entries
            }
        }

        return null;
    }

    // -------------------------------------------------------------------------
    // Internal Helpers
    // -------------------------------------------------------------------------

    private static List<(string Key, string DisplayName, string[] Paths)> GetCleanableTargets()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);

        return new List<(string, string, string[])>
        {
            ("temp", "Kullanıcı Geçici (%TEMP%)", new[] { Path.GetTempPath() }),
            ("win-temp", "Windows Temp", new[] { @"C:\Windows\Temp" }),
            ("crashdumps", "CrashDumps", new[] { Path.Combine(localAppData, "CrashDumps") }),
            ("wer", "Windows Hata Raporları (WER)", new[]
            {
                Path.Combine(programData, "Microsoft", "Windows", "WER"),
                Path.Combine(localAppData, "Microsoft", "Windows", "WER")
            }),
            ("npm-cache", "npm-cache", new[]
            {
                Path.Combine(appData, "npm-cache"),
                Path.Combine(localAppData, "npm-cache")
            })
        };
    }

    private static (long Bytes, int Files) MeasureDirectorySafe(string rootPath, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(rootPath) || !Directory.Exists(rootPath))
            return (0, 0);

        long totalBytes = 0;
        int totalFiles = 0;
        var stack = new Stack<string>();
        stack.Push(rootPath);

        while (stack.Count > 0)
        {
            if (ct.IsCancellationRequested)
                break;

            var current = stack.Pop();
            try
            {
                var attrs = File.GetAttributes(current);
                if ((attrs & FileAttributes.ReparsePoint) != 0)
                    continue;

                foreach (var file in Directory.EnumerateFiles(current))
                {
                    if (ct.IsCancellationRequested)
                        break;

                    try
                    {
                        var fi = new FileInfo(file);
                        totalBytes += fi.Length;
                        totalFiles++;
                    }
                    catch
                    {
                        // Skip inaccessible or transient files
                    }
                }

                foreach (var subDir in Directory.EnumerateDirectories(current))
                {
                    stack.Push(subDir);
                }
            }
            catch
            {
                // Skip inaccessible directories
            }
        }

        return (totalBytes, totalFiles);
    }

    private static (long FreedBytes, int DeletedFiles, int SkippedFiles) CleanDirectorySafe(string rootPath, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(rootPath) || !Directory.Exists(rootPath))
            return (0, 0, 0);

        long freedBytes = 0;
        int deletedFiles = 0;
        int skippedFiles = 0;

        try
        {
            var rootAttrs = File.GetAttributes(rootPath);
            if ((rootAttrs & FileAttributes.ReparsePoint) != 0)
                return (0, 0, 0);

            foreach (var file in Directory.EnumerateFiles(rootPath))
            {
                if (ct.IsCancellationRequested)
                    break;

                TryDeleteFile(file, ref freedBytes, ref deletedFiles, ref skippedFiles);
            }

            foreach (var subDir in Directory.EnumerateDirectories(rootPath))
            {
                if (ct.IsCancellationRequested)
                    break;

                CleanSubtreeRecursive(subDir, ct, ref freedBytes, ref deletedFiles, ref skippedFiles);
            }
        }
        catch
        {
            // Ignore root enumeration errors
        }

        return (freedBytes, deletedFiles, skippedFiles);
    }

    private static void CleanSubtreeRecursive(
        string dirPath,
        CancellationToken ct,
        ref long freedBytes,
        ref int deletedFiles,
        ref int skippedFiles)
    {
        try
        {
            var attrs = File.GetAttributes(dirPath);
            if ((attrs & FileAttributes.ReparsePoint) != 0)
                return;

            foreach (var file in Directory.EnumerateFiles(dirPath))
            {
                if (ct.IsCancellationRequested)
                    return;

                TryDeleteFile(file, ref freedBytes, ref deletedFiles, ref skippedFiles);
            }

            foreach (var subDir in Directory.EnumerateDirectories(dirPath))
            {
                if (ct.IsCancellationRequested)
                    return;

                CleanSubtreeRecursive(subDir, ct, ref freedBytes, ref deletedFiles, ref skippedFiles);
            }

            Directory.Delete(dirPath, recursive: false);
        }
        catch
        {
            // Directory not empty or locked; skip cleanly
        }
    }

    private static void TryDeleteFile(string filePath, ref long freedBytes, ref int deletedFiles, ref int skippedFiles)
    {
        try
        {
            var fi = new FileInfo(filePath);
            var size = fi.Exists ? fi.Length : 0;
            if ((fi.Attributes & FileAttributes.ReadOnly) != 0)
            {
                fi.Attributes &= ~FileAttributes.ReadOnly;
            }

            fi.Delete();
            freedBytes += size;
            deletedFiles++;
        }
        catch
        {
            skippedFiles++;
        }
    }

    private static (bool Success, int ExitCode, string StdOut, string StdErr) RunProcessSync(
        string fileName,
        string arguments,
        int timeoutMs)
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
                CreateNoWindow = true
            }
        };

        try
        {
            if (!proc.Start())
                return (false, -1, string.Empty, "Process failed to start.");

            var stdoutTask = proc.StandardOutput.ReadToEndAsync();
            var stderrTask = proc.StandardError.ReadToEndAsync();

            if (!proc.WaitForExit(timeoutMs))
            {
                try { proc.Kill(entireProcessTree: true); } catch { }
                return (false, -1, string.Empty, "Timeout.");
            }

            var stdout = stdoutTask.GetAwaiter().GetResult();
            var stderr = stderrTask.GetAwaiter().GetResult();
            return (proc.ExitCode == 0, proc.ExitCode, stdout, stderr);
        }
        catch (Exception ex)
        {
            return (false, -1, string.Empty, ex.Message);
        }
    }

    private static async Task<(bool Success, int ExitCode, string StdOut, string StdErr)> RunProcessAsync(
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
                CreateNoWindow = true
            }
        };

        try
        {
            if (!proc.Start())
                return (false, -1, string.Empty, "Process failed to start.");

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(timeoutMs);

            var stdoutTask = proc.StandardOutput.ReadToEndAsync(timeoutCts.Token);
            var stderrTask = proc.StandardError.ReadToEndAsync(timeoutCts.Token);

            await proc.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
            var stdout = await stdoutTask.ConfigureAwait(false);
            var stderr = await stderrTask.ConfigureAwait(false);

            return (proc.ExitCode == 0, proc.ExitCode, stdout, stderr);
        }
        catch (Exception ex)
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

            return (false, -1, string.Empty, ex.Message);
        }
    }
}
