using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;

namespace RustCommandCenter.Services;

public sealed class BackupExportService
{
    private const int WingetListTimeoutMs = 15_000;

    private static readonly string[] CoreRustCliWingetIds =
    {
        "BurntSushi.ripgrep.MSVC",
        "sharkdp.fd",
        "sharkdp.bat",
        "bootandy.dust",
        "eza-community.eza",
        "ajeetdsouza.zoxide",
        "Starship.Starship",
        "Alacritty.Alacritty",
        "Nushell.Nushell",
        "ouch-org.ouch",
        "Gyan.FFmpeg"
    };

    /// <summary>
    /// Bundles settings.json, alacritty.toml, starship.toml, PowerShell_profile.ps1, and a generated
    /// restore_winget.ps1 script into a single ZIP archive.
    /// </summary>
    public async Task<(bool Ok, string ZipPath, string Msg)> ExportBackupZipAsync(
        string outputZipPath,
        string settingsPath,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(outputZipPath))
            return (false, string.Empty, "Geçerli bir çıktı ZIP yolu belirtilmelidir.");

        var stagingDir = Path.Combine(Path.GetTempPath(), $"rcc_backup_{Guid.NewGuid():N}");

        try
        {
            Directory.CreateDirectory(stagingDir);
            var includedFiles = new List<string>();

            // 1. settings.json
            if (!string.IsNullOrWhiteSpace(settingsPath) && File.Exists(settingsPath))
            {
                File.Copy(settingsPath, Path.Combine(stagingDir, "settings.json"), overwrite: true);
                includedFiles.Add("settings.json");
            }

            // 2. alacritty.toml
            var alacrittyPath = FindFirstExisting(
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "alacritty", "alacritty.toml"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config", "alacritty", "alacritty.toml"));
            if (alacrittyPath is not null)
            {
                File.Copy(alacrittyPath, Path.Combine(stagingDir, "alacritty.toml"), overwrite: true);
                includedFiles.Add("alacritty.toml");
            }

            // 3. starship.toml
            var starshipPath = FindFirstExisting(
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config", "starship.toml"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "starship.toml"));
            if (starshipPath is not null)
            {
                File.Copy(starshipPath, Path.Combine(stagingDir, "starship.toml"), overwrite: true);
                includedFiles.Add("starship.toml");
            }

            // 4. PowerShell_profile.ps1
            var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            var psProfilePath = FindFirstExisting(
                Path.Combine(docs, "PowerShell", "Microsoft.PowerShell_profile.ps1"),
                Path.Combine(docs, "WindowsPowerShell", "Microsoft.PowerShell_profile.ps1"));
            if (psProfilePath is not null)
            {
                File.Copy(psProfilePath, Path.Combine(stagingDir, "PowerShell_profile.ps1"), overwrite: true);
                includedFiles.Add("PowerShell_profile.ps1");
            }

            // 5. Generated restore_winget.ps1
            var restoreScript = await GenerateRestoreWingetScriptAsync(ct).ConfigureAwait(false);
            await File.WriteAllTextAsync(
                Path.Combine(stagingDir, "restore_winget.ps1"),
                restoreScript,
                new UTF8Encoding(false),
                ct).ConfigureAwait(false);
            includedFiles.Add("restore_winget.ps1");

            // 6. manifest.json
            var manifest = new
            {
                App = "Rust Command Center v7.0",
                CreatedUtc = DateTime.UtcNow.ToString("O"),
                Machine = Environment.MachineName,
                IncludedFiles = includedFiles
            };
            await File.WriteAllTextAsync(
                Path.Combine(stagingDir, "manifest.json"),
                JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }),
                new UTF8Encoding(false),
                ct).ConfigureAwait(false);

            var outDir = Path.GetDirectoryName(outputZipPath);
            if (!string.IsNullOrWhiteSpace(outDir))
                Directory.CreateDirectory(outDir);

            if (File.Exists(outputZipPath))
                File.Delete(outputZipPath);

            ZipFile.CreateFromDirectory(stagingDir, outputZipPath, CompressionLevel.Optimal, includeBaseDirectory: false);

            var sizeKb = new FileInfo(outputZipPath).Length / 1024.0;
            return (true, outputZipPath, $"Yedek oluşturuldu ({includedFiles.Count} dosya, {sizeKb:0.0} KB).");
        }
        catch (OperationCanceledException)
        {
            return (false, string.Empty, "Yedekleme iptal edildi.");
        }
        catch (Exception ex)
        {
            return (false, string.Empty, $"Yedekleme hatası: {ex.Message}");
        }
        finally
        {
            try
            {
                if (Directory.Exists(stagingDir))
                    Directory.Delete(stagingDir, recursive: true);
            }
            catch
            {
                // Ignore temp staging cleanup errors
            }
        }
    }

    /// <summary>
    /// Safely restores settings.json from a backup ZIP archive, backing up the current settings.json first.
    /// </summary>
    public async Task<(bool Ok, string Msg)> ImportBackupZipAsync(
        string zipPath,
        string settingsPath,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(zipPath) || !File.Exists(zipPath))
            return (false, "Yedek ZIP dosyası bulunamadı.");

        if (string.IsNullOrWhiteSpace(settingsPath))
            return (false, "Hedef settings.json yolu geçersiz.");

        try
        {
            ct.ThrowIfCancellationRequested();

            string? extractedJson = null;
            using (var archive = ZipFile.OpenRead(zipPath))
            {
                var entry = archive.Entries.FirstOrDefault(e =>
                    e.Name.Equals("settings.json", StringComparison.OrdinalIgnoreCase));

                if (entry is null)
                    return (false, "ZIP arşivi içinde settings.json bulunamadı.");

                using var stream = entry.Open();
                using var reader = new StreamReader(stream, Encoding.UTF8);
                extractedJson = await reader.ReadToEndAsync(ct).ConfigureAwait(false);
            }

            if (string.IsNullOrWhiteSpace(extractedJson))
                return (false, "Arşivdeki settings.json dosyası boş.");

            // Validate JSON before touching live settings
            try
            {
                using var _ = JsonDocument.Parse(extractedJson);
            }
            catch (JsonException jex)
            {
                return (false, $"Arşivdeki settings.json geçerli JSON değil: {jex.Message}");
            }

            var targetDir = Path.GetDirectoryName(settingsPath);
            if (!string.IsNullOrWhiteSpace(targetDir))
                Directory.CreateDirectory(targetDir);

            string? backupFile = null;
            if (File.Exists(settingsPath))
            {
                backupFile = $"{settingsPath}.bak_{DateTime.Now:yyyyMMdd_HHmmss}";
                File.Copy(settingsPath, backupFile, overwrite: true);
            }

            await File.WriteAllTextAsync(settingsPath, extractedJson, new UTF8Encoding(false), ct).ConfigureAwait(false);

            var msg = backupFile is not null
                ? $"Ayarlar geri yüklendi. Eski ayarlar yedeklendi: {Path.GetFileName(backupFile)}"
                : "Ayarlar başarıyla geri yüklendi.";

            return (true, msg);
        }
        catch (OperationCanceledException)
        {
            return (false, "Geri yükleme iptal edildi.");
        }
        catch (Exception ex)
        {
            return (false, $"Geri yükleme hatası: {ex.Message}");
        }
    }

    private static string? FindFirstExisting(params string[] candidates)
    {
        foreach (var path in candidates)
        {
            if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
                return path;
        }

        return null;
    }

    private static async Task<string> GenerateRestoreWingetScriptAsync(CancellationToken ct)
    {
        var packageIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var detectedFromWinget = await QueryInstalledWingetIdsAsync(ct).ConfigureAwait(false);

        foreach (var id in detectedFromWinget)
            packageIds.Add(id);

        if (packageIds.Count == 0)
        {
            foreach (var fallbackId in CoreRustCliWingetIds)
                packageIds.Add(fallbackId);
        }

        var sb = new StringBuilder();
        sb.AppendLine("# Rust Command Center v7.0 - Open-Source CLI & Tools Restore Script");
        sb.AppendLine($"# Generated: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine("$ErrorActionPreference = 'Continue'");
        sb.AppendLine();
        sb.AppendLine("$packages = @(");
        foreach (var id in packageIds.OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
        {
            sb.AppendLine($"    '{id.Replace("'", "''")}'");
        }
        sb.AppendLine(")");
        sb.AppendLine();
        sb.AppendLine("foreach ($pkg in $packages) {");
        sb.AppendLine("    Write-Host \"Installing $pkg...\" -ForegroundColor Cyan");
        sb.AppendLine("    winget install --id $pkg -e --accept-source-agreements --accept-package-agreements");
        sb.AppendLine("}");
        sb.AppendLine("Write-Host 'Restore completed.' -ForegroundColor Green");

        return sb.ToString();
    }

    private static async Task<List<string>> QueryInstalledWingetIdsAsync(CancellationToken ct)
    {
        var results = new List<string>();

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "winget",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8
            };
            psi.ArgumentList.Add("list");
            psi.ArgumentList.Add("--source");
            psi.ArgumentList.Add("winget");
            psi.ArgumentList.Add("--accept-source-agreements");

            using var proc = new Process { StartInfo = psi };
            if (!proc.Start())
                return results;

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(WingetListTimeoutMs);

            var stdoutTask = proc.StandardOutput.ReadToEndAsync(timeoutCts.Token);
            try
            {
                await proc.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                try
                {
                    if (!proc.HasExited)
                        proc.Kill(entireProcessTree: true);
                }
                catch
                {
                    // Ignore
                }

                return results;
            }

            var output = await stdoutTask.ConfigureAwait(false);
            foreach (var rawLine in output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var line = rawLine.Trim();
                if (line.Length < 5 || line.StartsWith('-') || line.StartsWith("Name", StringComparison.OrdinalIgnoreCase))
                    continue;

                // Match Winget package IDs (Vendor.PackageName pattern)
                var tokens = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                foreach (var token in tokens)
                {
                    if (IsLikelyWingetId(token))
                    {
                        results.Add(token);
                        break;
                    }
                }
            }
        }
        catch
        {
            // Fall back to curated core Rust CLI list
        }

        return results;
    }

    private static bool IsLikelyWingetId(string token)
    {
        if (token.Length < 4 || token.Length > 90 || !token.Contains('.'))
            return false;

        if (token.StartsWith('.') || token.EndsWith('.'))
            return false;

        // Exclude version numbers like 1.2.3
        if (char.IsDigit(token[0]))
            return false;

        bool hasLetter = false;
        foreach (var ch in token)
        {
            if (char.IsLetter(ch))
                hasLetter = true;
            else if (!char.IsDigit(ch) && ch != '.' && ch != '-' && ch != '_')
                return false;
        }

        return hasLetter;
    }
}
