using RustCommandCenter.Services;
using Xunit;

namespace RustCommandCenter.Tests;

public sealed class SystemOptimizerServiceTests
{
    [Fact]
    public async Task GetHardwareHealthAsync_ReturnsValidNonNullFields()
    {
        var svc = new SystemOptimizerService();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        var health = await svc.GetHardwareHealthAsync(cts.Token);

        Assert.NotNull(health);
        Assert.False(string.IsNullOrWhiteSpace(health.BatteryStatus));
        Assert.False(string.IsNullOrWhiteSpace(health.PowerSource));
        Assert.InRange(health.BatteryPercent, 0, 100);
        Assert.False(string.IsNullOrWhiteSpace(health.SsdHealth));
        Assert.Contains("GB", health.SsdHealth, StringComparison.OrdinalIgnoreCase);
        Assert.False(string.IsNullOrWhiteSpace(health.ActiveAdapter));
        Assert.False(string.IsNullOrWhiteSpace(health.LocalIp));
        Assert.False(string.IsNullOrWhiteSpace(health.DnsServers));
        Assert.True(health.PingCloudflareMs >= -1);
        Assert.True(health.PingGoogleMs >= -1);
    }

    [Fact]
    public async Task ScanDeepCleanTargetsAsync_ReturnsAllSixExpectedTargetsWithValidDefaults()
    {
        var svc = new SystemOptimizerService();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));

        var targets = await svc.ScanDeepCleanTargetsAsync(cts.Token);

        Assert.NotNull(targets);
        Assert.Equal(6, targets.Count);

        var expectedIds = new[]
        {
            "winupdate",
            "deliveryopt",
            "syslogs",
            "prefetch",
            "shadercache",
            "winsxs"
        };

        foreach (var expectedId in expectedIds)
        {
            var target = Assert.Single(targets, t => string.Equals(t.Id, expectedId, StringComparison.OrdinalIgnoreCase));
            Assert.False(string.IsNullOrWhiteSpace(target.Name));
            Assert.False(string.IsNullOrWhiteSpace(target.PathOrTool));
            Assert.False(string.IsNullOrWhiteSpace(target.Description));
            Assert.True(target.SizeMb >= 0d, $"Target '{target.Id}' returned negative SizeMb: {target.SizeMb}");
        }

        var winsxs = Assert.Single(targets, t => t.Id == "winsxs");
        Assert.False(winsxs.IsSelected);
        Assert.True(winsxs.RequiresAdmin);

        var shaderCache = Assert.Single(targets, t => t.Id == "shadercache");
        Assert.False(shaderCache.RequiresAdmin);
        Assert.True(shaderCache.IsSelected);
    }

    [Fact]
    public async Task RunDeepCleanAsync_WithEmptySelection_ReturnsFalseWithoutExecuting()
    {
        var svc = new SystemOptimizerService();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));

        var (ok, summary) = await svc.RunDeepCleanAsync(Array.Empty<string>(), cts.Token);

        Assert.False(ok);
        Assert.False(string.IsNullOrWhiteSpace(summary));
    }
}
