using System.IO;
using RustCommandCenter.Services;
using Xunit;

namespace RustCommandCenter.Tests;

public sealed class SettingsServiceTests : IDisposable
{
    private readonly string _tempDir;

    public SettingsServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "RustCommandCenterTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
                Directory.Delete(_tempDir, recursive: true);
        }
        catch
        {
            // Ignore cleanup errors on temp folder
        }
    }

    [Fact]
    public void SaveAndLoad_RoundTrip_PreservesValidSettings()
    {
        var path = Path.Combine(_tempDir, "settings.json");
        var service = new SettingsService(path);

        var original = new AppSettings
        {
            RefreshIntervalMs = 1500,
            LastTabIndex = 4,
            CommandHistory = ["cargo test", "rg TODO"],
            FavoriteFolders = [@"C:\Projects", @"D:\Rust"],
            SavedApiUrls = ["http://localhost:1234/v1/models"],
            AutoCleanRamEnabled = true,
            AutoCleanRamThresholdPercent = 85,
            MinimizeToTrayOnClose = true,
            StartWithWindows = false,
            ShowMiniHudOnStart = true,
            MiniHudLeft = 120.5,
            MiniHudTop = 48.0,
            ThemeName = "Tokyo Night"
        };

        Assert.True(service.Save(original));
        Assert.True(File.Exists(path));

        var loaded = service.Load();
        Assert.Equal(1500, loaded.RefreshIntervalMs);
        Assert.Equal(4, loaded.LastTabIndex);
        Assert.Equal(new[] { "cargo test", "rg TODO" }, loaded.CommandHistory);
        Assert.Equal(new[] { @"C:\Projects", @"D:\Rust" }, loaded.FavoriteFolders);
        Assert.Equal(new[] { "http://localhost:1234/v1/models" }, loaded.SavedApiUrls);
        Assert.True(loaded.AutoCleanRamEnabled);
        Assert.Equal(85, loaded.AutoCleanRamThresholdPercent);
        Assert.True(loaded.MinimizeToTrayOnClose);
        Assert.True(loaded.ShowMiniHudOnStart);
        Assert.Equal(120.5, loaded.MiniHudLeft);
        Assert.Equal(48.0, loaded.MiniHudTop);
        Assert.Equal("Tokyo Night", loaded.ThemeName);
    }

    [Fact]
    public void SaveAndLoad_SanitizesInvalidRefreshIntervalThresholdAndTheme()
    {
        var path = Path.Combine(_tempDir, "invalid_settings.json");
        var service = new SettingsService(path);

        var invalid = new AppSettings
        {
            RefreshIntervalMs = 100,            // below MinRefreshIntervalMs (500) -> 2000
            LastTabIndex = -7,                  // negative -> 0
            AutoCleanRamThresholdPercent = 99,  // above 95 -> 80
            ThemeName = "NonExistentTheme",     // unknown -> Catppuccin Mocha
            MiniHudLeft = double.NaN,           // NaN -> -1
            MiniHudTop = double.PositiveInfinity, // Inf -> -1
            CommandHistory = ["", "   ", "valid-cmd"]
        };

        Assert.True(service.Save(invalid));
        var loaded = service.Load();

        Assert.Equal(SettingsService.DefaultRefreshIntervalMs, loaded.RefreshIntervalMs);
        Assert.Equal(0, loaded.LastTabIndex);
        Assert.Equal(80, loaded.AutoCleanRamThresholdPercent);
        Assert.Equal(ThemeService.DefaultThemeName, loaded.ThemeName);
        Assert.Equal(-1, loaded.MiniHudLeft);
        Assert.Equal(-1, loaded.MiniHudTop);
        Assert.Equal(new[] { "valid-cmd" }, loaded.CommandHistory);
    }

    [Fact]
    public void Load_WhenFileMissingOrCorrupt_ReturnsDefaults()
    {
        var missingPath = Path.Combine(_tempDir, "does_not_exist.json");
        var missingLoaded = new SettingsService(missingPath).Load();
        Assert.Equal(SettingsService.DefaultRefreshIntervalMs, missingLoaded.RefreshIntervalMs);
        Assert.Equal(ThemeService.DefaultThemeName, missingLoaded.ThemeName);

        var corruptPath = Path.Combine(_tempDir, "corrupt.json");
        File.WriteAllText(corruptPath, "{ invalid json !!!");
        var corruptLoaded = new SettingsService(corruptPath).Load();
        Assert.Equal(SettingsService.DefaultRefreshIntervalMs, corruptLoaded.RefreshIntervalMs);
        Assert.Equal(80, corruptLoaded.AutoCleanRamThresholdPercent);
        Assert.Equal(ThemeService.DefaultThemeName, corruptLoaded.ThemeName);
    }

    [Fact]
    public void Load_PopulatesFourDefaultSavedMacros_WhenEmptyOrMissing()
    {
        var missingPath = Path.Combine(_tempDir, "defaults_macros.json");
        var loaded = new SettingsService(missingPath).Load();

        Assert.Equal(4, loaded.SavedMacros.Count);
        Assert.All(loaded.SavedMacros, m =>
        {
            Assert.False(string.IsNullOrWhiteSpace(m.Id));
            Assert.False(string.IsNullOrWhiteSpace(m.Name));
            Assert.False(string.IsNullOrWhiteSpace(m.Command));
            Assert.False(string.IsNullOrWhiteSpace(m.Category));
        });
        Assert.Contains(loaded.SavedMacros, m => m.Id == "default-dns-flush");
        Assert.Contains(loaded.SavedMacros, m => m.Id == "default-winget-upgrade");
        Assert.Contains(loaded.SavedMacros, m => m.Id == "default-fastfetch");
        Assert.Contains(loaded.SavedMacros, m => m.Id == "default-dust");
    }

    [Fact]
    public void SaveAndLoad_SanitizesSavedMacros_AndPreservesValidCustomMacros()
    {
        var path = Path.Combine(_tempDir, "custom_macros.json");
        var service = new SettingsService(path);

        var settings = new AppSettings
        {
            SavedMacros =
            [
                new SavedMacroItem { Id = "", Name = "  Cargo Check  ", Command = "  cargo check  ", Category = "  Rust  " },
                new SavedMacroItem { Id = "bad-1", Name = "   ", Command = "echo hi", Category = "Test" },
                new SavedMacroItem { Id = "bad-2", Name = "NoCmd", Command = "", Category = "Test" }
            ]
        };

        Assert.True(service.Save(settings));
        var loaded = service.Load();

        Assert.Single(loaded.SavedMacros);
        var macro = loaded.SavedMacros[0];
        Assert.False(string.IsNullOrWhiteSpace(macro.Id));
        Assert.Equal("Cargo Check", macro.Name);
        Assert.Equal("cargo check", macro.Command);
        Assert.Equal("Rust", macro.Category);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(15, 15)]
    [InlineData(30, 30)]
    [InlineData(60, 60)]
    [InlineData(-15, 0)]
    [InlineData(10, 0)]
    [InlineData(45, 0)]
    [InlineData(120, 0)]
    public void SaveAndLoad_SanitizesScheduledRamCleanMinutes(int inputMinutes, int expectedMinutes)
    {
        var path = Path.Combine(_tempDir, $"sched_{inputMinutes}.json");
        var service = new SettingsService(path);

        var settings = new AppSettings { ScheduledRamCleanMinutes = inputMinutes };
        Assert.True(service.Save(settings));

        var loaded = service.Load();
        Assert.Equal(expectedMinutes, loaded.ScheduledRamCleanMinutes);
    }

    [Fact]
    public void MinimizeToTrayOnClose_DefaultsToTrue()
    {
        var fresh = new AppSettings();
        Assert.True(fresh.MinimizeToTrayOnClose);

        var missingPath = Path.Combine(_tempDir, "tray_default_missing.json");
        var loaded = new SettingsService(missingPath).Load();
        Assert.True(loaded.MinimizeToTrayOnClose);
    }
}
