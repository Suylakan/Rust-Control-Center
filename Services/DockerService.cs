using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace RustCommandCenter.Services;

public sealed class DockerContainerInfo
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Image { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public string Ports { get; set; } = string.Empty;
    public bool IsRunning { get; set; }
}

public sealed class DockerImageInfo
{
    public string Repository { get; set; } = string.Empty;
    public string Tag { get; set; } = string.Empty;
    public string Id { get; set; } = string.Empty;
    public string Size { get; set; } = string.Empty;
}

public sealed class DockerService
{
    public async Task<(bool Available, List<DockerContainerInfo> Containers, string Error)> GetContainersAsync(
        CancellationToken ct = default)
    {
        var containers = new List<DockerContainerInfo>();
        var result = await RunDockerAsync(
            "ps -a --format \"{{.ID}}\\t{{.Names}}\\t{{.Image}}\\t{{.Status}}\\t{{.Ports}}\\t{{.State}}\"",
            timeoutMs: 12000,
            ct).ConfigureAwait(false);

        if (!result.Started)
            return (false, containers, result.Error);

        if (result.ExitCode != 0)
        {
            var err = string.IsNullOrWhiteSpace(result.StdErr) ? result.StdOut : result.StdErr;
            return (false, containers, string.IsNullOrWhiteSpace(err) ? "Docker daemon erişilemiyor." : err.Trim());
        }

        foreach (var rawLine in result.StdOut.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = rawLine.Split('\t');
            if (parts.Length < 4)
                continue;

            var status = parts[3].Trim();
            var ports = parts.Length > 4 ? parts[4].Trim() : string.Empty;
            var state = parts.Length > 5 ? parts[5].Trim() : string.Empty;

            containers.Add(new DockerContainerInfo
            {
                Id = parts[0].Trim(),
                Name = parts[1].Trim(),
                Image = parts[2].Trim(),
                Status = status,
                Ports = ports,
                IsRunning = state.Equals("running", StringComparison.OrdinalIgnoreCase) ||
                            status.StartsWith("Up", StringComparison.OrdinalIgnoreCase)
            });
        }

        return (true, containers, string.Empty);
    }

    public async Task<List<DockerImageInfo>> GetImagesAsync(CancellationToken ct = default)
    {
        var images = new List<DockerImageInfo>();
        var result = await RunDockerAsync(
            "images --format \"{{.Repository}}\\t{{.Tag}}\\t{{.ID}}\\t{{.Size}}\"",
            timeoutMs: 12000,
            ct).ConfigureAwait(false);

        if (!result.Started || result.ExitCode != 0)
            return images;

        foreach (var rawLine in result.StdOut.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = rawLine.Split('\t');
            if (parts.Length < 4)
                continue;

            images.Add(new DockerImageInfo
            {
                Repository = parts[0].Trim(),
                Tag = parts[1].Trim(),
                Id = parts[2].Trim(),
                Size = parts[3].Trim()
            });
        }

        return images;
    }

    public async Task<string> StartOrStopContainerAsync(string id, bool start, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(id))
            return "Geçersiz konteyner kimliği.";

        var action = start ? "start" : "stop";
        var result = await RunDockerAsync($"{action} {EscapeArg(id.Trim())}", timeoutMs: 25000, ct)
            .ConfigureAwait(false);

        if (!result.Started)
            return result.Error;

        if (result.ExitCode != 0)
        {
            var err = string.IsNullOrWhiteSpace(result.StdErr) ? result.StdOut : result.StdErr;
            return $"Docker {action} hatası: {err.Trim()}";
        }

        return start
            ? $"Konteyner başlatıldı: {id.Trim()}"
            : $"Konteyner durduruldu: {id.Trim()}";
    }

    public async Task<string> GetContainerLogsAsync(string id, int tail = 80, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(id))
            return "Geçersiz konteyner kimliği.";

        var safeTail = Math.Clamp(tail, 1, 5000);
        var result = await RunDockerAsync(
            $"logs --tail {safeTail} {EscapeArg(id.Trim())}",
            timeoutMs: 15000,
            ct).ConfigureAwait(false);

        if (!result.Started)
            return result.Error;

        var combined = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(result.StdOut))
            combined.AppendLine(result.StdOut.TrimEnd());
        if (!string.IsNullOrWhiteSpace(result.StdErr))
            combined.AppendLine(result.StdErr.TrimEnd());

        return combined.Length > 0 ? combined.ToString().TrimEnd() : "(Log çıktısı yok)";
    }

    public async Task<string> SystemPruneAsync(CancellationToken ct = default)
    {
        var result = await RunDockerAsync("system prune -f", timeoutMs: 60000, ct).ConfigureAwait(false);
        if (!result.Started)
            return result.Error;

        if (result.ExitCode != 0)
        {
            var err = string.IsNullOrWhiteSpace(result.StdErr) ? result.StdOut : result.StdErr;
            return $"Docker prune hatası: {err.Trim()}";
        }

        return string.IsNullOrWhiteSpace(result.StdOut)
            ? "Docker temizliği tamamlandı."
            : result.StdOut.Trim();
    }

    private static async Task<(bool Started, int ExitCode, string StdOut, string StdErr, string Error)> RunDockerAsync(
        string arguments,
        int timeoutMs,
        CancellationToken ct)
    {
        try
        {
            using var proc = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = "docker",
                    Arguments = arguments,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8
                }
            };

            if (!proc.Start())
                return (false, -1, string.Empty, string.Empty, "Docker süreci başlatılamadı.");

            var stdoutTask = proc.StandardOutput.ReadToEndAsync(ct);
            var stderrTask = proc.StandardError.ReadToEndAsync(ct);

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(timeoutMs);

            try
            {
                await proc.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                try { proc.Kill(entireProcessTree: true); } catch { }
                return (false, -1, string.Empty, string.Empty, "Docker komutu zaman aşımına uğradı.");
            }

            var stdout = await stdoutTask.ConfigureAwait(false);
            var stderr = await stderrTask.ConfigureAwait(false);
            return (true, proc.ExitCode, stdout, stderr, string.Empty);
        }
        catch (Win32Exception)
        {
            return (false, -1, string.Empty, string.Empty, "Docker CLI bulunamadı (PATH içinde yüklü değil).");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return (false, -1, string.Empty, string.Empty, $"Docker çalıştırma hatası: {ex.Message}");
        }
    }

    private static string EscapeArg(string value)
    {
        if (value.Contains(' ') || value.Contains('"'))
            return $"\"{value.Replace("\"", "\\\"")}\"";
        return value;
    }
}
