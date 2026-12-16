using System.ComponentModel;
using System.Diagnostics;

namespace RustCommandCenter.Services;

public enum WorkMode
{
    GamingBoost,
    DevWorkspace,
    QuietBattery,
    LocalAiBoost
}

public sealed class WorkModeResult
{
    public bool Success { get; set; }
    public string ModeName { get; set; } = string.Empty;
    public List<string> StepsExecuted { get; set; } = new();
    public string Summary { get; set; } = string.Empty;
}

public sealed class AutomationService
{
    public async Task<WorkModeResult> ApplyWorkModeAsync(
        WorkMode mode,
        SystemOptimizerService optimizer,
        MemoryCleanerService ramCleaner,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(optimizer);
        ArgumentNullException.ThrowIfNull(ramCleaner);
        ct.ThrowIfCancellationRequested();

        var result = new WorkModeResult
        {
            ModeName = GetModeDisplayName(mode)
        };

        var anySucceeded = false;

        switch (mode)
        {
            case WorkMode.GamingBoost:
            {
                var (planOk, planStep) = await SwitchPowerPlanByKeywordsAsync(
                    optimizer,
                    ["Performance", "Nihai", "Yüksek"],
                    ct).ConfigureAwait(false);
                result.StepsExecuted.Add(planStep);
                anySucceeded |= planOk;

                var ramResult = await ramCleaner.CleanAsync(
                    new RamCleanOptions
                    {
                        WorkingSets = true,
                        StandbyList = true,
                        LowPriorityStandby = false,
                        ModifiedPageList = false
                    },
                    ct).ConfigureAwait(false);
                result.StepsExecuted.Add(ramResult.Summary);
                anySucceeded |= ramResult.Success;

                var (dnsOk, dnsStep) = await FlushDnsAsync(ct).ConfigureAwait(false);
                result.StepsExecuted.Add(dnsStep);
                anySucceeded |= dnsOk;
                break;
            }

            case WorkMode.DevWorkspace:
            {
                var (planOk, planStep) = await SwitchPowerPlanByKeywordsAsync(
                    optimizer,
                    ["Balance", "Dengeli"],
                    ct).ConfigureAwait(false);
                result.StepsExecuted.Add(planStep);
                anySucceeded |= planOk;
                break;
            }

            case WorkMode.QuietBattery:
            {
                var (planOk, planStep) = await SwitchPowerPlanByKeywordsAsync(
                    optimizer,
                    ["Quiet", "Dengeli", "Balance"],
                    ct).ConfigureAwait(false);
                result.StepsExecuted.Add(planStep);
                anySucceeded |= planOk;

                var ramResult = await ramCleaner.CleanAsync(
                    new RamCleanOptions
                    {
                        WorkingSets = true,
                        StandbyList = false,
                        LowPriorityStandby = true,
                        ModifiedPageList = false
                    },
                    ct).ConfigureAwait(false);
                result.StepsExecuted.Add(ramResult.Summary);
                anySucceeded |= ramResult.Success;
                break;
            }

            case WorkMode.LocalAiBoost:
            {
                var (planOk, planStep) = await SwitchPowerPlanByKeywordsAsync(
                    optimizer,
                    ["Performance", "Nihai", "Yüksek"],
                    ct).ConfigureAwait(false);
                result.StepsExecuted.Add(planStep);
                anySucceeded |= planOk;

                var ramResult = await ramCleaner.CleanAsync(RamCleanOptions.Deep, ct).ConfigureAwait(false);
                result.StepsExecuted.Add(ramResult.Summary);
                anySucceeded |= ramResult.Success;
                break;
            }

            default:
                throw new ArgumentOutOfRangeException(nameof(mode), mode, "Bilinmeyen çalışma modu.");
        }

        result.Success = anySucceeded;
        result.Summary = anySucceeded
            ? $"{result.ModeName} uygulandı ({result.StepsExecuted.Count} adım)."
            : $"{result.ModeName} uygulanamadı.";

        return result;
    }

