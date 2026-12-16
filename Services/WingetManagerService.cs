using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace RustCommandCenter.Services;

public sealed class WingetUpgradeItem
{
    public string Name { get; set; } = string.Empty;
    public string Id { get; set; } = string.Empty;
    public string CurrentVersion { get; set; } = string.Empty;
    public string AvailableVersion { get; set; } = string.Empty;
}

public sealed class CuratedAppItem
{
    public string Name { get; set; } = string.Empty;
    public string Id { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string BinaryName { get; set; } = string.Empty;
    public bool IsInstalled { get; set; }
}

public sealed class WingetManagerService
{
    private const int DefaultQueryTimeoutMs = 90_000;
    private const int DefaultActionTimeoutMs = 600_000;

    private static readonly string[] UninstallRegistryPaths =
    {
        @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall",
        @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"
    };

    private static readonly Regex FooterSummaryRegex = new(
        @"^\d+\s+(upgrade|upgrades|yükseltme|package|packages|paket)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex AnsiEscapeRegex = new(
        @"\x1B\[[0-9;?]*[A-Za-z]",
        RegexOptions.Compiled);

    // -------------------------------------------------------------------------
    // Winget Queries & Package Actions
    // -------------------------------------------------------------------------

    public async Task<List<WingetUpgradeItem>> GetUpgradablePackagesAsync(CancellationToken ct = default)
    {
        var args = new[]
        {
            "upgrade",
            "--source", "winget",
            "--accept-source-agreements",
            "--disable-interactivity"
        };

        var result = await RunWingetAsync(args, DefaultQueryTimeoutMs, ct).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(result.StdOut))
            return new List<WingetUpgradeItem>();

        return ParseUpgradeTable(result.StdOut);
    }

    public async Task<(bool Ok, string Output)> UpgradePackageAsync(string id, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(id))
            return (false, "Paket kimliği boş olamaz.");

        var trimmedId = id.Trim();
        var args = new[]
        {
            "upgrade",
            "--id", trimmedId,
            "--exact",
            "--source", "winget",
            "--silent",
            "--accept-package-agreements",
            "--accept-source-agreements"
        };

        if (!ElevationService.IsAdministrator())
        {
            var elevated = await ElevationService
                .RunElevatedProcessAsync(ResolveWingetExecutable(), BuildQuotedArguments(args), ct)
                .ConfigureAwait(false);

            if (elevated.Cancelled)
                return (false, "Yönetici izni iptal edildi.");

            return elevated.Ok
                ? (true, $"Paket yönetici izniyle başarıyla güncellendi ({trimmedId}).")
                : (false, $"winget yükseltme başarısız: {elevated.Output}");
        }

