using System.Diagnostics;
using System.IO;
using System.Net.NetworkInformation;
using System.Text;

namespace RustCommandCenter.Services;

public sealed class HostsDnsService
{
    public const string HostsFilePath = @"C:\Windows\System32\drivers\etc\hosts";

    public const string ProfileDefaultClean = "Varsayılan (Temiz)";
    public const string ProfileLocalDev = "Yerel Geliştirme (api.local, app.local, db.local -> 127.0.0.1)";
    public const string ProfileAdBlockBasic = "Reklam & İzleyici Engelleme (Temel)";

    public const string DnsCloudflare = "Cloudflare (1.1.1.1 / 1.0.0.1)";
    public const string DnsGoogle = "Google (8.8.8.8 / 8.8.4.4)";
    public const string DnsQuad9 = "Quad9 (9.9.9.9 / 149.112.112.112)";
    public const string DnsDhcp = "DHCP (Otomatik)";

    private const string BlockStartPrefix = "# >>> RustCommandCenter Profile: ";
    private const string BlockStartSuffix = " >>>";
    private const string BlockEndMarker = "# <<< RustCommandCenter Profile <<<";

    public static IReadOnlyList<string> BuiltInHostsProfiles { get; } = new[]
    {
        ProfileDefaultClean,
        ProfileLocalDev,
        ProfileAdBlockBasic
    };

    public static IReadOnlyList<string> BuiltInDnsProfiles { get; } = new[]
    {
        DnsCloudflare,
        DnsGoogle,
        DnsQuad9,
        DnsDhcp
    };

    private static readonly string[] BasicAdBlockDomains =
    {
        "doubleclick.net",
        "ad.doubleclick.net",
        "stats.g.doubleclick.net",
        "googlesyndication.com",
        "pagead2.googlesyndication.com",
        "googleadservices.com",
        "adservice.google.com",
        "google-analytics.com",
        "ssl.google-analytics.com",
        "ads.yahoo.com",
        "analytics.yahoo.com",
        "connect.facebook.net",
        "pixel.facebook.com",
        "ads.twitter.com",
        "analytics.twitter.com",
        "analytics.tiktok.com",
        "ads-api.tiktok.com",
        "telemetry.microsoft.com",
        "vortex.data.microsoft.com",
        "settings-win.data.microsoft.com"
    };

    public string ReadHostsContent()
    {
        if (!File.Exists(HostsFilePath))
            return string.Empty;

        return File.ReadAllText(HostsFilePath, Encoding.UTF8);
    }

    public string? GetActiveHostsProfile()
    {
        try
        {
            if (!File.Exists(HostsFilePath))
                return null;

            foreach (var line in File.ReadLines(HostsFilePath, Encoding.UTF8))
            {
                var trimmed = line.Trim();
                if (trimmed.StartsWith(BlockStartPrefix, StringComparison.Ordinal) &&
                    trimmed.EndsWith(BlockStartSuffix, StringComparison.Ordinal) &&
                    trimmed.Length > BlockStartPrefix.Length + BlockStartSuffix.Length)
                {
                    return trimmed[BlockStartPrefix.Length..^BlockStartSuffix.Length].Trim();
                }
            }

            return ProfileDefaultClean;
        }
        catch
        {
            return null;
        }
    }

    public async Task<(bool Ok, string Msg)> ApplyHostsProfileAsync(string profileName, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(profileName))
            return (false, "Geçerli bir Hosts profili seçilmedi.");

        var normalizedProfile = profileName.Trim();
        var blockEntries = GetProfileEntries(normalizedProfile);
        if (blockEntries is null)
            return (false, $"Bilinmeyen Hosts profili: {normalizedProfile}");

        string existingContent;
        try
        {
            existingContent = File.Exists(HostsFilePath)
                ? await File.ReadAllTextAsync(HostsFilePath, Encoding.UTF8, ct).ConfigureAwait(false)
                : string.Empty;
        }
        catch (Exception ex)
        {
            return (false, $"Hosts dosyası okunamadı: {ex.Message}");
        }

        var updatedContent = BuildHostsWithProfileBlock(existingContent, normalizedProfile, blockEntries);
        var (ok, msg) = await SaveRawHostsContentAsync(updatedContent, ct).ConfigureAwait(false);

