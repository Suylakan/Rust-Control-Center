using RustCommandCenter.Services;
using Xunit;

namespace RustCommandCenter.Tests;

public sealed class AwakeServiceTests
{
    [Fact]
    public void SetMode_UpdatesStateStatusTextAndDisposesCleanly()
    {
        var service = new AwakeService();
        Assert.Equal(AwakeMode.Off, service.CurrentMode);
        Assert.False(service.IsActive);
        Assert.Contains("Kapalı", service.GetStatusText());

        var eventCount = 0;
        service.StateChanged += (_, _) => eventCount++;

        service.SetMode(AwakeMode.Minutes30);
        Assert.Equal(AwakeMode.Minutes30, service.CurrentMode);
        Assert.True(service.IsActive);
        Assert.NotNull(service.ExpiresAt);
        Assert.Contains("Kalan:", service.GetStatusText());
        Assert.Equal(1, eventCount);

        service.SetMode(AwakeMode.Indefinite);
        Assert.Equal(AwakeMode.Indefinite, service.CurrentMode);
        Assert.True(service.IsActive);
        Assert.Null(service.ExpiresAt);
        Assert.Contains("Süresiz", service.GetStatusText());
        Assert.Equal(2, eventCount);

        service.SetMode(AwakeMode.Off);
        Assert.Equal(AwakeMode.Off, service.CurrentMode);
        Assert.False(service.IsActive);
        Assert.Contains("Kapalı", service.GetStatusText());
        Assert.Equal(3, eventCount);

        service.Dispose();
        service.Dispose(); // Idempotent dispose

        Assert.Throws<ObjectDisposedException>(() => service.SetMode(AwakeMode.Hours2));
    }
}
