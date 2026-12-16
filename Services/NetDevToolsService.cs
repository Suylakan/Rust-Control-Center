using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;

namespace RustCommandCenter.Services;

public sealed class SshProfile
{
    public string Name { get; set; } = string.Empty;
    public string Host { get; set; } = string.Empty;
    public int Port { get; set; } = 22;
    public string User { get; set; } = string.Empty;
    public string LocalForward { get; set; } = string.Empty;
}

public sealed class LanDeviceInfo
{
    public string Ip { get; set; } = string.Empty;
    public string Mac { get; set; } = string.Empty;
    public string Hostname { get; set; } = string.Empty;
    public string OpenPorts { get; set; } = string.Empty;
}

public sealed class EnvEntry
{
    public string Key { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
    public bool IsSecret { get; set; }
}

public sealed class NetDevToolsService
{
    private static readonly int[] CommonPorts = [22, 80, 443, 445, 3389, 8080, 1234, 11434];

    private static readonly string[] SecretKeyKeywords =
    [
        "KEY", "SECRET", "TOKEN", "PASS", "PWD", "AUTH", "URL"
    ];

    private static readonly string[] PriorityEnvFiles =
    [
        ".env", ".env.local", ".env.dev", ".env.prod"
    ];

    private static readonly Regex ArpLineRegex = new(
        @"(?<ip>\d{1,3}(?:\.\d{1,3}){3})\s+(?<mac>[0-9a-fA-F]{2}(?:-[0-9a-fA-F]{2}){5})",
        RegexOptions.Compiled);

    // -------------------------------------------------------------------------
    // SSH & Port Forwarding
    // -------------------------------------------------------------------------

    public string BuildSshCommand(SshProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);

        var host = profile.Host?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(host))
            return string.Empty;

        var args = new List<string> { "ssh" };

        if (profile.Port > 0 && profile.Port != 22)
        {
            args.Add("-p");
            args.Add(profile.Port.ToString());
        }

        if (!string.IsNullOrWhiteSpace(profile.LocalForward))
        {
            args.Add("-L");
            args.Add(profile.LocalForward.Trim());
        }

        var user = profile.User?.Trim();
        var target = string.IsNullOrWhiteSpace(user) ? host : $"{user}@{host}";
        args.Add(target);

