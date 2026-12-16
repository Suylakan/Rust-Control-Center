using System.IO;
using System.Text.Json;

namespace RustCommandCenter.Services;

public sealed class SavedMacroItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = string.Empty;
    public string Command { get; set; } = string.Empty;
    public string WorkingDirectory { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
}

public sealed class AppSettings
{
    public int RefreshIntervalMs { get; set; } = 2000;
    public int LastTabIndex { get; set; }
    public List<string> CommandHistory { get; set; } = new();
    public List<string> FavoriteFolders { get; set; } = new();
    public List<string> SavedApiUrls { get; set; } = new();
    public bool AutoCleanRamEnabled { get; set; } = false;
    public int AutoCleanRamThresholdPercent { get; set; } = 80;
    public int ScheduledRamCleanMinutes { get; set; } = 0;
    public List<SavedMacroItem> SavedMacros { get; set; } = new();
    public bool MinimizeToTrayOnClose { get; set; } = true;
    public bool StartWithWindows { get; set; } = false;
    public bool ShowMiniHudOnStart { get; set; } = false;
    public double MiniHudLeft { get; set; } = -1;
    public double MiniHudTop { get; set; } = -1;
    public string ThemeName { get; set; } = "Catppuccin Mocha";
    public AutoTriggerConfig AutoTrigger { get; set; } = new();
    public List<SavedWorkspace> SavedWorkspaces { get; set; } = new();
    public List<SshProfile> SshProfiles { get; set; } = new();
    public List<CustomWidgetDef> CustomWidgets { get; set; } = new();
    public bool HideMiniHudInFullscreen { get; set; } = true;
}