    public static (bool Ok, string Msg) SetProcessPriority(int pid, ProcessPriorityClass priority)
    {
        if (pid <= 0)
            return (false, "Geçersiz süreç kimliği (PID).");

        try
        {
            using var process = Process.GetProcessById(pid);
            var processName = process.ProcessName;

            if (process.HasExited)
                return (false, $"Süreç (PID {pid}) zaten sonlanmış.");

            process.PriorityClass = priority;
            return (true, $"PID {pid} ({processName}) önceliği '{priority}' olarak ayarlandı.");
        }
        catch (ArgumentException)
        {
            return (false, $"PID {pid} bulunamadı veya süreç zaten sonlanmış.");
        }
        catch (InvalidOperationException)
        {
            return (false, $"PID {pid} sonlandığı için öncelik değiştirilemedi.");
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 5)
        {
            return (false, $"PID {pid} için erişim reddedildi (yönetici yetkisi gerekebilir).");
        }
        catch (UnauthorizedAccessException)
        {
            return (false, $"PID {pid} için erişim reddedildi (yönetici yetkisi gerekebilir).");
        }
        catch (Win32Exception ex)
        {
            return (false, $"PID {pid} önceliği değiştirilemedi: {ex.Message}");
        }
        catch (Exception ex)
        {
            return (false, $"PID {pid} önceliği değiştirilemedi: {ex.Message}");
        }
    }

    private static string GetModeDisplayName(WorkMode mode) => mode switch
    {
        WorkMode.GamingBoost => "Oyun & Performans",
        WorkMode.DevWorkspace => "Geliştirici Modu",
        WorkMode.QuietBattery => "Sessiz & Pil",
        WorkMode.LocalAiBoost => "Yerel AI Boost",
        _ => mode.ToString()
    };

    private static async Task<(bool Ok, string Step)> SwitchPowerPlanByKeywordsAsync(
        SystemOptimizerService optimizer,
        string[] keywords,
        CancellationToken ct)
    {
        var plans = await Task.Run(optimizer.GetPowerPlans, ct).ConfigureAwait(false);
        if (plans.Count == 0)
            return (false, "Güç planları okunamadı.");

        PowerPlanInfo? matched = null;
        foreach (var keyword in keywords)
        {
            matched = plans.FirstOrDefault(p =>
                p.Name.Contains(keyword, StringComparison.OrdinalIgnoreCase));
            if (matched is not null)
                break;
        }

        if (matched is null)
            return (false, $"Eşleşen güç planı bulunamadı ({string.Join(" / ", keywords)}).");

        if (matched.IsActive)
            return (true, $"Güç planı zaten aktif: {matched.Name}");

        var (ok, msg) = await optimizer.SetPowerPlanAsync(matched.Guid, ct).ConfigureAwait(false);
        return ok
            ? (true, $"Güç planı değiştirildi: {matched.Name}")
            : (false, msg);
    }

    private static async Task<(bool Ok, string Step)> FlushDnsAsync(CancellationToken ct)
    {
        if (!ElevationService.IsAdministrator())
        {
            var elevated = await ElevationService
                .RunElevatedProcessAsync("ipconfig.exe", "/flushdns", ct)
                .ConfigureAwait(false);

            if (elevated.Ok)
                return (true, "DNS önbelleği yönetici izniyle temizlendi (ipconfig /flushdns).");

            if (elevated.Cancelled)
                return (false, "DNS önbelleği temizleme iptal edildi (yönetici izni reddedildi).");

            return (false, $"DNS önbelleği temizlenemedi: {elevated.Output}");
        }

        try
        {
            using var proc = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = "ipconfig.exe",
                    Arguments = "/flushdns",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                }
            };

            if (!proc.Start())
                return (false, "DNS önbelleği temizlenemedi (ipconfig başlatılamadı).");

            var stdoutTask = proc.StandardOutput.ReadToEndAsync(ct);
            var stderrTask = proc.StandardError.ReadToEndAsync(ct);

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(5));

            try
            {
                await proc.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                try { proc.Kill(entireProcessTree: true); } catch { }
                return (false, "DNS önbelleği temizleme zaman aşımına uğradı.");
            }

            await Task.WhenAll(stdoutTask, stderrTask).ConfigureAwait(false);

            return proc.ExitCode == 0
                ? (true, "DNS önbelleği temizlendi (ipconfig /flushdns).")
                : (false, $"DNS önbelleği temizlenemedi (çıkış kodu {proc.ExitCode}).");
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return (false, $"DNS önbelleği temizlenemedi: {ex.Message}");
        }
    }
}
