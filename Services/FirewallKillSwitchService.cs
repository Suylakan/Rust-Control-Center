using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace RustCommandCenter.Services;

public sealed class BlockedAppRule
{
    public string RuleName { get; set; } = string.Empty;
    public string AppName { get; set; } = string.Empty;
    public string ExecutablePath { get; set; } = string.Empty;
    public string Direction { get; set; } = string.Empty;
    public bool Enabled { get; set; }
}

public sealed partial class FirewallKillSwitchService
{
    public const string RulePrefix = "RCC_Block_";

    public async Task<(bool Ok, string Msg)> BlockAppAsync(
        string exePath,
        string appName,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(exePath))
            return (false, "Engellenecek yürütülebilir dosya yolu belirtilmedi.");

        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(exePath.Trim().Trim('"'));
        }
        catch (Exception ex)
        {
            return (false, $"Geçersiz dosya yolu: {ex.Message}");
        }

        if (!File.Exists(fullPath))
            return (false, $"Dosya bulunamadı: {fullPath}");

        var displayName = string.IsNullOrWhiteSpace(appName)
            ? Path.GetFileNameWithoutExtension(fullPath)
            : appName.Trim();

        var safeRuleBase = SanitizeRuleToken(displayName);
        if (string.IsNullOrWhiteSpace(safeRuleBase))
            safeRuleBase = SanitizeRuleToken(Path.GetFileNameWithoutExtension(fullPath));

        if (string.IsNullOrWhiteSpace(safeRuleBase))
            safeRuleBase = "App";

        var inRuleName = $"{RulePrefix}{safeRuleBase}_In";
        var outRuleName = $"{RulePrefix}{safeRuleBase}_Out";

        var argList = new List<string[]>
        {
            new[]
            {
                "advfirewall", "firewall", "add", "rule",
                $"name={inRuleName}",
                "dir=in",
                "action=block",
                $"program={fullPath}",
                "enable=yes"
            },
            new[]
            {
                "advfirewall", "firewall", "add", "rule",
                $"name={outRuleName}",
                "dir=out",
                "action=block",
                $"program={fullPath}",
                "enable=yes"
            }
        };

        var (ok, cancelled, output) = await ExecuteNetshBatchAsync(argList, ct).ConfigureAwait(false);
        if (ok)
            return (true, $"Uygulama ağ erişimi engellendi (Gelen + Giden): {displayName}");

        return cancelled
            ? (false, "Güvenlik duvarı kuralı eklemek için yönetici izni iptal edildi.")
            : (false, $"Güvenlik duvarı kuralı eklenemedi: {output}");
    }

    public async Task<(bool Ok, string Msg)> UnblockAppAsync(string exePath, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(exePath))
            return (false, "Engeli kaldırılacak uygulama yolu belirtilmedi.");

        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(exePath.Trim().Trim('"'));
        }
        catch (Exception ex)
        {
            return (false, $"Geçersiz dosya yolu: {ex.Message}");
        }

        var existingRules = await GetBlockedAppsAsync(ct).ConfigureAwait(false);
        var matchingRuleNames = existingRules
            .Where(r => string.Equals(NormalizePath(r.ExecutablePath), NormalizePath(fullPath), StringComparison.OrdinalIgnoreCase))
            .Select(r => r.RuleName)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (matchingRuleNames.Count == 0)
            return (false, $"Bu uygulama için aktif {RulePrefix} kuralı bulunamadı.");

        var argList = matchingRuleNames
            .Select(ruleName => new[] { "advfirewall", "firewall", "delete", "rule", $"name={ruleName}" })
            .ToList();

        var (ok, cancelled, output) = await ExecuteNetshBatchAsync(argList, ct).ConfigureAwait(false);
        if (ok)
            return (true, $"Uygulama ağ engeli kaldırıldı ({matchingRuleNames.Count} kural silindi).");

        return cancelled
            ? (false, "Güvenlik duvarı kuralını silmek için yönetici izni iptal edildi.")
            : (false, $"Güvenlik duvarı kuralı silinemedi: {output}");
    }

    public async Task<List<BlockedAppRule>> GetBlockedAppsAsync(CancellationToken ct = default)
    {
        var psi = new ProcessStartInfo
        {
            FileName = "cmd.exe",
            Arguments = "/c \"chcp 65001 >nul && netsh advfirewall firewall show rule name=all verbose\"",
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            CreateNoWindow = true
        };

        using var proc = Process.Start(psi);
        if (proc is null)
            return new List<BlockedAppRule>();

        var stdoutTask = proc.StandardOutput.ReadToEndAsync(ct);
        var stderrTask = proc.StandardError.ReadToEndAsync(ct);

        await proc.WaitForExitAsync(ct).ConfigureAwait(false);
        var stdout = await stdoutTask.ConfigureAwait(false);
        _ = await stderrTask.ConfigureAwait(false);

        return ParseBlockedRules(stdout);
    }

    private static List<BlockedAppRule> ParseBlockedRules(string output)
    {
        var rules = new List<BlockedAppRule>();
        if (string.IsNullOrWhiteSpace(output))
            return rules;

        string? currentRuleName = null;
        string? currentProgram = null;
        string? currentDirection = null;
        bool currentEnabled = false;

        void FlushCurrent()
        {
            if (string.IsNullOrWhiteSpace(currentRuleName) ||
                !currentRuleName.StartsWith(RulePrefix, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            rules.Add(new BlockedAppRule
            {
                RuleName = currentRuleName,
                AppName = ExtractAppNameFromRuleName(currentRuleName),
                ExecutablePath = currentProgram ?? string.Empty,
                Direction = NormalizeDirection(currentDirection),
                Enabled = currentEnabled
            });
        }

        using var reader = new StringReader(output);
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            var trimmed = line.Trim();
            if (string.IsNullOrEmpty(trimmed))
            {
                FlushCurrent();
                currentRuleName = null;
                currentProgram = null;
                currentDirection = null;
                currentEnabled = false;
                continue;
            }

            var colonIndex = trimmed.IndexOf(':');
            if (colonIndex <= 0)
                continue;

            var key = trimmed[..colonIndex].Trim();
            var value = trimmed[(colonIndex + 1)..].Trim();

            if (IsRuleNameKey(key))
            {
                if (currentRuleName is not null)
                {
                    FlushCurrent();
                    currentProgram = null;
                    currentDirection = null;
                    currentEnabled = false;
                }
                currentRuleName = value;
            }
            else if (IsEnabledKey(key))
            {
                currentEnabled = IsTruthyYes(value);
            }
            else if (IsDirectionKey(key))
            {
                currentDirection = value;
            }
            else if (IsProgramKey(key))
            {
                currentProgram = value;
            }
        }

        FlushCurrent();

        return rules
            .OrderBy(r => r.AppName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.Direction, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static async Task<(bool Ok, bool Cancelled, string Output)> ExecuteNetshBatchAsync(
        List<string[]> commandArgLists,
        CancellationToken ct)
    {
        if (ElevationService.IsAdministrator())
        {
            foreach (var args in commandArgLists)
            {
                var (ok, output) = await RunNetshDirectAsync(args, ct).ConfigureAwait(false);
                if (!ok)
                    return (false, false, output);
            }

            return (true, false, "Başarılı.");
        }

        var scriptBuilder = new StringBuilder();
        scriptBuilder.AppendLine("$ErrorActionPreference = 'Stop'");
        foreach (var args in commandArgLists)
        {
            var escapedArgs = string.Join(" ", args.Select(a => $"'{a.Replace("'", "''")}'"));
            scriptBuilder.AppendLine($"& netsh.exe {escapedArgs}");
            scriptBuilder.AppendLine("if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }");
        }

        var encodedCommand = Convert.ToBase64String(Encoding.Unicode.GetBytes(scriptBuilder.ToString()));
        return await ElevationService
            .RunElevatedProcessAsync(
                "powershell.exe",
                $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand {encodedCommand}",
                ct)
            .ConfigureAwait(false);
    }

    private static async Task<(bool Ok, string Output)> RunNetshDirectAsync(string[] arguments, CancellationToken ct)
    {
        var psi = new ProcessStartInfo
        {
            FileName = "netsh.exe",
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };

        foreach (var arg in arguments)
        {
            psi.ArgumentList.Add(arg);
        }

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

    private static string SanitizeRuleToken(string input)
    {
        var cleaned = InvalidRuleCharsRegex().Replace(input.Trim(), "_");
        return cleaned.Trim('_');
    }

    private static string ExtractAppNameFromRuleName(string ruleName)
    {
        var name = ruleName;
        if (name.StartsWith(RulePrefix, StringComparison.OrdinalIgnoreCase))
            name = name[RulePrefix.Length..];

        if (name.EndsWith("_In", StringComparison.OrdinalIgnoreCase))
            name = name[..^3];
        else if (name.EndsWith("_Out", StringComparison.OrdinalIgnoreCase))
            name = name[..^4];

        return name.Replace('_', ' ').Trim();
    }

    private static string NormalizePath(string path)
    {
        try
        {
            var expanded = Environment.ExpandEnvironmentVariables(path).Trim().Trim('"');
            return Path.GetFullPath(expanded);
        }
        catch
        {
            return path.Trim().Trim('"');
        }
    }

    private static string NormalizeDirection(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return "Bilinmiyor";

        var val = raw.Trim();
        if (val.Equals("In", StringComparison.OrdinalIgnoreCase) ||
            val.Equals("Inbound", StringComparison.OrdinalIgnoreCase) ||
            val.Contains("İçeri", StringComparison.OrdinalIgnoreCase) ||
            val.Contains("Gelen", StringComparison.OrdinalIgnoreCase))
        {
            return "In";
        }

        if (val.Equals("Out", StringComparison.OrdinalIgnoreCase) ||
            val.Equals("Outbound", StringComparison.OrdinalIgnoreCase) ||
            val.Contains("Dışarı", StringComparison.OrdinalIgnoreCase) ||
            val.Contains("Giden", StringComparison.OrdinalIgnoreCase))
        {
            return "Out";
        }

        return val;
    }

    private static bool IsRuleNameKey(string key) =>
        key.Equals("Rule Name", StringComparison.OrdinalIgnoreCase) ||
        key.Equals("Kural Adı", StringComparison.OrdinalIgnoreCase);

    private static bool IsEnabledKey(string key) =>
        key.Equals("Enabled", StringComparison.OrdinalIgnoreCase) ||
        key.Equals("Etkin", StringComparison.OrdinalIgnoreCase);

    private static bool IsDirectionKey(string key) =>
        key.Equals("Direction", StringComparison.OrdinalIgnoreCase) ||
        key.Equals("Yön", StringComparison.OrdinalIgnoreCase);

    private static bool IsProgramKey(string key) =>
        key.Equals("Program", StringComparison.OrdinalIgnoreCase);

    private static bool IsTruthyYes(string value) =>
        value.Equals("Yes", StringComparison.OrdinalIgnoreCase) ||
        value.Equals("Evet", StringComparison.OrdinalIgnoreCase) ||
        value.Equals("True", StringComparison.OrdinalIgnoreCase);

    [GeneratedRegex(@"[^a-zA-Z0-9._-]+")]
    private static partial Regex InvalidRuleCharsRegex();
}
