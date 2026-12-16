using RustCommandCenter.Services;
using Xunit;

namespace RustCommandCenter.Tests;

public sealed class SystemMonitorServiceTests
{
    private static List<ProcessMetric> CreateSampleProcesses() =>
    [
        new ProcessMetric { Pid = 300, Name = "zed", CpuPercent = 12.5, RamMb = 850, GpuPercent = 5.0, GpuVramMb = 120 },
        new ProcessMetric { Pid = 100, Name = "Alacritty", CpuPercent = 45.0, RamMb = 220, GpuPercent = 18.0, GpuVramMb = 90 },
        new ProcessMetric { Pid = 200, Name = "cargo", CpuPercent = 5.0, RamMb = 1400, GpuPercent = 0.0, GpuVramMb = 0 },
        new ProcessMetric { Pid = 400, Name = "lmstudio", CpuPercent = 25.0, RamMb = 4200, GpuPercent = 82.0, GpuVramMb = 6400 }
    ];

    [Fact]
    public void SortProcesses_ByCpu_DescAndAsc()
    {
        var input = CreateSampleProcesses();

        var desc = SystemMonitorService.SortProcesses(input, ProcessSortField.Cpu, descending: true);
        Assert.Equal(new[] { 100, 400, 300, 200 }, desc.Select(p => p.Pid));

        var asc = SystemMonitorService.SortProcesses(input, ProcessSortField.Cpu, descending: false);
        Assert.Equal(new[] { 200, 300, 400, 100 }, asc.Select(p => p.Pid));
    }

    [Fact]
    public void SortProcesses_ByRam_DescAndAsc()
    {
        var input = CreateSampleProcesses();

        var desc = SystemMonitorService.SortProcesses(input, ProcessSortField.Ram, descending: true);
        Assert.Equal(new[] { 400, 200, 300, 100 }, desc.Select(p => p.Pid));

        var asc = SystemMonitorService.SortProcesses(input, ProcessSortField.Ram, descending: false);
        Assert.Equal(new[] { 100, 300, 200, 400 }, asc.Select(p => p.Pid));
    }

    [Fact]
    public void SortProcesses_ByGpu_DescAndAsc()
    {
        var input = CreateSampleProcesses();

        var desc = SystemMonitorService.SortProcesses(input, ProcessSortField.Gpu, descending: true);
        Assert.Equal(new[] { 400, 100, 300, 200 }, desc.Select(p => p.Pid));

        var asc = SystemMonitorService.SortProcesses(input, ProcessSortField.Gpu, descending: false);
        Assert.Equal(new[] { 200, 300, 100, 400 }, asc.Select(p => p.Pid));
    }

    [Fact]
    public void SortProcesses_ByName_DescAndAsc_CaseInsensitive()
    {
        var input = CreateSampleProcesses();

        var asc = SystemMonitorService.SortProcesses(input, ProcessSortField.Name, descending: false);
        Assert.Equal(new[] { "Alacritty", "cargo", "lmstudio", "zed" }, asc.Select(p => p.Name));

        var desc = SystemMonitorService.SortProcesses(input, ProcessSortField.Name, descending: true);
        Assert.Equal(new[] { "zed", "lmstudio", "cargo", "Alacritty" }, desc.Select(p => p.Name));
    }

    [Fact]
    public void SortProcesses_ByPid_DescAndAsc()
    {
        var input = CreateSampleProcesses();

        var desc = SystemMonitorService.SortProcesses(input, ProcessSortField.Pid, descending: true);
        Assert.Equal(new[] { 400, 300, 200, 100 }, desc.Select(p => p.Pid));

        var asc = SystemMonitorService.SortProcesses(input, ProcessSortField.Pid, descending: false);
        Assert.Equal(new[] { 100, 200, 300, 400 }, asc.Select(p => p.Pid));
    }

    [Fact]
    public void SortProcesses_NullList_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() =>
            SystemMonitorService.SortProcesses(null!, ProcessSortField.Cpu));
    }
}
