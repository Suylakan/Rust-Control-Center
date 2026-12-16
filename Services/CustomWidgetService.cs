using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace RustCommandCenter.Services;

public sealed class CustomWidgetDef
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Title { get; set; } = string.Empty;
    public string Shell { get; set; } = "powershell"; // "powershell" | "nu"
    public string Command { get; set; } = string.Empty;
    public string AccentColor { get; set; } = "#89B4FA";
}

public sealed class CustomWidgetService
{
    private const int WidgetTimeoutMs = 3000;
    private const int MaxOutputLength = 120;
    private const string DefaultNuPath = @"C:\Program Files\WinGet\Links\nu.exe";

    private enum QUERY_USER_NOTIFICATION_STATE
    {
        QUNS_NOT_PRESENT = 1,
        QUNS_BUSY = 2,
        QUNS_RUNNING_D3D_FULL_SCREEN = 3,
        QUNS_PRESENTATION_MODE = 4,
        QUNS_ACCEPTS_NOTIFICATIONS = 5,
        QUNS_QUIET_TIME = 6,
        QUNS_APP = 7
    }

    [DllImport("shell32.dll")]
    private static extern int SHQueryUserNotificationState(out QUERY_USER_NOTIFICATION_STATE pquns);

    /// <summary>
    /// Executes a custom user widget command (PowerShell or Nushell) with a strict 3-second timeout
    /// and returns a trimmed single-line result.
    /// </summary>
    public async Task<string> ExecuteWidgetAsync(
        CustomWidgetDef widget,
        CancellationToken ct = default)
    {
        if (widget is null || string.IsNullOrWhiteSpace(widget.Command))
            return "--";

        var isNu = string.Equals(widget.Shell?.Trim(), "nu", StringComparison.OrdinalIgnoreCase);

        var psi = new ProcessStartInfo
        {
            FileName = isNu ? ResolveNuPath() : "powershell.exe",
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        if (isNu)
        {
            psi.ArgumentList.Add("-c");
            psi.ArgumentList.Add(widget.Command);
        }
        else
        {
            psi.ArgumentList.Add("-NoProfile");
            psi.ArgumentList.Add("-NonInteractive");
            psi.ArgumentList.Add("-ExecutionPolicy");
            psi.ArgumentList.Add("Bypass");
            psi.ArgumentList.Add("-Command");
            psi.ArgumentList.Add($"[Console]::OutputEncoding=[System.Text.Encoding]::UTF8; {widget.Command}");
        }

        try
        {
            using var proc = new Process { StartInfo = psi };
            if (!proc.Start())
                return "Err: start";

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(WidgetTimeoutMs);

            var stdoutTask = proc.StandardOutput.ReadToEndAsync(timeoutCts.Token);
            var stderrTask = proc.StandardError.ReadToEndAsync(timeoutCts.Token);

            try
            {
                await proc.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                TryKill(proc);
                return ct.IsCancellationRequested ? "İptal" : "Zaman aşımı (>3s)";
            }

            var stdout = await stdoutTask.ConfigureAwait(false);
            var stderr = await stderrTask.ConfigureAwait(false);

            var firstLine = ExtractFirstLine(stdout);
            if (!string.IsNullOrEmpty(firstLine))
                return Truncate(firstLine, MaxOutputLength);

            if (proc.ExitCode != 0)
            {
                var errLine = ExtractFirstLine(stderr);
                return string.IsNullOrEmpty(errLine)
                    ? $"Err ({proc.ExitCode})"
                    : Truncate($"Err: {errLine}", MaxOutputLength);
            }

            return "--";
        }
        catch (Exception ex)
        {
            return Truncate($"Err: {ex.Message}", MaxOutputLength);
        }
    }

    /// <summary>
    /// Zero-overhead Win32 fullscreen / presentation / D3D game detector for Smart Mini-HUD auto-hide.
    /// </summary>
    public static bool IsFullscreenAppActive()
    {
        try
        {
            if (SHQueryUserNotificationState(out var state) != 0)
                return false;

            return state is QUERY_USER_NOTIFICATION_STATE.QUNS_BUSY
                or QUERY_USER_NOTIFICATION_STATE.QUNS_RUNNING_D3D_FULL_SCREEN
                or QUERY_USER_NOTIFICATION_STATE.QUNS_PRESENTATION_MODE;
        }
        catch
        {
            return false;
        }
    }

    private static string ResolveNuPath()
        => File.Exists(DefaultNuPath) ? DefaultNuPath : "nu";

    private static string ExtractFirstLine(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return string.Empty;

        foreach (var line in raw.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var trimmed = line.Trim();
            if (trimmed.Length > 0)
                return trimmed;
        }

        return string.Empty;
    }

    private static string Truncate(string text, int maxLen)
        => text.Length <= maxLen ? text : text[..(maxLen - 1)] + "…";

    private static void TryKill(Process proc)
    {
        try
        {
            if (!proc.HasExited)
                proc.Kill(entireProcessTree: true);
        }
        catch
        {
            // Ignore kill failures
        }
    }
}