        return ok
            ? (true, $"Hosts profili uygulandı: {normalizedProfile}")
            : (false, msg);
    }

    public async Task<(bool Ok, string Msg)> SaveRawHostsContentAsync(string content, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        var normalizedContent = (content ?? string.Empty).Replace("\r\n", "\n").Replace("\n", Environment.NewLine);
        var utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        if (ElevationService.IsAdministrator())
        {
            try
            {
                await File.WriteAllTextAsync(HostsFilePath, normalizedContent, utf8NoBom, ct).ConfigureAwait(false);
                return (true, "Hosts dosyası başarıyla güncellendi.");
            }
            catch (Exception ex)
            {
                return (false, $"Hosts dosyası yazılamadı: {ex.Message}");
            }
        }

        var tempFile = Path.Combine(Path.GetTempPath(), $"rcc_hosts_{Guid.NewGuid():N}.tmp");
        try
        {
            await File.WriteAllTextAsync(tempFile, normalizedContent, utf8NoBom, ct).ConfigureAwait(false);

            var escapedTemp = tempFile.Replace("'", "''");
            var escapedTarget = HostsFilePath.Replace("'", "''");
            var script = $"[System.IO.File]::Copy('{escapedTemp}', '{escapedTarget}', $true)";
            var encodedCommand = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));

            var (ok, cancelled, output) = await ElevationService
                .RunElevatedProcessAsync(
                    "powershell.exe",
                    $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand {encodedCommand}",
                    ct)
                .ConfigureAwait(false);

            if (ok)
                return (true, "Hosts dosyası yönetici izniyle başarıyla güncellendi.");

            return cancelled
                ? (false, "Hosts dosyasını güncellemek için yönetici izni iptal edildi.")
                : (false, $"Hosts dosyası güncellenemedi: {output}");
        }
        catch (Exception ex)
        {
            return (false, $"Hosts dosyası güncellenirken hata oluştu: {ex.Message}");
        }
        finally
        {
            try
            {
                if (File.Exists(tempFile))
                    File.Delete(tempFile);
            }
            catch
            {
                // Best-effort cleanup
            }
        }
    }

    public List<string> GetActiveAdapterNames()
    {
        try
        {
            return NetworkInterface.GetAllNetworkInterfaces()
                .Where(ni =>
                    ni.OperationalStatus == OperationalStatus.Up &&
                    ni.NetworkInterfaceType != NetworkInterfaceType.Loopback &&
                    ni.NetworkInterfaceType != NetworkInterfaceType.Tunnel &&
                    !string.IsNullOrWhiteSpace(ni.Name))
                .Select(ni => ni.Name.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch
        {
            return new List<string>();
        }
    }

    public async Task<(bool Ok, string Msg)> SetDnsProfileAsync(
        string adapterName,
        string profile,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(adapterName))
            return (false, "Geçerli bir ağ bağdaştırıcısı seçilmedi.");

        if (string.IsNullOrWhiteSpace(profile))
            return (false, "Geçerli bir DNS profili seçilmedi.");

        var cleanAdapter = adapterName.Trim().Replace("\"", string.Empty);
        var commands = BuildNetshDnsCommands(cleanAdapter, profile.Trim());
        if (commands is null)
            return (false, $"Desteklenmeyen DNS profili: {profile}");

        if (ElevationService.IsAdministrator())
        {
            foreach (var netshArgs in commands)
            {
                var (ok, output) = await RunNetshDirectAsync(netshArgs, ct).ConfigureAwait(false);
                if (!ok)
                    return (false, $"DNS ayarlanamadı ({cleanAdapter}): {output}");
            }

            return (true, $"DNS profili uygulandı ({cleanAdapter}): {profile}");
        }

        var scriptBuilder = new StringBuilder();
        scriptBuilder.AppendLine("$ErrorActionPreference = 'Stop'");
        foreach (var netshArgs in commands)
        {
            var escapedArgs = netshArgs.Replace("'", "''");
            scriptBuilder.AppendLine($"$p = Start-Process -FilePath 'netsh.exe' -ArgumentList '{escapedArgs}' -NoNewWindow -Wait -PassThru");
            scriptBuilder.AppendLine("if ($p.ExitCode -ne 0) { exit $p.ExitCode }");
        }

        var encodedCommand = Convert.ToBase64String(Encoding.Unicode.GetBytes(scriptBuilder.ToString()));
        var (elevatedOk, cancelled, elevatedOutput) = await ElevationService
            .RunElevatedProcessAsync(
                "powershell.exe",
                $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand {encodedCommand}",
                ct)
            .ConfigureAwait(false);

        if (elevatedOk)
            return (true, $"DNS profili yönetici izniyle uygulandı ({cleanAdapter}): {profile}");

        return cancelled
            ? (false, "DNS değişikliği için yönetici izni iptal edildi.")
            : (false, $"DNS ayarlanamadı ({cleanAdapter}): {elevatedOutput}");
    }

    private static string[]? GetProfileEntries(string profileName)
    {
        if (profileName.Equals(ProfileDefaultClean, StringComparison.OrdinalIgnoreCase) ||
            profileName.Contains("Varsayılan", StringComparison.OrdinalIgnoreCase))
        {
            return Array.Empty<string>();
        }

        if (profileName.Equals(ProfileLocalDev, StringComparison.OrdinalIgnoreCase) ||
            profileName.Contains("Yerel Geliştirme", StringComparison.OrdinalIgnoreCase))
        {
            return new[]
            {
                "127.0.0.1 api.local",
                "127.0.0.1 app.local",
                "127.0.0.1 db.local"
            };
        }

        if (profileName.Equals(ProfileAdBlockBasic, StringComparison.OrdinalIgnoreCase) ||
            profileName.Contains("Reklam", StringComparison.OrdinalIgnoreCase))
        {
            return BasicAdBlockDomains.Select(d => $"0.0.0.0 {d}").ToArray();
        }

        return null;
    }

    private static string BuildHostsWithProfileBlock(string existingContent, string profileName, string[] entries)
    {
        var preservedLines = new List<string>();
        var insideManagedBlock = false;

        using (var reader = new StringReader(existingContent))
        {
            string? line;
            while ((line = reader.ReadLine()) is not null)
            {
                var trimmed = line.Trim();

                if (!insideManagedBlock &&
                    trimmed.StartsWith(BlockStartPrefix, StringComparison.Ordinal) &&
                    trimmed.EndsWith(BlockStartSuffix, StringComparison.Ordinal))
                {
                    insideManagedBlock = true;
                    continue;
                }

                if (insideManagedBlock)
                {
                    if (trimmed.Equals(BlockEndMarker, StringComparison.Ordinal))
                    {
                        insideManagedBlock = false;
                    }
                    continue;
                }

                preservedLines.Add(line);
            }
        }

        while (preservedLines.Count > 0 && string.IsNullOrWhiteSpace(preservedLines[^1]))
        {
            preservedLines.RemoveAt(preservedLines.Count - 1);
        }

        var sb = new StringBuilder();
        foreach (var line in preservedLines)
        {
            sb.AppendLine(line);
        }

        if (entries.Length > 0)
        {
            if (sb.Length > 0)
                sb.AppendLine();

            sb.Append(BlockStartPrefix).Append(profileName).AppendLine(BlockStartSuffix);
            foreach (var entry in entries)
            {
                sb.AppendLine(entry);
            }
            sb.AppendLine(BlockEndMarker);
        }

        return sb.ToString();
    }

    private static List<string>? BuildNetshDnsCommands(string adapterName, string profile)
    {
        if (profile.Equals(DnsDhcp, StringComparison.OrdinalIgnoreCase) ||
            profile.Contains("DHCP", StringComparison.OrdinalIgnoreCase))
        {
            return new List<string>
            {
                $"interface ip set dns name=\"{adapterName}\" source=dhcp"
            };
        }

        string? primary = null;
        string? secondary = null;

        if (profile.Equals(DnsCloudflare, StringComparison.OrdinalIgnoreCase) ||
            profile.Contains("Cloudflare", StringComparison.OrdinalIgnoreCase))
        {
            primary = "1.1.1.1";
            secondary = "1.0.0.1";
        }
        else if (profile.Equals(DnsGoogle, StringComparison.OrdinalIgnoreCase) ||
                 profile.Contains("Google", StringComparison.OrdinalIgnoreCase))
        {
            primary = "8.8.8.8";
            secondary = "8.8.4.4";
        }
        else if (profile.Equals(DnsQuad9, StringComparison.OrdinalIgnoreCase) ||
                 profile.Contains("Quad9", StringComparison.OrdinalIgnoreCase))
        {
            primary = "9.9.9.9";
            secondary = "149.112.112.112";
        }

        if (primary is null || secondary is null)
            return null;

        return new List<string>
        {
            $"interface ip set dns name=\"{adapterName}\" source=static addr={primary} validate=no",
            $"interface ip add dns name=\"{adapterName}\" addr={secondary} index=2 validate=no"
        };
    }

    private static async Task<(bool Ok, string Output)> RunNetshDirectAsync(string arguments, CancellationToken ct)
    {
        var psi = new ProcessStartInfo
        {
            FileName = "netsh.exe",
            Arguments = arguments,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };

        using var proc = Process.Start(psi);
        if (proc is null)
            return (false, "netsh.exe başlatılamadı.");

        var stdoutTask = proc.StandardOutput.ReadToEndAsync(ct);
        var stderrTask = proc.StandardError.ReadToEndAsync(ct);

        await proc.WaitForExitAsync(ct).ConfigureAwait(false);
        var stdout = (await stdoutTask.ConfigureAwait(false)).Trim();
        var stderr = (await stderrTask.ConfigureAwait(false)).Trim();

        var combined = string.IsNullOrWhiteSpace(stderr) ? stdout : $"{stdout} {stderr}".Trim();
        return proc.ExitCode == 0
            ? (true, combined)
            : (false, string.IsNullOrWhiteSpace(combined) ? $"Çıkış kodu: {proc.ExitCode}" : combined);
    }
}