        return string.Join(" ", args);
    }

    public List<string> GetActiveSshTunnels()
    {
        var results = new List<string>();
        Process[] sshProcesses;
        try
        {
            sshProcesses = Process.GetProcessesByName("ssh");
        }
        catch
        {
            return results;
        }

        if (sshProcesses.Length == 0)
            return results;

        try
        {
            var cimLines = QuerySshCommandLinesViaCim();
            if (cimLines.Count > 0)
                return cimLines;

            foreach (var proc in sshProcesses)
            {
                results.Add($"PID {proc.Id} | ssh.exe");
            }

            return results;
        }
        finally
        {
            foreach (var proc in sshProcesses)
            {
                proc.Dispose();
            }
        }
    }

    private static List<string> QuerySshCommandLinesViaCim()
    {
        var lines = new List<string>();
        try
        {
            using var proc = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = "powershell.exe",
                    Arguments = "-NoProfile -NonInteractive -Command \"Get-CimInstance Win32_Process -Filter \\\"Name='ssh.exe'\\\" | ForEach-Object { \\\"PID $($_.ProcessId) | $($_.CommandLine)\\\" }\"",
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    StandardOutputEncoding = Encoding.UTF8
                }
            };

            if (!proc.Start())
                return lines;

            var output = proc.StandardOutput.ReadToEnd();
            if (!proc.WaitForExit(4000))
            {
                try { proc.Kill(entireProcessTree: true); } catch { }
                return lines;
            }

            foreach (var line in output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
            {
                var trimmed = line.Trim();
                if (!string.IsNullOrEmpty(trimmed))
                    lines.Add(trimmed);
            }
        }
        catch
        {
            // Fallback handled by caller.
        }

        return lines;
    }

    // -------------------------------------------------------------------------
    // LAN Device & Port Scanner
    // -------------------------------------------------------------------------

    public async Task<List<LanDeviceInfo>> ScanLanAsync(CancellationToken ct = default)
    {
        var localIp = GetPrimaryLocalIPv4();
        if (localIp is null)
            return new List<LanDeviceInfo>();

        var bytes = localIp.GetAddressBytes();
        var prefix = $"{bytes[0]}.{bytes[1]}.{bytes[2]}.";
        var liveIps = new ConcurrentBag<string>();

        using (var pingGate = new SemaphoreSlim(64))
        {
            var pingTasks = new List<Task>(254);
            for (var octet = 1; octet <= 254; octet++)
            {
                var ip = prefix + octet;
                pingTasks.Add(Task.Run(async () =>
                {
                    await pingGate.WaitAsync(ct).ConfigureAwait(false);
                    try
                    {
                        using var ping = new Ping();
                        var reply = await ping.SendPingAsync(ip, 250).ConfigureAwait(false);
                        if (reply.Status == IPStatus.Success)
                        {
                            liveIps.Add(ip);
                        }
                    }
                    catch
                    {
                        // Host unreachable or timed out.
                    }
                    finally
                    {
                        pingGate.Release();
                    }
                }, ct));
            }

            await Task.WhenAll(pingTasks).ConfigureAwait(false);
        }

        var uniqueLiveIps = new HashSet<string>(liveIps, StringComparer.OrdinalIgnoreCase)
        {
            localIp.ToString()
        };

        var arpTable = await ReadArpTableAsync(ct).ConfigureAwait(false);
        var devices = new ConcurrentBag<LanDeviceInfo>();

        using (var probeGate = new SemaphoreSlim(16))
        {
            var probeTasks = uniqueLiveIps.Select(ip => Task.Run(async () =>
            {
                await probeGate.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    var hostnameTask = ResolveHostnameAsync(ip, ct);
                    var portsTask = ScanCommonPortsAsync(ip, ct);
                    await Task.WhenAll(hostnameTask, portsTask).ConfigureAwait(false);

                    arpTable.TryGetValue(ip, out var mac);
                    devices.Add(new LanDeviceInfo
                    {
                        Ip = ip,
                        Mac = mac ?? string.Empty,
                        Hostname = hostnameTask.Result,
                        OpenPorts = string.Join(", ", portsTask.Result)
                    });
                }
                finally
                {
                    probeGate.Release();
                }
            }, ct));

            await Task.WhenAll(probeTasks).ConfigureAwait(false);
        }

        return devices
            .OrderBy(d => ParseLastOctet(d.Ip))
            .ToList();
    }

    private static IPAddress? GetPrimaryLocalIPv4()
    {
        IPAddress? fallback = null;

        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up)
                continue;

            if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                continue;

            var props = nic.GetIPProperties();
            var hasGateway = props.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork);

            foreach (var unicast in props.UnicastAddresses)
            {
                if (unicast.Address.AddressFamily != AddressFamily.InterNetwork)
                    continue;

                if (IPAddress.IsLoopback(unicast.Address))
                    continue;

                if (hasGateway)
                    return unicast.Address;

                fallback ??= unicast.Address;
            }
        }

        return fallback;
    }

    private static async Task<Dictionary<string, string>> ReadArpTableAsync(CancellationToken ct)
    {
        var table = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var proc = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = "arp",
                    Arguments = "-a",
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                }
            };

            if (!proc.Start())
                return table;

            var output = await proc.StandardOutput.ReadToEndAsync(ct).ConfigureAwait(false);
            await proc.WaitForExitAsync(ct).ConfigureAwait(false);

            foreach (Match match in ArpLineRegex.Matches(output))
            {
                var ip = match.Groups["ip"].Value;
                var mac = match.Groups["mac"].Value.ToUpperInvariant();
                table[ip] = mac;
            }
        }
        catch
        {
            // ARP lookup is best-effort.
        }

        return table;
    }

    private static async Task<string> ResolveHostnameAsync(string ip, CancellationToken ct)
    {
        try
        {
            var resolveTask = Dns.GetHostEntryAsync(ip);
            var completed = await Task.WhenAny(resolveTask, Task.Delay(400, ct)).ConfigureAwait(false);
            if (completed == resolveTask)
            {
                var entry = await resolveTask.ConfigureAwait(false);
                return entry.HostName ?? string.Empty;
            }
        }
        catch
        {
            // Reverse DNS unavailable.
        }

        return string.Empty;
    }

    private static async Task<List<int>> ScanCommonPortsAsync(string ip, CancellationToken ct)
    {
        var open = new ConcurrentBag<int>();

        var tasks = CommonPorts.Select(async port =>
        {
            using var client = new TcpClient();
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(200);
            try
            {
                await client.ConnectAsync(ip, port, timeoutCts.Token).ConfigureAwait(false);
                if (client.Connected)
                    open.Add(port);
            }
            catch
            {
                // Port closed or filtered.
            }
        });

        await Task.WhenAll(tasks).ConfigureAwait(false);
        return open.OrderBy(p => p).ToList();
    }

    private static int ParseLastOctet(string ip)
    {
        var lastDot = ip.LastIndexOf('.');
        if (lastDot >= 0 && int.TryParse(ip.AsSpan(lastDot + 1), out var octet))
            return octet;
        return 999;
    }

    // -------------------------------------------------------------------------
    // .env Secure Editor
    // -------------------------------------------------------------------------

    public static bool IsSecretKey(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
            return false;

        foreach (var keyword in SecretKeyKeywords)
        {
            if (key.Contains(keyword, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    public List<EnvEntry> ParseEnvFile(string path)
    {
        var entries = new List<EnvEntry>();
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return entries;

        foreach (var rawLine in File.ReadAllLines(path, Encoding.UTF8))
        {
            var line = rawLine.Trim();
            if (string.IsNullOrEmpty(line) || line.StartsWith('#'))
                continue;

            if (line.StartsWith("export ", StringComparison.Ordinal))
                line = line[7..].TrimStart();

            var eqIndex = line.IndexOf('=');
            if (eqIndex <= 0)
                continue;

            var key = line[..eqIndex].Trim();
            var value = line[(eqIndex + 1)..].Trim();

            if (value.Length >= 2 &&
                ((value[0] == '"' && value[^1] == '"') || (value[0] == '\'' && value[^1] == '\'')))
            {
                value = value[1..^1];
            }

            entries.Add(new EnvEntry
            {
                Key = key,
                Value = value,
                IsSecret = IsSecretKey(key)
            });
        }

        return entries;
    }

    public void SaveEnvFile(string path, IEnumerable<EnvEntry> entries)
    {
        if (string.IsNullOrWhiteSpace(path))
            throw new ArgumentException("Dosya yolu boş olamaz.", nameof(path));

        ArgumentNullException.ThrowIfNull(entries);

        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(dir))
            Directory.CreateDirectory(dir);

        var lines = new List<string>();
        foreach (var entry in entries)
        {
            if (string.IsNullOrWhiteSpace(entry.Key))
                continue;

            var key = entry.Key.Trim();
            var val = entry.Value ?? string.Empty;
            var formattedValue = NeedsEnvQuoting(val)
                ? $"\"{val.Replace("\\", "\\\\").Replace("\"", "\\\"")}\""
                : val;

            lines.Add($"{key}={formattedValue}");
        }

        File.WriteAllLines(path, lines, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    public List<string> FindEnvProfiles(string folder)
    {
        var profiles = new List<string>();
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
            return profiles;

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var priority in PriorityEnvFiles)
        {
            var fullPath = Path.Combine(folder, priority);
            if (File.Exists(fullPath) && seen.Add(priority))
                profiles.Add(priority);
        }

        foreach (var file in Directory.GetFiles(folder, ".env*", System.IO.SearchOption.TopDirectoryOnly))
        {
            var fileName = Path.GetFileName(file);
            if (seen.Add(fileName))
                profiles.Add(fileName);
        }

        return profiles;
    }

    public void SwitchEnvProfile(string folder, string sourceProfileFile)
    {
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
            throw new DirectoryNotFoundException($"Klasör bulunamadı: {folder}");

        if (string.IsNullOrWhiteSpace(sourceProfileFile))
            throw new ArgumentException("Kaynak profil dosyası belirtilmedi.", nameof(sourceProfileFile));

        var sourcePath = Path.IsPathRooted(sourceProfileFile)
            ? sourceProfileFile
            : Path.Combine(folder, sourceProfileFile);

        if (!File.Exists(sourcePath))
            throw new FileNotFoundException("Kaynak .env profili bulunamadı.", sourcePath);

        var targetPath = Path.Combine(folder, ".env");
        if (string.Equals(Path.GetFullPath(sourcePath), Path.GetFullPath(targetPath), StringComparison.OrdinalIgnoreCase))
            return;

        File.Copy(sourcePath, targetPath, overwrite: true);
    }

    private static bool NeedsEnvQuoting(string value)
    {
        if (string.IsNullOrEmpty(value))
            return false;

        return value.Contains(' ') ||
               value.Contains('\t') ||
               value.Contains('#') ||
               value.Contains('"') ||
               value.Contains('\'') ||
               value.Contains('\r') ||
               value.Contains('\n');
    }
}