        var result = await RunWingetAsync(args, DefaultActionTimeoutMs, ct).ConfigureAwait(false);
        var output = FormatProcessOutput(result.StdOut, result.StdErr, result.ExitCode);
        return (result.ExitCode == 0, output);
    }

    public async Task<(bool Ok, string Output)> InstallPackageAsync(string id, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(id))
            return (false, "Paket kimliği boş olamaz.");

        var trimmedId = id.Trim();
        var args = new[]
        {
            "install",
            "--id", trimmedId,
            "--exact",
            "--source", "winget",
            "--scope", "machine",
            "--silent",
            "--accept-package-agreements",
            "--accept-source-agreements"
        };

        if (!ElevationService.IsAdministrator())
        {
            var elevated = await ElevationService
                .RunElevatedProcessAsync(ResolveWingetExecutable(), BuildQuotedArguments(args), ct)
                .ConfigureAwait(false);

            if (elevated.Cancelled)
                return (false, "Yönetici izni iptal edildi.");

            return elevated.Ok
                ? (true, $"Paket yönetici izniyle başarıyla kuruldu ({trimmedId}).")
                : (false, $"winget kurulum başarısız: {elevated.Output}");
        }

        var result = await RunWingetAsync(args, DefaultActionTimeoutMs, ct).ConfigureAwait(false);
        var output = FormatProcessOutput(result.StdOut, result.StdErr, result.ExitCode);
        return (result.ExitCode == 0, output);
    }

    private static string BuildQuotedArguments(IEnumerable<string> arguments)
    {
        return string.Join(" ", arguments.Select(arg =>
            arg.Contains(' ') || arg.Contains('"')
                ? $"\"{arg.Replace("\"", "\\\"")}\""
                : arg));
    }

    // -------------------------------------------------------------------------
    // Curated Open-Source App Catalog
    // -------------------------------------------------------------------------

    public List<CuratedAppItem> GetCuratedCatalog(RustProcessService procService)
    {
        var installedDisplayNames = CollectInstalledDisplayNames();

        var entries = new (string Name, string Id, string Category, string Description, string BinaryName, string[] RegistryTokens, string[] KnownPaths)[]
        {
            (
                "Fastfetch",
                "Fastfetch-cli.Fastfetch",
                "Sistem",
                "C tabanlı ultra hızlı sistem bilgi aracı (Neofetch alternatifi).",
                "fastfetch",
                new[] { "fastfetch" },
                Array.Empty<string>()
            ),
            (
                "FFmpeg",
                "Gyan.FFmpeg",
                "Medya",
                "Video ve ses dönüştürme, kayıt ve akış için endüstri standardı CLI araç seti.",
                "ffmpeg",
                new[] { "ffmpeg" },
                Array.Empty<string>()
            ),
            (
                "yt-dlp",
                "yt-dlp.yt-dlp",
                "Medya",
                "Binlerce siteden yüksek kaliteli video ve ses indiren açık kaynaklı CLI aracı.",
                "yt-dlp",
                new[] { "yt-dlp" },
                Array.Empty<string>()
            ),
            (
                "LocalSend",
                "LocalSend.LocalSend",
                "Ağ & Paylaşım",
                "Yerel ağ üzerinden cihazlar arası güvenli, internetsiz dosya paylaşımı (AirDrop alternatifi).",
                "localsend_app",
                new[] { "localsend" },
                BuildKnownGuiPaths(@"LocalSend\localsend_app.exe")
            ),
            (
                "ImageGlass",
                "DuongDieuPhap.ImageGlass",
                "Medya",
                "80+ format destekli hafif, hızlı ve modern açık kaynaklı görsel görüntüleyici.",
                "ImageGlass",
                new[] { "imageglass" },
                BuildKnownGuiPaths(@"ImageGlass\ImageGlass.exe")
            ),
            (
                "lazygit",
                "JesseDuffield.lazygit",
                "Geliştirici",
                "Git işlemleri için klavye odaklı, hızlı ve sezgisel terminal arayüzü (TUI).",
                "lazygit",
                new[] { "lazygit" },
                Array.Empty<string>()
            ),
            (
                "Glow",
                "charmbracelet.glow",
                "Geliştirici",
                "Markdown dosyalarını terminalde şık biçimlendirmeyle okuyan CLI görüntüleyici.",
                "glow",
                new[] { "charmbracelet.glow", "glow" },
                Array.Empty<string>()
            ),
            (
                "btop4win",
                "aristocratos.btop4win",
                "Sistem",
                "CPU, bellek, disk, ağ ve süreçleri grafiksel izleyen modern terminal kaynak monitörü.",
                "btop4win",
                new[] { "btop4win" },
                Array.Empty<string>()
            ),
            (
                "Brave Browser",
                "Brave.Brave",
                "Tarayıcı",
                "Yerleşik reklam ve izleyici engelleyicili, gizlilik odaklı hızlı Chromium tarayıcı.",
                "brave",
                new[] { "brave" },
                BuildKnownGuiPaths(@"BraveSoftware\Brave-Browser\Application\brave.exe")
            ),
            (
                "Zen Browser",
                "Zen-Team.Zen-Browser",
                "Tarayıcı",
                "Firefox tabanlı, dikey sekmeli, gizlilik ve verimlilik odaklı modern açık kaynak tarayıcı.",
                "zen",
                new[] { "zen browser" },
                BuildKnownGuiPaths(@"Zen Browser\zen.exe")
            )
        };

        var catalog = new List<CuratedAppItem>(entries.Length);
        foreach (var entry in entries)
        {
            var isInstalled = CheckIsInstalled(procService, entry.BinaryName, entry.KnownPaths, entry.RegistryTokens, installedDisplayNames);
            catalog.Add(new CuratedAppItem
            {
                Name = entry.Name,
                Id = entry.Id,
                Category = entry.Category,
                Description = entry.Description,
                BinaryName = entry.BinaryName,
                IsInstalled = isInstalled
            });
        }

        return catalog;
    }

    // -------------------------------------------------------------------------
    // Table Parser
    // -------------------------------------------------------------------------

    internal static List<WingetUpgradeItem> ParseUpgradeTable(string rawOutput)
    {
        var items = new List<WingetUpgradeItem>();
        if (string.IsNullOrWhiteSpace(rawOutput))
            return items;

        var lines = NormalizeOutputLines(rawOutput);

        var nameCol = -1;
        var idCol = -1;
        var versionCol = -1;
        var availableCol = -1;
        var sourceCol = -1;
        var dataStartIndex = -1;

        for (var i = 0; i < lines.Count - 1; i++)
        {
            var header = lines[i];
            if (string.IsNullOrWhiteSpace(header))
                continue;

            var nIdx = FindHeaderColumnIndex(header, "Name", "Ad");
            var iIdx = FindHeaderColumnIndex(header, "Id", "Kimlik");
            var vIdx = FindHeaderColumnIndex(header, "Version", "Sürüm");
            var aIdx = FindHeaderColumnIndex(header, "Available", "Kullanılabilir");

            if (nIdx >= 0 && iIdx > nIdx && vIdx > iIdx && aIdx > vIdx && IsSeparatorLine(lines[i + 1]))
            {
                nameCol = nIdx;
                idCol = iIdx;
                versionCol = vIdx;
                availableCol = aIdx;
                sourceCol = FindHeaderColumnIndex(header, "Source", "Kaynak");
                dataStartIndex = i + 2;
                break;
            }
        }

        if (dataStartIndex < 0)
            return items;

        for (var i = dataStartIndex; i < lines.Count; i++)
        {
            var line = lines[i];
            var trimmed = line.Trim();

            if (string.IsNullOrEmpty(trimmed))
            {
                if (items.Count > 0)
                    break;
                continue;
            }

            if (IsSeparatorLine(trimmed))
                continue;

            if (FooterSummaryRegex.IsMatch(trimmed))
                break;

            if (line.Length <= availableCol)
            {
                if (items.Count > 0)
                    break;
                continue;
            }

            var name = SliceColumn(line, nameCol, idCol);
            var id = SliceColumn(line, idCol, versionCol);
            var currentVersion = SliceColumn(line, versionCol, availableCol);
            var availableVersion = sourceCol > availableCol
                ? SliceColumn(line, availableCol, sourceCol)
                : SliceColumn(line, availableCol, line.Length);

            // Fallback for rows where wide Unicode characters in Name shift column positions slightly
            if ((string.IsNullOrWhiteSpace(id) || id.Contains(' ') || string.IsNullOrWhiteSpace(availableVersion))
                && TryParseWhitespaceFallback(trimmed, out var fallbackItem))
            {
                items.Add(fallbackItem);
                continue;
            }

            if (string.IsNullOrWhiteSpace(name)
                || string.IsNullOrWhiteSpace(id)
                || id.Contains(' ')
                || string.IsNullOrWhiteSpace(availableVersion)
                || availableVersion.Contains(' '))
            {
                continue;
            }

            items.Add(new WingetUpgradeItem
            {
                Name = name,
                Id = id,
                CurrentVersion = currentVersion,
                AvailableVersion = availableVersion
            });
        }

        return items;
    }

    private static List<string> NormalizeOutputLines(string rawOutput)
    {
        var result = new List<string>();
        var rawLines = rawOutput.Split('\n');

        foreach (var rawLine in rawLines)
        {
            var cleaned = AnsiEscapeRegex.Replace(rawLine, string.Empty).TrimEnd('\r');
            var lastCr = cleaned.LastIndexOf('\r');
            if (lastCr >= 0)
            {
                cleaned = cleaned[(lastCr + 1)..];
            }

            result.Add(cleaned);
        }

        return result;
    }

    private static int FindHeaderColumnIndex(string headerLine, params string[] candidates)
    {
        foreach (var candidate in candidates)
        {
            var searchFrom = 0;
            while (searchFrom < headerLine.Length)
            {
                var idx = headerLine.IndexOf(candidate, searchFrom, StringComparison.OrdinalIgnoreCase);
                if (idx < 0)
                    break;

                var leftBoundaryOk = idx == 0 || char.IsWhiteSpace(headerLine[idx - 1]);
                var endIdx = idx + candidate.Length;
                var rightBoundaryOk = endIdx >= headerLine.Length || char.IsWhiteSpace(headerLine[endIdx]);

                if (leftBoundaryOk && rightBoundaryOk)
                    return idx;

                searchFrom = idx + 1;
            }
        }

        return -1;
    }

    private static bool IsSeparatorLine(string line)
    {
        var trimmed = line.Trim();
        if (trimmed.Length < 10)
            return false;

        foreach (var ch in trimmed)
        {
            if (ch != '-')
                return false;
        }

        return true;
    }

    private static string SliceColumn(string line, int start, int end)
    {
        if (start < 0 || start >= line.Length)
            return string.Empty;

        var clampedEnd = Math.Min(end, line.Length);
        if (clampedEnd <= start)
            return string.Empty;

        return line[start..clampedEnd].Trim();
    }

    private static bool TryParseWhitespaceFallback(string trimmedLine, out WingetUpgradeItem item)
    {
        item = new WingetUpgradeItem();

        // Split by runs of 2+ spaces to preserve single spaces in Name or "< 1.2.3" versions
        var parts = Regex.Split(trimmedLine, @"\s{2,}");
        if (parts.Length < 4)
            return false;

        var name = parts[0].Trim();
        var id = parts[1].Trim();
        var currentVersion = parts[2].Trim();
        var availableVersion = parts[3].Trim();

        if (string.IsNullOrWhiteSpace(name)
            || string.IsNullOrWhiteSpace(id)
            || id.Contains(' ')
            || string.IsNullOrWhiteSpace(availableVersion)
            || availableVersion.Contains(' '))
        {
            return false;
        }

        item = new WingetUpgradeItem
        {
            Name = name,
            Id = id,
            CurrentVersion = currentVersion,
            AvailableVersion = availableVersion
        };
        return true;
    }

    // -------------------------------------------------------------------------
    // Process & Registry Helpers
    // -------------------------------------------------------------------------

    private static string ResolveWingetExecutable()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var windowsAppsWinget = Path.Combine(localAppData, "Microsoft", "WindowsApps", "winget.exe");
        return File.Exists(windowsAppsWinget) ? windowsAppsWinget : "winget.exe";
    }

    private static async Task<(int ExitCode, string StdOut, string StdErr)> RunWingetAsync(
        IEnumerable<string> arguments,
        int timeoutMs,
        CancellationToken ct)
    {
        var psi = new ProcessStartInfo
        {
            FileName = ResolveWingetExecutable(),
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        foreach (var arg in arguments)
        {
            psi.ArgumentList.Add(arg);
        }

        using var process = new Process { StartInfo = psi };

        try
        {
            if (!process.Start())
                return (-1, string.Empty, "winget süreci başlatılamadı.");
        }
        catch (Exception ex)
        {
            return (-1, string.Empty, $"winget çalıştırılamadı: {ex.Message}");
        }

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(timeoutMs);

        using var reg = timeoutCts.Token.Register(() =>
        {
            try
            {
                if (!process.HasExited)
                    process.Kill(entireProcessTree: true);
            }
            catch
            {
                // Ignore kill errors on already-exiting process
            }
        });

        try
        {
            var stdoutTask = process.StandardOutput.ReadToEndAsync(timeoutCts.Token);
            var stderrTask = process.StandardError.ReadToEndAsync(timeoutCts.Token);

            await process.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);

            var stdout = await stdoutTask.ConfigureAwait(false);
            var stderr = await stderrTask.ConfigureAwait(false);
            return (process.ExitCode, stdout, stderr);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return (-1, string.Empty, "winget işlemi zaman aşımına uğradı.");
        }
    }

    private static string FormatProcessOutput(string stdout, string stderr, int exitCode)
    {
        var sb = new StringBuilder();

        AppendCleanedLines(sb, stdout);
        AppendCleanedLines(sb, stderr);

        var text = sb.ToString().Trim();
        if (!string.IsNullOrEmpty(text))
            return text;

        return exitCode == 0
            ? "İşlem başarıyla tamamlandı."
            : $"winget işlemi hata kodu {exitCode} ile sonlandı.";
    }

    private static void AppendCleanedLines(StringBuilder sb, string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return;

        foreach (var line in NormalizeOutputLines(raw))
        {
            var trimmed = line.Trim();
            if (string.IsNullOrEmpty(trimmed) || IsProgressNoise(trimmed))
                continue;

            sb.AppendLine(trimmed);
        }
    }

    private static bool IsProgressNoise(string trimmedLine)
    {
        // Filter pure spinner frames ("-", "\", "|", "/") and progress bars ("████  50%")
        if (trimmedLine.Length == 1 && (trimmedLine[0] is '-' or '\\' or '|' or '/'))
            return true;

        var hasBlockChars = trimmedLine.Contains('█') || trimmedLine.Contains('▒') || trimmedLine.Contains('░');
        return hasBlockChars;
    }

    private static bool CheckIsInstalled(
        RustProcessService? procService,
        string binaryName,
        string[] knownPaths,
        string[] registryTokens,
        List<string> installedDisplayNames)
    {
        if (procService is not null && !string.IsNullOrWhiteSpace(binaryName))
        {
            if (procService.ResolveExecutable(binaryName) is not null)
                return true;
        }

        foreach (var path in knownPaths)
        {
            if (File.Exists(path))
                return true;
        }

        foreach (var displayName in installedDisplayNames)
        {
            foreach (var token in registryTokens)
            {
                if (MatchesDisplayNameToken(displayName, token))
                    return true;
            }
        }

        return false;
    }

    private static bool MatchesDisplayNameToken(string displayName, string token)
    {
        var idx = displayName.IndexOf(token, StringComparison.OrdinalIgnoreCase);
        if (idx < 0)
            return false;

        var leftOk = idx == 0 || !char.IsLetterOrDigit(displayName[idx - 1]);
        var endIdx = idx + token.Length;
        var rightOk = endIdx >= displayName.Length || !char.IsLetterOrDigit(displayName[endIdx]);

        return leftOk && rightOk;
    }

    private static string[] BuildKnownGuiPaths(string relativeExePath)
    {
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        return new[]
        {
            Path.Combine(programFiles, relativeExePath),
            Path.Combine(programFilesX86, relativeExePath),
            Path.Combine(localAppData, "Programs", relativeExePath),
            Path.Combine(localAppData, relativeExePath)
        };
    }

    private static List<string> CollectInstalledDisplayNames()
    {
        var names = new List<string>();

        CollectFromHive(Registry.LocalMachine, names);
        CollectFromHive(Registry.CurrentUser, names);

        return names;
    }

    private static void CollectFromHive(RegistryKey root, List<string> names)
    {
        foreach (var path in UninstallRegistryPaths)
        {
            try
            {
                using var uninstallKey = root.OpenSubKey(path, writable: false);
                if (uninstallKey is null)
                    continue;

                foreach (var subKeyName in uninstallKey.GetSubKeyNames())
                {
                    try
                    {
                        using var appKey = uninstallKey.OpenSubKey(subKeyName, writable: false);
                        var displayName = appKey?.GetValue("DisplayName") as string;
                        if (!string.IsNullOrWhiteSpace(displayName))
                        {
                            names.Add(displayName.Trim());
                        }
                    }
                    catch
                    {
                        // Skip inaccessible subkey
                    }
                }
            }
            catch
            {
                // Skip inaccessible registry root
            }
        }
    }
}
