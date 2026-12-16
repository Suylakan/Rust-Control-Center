using System.Windows;
using System.Windows.Media;

namespace RustCommandCenter.Services;

public sealed class TelemetryHistoryService
{
    private readonly object _lock = new();
    private readonly double[] _cpu;
    private readonly double[] _ram;
    private readonly double[] _gpu;
    private readonly double[] _gpuTemp;
    private readonly double[] _vram;

    private int _head;
    private int _count;

    public TelemetryHistoryService(int capacity = 60)
    {
        if (capacity <= 0)
            throw new ArgumentOutOfRangeException(nameof(capacity), "Capacity must be greater than zero.");

        Capacity = capacity;
        _cpu = new double[capacity];
        _ram = new double[capacity];
        _gpu = new double[capacity];
        _gpuTemp = new double[capacity];
        _vram = new double[capacity];
    }

    public int Capacity { get; }

    public int Count
    {
        get
        {
            lock (_lock)
            {
                return _count;
            }
        }
    }

    public IReadOnlyList<double> CpuHistory => SnapshotBuffer(_cpu);

    public IReadOnlyList<double> RamHistory => SnapshotBuffer(_ram);

    public IReadOnlyList<double> GpuHistory => SnapshotBuffer(_gpu);

    public IReadOnlyList<double> GpuTempHistory => SnapshotBuffer(_gpuTemp);

    public IReadOnlyList<double> VramHistory => SnapshotBuffer(_vram);

    public void Record(SystemSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        var cpu = SanitizePercent(snapshot.CpuPercent);
        var ram = SanitizePercent(snapshot.RamPercent);
        var gpu = snapshot.Gpu is not null ? SanitizePercent(snapshot.Gpu.UtilizationPercent) : 0d;
        var gpuTemp = snapshot.Gpu is not null ? SanitizeNonNegative(snapshot.Gpu.TemperatureC) : 0d;
        var vramPercent = snapshot.Gpu is not null && snapshot.Gpu.VramTotalMb > 0d
            ? SanitizePercent((snapshot.Gpu.VramUsedMb / snapshot.Gpu.VramTotalMb) * 100d)
            : 0d;

        lock (_lock)
        {
            var writeIndex = (_head + _count) % Capacity;
            _cpu[writeIndex] = cpu;
            _ram[writeIndex] = ram;
            _gpu[writeIndex] = gpu;
            _gpuTemp[writeIndex] = gpuTemp;
            _vram[writeIndex] = vramPercent;

            if (_count < Capacity)
            {
                _count++;
            }
            else
            {
                _head = (_head + 1) % Capacity;
            }
        }
    }

    public void Clear()
    {
        lock (_lock)
        {
            _head = 0;
            _count = 0;
            Array.Clear(_cpu);
            Array.Clear(_ram);
            Array.Clear(_gpu);
            Array.Clear(_gpuTemp);
            Array.Clear(_vram);
        }
    }

    /// <summary>
    /// Converts a series of numeric telemetry samples into normalized WPF <see cref="PointCollection"/>
    /// coordinates suitable for direct binding to a &lt;Polyline&gt; sparkline.
    /// </summary>
    public static PointCollection GetNormalizedPoints(
        IReadOnlyList<double> values,
        double width,
        double height,
        double maxValue = 100.0)
    {
        var points = new PointCollection();
        if (values is null || values.Count == 0 || width <= 0d || height <= 0d)
            return points;

        var effectiveMax = (!double.IsNaN(maxValue) && !double.IsInfinity(maxValue) && maxValue > 0d)
            ? maxValue
            : 100.0;

        if (values.Count == 1)
        {
            var y = ComputeY(values[0], height, effectiveMax);
            points.Add(new Point(0d, y));
            points.Add(new Point(width, y));
            return points;
        }

        var stepX = width / (values.Count - 1);
        for (var i = 0; i < values.Count; i++)
        {
            var x = i * stepX;
            var y = ComputeY(values[i], height, effectiveMax);
            points.Add(new Point(x, y));
        }

        return points;
    }

    private IReadOnlyList<double> SnapshotBuffer(double[] buffer)
    {
        lock (_lock)
        {
            if (_count == 0)
                return Array.Empty<double>();

            var result = new double[_count];
            for (var i = 0; i < _count; i++)
            {
                result[i] = buffer[(_head + i) % Capacity];
            }

            return result;
        }
    }

    private static double ComputeY(double value, double height, double maxValue)
    {
        var safeValue = (double.IsNaN(value) || double.IsInfinity(value)) ? 0d : value;
        var ratio = Math.Clamp(safeValue / maxValue, 0d, 1d);
        return height - (ratio * height);
    }

    private static double SanitizePercent(double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value))
            return 0d;

        return Math.Clamp(value, 0d, 100d);
    }

    private static double SanitizeNonNegative(double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value))
            return 0d;

        return Math.Max(0d, value);
    }
}
