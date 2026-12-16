using System.IO;
using System.Text;
using System.Text.Json;

namespace RustCommandCenter.Services;

public sealed class PathEntryItem
{
    public string Path { get; set; } = string.Empty;
    public bool Exists { get; set; }
    public bool IsDuplicate { get; set; }
    public int Index { get; set; }
}

public sealed class PathEditorService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private sealed class PathBackupPayload
    {
        public DateTime ExportedAtUtc { get; set; } = DateTime.UtcNow;
        public List<string> UserEntries { get; set; } = new();
        public List<string> MachineEntries { get; set; } = new();
    }

    public List<PathEntryItem> GetPathEntries(EnvironmentVariableTarget target)
    {
        if (target is not EnvironmentVariableTarget.User and not EnvironmentVariableTarget.Machine)
            throw new ArgumentOutOfRangeException(nameof(target), "Yalnızca User veya Machine hedefi desteklenir.");

        var raw = Environment.GetEnvironmentVariable("Path", target) ?? string.Empty;
        var parts = raw.Split(';', StringSplitOptions.RemoveEmptyEntries);

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var items = new List<PathEntryItem>(parts.Length);

        for (var i = 0; i < parts.Length; i++)
        {
            var entry = parts[i].Trim();
            if (string.IsNullOrEmpty(entry))
                continue;

            var normalized = NormalizeForDuplicateCheck(entry);
            var isDuplicate = !seen.Add(normalized);
            var exists = CheckDirectoryExistsSafe(entry);

            items.Add(new PathEntryItem
            {
                Path = entry,
                Exists = exists,
                IsDuplicate = isDuplicate,
                Index = items.Count
            });
        }

        return items;
    }

    public bool SavePathEntries(EnvironmentVariableTarget target, IEnumerable<string> entries, out string message)
    {
        if (target is not EnvironmentVariableTarget.User and not EnvironmentVariableTarget.Machine)
        {
            message = "Geçersiz PATH hedefi. Yalnızca Kullanıcı (User) veya Sistem (Machine) desteklenir.";
            return false;
        }

        if (entries is null)
        {
            message = "Kaydedilecek PATH girdisi belirtilmedi.";
            return false;
        }

        var cleaned = entries
            .Select(e => (e ?? string.Empty).Trim())
            .Where(e => !string.IsNullOrEmpty(e))
            .ToList();

        var joined = string.Join(";", cleaned);

        if (target == EnvironmentVariableTarget.Machine && !ElevationService.IsAdministrator())
        {
            var elevatedResult = SaveMachinePathElevatedAsync(joined).GetAwaiter().GetResult();
            message = elevatedResult.Msg;
            return elevatedResult.Ok;
        }

        try
        {
            Environment.SetEnvironmentVariable("Path", joined, target);
            var label = target == EnvironmentVariableTarget.Machine ? "Sistem (Machine)" : "Kullanıcı (User)";
            message = $"{label} PATH değişkeni başarıyla güncellendi ({cleaned.Count} girdi).";
            return true;
        }
        catch (Exception ex)
        {
            message = $"PATH kaydedilemedi: {ex.Message}";
            return false;
        }
    }

    public string ExportBackupJson()
    {
        var payload = new PathBackupPayload
        {
            ExportedAtUtc = DateTime.UtcNow,
            UserEntries = GetPathEntries(EnvironmentVariableTarget.User).Select(x => x.Path).ToList(),
            MachineEntries = GetPathEntries(EnvironmentVariableTarget.Machine).Select(x => x.Path).ToList()
        };

        return JsonSerializer.Serialize(payload, JsonOptions);
    }

    public (bool Ok, string Msg) RestoreBackupJson(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return (false, "Yedek JSON içeriği boş.");

        PathBackupPayload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<PathBackupPayload>(json, JsonOptions);
        }
        catch (Exception ex)
        {
            return (false, $"Geçersiz JSON yedek formatı: {ex.Message}");
        }

        if (payload is null)
            return (false, "JSON yedek dosyası okunamadı.");

        var messages = new List<string>();
        var allOk = true;

        if (payload.UserEntries is not null)
        {
            if (SavePathEntries(EnvironmentVariableTarget.User, payload.UserEntries, out var userMsg))
            {
                messages.Add(userMsg);
            }
            else
            {
                allOk = false;
                messages.Add(userMsg);
            }
        }

        if (payload.MachineEntries is not null)
        {
            var currentMachine = GetPathEntries(EnvironmentVariableTarget.Machine).Select(x => x.Path).ToList();
            var machineChanged = !currentMachine.SequenceEqual(payload.MachineEntries, StringComparer.OrdinalIgnoreCase);

            if (machineChanged)
            {
                if (SavePathEntries(EnvironmentVariableTarget.Machine, payload.MachineEntries, out var machineMsg))
                {
                    messages.Add(machineMsg);
                }
                else
                {
                    allOk = false;
                    messages.Add(machineMsg);
                }
            }
            else
            {
                messages.Add("Sistem (Machine) PATH zaten yedekle aynı.");
            }
        }

        if (messages.Count == 0)
            return (false, "Yedek dosyasında geri yüklenecek PATH girdisi bulunamadı.");

        return (allOk, string.Join(" ", messages));
    }

    private static async Task<(bool Ok, string Msg)> SaveMachinePathElevatedAsync(
        string joinedPath,
        CancellationToken ct = default)
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"rcc_path_{Guid.NewGuid():N}.txt");
        try
        {
            await File.WriteAllTextAsync(tempFile, joinedPath, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), ct)
                .ConfigureAwait(false);

            var escapedTempPath = tempFile.Replace("'", "''");
            var script =
                $"$v = [System.IO.File]::ReadAllText('{escapedTempPath}', [System.Text.Encoding]::UTF8); " +
                "[Environment]::SetEnvironmentVariable('Path', $v, [EnvironmentVariableTarget]::Machine)";

            var encodedCommand = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
            var (ok, cancelled, output) = await ElevationService
                .RunElevatedProcessAsync(
                    "powershell.exe",
                    $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand {encodedCommand}",
                    ct)
                .ConfigureAwait(false);

            if (ok)
                return (true, "Sistem (Machine) PATH değişkeni yönetici izniyle başarıyla güncellendi.");

            return cancelled
                ? (false, "Sistem PATH güncellemesi için yönetici izni iptal edildi.")
                : (false, $"Sistem PATH güncellenemedi: {output}");
        }
        catch (Exception ex)
        {
            return (false, $"Sistem PATH yönetici izniyle güncellenemedi: {ex.Message}");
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

    private static string NormalizeForDuplicateCheck(string entry)
    {
        var expanded = Environment.ExpandEnvironmentVariables(entry).Trim();
        return expanded.TrimEnd('\\', '/');
    }

    private static bool CheckDirectoryExistsSafe(string entry)
    {
        try
        {
            var expanded = Environment.ExpandEnvironmentVariables(entry).Trim().Trim('"');
            return !string.IsNullOrWhiteSpace(expanded) && Directory.Exists(expanded);
        }
        catch
        {
            return false;
        }
    }
}
