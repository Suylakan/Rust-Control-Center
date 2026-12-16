using System.Windows.Media;
using RustCommandCenter.Services;

namespace RustCommandCenter.Models;

public sealed class ProcessRowViewModel
{
    public ProcessMetric Metric { get; init; } = new();
    public int Pid => Metric.Pid;
    public string Name => Metric.Name;
    public double CpuPercent => Metric.CpuPercent;
    public double RamMb => Metric.RamMb;
    public double GpuPercent => Metric.GpuPercent;
    public double GpuVramMb => Metric.GpuVramMb;
    public string? ExecutablePath => Metric.ExecutablePath;

    public string CpuText => $"{Metric.CpuPercent:0.0}%";
    public string RamText => $"{Metric.RamMb:N1} MB";
    public string GpuText => Metric.GpuPercent > 0.05 ? $"{Metric.GpuPercent:0.0}%" : "-";
    public string VramText => Metric.GpuVramMb > 0.5 ? $"{Metric.GpuVramMb:N0} MB" : "-";
}

public sealed class SearchResultItem
{
    public string FileName { get; set; } = string.Empty;
    public string FullPath { get; set; } = string.Empty;
    public string DirectoryPath { get; set; } = string.Empty;
    public int? LineNumber { get; set; }
    public string DetailText { get; set; } = string.Empty;
    public string BadgeText { get; set; } = string.Empty;
}

public sealed class DiskUsageItem
{
    public string SizeText { get; set; } = string.Empty;
    public double SizeBytes { get; set; }
    public double Percent { get; set; }
    public string PercentText => $"{Percent:0.0}%";
    public double BarWidth { get; set; }
    public string DisplayPath { get; set; } = string.Empty;
    public string FullPath { get; set; } = string.Empty;
    public Brush BarBrush { get; set; } = Brushes.CornflowerBlue;
}

public sealed class ProcessInfoItem
{
    public string Name { get; set; } = string.Empty;
    public int Pid { get; set; }
    public double RamMb { get; set; }
    public string RamText => $"{RamMb:N1} MB";
}

public sealed class SystemSnapshot
{
    public double CpuPercent { get; set; }
    public int LogicalCores { get; set; }
    public double RamUsedGb { get; set; }
    public double RamTotalGb { get; set; }
    public double RamPercent { get; set; }
    public double DiskFreeGb { get; set; }
    public double DiskUsedGb { get; set; }
    public double DiskTotalGb { get; set; }
    public double DiskUsedPercent { get; set; }
    public List<ProcessInfoItem> TopProcesses { get; set; } = new();
}