public sealed class SettingsService
{
    public const int DefaultRefreshIntervalMs = 2000;
    public const int MinRefreshIntervalMs = 500;
    public const int MaxRefreshIntervalMs = 60000;
    public const int MaxCommandHistory = 50;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public SettingsService(string? customSettingsPath = null)
    {
        SettingsFilePath = string.IsNullOrWhiteSpace(customSettingsPath)
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "RustCommandCenter",
                "settings.json")
            : customSettingsPath;
    }

    public string SettingsFilePath { get; }

    public AppSettings Load()
    {
        try
        {
            if (!File.Exists(SettingsFilePath))
                return Sanitize(new AppSettings());

            var json = File.ReadAllText(SettingsFilePath);
            if (string.IsNullOrWhiteSpace(json))
                return Sanitize(new AppSettings());

            var loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
            return Sanitize(loaded);
        }
        catch
        {
            return Sanitize(new AppSettings());
        }
    }

    public bool Save(AppSettings settings)
    {
        try
        {
            var sanitized = Sanitize(settings);
            var directory = Path.GetDirectoryName(SettingsFilePath);
            if (!string.IsNullOrWhiteSpace(directory))
                Directory.CreateDirectory(directory);

            var json = JsonSerializer.Serialize(sanitized, JsonOptions);
            var tempPath = SettingsFilePath + ".tmp";

            try
            {
                File.WriteAllText(tempPath, json);
                File.Move(tempPath, SettingsFilePath, overwrite: true);
            }
            catch
            {
                File.WriteAllText(SettingsFilePath, json);
            }

            return true;
        }
        catch
        {
            return false;
        }
    }

    public static void RecordCommandHistory(AppSettings settings, string command)
    {
        if (settings is null || string.IsNullOrWhiteSpace(command))
            return;

        var trimmed = command.Trim();
        settings.CommandHistory ??= new List<string>();
        settings.CommandHistory.RemoveAll(x => string.Equals(x, trimmed, StringComparison.Ordinal));
        settings.CommandHistory.Insert(0, trimmed);

        if (settings.CommandHistory.Count > MaxCommandHistory)
        {
            settings.CommandHistory.RemoveRange(MaxCommandHistory, settings.CommandHistory.Count - MaxCommandHistory);
        }
    }

    public static List<SavedMacroItem> CreateDefaultMacros() =>
    [
        new SavedMacroItem
        {
            Id = "default-dns-flush",
            Name = "Ağ & DNS Yenile",
            Command = "ipconfig /flushdns",
            WorkingDirectory = string.Empty,
            Category = "Ağ"
        },
        new SavedMacroItem
        {
            Id = "default-winget-upgrade",
            Name = "Winget Güncelleme Kontrolü",
            Command = "winget upgrade --source winget --accept-source-agreements",
            WorkingDirectory = string.Empty,
            Category = "Bakım"
        },
        new SavedMacroItem
        {
            Id = "default-fastfetch",
            Name = "Sistem Özeti (Fastfetch)",
            Command = "fastfetch --logo none --pipe",
            WorkingDirectory = string.Empty,
            Category = "Sistem"
        },
        new SavedMacroItem
        {
            Id = "default-dust",
            Name = "Disk Durumu (Dust)",
            Command = "dust -n 15 -d 2 --no-colors",
            WorkingDirectory = string.Empty,
            Category = "Disk"
        }
    ];

    private static AppSettings Sanitize(AppSettings? settings)
    {
        if (settings is null)
            return Sanitize(new AppSettings());

        var interval = settings.RefreshIntervalMs;
        if (interval < MinRefreshIntervalMs || interval > MaxRefreshIntervalMs)
            interval = DefaultRefreshIntervalMs;

        var tabIndex = Math.Max(0, settings.LastTabIndex);

        var history = (settings.CommandHistory ?? new List<string>())
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Take(MaxCommandHistory)
            .ToList();

        var folders = (settings.FavoriteFolders ?? new List<string>())
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var urls = (settings.SavedApiUrls ?? new List<string>())
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var ramThreshold = settings.AutoCleanRamThresholdPercent;
        if (ramThreshold < 50 || ramThreshold > 95)
            ramThreshold = 80;

        var scheduledRamMinutes = settings.ScheduledRamCleanMinutes is 0 or 15 or 30 or 60
            ? settings.ScheduledRamCleanMinutes
            : 0;

        var macros = (settings.SavedMacros ?? new List<SavedMacroItem>())
            .Where(m => m is not null && !string.IsNullOrWhiteSpace(m.Name) && !string.IsNullOrWhiteSpace(m.Command))
            .Select(m => new SavedMacroItem
            {
                Id = string.IsNullOrWhiteSpace(m.Id) ? Guid.NewGuid().ToString("N") : m.Id.Trim(),
                Name = m.Name.Trim(),
                Command = m.Command.Trim(),
                WorkingDirectory = m.WorkingDirectory?.Trim() ?? string.Empty,
                Category = m.Category?.Trim() ?? string.Empty
            })
            .ToList();

        if (macros.Count == 0)
            macros = CreateDefaultMacros();

        var miniHudLeft = double.IsNaN(settings.MiniHudLeft) || double.IsInfinity(settings.MiniHudLeft)
            ? -1
            : settings.MiniHudLeft;
        var miniHudTop = double.IsNaN(settings.MiniHudTop) || double.IsInfinity(settings.MiniHudTop)
            ? -1
            : settings.MiniHudTop;
        var themeName = string.IsNullOrWhiteSpace(settings.ThemeName)
            ? ThemeService.DefaultThemeName
            : ThemeService.GetPalette(settings.ThemeName).Name;

        var autoTrigger = settings.AutoTrigger ?? new AutoTriggerConfig();
        autoTrigger.GamingProcesses = (autoTrigger.GamingProcesses ?? new List<string>())
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        autoTrigger.DevProcesses = (autoTrigger.DevProcesses ?? new List<string>())
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var savedWorkspaces = (settings.SavedWorkspaces ?? new List<SavedWorkspace>())
            .Where(w => w is not null && !string.IsNullOrWhiteSpace(w.Name))
            .Select(w => new SavedWorkspace
            {
                Name = w.Name.Trim(),
                Windows = (w.Windows ?? new List<WindowSlot>())
                    .Where(s => s is not null && (!string.IsNullOrWhiteSpace(s.ProcessName) || !string.IsNullOrWhiteSpace(s.ExecutablePath)))
                    .ToList()
            })
            .ToList();

        var sshProfiles = (settings.SshProfiles ?? new List<SshProfile>())
            .Where(p => p is not null && !string.IsNullOrWhiteSpace(p.Host))
            .Select(p => new SshProfile
            {
                Name = string.IsNullOrWhiteSpace(p.Name) ? p.Host.Trim() : p.Name.Trim(),
                Host = p.Host.Trim(),
                Port = p.Port is > 0 and <= 65535 ? p.Port : 22,
                User = p.User?.Trim() ?? string.Empty,
                LocalForward = p.LocalForward?.Trim() ?? string.Empty
            })
            .ToList();

        var customWidgets = (settings.CustomWidgets ?? new List<CustomWidgetDef>())
            .Where(w => w is not null && !string.IsNullOrWhiteSpace(w.Title) && !string.IsNullOrWhiteSpace(w.Command))
            .Select(w => new CustomWidgetDef
            {
                Id = string.IsNullOrWhiteSpace(w.Id) ? Guid.NewGuid().ToString("N") : w.Id.Trim(),
                Title = w.Title.Trim(),
                Shell = string.IsNullOrWhiteSpace(w.Shell) ? "powershell" : w.Shell.Trim(),
                Command = w.Command.Trim(),
                AccentColor = string.IsNullOrWhiteSpace(w.AccentColor) ? "#89B4FA" : w.AccentColor.Trim()
            })
            .ToList();

        return new AppSettings
        {
            RefreshIntervalMs = interval,
            LastTabIndex = tabIndex,
            CommandHistory = history,
            FavoriteFolders = folders,
            SavedApiUrls = urls,
            AutoCleanRamEnabled = settings.AutoCleanRamEnabled,
            AutoCleanRamThresholdPercent = ramThreshold,
            ScheduledRamCleanMinutes = scheduledRamMinutes,
            SavedMacros = macros,
            MinimizeToTrayOnClose = settings.MinimizeToTrayOnClose,
            StartWithWindows = settings.StartWithWindows,
            ShowMiniHudOnStart = settings.ShowMiniHudOnStart,
            MiniHudLeft = miniHudLeft,
            MiniHudTop = miniHudTop,
            ThemeName = themeName,
            AutoTrigger = autoTrigger,
            SavedWorkspaces = savedWorkspaces,
            SshProfiles = sshProfiles,
            CustomWidgets = customWidgets,
            HideMiniHudInFullscreen = settings.HideMiniHudInFullscreen
        };
    }
}
