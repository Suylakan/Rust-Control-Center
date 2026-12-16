using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace RustCommandCenter.Services;

public sealed class WindowSlot
{
    public string ProcessName { get; set; } = string.Empty;
    public string ExecutablePath { get; set; } = string.Empty;
    public string TitleHint { get; set; } = string.Empty;
    public int X { get; set; }
    public int Y { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
}

public sealed class SavedWorkspace
{
    public string Name { get; set; } = string.Empty;
    public List<WindowSlot> Windows { get; set; } = new();
}

public sealed class WorkspaceLayoutService
{
    private const int GwlExStyle = -20;
    private const int WsExToolWindow = 0x00000080;
    private const int SwRestore = 9;

    private static readonly HashSet<string> IgnoredProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "TextInputHost",
        "StartMenuExperienceHost",
        "ShellExperienceHost",
        "SearchHost",
        "SystemSettings",
        "LockApp",
        "NVIDIA Overlay"
    };

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern int GetWindowTextLength(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetShellWindow();

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool MoveWindow(IntPtr hWnd, int x, int y, int nWidth, int nHeight, bool bRepaint);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    public List<WindowSlot> CaptureCurrentWindows()
    {
        var slots = new List<WindowSlot>();
        var currentPid = (uint)Environment.ProcessId;
        var shellWindow = GetShellWindow();

        EnumWindows((hWnd, _) =>
        {
            if (hWnd == IntPtr.Zero || hWnd == shellWindow)
                return true;

            if (!IsWindowVisible(hWnd) || IsIconic(hWnd))
                return true;

            var exStyle = GetWindowLong(hWnd, GwlExStyle);
            if ((exStyle & WsExToolWindow) != 0)
                return true;

            var title = ReadWindowTitle(hWnd);
            if (string.IsNullOrWhiteSpace(title))
                return true;

            if (!GetWindowRect(hWnd, out var rect))
                return true;

            var width = rect.Right - rect.Left;
            var height = rect.Bottom - rect.Top;
            if (width < 100 || height < 60)
                return true;

            GetWindowThreadProcessId(hWnd, out var pid);
            if (pid == 0 || pid == currentPid)
                return true;

            var (processName, executablePath) = TryGetProcessInfo((int)pid);
            if (string.IsNullOrWhiteSpace(processName) || IgnoredProcesses.Contains(processName))
                return true;

            if (processName.Equals("explorer", StringComparison.OrdinalIgnoreCase) &&
                (title.Equals("Program Manager", StringComparison.OrdinalIgnoreCase) ||
                 title.Equals("Windows Input Experience", StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }

            slots.Add(new WindowSlot
            {
                ProcessName = processName,
                ExecutablePath = executablePath,
                TitleHint = title,
                X = rect.Left,
                Y = rect.Top,
                Width = width,
                Height = height
            });

            return true;
        }, IntPtr.Zero);

        return slots;
    }

    public async Task<(int Restored, List<string> Logs)> RestoreWorkspaceAsync(
        SavedWorkspace workspace,
        CancellationToken ct = default)
    {
        var logs = new List<string>();
        if (workspace is null || workspace.Windows is null || workspace.Windows.Count == 0)
        {
            logs.Add("Geri yüklenecek pencere düzeni bulunamadı.");
            return (0, logs);
        }

        var restored = 0;
        var usedHandles = new HashSet<IntPtr>();

        foreach (var slot in workspace.Windows)
        {
            ct.ThrowIfCancellationRequested();

            if (string.IsNullOrWhiteSpace(slot.ProcessName) && string.IsNullOrWhiteSpace(slot.ExecutablePath))
                continue;

            var handle = FindMatchingWindow(slot.ProcessName, slot.TitleHint, usedHandles);

            if (handle == IntPtr.Zero &&
                !string.IsNullOrWhiteSpace(slot.ExecutablePath) &&
                File.Exists(slot.ExecutablePath))
            {
                try
                {
                    using var started = Process.Start(new ProcessStartInfo
                    {
                        FileName = slot.ExecutablePath,
                        UseShellExecute = true
                    });

                    logs.Add($"Uygulama başlatıldı: {slot.ProcessName} ({Path.GetFileName(slot.ExecutablePath)})");

                    var waitDeadline = DateTime.UtcNow.AddMilliseconds(3500);
                    while (DateTime.UtcNow < waitDeadline)
                    {
                        ct.ThrowIfCancellationRequested();
                        await Task.Delay(250, ct).ConfigureAwait(false);

                        if (started is not null)
                        {
                            try
                            {
                                started.Refresh();
                                if (started.MainWindowHandle != IntPtr.Zero &&
                                    !usedHandles.Contains(started.MainWindowHandle))
                                {
                                    handle = started.MainWindowHandle;
                                    break;
                                }
                            }
                            catch
                            {
                                // Process may have spawned a child and exited.
                            }
                        }

                        handle = FindMatchingWindow(slot.ProcessName, slot.TitleHint, usedHandles);
                        if (handle != IntPtr.Zero)
                            break;
                    }
                }
                catch (Exception ex)
                {
                    logs.Add($"Uygulama başlatılamadı ({slot.ProcessName}): {ex.Message}");
                    continue;
                }
            }

            if (handle == IntPtr.Zero)
            {
                logs.Add($"Pencere bulunamadı, atlandı: {slot.ProcessName}");
                continue;
            }

            if (IsIconic(handle))
            {
                ShowWindow(handle, SwRestore);
            }

            var targetWidth = Math.Max(120, slot.Width);
            var targetHeight = Math.Max(80, slot.Height);
            if (MoveWindow(handle, slot.X, slot.Y, targetWidth, targetHeight, true))
            {
                usedHandles.Add(handle);
                restored++;
                logs.Add($"Konumlandırıldı: {slot.ProcessName} ({slot.X},{slot.Y} {targetWidth}x{targetHeight})");
            }
            else
            {
                logs.Add($"Pencere taşınamadı: {slot.ProcessName}");
            }
        }

        return (restored, logs);
    }

    private static IntPtr FindMatchingWindow(string processName, string titleHint, HashSet<IntPtr> usedHandles)
    {
        var currentPid = (uint)Environment.ProcessId;
        var shellWindow = GetShellWindow();
        var candidates = new List<(IntPtr Handle, string Title)>();

        EnumWindows((hWnd, _) =>
        {
            if (hWnd == IntPtr.Zero || hWnd == shellWindow || usedHandles.Contains(hWnd))
                return true;

            if (!IsWindowVisible(hWnd))
                return true;

            GetWindowThreadProcessId(hWnd, out var pid);
            if (pid == 0 || pid == currentPid)
                return true;

            var (name, _) = TryGetProcessInfo((int)pid);
            if (!string.Equals(name, processName, StringComparison.OrdinalIgnoreCase))
                return true;

            var title = ReadWindowTitle(hWnd);
            if (string.IsNullOrWhiteSpace(title))
                return true;

            candidates.Add((hWnd, title));
            return true;
        }, IntPtr.Zero);

        if (candidates.Count == 0)
            return IntPtr.Zero;

        if (!string.IsNullOrWhiteSpace(titleHint))
        {
            var exactOrPartial = candidates.FirstOrDefault(c =>
                c.Title.Contains(titleHint, StringComparison.OrdinalIgnoreCase) ||
                titleHint.Contains(c.Title, StringComparison.OrdinalIgnoreCase));
            if (exactOrPartial.Handle != IntPtr.Zero)
                return exactOrPartial.Handle;
        }

        return candidates[0].Handle;
    }

    private static string ReadWindowTitle(IntPtr hWnd)
    {
        var length = GetWindowTextLength(hWnd);
        if (length <= 0)
            return string.Empty;

        var sb = new StringBuilder(length + 1);
        _ = GetWindowText(hWnd, sb, sb.Capacity);
        return sb.ToString().Trim();
    }

    private static (string ProcessName, string ExecutablePath) TryGetProcessInfo(int pid)
    {
        try
        {
            using var proc = Process.GetProcessById(pid);
            var name = proc.ProcessName;
            var path = string.Empty;
            try
            {
                path = proc.MainModule?.FileName ?? string.Empty;
            }
            catch
            {
                // Elevated or protected process; keep process name only.
            }

            return (name, path);
        }
        catch
        {
            return (string.Empty, string.Empty);
        }
    }
}
