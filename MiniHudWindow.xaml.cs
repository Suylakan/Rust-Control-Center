using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using RustCommandCenter.Services;

namespace RustCommandCenter;

public partial class MiniHudWindow : Window
{
    private readonly SettingsService _settingsService;
    private readonly AppSettings _appSettings;
    private bool _positionInitialized;

    public event Action? QuickCleanRequested;
    public event Action? RestoreMainRequested;
    public event Action? HudHidden;
    public event Action? AwakeCycleRequested;

    public MiniHudWindow(SettingsService settingsService, AppSettings appSettings)
    {
        InitializeComponent();
        _settingsService = settingsService;
        _appSettings = appSettings;

        Loaded += (_, _) => ApplyInitialPosition();
    }

    public void UpdateTelemetry(SystemSnapshot snap)
    {
        if (snap is null)
            return;

        TxtHudCpu.Text = $"{snap.CpuPercent:0}%";
        TxtHudCpu.Foreground = GetMetricBrush(snap.CpuPercent, 85, 65);

        TxtHudRam.Text = $"{snap.RamPercent:0}%";
        TxtHudRam.Foreground = GetMetricBrush(snap.RamPercent, 85, 70);

        if (snap.Gpu.IsAvailable)
        {
            var tempText = snap.Gpu.TemperatureC > 0 ? $"{snap.Gpu.TemperatureC:0}°C" : "--°C";
            TxtHudGpu.Text = $"{snap.Gpu.UtilizationPercent:0}% • {tempText}";
            TxtHudGpu.Foreground = snap.Gpu.TemperatureC >= 78
                ? (Brush)FindResource("AccentRedBrush")
                : (Brush)FindResource("TextPrimaryBrush");
        }
        else
        {
            TxtHudGpu.Text = "N/A";
            TxtHudGpu.Foreground = (Brush)FindResource("TextMutedBrush");
        }
    }

    public void SetRamCleaning(bool cleaning)
    {
        BtnHudCleanRam.IsEnabled = !cleaning;
        BtnHudCleanRam.ToolTip = cleaning ? "RAM temizleniyor..." : "Hızlı RAM Temizle";
    }

    public void UpdateAwakeState(AwakeMode mode, string statusText)
    {
        var active = mode != AwakeMode.Off;
        BtnHudAwake.Foreground = (Brush)FindResource(active ? "AccentGreenBrush" : "TextMutedBrush");
        BtnHudAwake.ToolTip = $"Uyanık Tutucu (Awake): {statusText} — Tıklayarak modu değiştir";
    }

    private Brush GetMetricBrush(double percent, double highThreshold, double warnThreshold)
    {
        if (percent >= highThreshold)
            return (Brush)FindResource("AccentRedBrush");
        if (percent >= warnThreshold)
            return (Brush)FindResource("AccentPeachBrush");
        return (Brush)FindResource("TextPrimaryBrush");
    }

    private void ApplyInitialPosition()
    {
        if (_positionInitialized)
            return;

        _positionInitialized = true;

        var workArea = SystemParameters.WorkArea;
        var width = ActualWidth > 0 ? ActualWidth : 340;
        var height = ActualHeight > 0 ? ActualHeight : 40;

        if (_appSettings.MiniHudLeft >= 0 && _appSettings.MiniHudTop >= 0)
        {
            var virtualLeft = SystemParameters.VirtualScreenLeft;
            var virtualTop = SystemParameters.VirtualScreenTop;
            var virtualRight = virtualLeft + SystemParameters.VirtualScreenWidth;
            var virtualBottom = virtualTop + SystemParameters.VirtualScreenHeight;

            Left = Math.Clamp(_appSettings.MiniHudLeft, virtualLeft, Math.Max(virtualLeft, virtualRight - width));
            Top = Math.Clamp(_appSettings.MiniHudTop, virtualTop, Math.Max(virtualTop, virtualBottom - height));
        }
        else
        {
            Left = Math.Max(workArea.Left + 12, workArea.Right - width - 18);
            Top = workArea.Top + 14;
        }
    }

    private void PersistCurrentPosition()
    {
        if (double.IsNaN(Left) || double.IsNaN(Top) || double.IsInfinity(Left) || double.IsInfinity(Top))
            return;

        _appSettings.MiniHudLeft = Math.Round(Left, 1);
        _appSettings.MiniHudTop = Math.Round(Top, 1);
        _settingsService.Save(_appSettings);
    }

    private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState != MouseButtonState.Pressed)
            return;

        try
        {
            DragMove();
            PersistCurrentPosition();
        }
        catch
        {
            // Ignore transient DragMove errors if mouse button released early
        }
    }

    private void BtnHudAwake_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        AwakeCycleRequested?.Invoke();
    }

    private void BtnHudCleanRam_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        QuickCleanRequested?.Invoke();
    }

    private void BtnHudRestoreMain_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        RestoreMainRequested?.Invoke();
    }

    private void BtnHudClose_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        PersistCurrentPosition();
        Hide();
        HudHidden?.Invoke();
    }
}
