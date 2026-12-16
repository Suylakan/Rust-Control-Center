using RustCommandCenter.Services;
using Xunit;

namespace RustCommandCenter.Tests;

public sealed class AutoTriggerServiceTests
{
    [Fact]
    public void EvaluateTrigger_MatchesGamingDevAndBatteryInPriorityOrder()
    {
        var service = new AutoTriggerService(TimeSpan.FromSeconds(120));
        var config = new AutoTriggerConfig { Enabled = true, QuietOnBattery = true };

        // Gaming process takes priority over Dev and Battery
        var gaming = service.EvaluateTrigger(config, new[] { "cs2.exe", "Zed.exe" }, isOnBattery: true);
        Assert.Equal(WorkMode.GamingBoost, gaming);

        // Dev process takes priority over Battery
        var dev = service.EvaluateTrigger(config, new[] { "devenv", "notepad" }, isOnBattery: true);
        Assert.Equal(WorkMode.DevWorkspace, dev);

        // Battery quiet mode when no gaming/dev process is running
        var battery = service.EvaluateTrigger(config, new[] { "explorer", "chrome" }, isOnBattery: true);
        Assert.Equal(WorkMode.QuietBattery, battery);
    }

    [Fact]
    public void EvaluateTrigger_SuppressesWithinCooldownAndResetsCleanly()
    {
        var service = new AutoTriggerService(TimeSpan.FromSeconds(60));
        var config = new AutoTriggerConfig { Enabled = true, QuietOnBattery = true };

        var first = service.EvaluateTrigger(config, new[] { "Cyberpunk2077" }, isOnBattery: false);
        Assert.Equal(WorkMode.GamingBoost, first);
        Assert.True(service.GetRemainingCooldown(WorkMode.GamingBoost) > TimeSpan.Zero);

        // Second call inside cooldown must be suppressed
        var suppressed = service.EvaluateTrigger(config, new[] { "Cyberpunk2077" }, isOnBattery: false);
        Assert.Null(suppressed);

        // Resetting cooldowns allows triggering again
        service.ResetCooldowns();
        Assert.Equal(TimeSpan.Zero, service.GetRemainingCooldown(WorkMode.GamingBoost));

        var afterReset = service.EvaluateTrigger(config, new[] { "Cyberpunk2077" }, isOnBattery: false);
        Assert.Equal(WorkMode.GamingBoost, afterReset);
    }

    [Fact]
    public void EvaluateTrigger_ReturnsNullWhenDisabledOrNoMatch()
    {
        var service = new AutoTriggerService(TimeSpan.FromSeconds(30));
        var disabled = new AutoTriggerConfig { Enabled = false };
        Assert.Null(service.EvaluateTrigger(disabled, new[] { "cs2" }, isOnBattery: true));

        var enabledNoBattery = new AutoTriggerConfig { Enabled = true, QuietOnBattery = false };
        Assert.Null(service.EvaluateTrigger(enabledNoBattery, new[] { "notepad" }, isOnBattery: true));
    }
}
