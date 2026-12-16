using RustCommandCenter.Services;
using Xunit;

namespace RustCommandCenter.Tests;

public sealed class TelemetryHistoryServiceTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(-50)]
    public void Constructor_ThrowsOnNonPositiveCapacity(int invalidCapacity)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new TelemetryHistoryService(invalidCapacity));
    }

    [Fact]
    public void Record_ClampsCapacityAndPreservesRingBufferOrder()
    {
        var history = new TelemetryHistoryService(capacity: 3);

        for (int i = 1; i <= 5; i++)
        {
            history.Record(new SystemSnapshot
            {
                CpuPercent = i * 10,
                RamPercent = i * 15,
                Gpu = new GpuInfo
                {
                    UtilizationPercent = i * 5,
                    TemperatureC = 40 + i,
                    VramUsedMb = i * 1000,
                    VramTotalMb = 10000
                }
            });
        }

        Assert.Equal(3, history.Capacity);
        Assert.Equal(3, history.Count);
        Assert.Equal(new[] { 30d, 40d, 50d }, history.CpuHistory);
        Assert.Equal(new[] { 45d, 60d, 75d }, history.RamHistory);
        Assert.Equal(new[] { 15d, 20d, 25d }, history.GpuHistory);
        Assert.Equal(new[] { 43d, 44d, 45d }, history.GpuTempHistory);
        Assert.Equal(new[] { 30d, 40d, 50d }, history.VramHistory);
    }

    [Fact]
    public void Record_SanitizesOutOfRangeAndNonFiniteValues()
    {
        var history = new TelemetryHistoryService(capacity: 4);

        history.Record(new SystemSnapshot
        {
            CpuPercent = -25,
            RamPercent = 150,
            Gpu = new GpuInfo
            {
                UtilizationPercent = double.NaN,
                TemperatureC = -10,
                VramUsedMb = double.PositiveInfinity,
                VramTotalMb = 8000
            }
        });

        Assert.Equal(1, history.Count);
        Assert.Equal(0d, history.CpuHistory[0]);
        Assert.Equal(100d, history.RamHistory[0]);
        Assert.Equal(0d, history.GpuHistory[0]);
        Assert.Equal(0d, history.GpuTempHistory[0]);
        Assert.Equal(0d, history.VramHistory[0]);
    }

    [Fact]
    public void Clear_ResetsCountAndBuffers()
    {
        var history = new TelemetryHistoryService(capacity: 3);
        history.Record(new SystemSnapshot { CpuPercent = 50, RamPercent = 60 });
        history.Clear();

        Assert.Equal(0, history.Count);
        Assert.Empty(history.CpuHistory);
        Assert.Empty(history.RamHistory);
    }

    [Fact]
    public void GetNormalizedPoints_EmptyOrInvalidDimensions_ReturnsEmpty()
    {
        Assert.Empty(TelemetryHistoryService.GetNormalizedPoints(Array.Empty<double>(), 100, 50));
        Assert.Empty(TelemetryHistoryService.GetNormalizedPoints(new[] { 10d, 20d }, 0, 50));
        Assert.Empty(TelemetryHistoryService.GetNormalizedPoints(new[] { 10d, 20d }, 100, 0));
    }

    [Fact]
    public void GetNormalizedPoints_SingleSample_SpansFullWidth()
    {
        var pts = TelemetryHistoryService.GetNormalizedPoints(new[] { 50d }, width: 200, height: 100, maxValue: 100);

        Assert.Equal(2, pts.Count);
        Assert.Equal(0d, pts[0].X, precision: 6);
        Assert.Equal(50d, pts[0].Y, precision: 6);
        Assert.Equal(200d, pts[1].X, precision: 6);
        Assert.Equal(50d, pts[1].Y, precision: 6);
    }

    [Fact]
    public void GetNormalizedPoints_MultiSample_StaysWithinBoundsAndClampsExtremes()
    {
        var values = new[] { -20d, 0d, 50d, 100d, 250d, double.NaN };
        double width = 250;
        double height = 80;

        var pts = TelemetryHistoryService.GetNormalizedPoints(values, width, height, maxValue: 100);

        Assert.Equal(values.Length, pts.Count);
        Assert.Equal(0d, pts[0].X, precision: 6);
        Assert.Equal(width, pts[^1].X, precision: 6);

        // 0% (and negative / NaN) maps to Y = height; 100% (and >100%) maps to Y = 0
        Assert.Equal(height, pts[0].Y, precision: 6);
        Assert.Equal(height, pts[1].Y, precision: 6);
        Assert.Equal(height / 2d, pts[2].Y, precision: 6);
        Assert.Equal(0d, pts[3].Y, precision: 6);
        Assert.Equal(0d, pts[4].Y, precision: 6);
        Assert.Equal(height, pts[5].Y, precision: 6);

        foreach (var pt in pts)
        {
            Assert.InRange(pt.X, 0d, width);
            Assert.InRange(pt.Y, 0d, height);
        }
    }
}
