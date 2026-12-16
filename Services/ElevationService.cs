using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Principal;

namespace RustCommandCenter.Services;

public static class ElevationService
{
    private const int ErrorCancelled = 1223;

    public static bool IsAdministrator()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    public static (bool Ok, bool Cancelled, string Message) RestartAsAdministrator(int? tabIndex = null, string? actionArg = null)
    {
        var exePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exePath))
            return (false, false, "Uygulama yürütülebilir yolu belirlenemedi.");

        var args = new List<string>();
        if (tabIndex.HasValue && tabIndex.Value >= 0)
        {
            args.Add($"--tab {tabIndex.Value.ToString(CultureInfo.InvariantCulture)}");
        }

        if (!string.IsNullOrWhiteSpace(actionArg))
        {
            var escapedAction = actionArg.Trim().Replace("\"", "\\\"");
            args.Add($"--action \"{escapedAction}\"");
        }

        var psi = new ProcessStartInfo
        {
            FileName = exePath,
            Arguments = string.Join(" ", args),
            UseShellExecute = true,
            Verb = "runas",
            WorkingDirectory = Path.GetDirectoryName(exePath) ?? Environment.CurrentDirectory
        };

        try
        {
            using var proc = Process.Start(psi);
            if (proc is null)
                return (false, false, "Yönetici süreci başlatılamadı.");

            return (true, false, "Uygulama Yönetici olarak yeniden başlatılıyor...");
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ErrorCancelled)
        {
            return (false, true, "Yönetici izni iptal edildi.");
        }
        catch (Exception ex)
        {
            return (false, false, $"Yönetici olarak başlatılamadı: {ex.Message}");
        }
    }

    public static async Task<(bool Ok, bool Cancelled, string Output)> RunElevatedProcessAsync(
        string fileName,
        string arguments,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(fileName))
            return (false, false, "Çalıştırılacak komut belirtilmedi.");

        ct.ThrowIfCancellationRequested();

        var psi = new ProcessStartInfo
        {
            FileName = fileName,
            Arguments = arguments ?? string.Empty,
            UseShellExecute = true,
            Verb = "runas",
            WindowStyle = ProcessWindowStyle.Hidden
        };

        Process? proc = null;
        try
        {
            proc = Process.Start(psi);
            if (proc is null)
                return (false, false, "Yönetici komutu başlatılamadı.");

            await proc.WaitForExitAsync(ct).ConfigureAwait(false);

            return proc.ExitCode == 0
                ? (true, false, "Yönetici izniyle başarıyla tamamlandı.")
                : (false, false, $"Yönetici komutu çıkış kodu {proc.ExitCode} ile sonlandı.");
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ErrorCancelled)
        {
            return (false, true, "Yönetici izni iptal edildi.");
        }
        catch (OperationCanceledException)
        {
            try
            {
                if (proc is not null && !proc.HasExited)
                    proc.Kill(entireProcessTree: true);
            }
            catch
            {
                // Best-effort cleanup on cancellation
            }

            throw;
        }
        catch (Exception ex)
        {
            return (false, false, $"Yönetici komutu çalıştırılamadı: {ex.Message}");
        }
        finally
        {
            proc?.Dispose();
        }
    }

    public static bool TryParseStartupArgs(string[] args, out int? tabIndex, out string? actionArg)
    {
        tabIndex = null;
        actionArg = null;

        if (args is null || args.Length == 0)
            return false;

        for (var i = 0; i < args.Length; i++)
        {
            var token = args[i];
            if (string.IsNullOrWhiteSpace(token))
                continue;

            if (token.Equals("--tab", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                if (int.TryParse(args[i + 1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedTab) && parsedTab >= 0)
                {
                    tabIndex = parsedTab;
                }
                i++;
            }
            else if (token.StartsWith("--tab=", StringComparison.OrdinalIgnoreCase))
            {
                var value = token["--tab=".Length..];
                if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedTab) && parsedTab >= 0)
                {
                    tabIndex = parsedTab;
                }
            }
            else if (token.Equals("--action", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                var value = args[i + 1]?.Trim();
                if (!string.IsNullOrWhiteSpace(value))
                {
                    actionArg = value;
                }
                i++;
            }
            else if (token.StartsWith("--action=", StringComparison.OrdinalIgnoreCase))
            {
                var value = token["--action=".Length..].Trim();
                if (!string.IsNullOrWhiteSpace(value))
                {
                    actionArg = value;
                }
            }
        }

        return tabIndex.HasValue || !string.IsNullOrWhiteSpace(actionArg);
    }
}
