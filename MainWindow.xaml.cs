using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using RustCommandCenter.Models;
using RustCommandCenter.Services;
using Drawing = System.Drawing;
using Drawing2D = System.Drawing.Drawing2D;
using Forms = System.Windows.Forms;
using MonitorSnapshot = RustCommandCenter.Services.SystemSnapshot;

namespace RustCommandCenter;

public partial class MainWindow : Window
{
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const int WM_HOTKEY = 0x0312;
    private const int HOTKEY_ID = 0x5243; // 'RC'
    private const int HOTKEY_ID_OCR = 0x5244;
    private const int HOTKEY_ID_EYEDROPPER = 0x5245;
    private const uint MOD_CONTROL = 0x0002;
    private const uint MOD_SHIFT = 0x0004;
    private const uint MOD_NOREPEAT = 0x4000;
    private const uint VK_R = 0x52;
    private const uint VK_O = 0x4F;
    private const uint VK_C = 0x43;

    private const string RunRegistryKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunRegistryValueName = "RustCommandCenter";

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    private readonly RustProcessService _rustService = new();
    private readonly SystemMonitorService _monitorService = new();
    private readonly TelemetryHistoryService _telemetryHistory = new(60);
    private readonly SystemOptimizerService _optimizerService = new();
    private readonly MemoryCleanerService _memoryCleaner = new();
    private readonly SettingsService _settingsService = new();
    private readonly WingetManagerService _wingetService = new();
    private readonly GitWorkspaceService _gitWorkspaceService = new();
    private readonly ClipboardHistoryService _clipboardHistoryService = new();
    private readonly AutomationService _automationService = new();
    private readonly FileToolsService _fileToolsService = new();
    private readonly FileLocksmithService _fileLocksmithService = new();
    private readonly PathEditorService _pathEditorService = new();
    private readonly HostsDnsService _hostsDnsService = new();
    private readonly FirewallKillSwitchService _firewallService = new();
    private readonly AwakeService _awakeService = new();
    private readonly AutoTriggerService _autoTriggerService = new();
    private readonly FolderOrganizerService _folderOrganizerService = new();
    private readonly WorkspaceLayoutService _workspaceLayoutService = new();
    private readonly BackupExportService _backupExportService = new();
    private readonly CustomWidgetService _customWidgetService = new();
    private readonly DockerService _dockerService = new();
    private readonly NetDevToolsService _netDevToolsService = new();
    private readonly ScreenCaptureToolsService _screenCaptureToolsService = new();
    private readonly ImagePdfService _imagePdfService = new();
    private readonly LocalAiToolsService _localAiToolsService = new();
    private readonly DispatcherTimer _monitorTimer;
    private readonly DispatcherTimer _scheduledRamTimer;

    private static readonly HttpClient LocalAiHttpClient = new()
    {
        Timeout = TimeSpan.FromSeconds(60)
    };

    private AppSettings _appSettings = new();
    private readonly ObservableCollection<SearchResultItem> _searchResults = new();
    private readonly ObservableCollection<DiskUsageItem> _diskResults = new();
    private readonly ObservableCollection<WingetUpgradeItem> _wingetUpgrades = new();
    private readonly ObservableCollection<CuratedAppCardViewModel> _curatedApps = new();
    private readonly ObservableCollection<GitRepoRowViewModel> _gitRepos = new();
    private readonly ObservableCollection<ClipboardHistoryEntry> _clipboardEntries = new();
    private readonly ObservableCollection<CommandPaletteItem> _filteredPaletteItems = new();
    private readonly ObservableCollection<SavedMacroItem> _savedMacros = new();
    private readonly ObservableCollection<DeepCleanTargetViewModel> _deepCleanTargets = new();
    private readonly ObservableCollection<DuplicateFileEntry> _duplicateFiles = new();
    private readonly ObservableCollection<RenamePreviewItem> _renamePreviewItems = new();
    private readonly ObservableCollection<LockingProcessInfo> _lockingProcesses = new();
    private readonly ObservableCollection<PathEntryRowViewModel> _pathEntries = new();
    private readonly ObservableCollection<BlockedAppRule> _blockedApps = new();
    private readonly ObservableCollection<SavedWorkspaceRowViewModel> _savedWorkspaces = new();
    private readonly ObservableCollection<CustomWidgetViewModel> _customWidgets = new();
    private readonly ObservableCollection<DockerContainerInfo> _dockerContainers = new();
    private readonly ObservableCollection<EnvEntryRowViewModel> _envEntries = new();
    private readonly ObservableCollection<SshProfile> _sshProfiles = new();
    private readonly ObservableCollection<LanDeviceInfo> _lanDevices = new();
    private List<string> _selectedPdfFiles = new();
    private ClipboardHistoryEntry? _selectedClipboardEntry;
    private bool _envProfileUpdating;
    private bool _aiBenchmarkRunning;
    private bool _paletteAiRunning;
    private bool _screenToolActive;
    private bool _hotkeyOcrRegistered;
    private bool _hotkeyEyedropperRegistered;
    private List<CommandPaletteItem> _allPaletteItems = new();
    private List<ProcessMetric> _latestProcesses = new();
    private List<ListeningPortInfo> _allListeningPorts = new();
    private LocalAiStatus? _latestLocalAiStatus;

    private ProcessSortField _currentSortField = ProcessSortField.Cpu;
    private bool _sortDescending = true;
    private bool _monitorPaused;
    private bool _monitorUpdating;
    private bool _devInitialized;
    private bool _gitWorkspaceLoading;
    private bool _gitCommandRunning;
    private bool _maintenanceInitialized;
    private bool _localAiInitialized;
    private bool _packagesMediaInitialized;
    private bool _wingetBusy;
    private string? _lastFfmpegOutputPath;
    private bool _applyingSettings;
    private bool _ramCleaning;
    private bool _deepCleanBusy;
    private bool _workModeRunning;
    private bool _macroRunning;
    private string? _memReductPath;
    private DateTime _lastAutoRamCleanUtc = DateTime.MinValue;

    private CancellationTokenSource? _searchCts;
    private CancellationTokenSource? _diskCts;
    private CancellationTokenSource? _monitorCts;
    private CancellationTokenSource? _wingetCts;
    private CancellationTokenSource? _ffmpegCts;
    private CancellationTokenSource? _ytDlpCts;
    private CancellationTokenSource? _gitCts;
    private CancellationTokenSource? _hashCts;
    private CancellationTokenSource? _dupScanCts;

    private const string LocalSendExecutablePath = @"C:\Program Files\LocalSend\localsend_app.exe";

    private readonly List<string> _cmdHistory = new();
    private int _cmdHistoryIndex = -1;

    private Forms.NotifyIcon? _notifyIcon;
    private Drawing.Icon? _trayIcon;
    private Forms.ToolStripMenuItem? _trayAwakeMenu;
    private Forms.ToolStripMenuItem? _trayAwakeOff;
    private Forms.ToolStripMenuItem? _trayAwake30m;
    private Forms.ToolStripMenuItem? _trayAwake2h;
    private Forms.ToolStripMenuItem? _trayAwakeIndef;
    private MiniHudWindow? _miniHudWindow;
    private MonitorSnapshot? _latestSnapshot;
    private HwndSource? _hwndSource;
    private bool _hotkeyRegistered;
    private bool _isExplicitExit;
    private bool _forceExitOnClose;
    private bool _trayBalloonShown;
    private bool _miniHudAutoHiddenForFullscreen;
    private bool _customWidgetsRefreshing;
    private DateTime _lastCustomWidgetRefreshUtc = DateTime.MinValue;
    private bool _updatingAwakeUi;

    private static readonly string[] CoreRustTools =
    [
        "fd", "rg", "dust", "ouch", "zed", "alacritty", "yazi", "btm", "eza", "bat",
        "starship", "hyperfine", "tokei", "procs", "delta", "sd", "xh", "gping",
        "nu", "gitui", "miniserve", "trip", "hexyl"
    ];

    private static readonly Regex DustLineRegex = new(
        @"^\s*(?<size>\d+(?:[.,]\d+)?)\s*(?<unit>[KMGTPE]?i?B?)\s+(?<tree>[┌├└│─┴┬┼\s]+)?(?<path>.+?)\s*$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex HttpStatusLineRegex = new(
        @"^HTTP/\S+\s+(?<code>\d{3})(?:\s+(?<reason>.*))?$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex AnsiEscapeRegex = new(
        @"\x1B\[[0-9;?]*[ -/]*[@-~]",
        RegexOptions.Compiled);

    public MainWindow()
    {
        InitializeComponent();

        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        TxtSearchFolder.Text = userProfile;
        TxtDiskPath.Text = userProfile;
        TxtArchiveOutput.Text = Path.Combine(userProfile, "Downloads");
        TxtMiniserveFolder.Text = Path.Combine(userProfile, "Downloads");
        TxtTokeiFolder.Text = userProfile;
        TxtGitUiFolder.Text = userProfile;
        TxtQuickCmdWorkDir.Text = userProfile;
        TxtYtDlpOutputDir.Text = Path.Combine(userProfile, "Downloads");
        TxtDupFolder.Text = Path.Combine(userProfile, "Downloads");
        TxtRenameFolder.Text = Path.Combine(userProfile, "Downloads");
        TxtOrganizerFolder.Text = Path.Combine(userProfile, "Downloads");
        _forceExitOnClose = App.AllowCloseOnExit;

        GridSearchResults.ItemsSource = _searchResults;
        ListDiskResults.ItemsSource = _diskResults;
        GridWingetUpgrades.ItemsSource = _wingetUpgrades;
        ListCuratedApps.ItemsSource = _curatedApps;
        GridGitRepos.ItemsSource = _gitRepos;
        ListClipboardHistory.ItemsSource = _clipboardEntries;
        ListPaletteItems.ItemsSource = _filteredPaletteItems;
        GridSavedMacros.ItemsSource = _savedMacros;
        ListDeepCleanTargets.ItemsSource = _deepCleanTargets;
        GridDuplicateFiles.ItemsSource = _duplicateFiles;
        GridRenamePreview.ItemsSource = _renamePreviewItems;
        GridLockingProcesses.ItemsSource = _lockingProcesses;
        GridPathEntries.ItemsSource = _pathEntries;
        GridBlockedApps.ItemsSource = _blockedApps;
        GridSavedWorkspaces.ItemsSource = _savedWorkspaces;
        ListCustomWidgets.ItemsSource = _customWidgets;
        GridDockerContainers.ItemsSource = _dockerContainers;
        GridEnvEntries.ItemsSource = _envEntries;
        GridSshProfiles.ItemsSource = _sshProfiles;
        GridLanDevices.ItemsSource = _lanDevices;
        _clipboardHistoryService.HistoryChanged += RefreshClipboardHistoryUi;
        _awakeService.StateChanged += (_, _) => Dispatcher.Invoke(SyncAwakeUi);
        _folderOrganizerService.FolderOrganized += OnFolderOrganizedLive;
        InitializeCommandPaletteCommands();

        var available = _rustService.CountAvailableTools(CoreRustTools);
        TxtToolsStatus.Text = $"{available}/{CoreRustTools.Length} Rust aracı hazır";
        InitializeElevationIndicator();

        _appSettings = _settingsService.Load();
        ThemeService.ApplyTheme(_appSettings.ThemeName);
        CmbTheme.ItemsSource = ThemeService.AvailableThemes;
        if (_appSettings.CommandHistory.Count > 0)
        {
            for (var i = _appSettings.CommandHistory.Count - 1; i >= 0; i--)
            {
                _cmdHistory.Add(_appSettings.CommandHistory[i]);
            }
        }

        var initialIntervalMs = NormalizeRefreshInterval(_appSettings.RefreshIntervalMs);
        _appSettings.RefreshIntervalMs = initialIntervalMs;
        ApplyRefreshIntervalToCombo(initialIntervalMs);
        InitializeRamCleanerControls();
        InitializeAppPreferenceControls();
        InitializeAppIconAndTray();

        _monitorTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(initialIntervalMs)
        };
        _monitorTimer.Tick += async (_, _) => await RefreshSystemMonitorAsync();
        UpdateMonitorSubtitle();

        _scheduledRamTimer = new DispatcherTimer();
        _scheduledRamTimer.Tick += async (_, _) => await RunScheduledRamCleanAsync();
        InitializeAutomationControls();
        InitializeV7AutomationControls();
        InitializeCustomWidgets();
        InitializeSshProfilesUi();
        InitializeMicroToolsDefaults();
        SyncAwakeUi();

        Loaded += async (_, _) =>
        {
            var initialTab = App.StartupTabIndex ?? _appSettings.LastTabIndex;
            SelectTabByIndex(initialTab);

            if (_appSettings.ShowMiniHudOnStart)
            {
                ShowMiniHud();
            }

            // Initial baseline capture + quick second tick so delta CPU % populates immediately
            await RefreshSystemMonitorAsync();
            await Task.Delay(500);
            if (!_monitorPaused && IsLoaded)
            {
                await RefreshSystemMonitorAsync();
            }
            _monitorTimer.Start();
        };

        Closing += (_, e) =>
        {
            if (!_isExplicitExit && !_forceExitOnClose && _appSettings.MinimizeToTrayOnClose)
            {
                e.Cancel = true;
                Hide();
                if (!_trayBalloonShown)
                {
                    _trayBalloonShown = true;
                    _notifyIcon?.ShowBalloonTip(
                        2500,
                        "Rust Komuta Merkezi",
                        "Sistem tepsisinde çalışmaya devam ediyor (Ctrl+Shift+R ile açabilirsiniz).",
                        Forms.ToolTipIcon.Info);
                }
            }
        };

        Closed += (_, _) =>
        {
            _monitorTimer.Stop();
            _scheduledRamTimer.Stop();
            _monitorCts?.Cancel();
            _searchCts?.Cancel();
            _diskCts?.Cancel();
            _wingetCts?.Cancel();
            _ffmpegCts?.Cancel();
            _ytDlpCts?.Cancel();
            _gitCts?.Cancel();
            _hashCts?.Cancel();
            _dupScanCts?.Cancel();
            _appSettings.LastTabIndex = GetActiveTabIndex();
            _settingsService.Save(_appSettings);
            _awakeService.Dispose();
            _folderOrganizerService.Dispose();
            CleanupTrayAndHotkey();
        };
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            int useDark = 1;
            _ = DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref useDark, sizeof(int));

            _hwndSource = HwndSource.FromHwnd(hwnd);
            _hwndSource?.AddHook(WndProc);
            _hotkeyRegistered = RegisterHotKey(hwnd, HOTKEY_ID, MOD_CONTROL | MOD_SHIFT | MOD_NOREPEAT, VK_R);
            _hotkeyOcrRegistered = RegisterHotKey(hwnd, HOTKEY_ID_OCR, MOD_CONTROL | MOD_SHIFT | MOD_NOREPEAT, VK_O);
            _hotkeyEyedropperRegistered = RegisterHotKey(hwnd, HOTKEY_ID_EYEDROPPER, MOD_CONTROL | MOD_SHIFT | MOD_NOREPEAT, VK_C);

            var clipboardAttached = _clipboardHistoryService.Attach(hwnd, seedCurrentClipboard: true);
            TxtClipboardStatus.Text = clipboardAttached
                ? "Canlı dinleyici aktif • 0% CPU"
                : "Pano dinleyici başlatılamadı";
            RefreshClipboardHistoryUi();
        }
    }

    // ==================== UAC ELEVATION HELPERS ====================

    private void InitializeElevationIndicator()
    {
        var isAdmin = ElevationService.IsAdministrator();
        BorderAdminBadge.Visibility = isAdmin ? Visibility.Visible : Visibility.Collapsed;
        BtnElevateAdmin.Visibility = isAdmin ? Visibility.Collapsed : Visibility.Visible;
    }

    private void BtnElevateAdmin_Click(object sender, RoutedEventArgs e)
    {
        RelaunchAsAdministrator(GetActiveTabIndex());
    }

    private bool PromptAndRelaunchElevated(string featureName, int returnTabIndex)
    {
        var answer = MessageBox.Show(
            $"'{featureName}' tam yetki için Yönetici izni gerektirir.\n\nUygulama Yönetici olarak yeniden başlatılsın mı? (Aynı sekmede açılacaktır)",
            "Yönetici İzni Gerekli",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (answer != MessageBoxResult.Yes)
            return false;

        return RelaunchAsAdministrator(returnTabIndex);
    }

    private bool RelaunchAsAdministrator(int returnTabIndex)
    {
        var (ok, cancelled, message) = ElevationService.RestartAsAdministrator(returnTabIndex);
        if (ok)
        {
            _isExplicitExit = true;
            Close();
            return true;
        }

        if (!cancelled)
        {
            MessageBox.Show(message, "Yönetici Başlatma Hatası", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        return false;
    }

    private static bool IsAccessDeniedMessage(string? message)
    {
        if (string.IsNullOrWhiteSpace(message))
            return false;

        return message.Contains("erişim reddedildi", StringComparison.OrdinalIgnoreCase)
            || message.Contains("access is denied", StringComparison.OrdinalIgnoreCase)
            || message.Contains("access denied", StringComparison.OrdinalIgnoreCase)
            || message.Contains("yönetici yetkisi", StringComparison.OrdinalIgnoreCase)
            || message.Contains("unauthorized", StringComparison.OrdinalIgnoreCase);
    }

    // ==================== SIDEBAR NAVIGATION & SHORTCUTS ====================

    private RadioButton[] GetNavButtons() =>
    [
        NavSearch,
        NavDisk,
        NavMonitor,
        NavArchive,
        NavNetwork,
        NavDev,
        NavMaintenance,
        NavLocalAi,
        NavTools,
        NavPackagesMedia,
        NavAutomation,
        NavMicroTools,
        NavFileTools
    ];

    private int GetActiveTabIndex()
    {
        var buttons = GetNavButtons();
        for (var i = 0; i < buttons.Length; i++)
        {
            if (buttons[i].IsChecked == true)
                return i;
        }
        return 0;
    }

    private void SelectTabByIndex(int index)
    {
        var buttons = GetNavButtons();
        var clamped = Math.Clamp(index, 0, buttons.Length - 1);
        buttons[clamped].IsChecked = true;
        UpdateVisibleTabPanel();
    }

    private async void NavTab_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded)
            return;

        UpdateVisibleTabPanel();

        var activeIndex = GetActiveTabIndex();
        if (_appSettings.LastTabIndex != activeIndex)
        {
            _appSettings.LastTabIndex = activeIndex;
            _settingsService.Save(_appSettings);
        }

        if (NavDev.IsChecked == true && !_devInitialized)
        {
            _devInitialized = true;
            await RefreshGitReposAsync();
        }
        else if (NavMaintenance.IsChecked == true && !_maintenanceInitialized)
        {
            _maintenanceInitialized = true;
            await RefreshMaintenanceTabAsync();
        }
        else if (NavLocalAi.IsChecked == true && !_localAiInitialized)
        {
            _localAiInitialized = true;
            await RefreshLocalAiStatusAsync();
        }
        else if (NavPackagesMedia.IsChecked == true && !_packagesMediaInitialized)
        {
            _packagesMediaInitialized = true;
            await RefreshCuratedCatalogAsync();
        }
    }

    private void UpdateVisibleTabPanel()
    {
        PanelSearch.Visibility = NavSearch.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PanelDisk.Visibility = NavDisk.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PanelMonitor.Visibility = NavMonitor.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PanelArchive.Visibility = NavArchive.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PanelNetwork.Visibility = NavNetwork.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PanelDev.Visibility = NavDev.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PanelMaintenance.Visibility = NavMaintenance.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PanelLocalAi.Visibility = NavLocalAi.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PanelTools.Visibility = NavTools.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PanelPackagesMedia.Visibility = NavPackagesMedia.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PanelAutomation.Visibility = NavAutomation.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PanelMicroTools.Visibility = NavMicroTools.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PanelFileTools.Visibility = NavFileTools.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;

        if (NavMonitor.IsChecked == true)
        {
            Dispatcher.BeginInvoke(UpdateMonitorSparklines, DispatcherPriority.Loaded);
        }
    }

    private async void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.K && Keyboard.Modifiers == ModifierKeys.Control)
        {
            e.Handled = true;
            ToggleCommandPalette();
            return;
        }

        if (OverlayCommandPalette.Visibility == Visibility.Visible)
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                CloseCommandPalette();
            }
            return;
        }

        if (Keyboard.Modifiers == ModifierKeys.Control)
        {
            var tabIndex = e.Key switch
            {
                Key.D1 or Key.NumPad1 => 0,
                Key.D2 or Key.NumPad2 => 1,
                Key.D3 or Key.NumPad3 => 2,
                Key.D4 or Key.NumPad4 => 3,
                Key.D5 or Key.NumPad5 => 4,
                Key.D6 or Key.NumPad6 => 5,
                Key.D7 or Key.NumPad7 => 6,
                Key.D8 or Key.NumPad8 => 7,
                Key.D9 or Key.NumPad9 => 8,
                Key.D0 or Key.NumPad0 => 9,
                _ => -1
            };

            if (tabIndex >= 0)
            {
                e.Handled = true;
                SelectTabByIndex(tabIndex);
                return;
            }
        }

        if (e.Key == Key.F5 && Keyboard.Modifiers == ModifierKeys.None)
        {
            e.Handled = true;
            if (NavMonitor.IsChecked == true)
            {
                await RefreshSystemMonitorAsync();
            }
            else if (NavMaintenance.IsChecked == true)
            {
                await RefreshMaintenanceTabAsync();
            }
            else if (NavLocalAi.IsChecked == true)
            {
                await RefreshLocalAiStatusAsync();
            }
            else if (NavDisk.IsChecked == true)
            {
                await RunDiskAnalysisAsync();
            }
            else if (NavSearch.IsChecked == true && !string.IsNullOrWhiteSpace(TxtSearchQuery.Text))
            {
                await ExecuteSearchAsync();
            }
            else if (NavNetwork.IsChecked == true)
            {
                await ExecuteHttpRequestAsync();
            }
            else if (NavDev.IsChecked == true)
            {
                await RefreshGitReposAsync();
            }
            else if (NavPackagesMedia.IsChecked == true)
            {
                await RefreshCuratedCatalogAsync();
            }
        }
    }

    // ==================== TAB 1: ARAMA (fd + rg + bat) ====================

    private void BtnPickSearchFolder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Arama Klasörü Seçin",
            InitialDirectory = Directory.Exists(TxtSearchFolder.Text)
                ? TxtSearchFolder.Text
                : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
        };
        if (dialog.ShowDialog(this) == true)
        {
            TxtSearchFolder.Text = dialog.FolderName;
        }
    }

    private void BtnSearchQuickFolder_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag })
            return;

        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        TxtSearchFolder.Text = tag switch
        {
            "Desktop" => Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            "Documents" => Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            "Downloads" => Path.Combine(userProfile, "Downloads"),
            "CDrive" => @"C:\",
            _ => userProfile
        };
    }

    private async void TxtSearchQuery_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            await ExecuteSearchAsync();
        }
    }

    private async void BtnRunSearch_Click(object sender, RoutedEventArgs e)
    {
        await ExecuteSearchAsync();
    }

    private void BtnStopSearch_Click(object sender, RoutedEventArgs e)
    {
        _searchCts?.Cancel();
    }

    private async Task ExecuteSearchAsync()
    {
        var folder = TxtSearchFolder.Text.Trim();
        var query = TxtSearchQuery.Text.Trim();
        var rawExt = TxtSearchExt.Text.Trim();
        var caseSensitive = ChkSearchCaseSensitive.IsChecked == true;

        if (!Directory.Exists(folder))
        {
            TxtSearchStatus.Text = "Hata: Geçerli bir arama klasörü seçin.";
            return;
        }

        if (string.IsNullOrWhiteSpace(query))
        {
            TxtSearchStatus.Text = "Lütfen aranacak kelime veya dosya adı girin.";
            return;
        }

        var extensions = rawExt
            .Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(x => x.TrimStart('.'))
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        _searchCts?.Cancel();
        _searchCts = new CancellationTokenSource();
        var ct = _searchCts.Token;

        _searchResults.Clear();
        BtnRunSearch.IsEnabled = false;
        BtnStopSearch.IsEnabled = true;

        var isFd = RbModeFd.IsChecked == true;
        TxtSearchStatus.Text = isFd
            ? $"fd ile '{query}' aranıyor..."
            : $"ripgrep (rg) ile '{query}' içeriği taranıyor...";
        TxtSearchStatsBadge.Text = "Taranıyor...";

        var sw = Stopwatch.StartNew();
        var buffer = new List<SearchResultItem>(256);

        try
        {
            if (isFd)
            {
                var args = new List<string>
                {
                    "--color=never",
                    "--max-results", "300",
                    caseSensitive ? "--case-sensitive" : "--ignore-case"
                };

                foreach (var ext in extensions)
                {
                    args.Add("-e");
                    args.Add(ext);
                }

                args.Add(query);
                args.Add(folder);

                await _rustService.RunStreamingAsync(
                    "fd",
                    args,
                    line =>
                    {
                        if (string.IsNullOrWhiteSpace(line))
                            return;

                        var fullPath = Path.IsPathRooted(line) ? line : Path.Combine(folder, line);
                        var isDir = Directory.Exists(fullPath);
                        lock (buffer)
                        {
                            buffer.Add(new SearchResultItem
                            {
                                FileName = Path.GetFileName(fullPath.TrimEnd('\\')),
                                FullPath = fullPath,
                                DirectoryPath = isDir ? fullPath : (Path.GetDirectoryName(fullPath) ?? folder),
                                DetailText = isDir ? "[Klasör]" : Path.GetExtension(fullPath)
                            });
                        }
                    },
                    workingDirectory: folder,
                    maxLines: 300,
                    cancellationToken: ct);
            }
            else
            {
                var args = new List<string>
                {
                    "--color=never",
                    "--no-heading",
                    "--line-number",
                    caseSensitive ? "--case-sensitive" : "--smart-case",
                    "--max-count", "5"
                };

                foreach (var ext in extensions)
                {
                    args.Add("-g");
                    args.Add($"*.{ext}");
                }

                args.Add(query);
                args.Add(folder);

                await _rustService.RunStreamingAsync(
                    "rg",
                    args,
                    line =>
                    {
                        if (string.IsNullOrWhiteSpace(line))
                            return;

                        var searchStart = line.Length > 2 && line[1] == ':' ? 2 : 0;
                        var firstColon = line.IndexOf(':', searchStart);
                        if (firstColon <= 0)
                            return;

                        var secondColon = line.IndexOf(':', firstColon + 1);
                        if (secondColon <= firstColon)
                            return;

                        var filePath = line[..firstColon];
                        var lineNumStr = line[(firstColon + 1)..secondColon];
                        var preview = line[(secondColon + 1)..].Trim();
                        int.TryParse(lineNumStr, out var lineNum);

                        lock (buffer)
                        {
                            buffer.Add(new SearchResultItem
                            {
                                FileName = Path.GetFileName(filePath),
                                FullPath = filePath,
                                DirectoryPath = Path.GetDirectoryName(filePath) ?? folder,
                                LineNumber = lineNum > 0 ? lineNum : null,
                                DetailText = $"Satır {lineNum}: {preview}"
                            });
                        }
                    },
                    workingDirectory: folder,
                    maxLines: 300,
                    cancellationToken: ct);
            }

            sw.Stop();
            foreach (var item in buffer)
            {
                _searchResults.Add(item);
            }

            TxtSearchStatsBadge.Text = $"{_searchResults.Count} sonuç • {sw.ElapsedMilliseconds} ms";
            TxtSearchStatus.Text = ct.IsCancellationRequested
                ? "Arama durduruldu"
                : "Tamamlandı • Çift tık: Zed'de aç • Önizle: bat";
        }
        catch (Exception ex)
        {
            TxtSearchStatus.Text = $"Arama hatası: {ex.Message}";
            TxtSearchStatsBadge.Text = "Hata";
        }
        finally
        {
            BtnRunSearch.IsEnabled = true;
            BtnStopSearch.IsEnabled = false;
        }
    }

    private void GridSearchResults_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        OpenSelectedSearchItemInZed();
    }

    private void BtnSearchOpenZed_Click(object sender, RoutedEventArgs e)
    {
        OpenSelectedSearchItemInZed();
    }

    private void OpenSelectedSearchItemInZed()
    {
        if (GridSearchResults.SelectedItem is not SearchResultItem item)
            return;

        try
        {
            _rustService.OpenInZed(item.FullPath, item.LineNumber);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Zed başlatılamadı: {ex.Message}", "Hata", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void BtnSearchOpenExplorer_Click(object sender, RoutedEventArgs e)
    {
        if (GridSearchResults.SelectedItem is SearchResultItem item)
        {
            _rustService.OpenInExplorer(item.FullPath);
        }
    }

    private void BtnSearchCopyPath_Click(object sender, RoutedEventArgs e)
    {
        if (GridSearchResults.SelectedItem is SearchResultItem item)
        {
            Clipboard.SetText(item.FullPath);
            TxtSearchStatus.Text = $"Yol panoya kopyalandı: {item.FullPath}";
        }
    }

    private async void BtnSearchPreviewBat_Click(object sender, RoutedEventArgs e)
    {
        if (GridSearchResults.SelectedItem is not SearchResultItem item)
        {
            TxtSearchStatus.Text = "Önizlemek için önce listeden bir dosya seçin.";
            return;
        }

        if (!File.Exists(item.FullPath))
        {
            TxtSearchStatus.Text = "Seçilen öğe bir dosya değil veya bulunamadı.";
            return;
        }

        BorderSearchPreview.Visibility = Visibility.Visible;
        TxtSearchPreviewTitle.Text = $"ÖNİZLEME (bat) — {item.FileName}";
        TxtSearchPreview.Text = "bat ile yükleniyor...";

        try
        {
            var startLine = item.LineNumber.HasValue ? Math.Max(1, item.LineNumber.Value - 15) : 1;
            var endLine = startLine + 119;

            var args = new[]
            {
                "--color=never",
                "--style=numbers,header",
                "--paging=never",
                "--line-range", $"{startLine}:{endLine}",
                item.FullPath
            };

            var (exitCode, stdout, stderr) = await _rustService.RunCaptureAsync("bat", args);
            if (exitCode == 0 && !string.IsNullOrWhiteSpace(stdout))
            {
                TxtSearchPreview.Text = stdout.TrimEnd();
            }
            else if (!string.IsNullOrWhiteSpace(stderr))
            {
                TxtSearchPreview.Text = stderr.TrimEnd();
            }
            else
            {
                TxtSearchPreview.Text = "(dosya boş veya ikili formatta)";
            }
        }
        catch (Exception ex)
        {
            TxtSearchPreview.Text = $"bat önizleme hatası: {ex.Message}";
        }
    }

    private void BtnCloseSearchPreview_Click(object sender, RoutedEventArgs e)
    {
        BorderSearchPreview.Visibility = Visibility.Collapsed;
    }

    // ==================== TAB 2: DİSK ANALİZİ (dust) ====================

    private void BtnPickDiskFolder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Analiz Edilecek Klasörü Seçin",
            InitialDirectory = Directory.Exists(TxtDiskPath.Text)
                ? TxtDiskPath.Text
                : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
        };
        if (dialog.ShowDialog(this) == true)
        {
            TxtDiskPath.Text = dialog.FolderName;
        }
    }

    private async void BtnDiskQuickC_Click(object sender, RoutedEventArgs e)
    {
        TxtDiskPath.Text = @"C:\";
        await RunDiskAnalysisAsync();
    }

    private async void BtnDiskQuickUser_Click(object sender, RoutedEventArgs e)
    {
        TxtDiskPath.Text = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        await RunDiskAnalysisAsync();
    }

    private async void BtnDiskQuickAppData_Click(object sender, RoutedEventArgs e)
    {
        TxtDiskPath.Text = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        await RunDiskAnalysisAsync();
    }

    private async void BtnDiskQuickDesktop_Click(object sender, RoutedEventArgs e)
    {
        TxtDiskPath.Text = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        await RunDiskAnalysisAsync();
    }

    private async void BtnDiskQuickDownloads_Click(object sender, RoutedEventArgs e)
    {
        TxtDiskPath.Text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        await RunDiskAnalysisAsync();
    }

    private async void BtnRunDisk_Click(object sender, RoutedEventArgs e)
    {
        await RunDiskAnalysisAsync();
    }

    private async Task RunDiskAnalysisAsync()
    {
        var target = TxtDiskPath.Text.Trim();
        if (!Directory.Exists(target))
        {
            TxtDiskStatus.Text = "Hata: Geçerli bir klasör veya sürücü yolu girin.";
            return;
        }

        var depth = (CmbDiskDepth.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "3";

        _diskCts?.Cancel();
        _diskCts = new CancellationTokenSource();
        var ct = _diskCts.Token;

        _diskResults.Clear();
        BtnRunDisk.IsEnabled = false;
        TxtDiskStatus.Text = $"dust (derinlik {depth}) ile '{target}' taranıyor...";
        TxtDiskTotalSize.Text = "Taranıyor...";

        var sw = Stopwatch.StartNew();

        try
        {
            var args = new[]
            {
                "-n", "30",
                "-d", depth,
                "-p",
                "-r",
                "-P",
                "--no-colors",
                "--no-percent-bars",
                "-w", "300",
                target
            };

            var (_, stdout, stderr) = await _rustService.RunCaptureAsync("dust", args, cancellationToken: ct);
            sw.Stop();

            var parsed = ParseDustOutput(stdout);
            foreach (var item in parsed)
            {
                _diskResults.Add(item);
            }

            if (_diskResults.Count > 0)
            {
                var topItem = _diskResults.OrderByDescending(x => x.SizeBytes).First();
                TxtDiskTotalSize.Text = $"Toplam Taranan: {topItem.SizeText}";
                TxtDiskStatus.Text = $"Analiz tamamlandı • {_diskResults.Count} öğe • Derinlik {depth} ({sw.ElapsedMilliseconds} ms)";
            }
            else if (!string.IsNullOrWhiteSpace(stderr))
            {
                TxtDiskTotalSize.Text = "Toplam Taranan: --";
                TxtDiskStatus.Text = $"dust uyarısı: {stderr.Trim()}";
            }
            else
            {
                TxtDiskTotalSize.Text = "Toplam Taranan: 0 B";
                TxtDiskStatus.Text = $"Sonuç bulunamadı ({sw.ElapsedMilliseconds} ms)";
            }
        }
        catch (Exception ex)
        {
            TxtDiskTotalSize.Text = "Toplam Taranan: --";
            TxtDiskStatus.Text = $"Disk analizi hatası: {ex.Message}";
        }
        finally
        {
            BtnRunDisk.IsEnabled = true;
        }
    }

    private List<DiskUsageItem> ParseDustOutput(string output)
    {
        var items = new List<DiskUsageItem>();
        var lines = output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);

        foreach (var rawLine in lines)
        {
            var match = DustLineRegex.Match(rawLine);
            if (!match.Success)
                continue;

            var numStr = match.Groups["size"].Value.Replace(',', '.');
            var unit = match.Groups["unit"].Value.Trim();
            var rawPath = match.Groups["path"].Value.Trim();

            if (!double.TryParse(numStr, NumberStyles.Float, CultureInfo.InvariantCulture, out var val))
                continue;

            var bytes = ConvertToBytes(val, unit);
            var cleanPath = rawPath.Replace(@"\\", @"\");

            items.Add(new DiskUsageItem
            {
                SizeText = $"{match.Groups["size"].Value}{unit}",
                SizeBytes = bytes,
                DisplayPath = cleanPath,
                FullPath = cleanPath
            });
        }

        if (items.Count == 0)
            return items;

        var maxBytes = Math.Max(1d, items.Max(x => x.SizeBytes));
        var redBrush = (Brush)FindResource("AccentRedBrush");
        var peachBrush = (Brush)FindResource("AccentPeachBrush");
        var blueBrush = (Brush)FindResource("AccentBlueBrush");

        foreach (var item in items)
        {
            var ratio = Math.Clamp(item.SizeBytes / maxBytes, 0.0, 1.0);
            item.Percent = ratio * 100.0;
            item.BarWidth = Math.Max(6, ratio * 158.0);
            // Color-coded proportional bars: red >30%, peach 10–30%, blue <10%
            item.BarBrush = ratio switch
            {
                > 0.30 => redBrush,
                >= 0.10 => peachBrush,
                _ => blueBrush
            };
        }

        return items;
    }

    private static double ConvertToBytes(double value, string unit)
    {
        return unit.ToUpperInvariant() switch
        {
            "T" or "TI" or "TB" or "TIB" => value * 1024d * 1024d * 1024d * 1024d,
            "G" or "GI" or "GB" or "GIB" => value * 1024d * 1024d * 1024d,
            "M" or "MI" or "MB" or "MIB" => value * 1024d * 1024d,
            "K" or "KI" or "KB" or "KIB" => value * 1024d,
            _ => value
        };
    }

    private void BtnDiskOpenItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string path })
        {
            _rustService.OpenInExplorer(path);
        }
    }

    // ==================== TAB 3: SİSTEM MONİTÖRÜ (PRO v3) ====================

    private async Task RefreshSystemMonitorAsync(bool force = false)
    {
        if (_monitorUpdating || (_monitorPaused && !force))
            return;

        _monitorUpdating = true;
        try
        {
            _monitorCts?.Cancel();
            _monitorCts = new CancellationTokenSource();
            MonitorSnapshot snapshot = await _monitorService.CollectAsync(_monitorCts.Token);
            _latestSnapshot = snapshot;
            _telemetryHistory.Record(snapshot);
            UpdateTrayAndHudTelemetry(snapshot);

            // 1. CPU Card
            TxtCpuPercent.Text = $"{snapshot.CpuPercent:0.0}%";
            TxtCpuCores.Text = $"{snapshot.CpuCores} Çekirdek";
            BarCpu.Value = snapshot.CpuPercent;

            // 2. RAM Card
            TxtRamUsage.Text = $"{snapshot.RamUsedGb:0.0} / {snapshot.RamTotalGb:0.0} GB";
            TxtRamPercent.Text = $"{snapshot.RamPercent:0.0}%";
            BarRam.Value = snapshot.RamPercent;

            // 3. GPU Card (+ Sync to Yerel AI Hub GPU Status Bar)
            var gpu = snapshot.Gpu;
            TxtGpuName.Text = string.IsNullOrWhiteSpace(gpu.Name) ? "GPU Algılanamadı" : gpu.Name;
            TxtGpuName.ToolTip = TxtGpuName.Text;
            TxtAiGpuName.Text = TxtGpuName.Text;

            if (gpu.IsAvailable)
            {
                TxtGpuPercent.Text = $"{gpu.UtilizationPercent:0}%";
                var vramUsedGb = gpu.VramUsedMb / 1024d;
                var vramTotalGb = gpu.VramTotalMb / 1024d;
                var vramPct = vramTotalGb > 0 ? Math.Clamp((vramUsedGb / vramTotalGb) * 100d, 0d, 100d) : 0d;

                TxtGpuVram.Text = vramTotalGb > 0
                    ? $"VRAM: {vramUsedGb:0.0} / {vramTotalGb:0.0} GB"
                    : "VRAM: --";
                var tempText = gpu.TemperatureC > 0 ? $"{gpu.TemperatureC:0} °C" : "-- °C";
                var tempBrush = gpu.TemperatureC >= 78
                    ? (Brush)FindResource("AccentRedBrush")
                    : (Brush)FindResource("AccentPeachBrush");

                TxtGpuTemp.Text = tempText;
                TxtGpuTemp.Foreground = tempBrush;
                BarGpu.Value = gpu.UtilizationPercent;

                // Sync Local AI Hub GPU bar
                TxtAiGpuUtil.Text = $"GPU Yükü: {gpu.UtilizationPercent:0}%";
                TxtAiGpuVram.Text = vramTotalGb > 0 ? $"{vramUsedGb:0.0} / {vramTotalGb:0.0} GB ({vramPct:0}%)" : "-- / -- GB";
                BarAiVram.Value = vramPct;
                TxtAiGpuTemp.Text = tempText;
                TxtAiGpuTemp.Foreground = tempBrush;
            }
            else
            {
                TxtGpuPercent.Text = "N/A";
                TxtGpuVram.Text = "VRAM: --";
                TxtGpuTemp.Text = "-- °C";
                BarGpu.Value = 0;

                TxtAiGpuUtil.Text = "GPU Yükü: N/A";
                TxtAiGpuVram.Text = "-- / -- GB";
                BarAiVram.Value = 0;
                TxtAiGpuTemp.Text = "-- °C";
            }

            // 4. Disk C & Network Speed Card
            TxtDiskUsage.Text = $"{snapshot.DiskFreeGb:0.0} / {snapshot.DiskTotalGb:0.0} GB";
            TxtDiskUsedPct.Text = $"{snapshot.DiskUsedPercent:0.0}% dolu";
            TxtNetworkSpeed.Text = $"↓ {SystemMonitorService.FormatNetworkSpeed(snapshot.NetworkDownKbps)} • ↑ {SystemMonitorService.FormatNetworkSpeed(snapshot.NetworkUpKbps)}";
            BarDisk.Value = snapshot.DiskUsedPercent;

            // Live Sparklines
            UpdateMonitorSparklines();

            // Process Table
            _latestProcesses = snapshot.Processes;
            ApplyProcessSortAndFilter();

            // Auto-Clean RAM check (cooldown >= 60s)
            if (!force &&
                _appSettings.AutoCleanRamEnabled &&
                !_ramCleaning &&
                snapshot.RamPercent >= _appSettings.AutoCleanRamThresholdPercent &&
                (DateTime.UtcNow - _lastAutoRamCleanUtc).TotalSeconds >= 60)
            {
                _lastAutoRamCleanUtc = DateTime.UtcNow;
                _ = RunAutoRamCleanAsync();
            }

            // v7.0 Pillar 6: Mini-HUD Smart Fullscreen Auto-Hide
            HandleMiniHudFullscreenAutoHide();

            // v7.0 Pillar 2: Auto-Trigger Work Mode
            if (!force && !_workModeRunning && _appSettings.AutoTrigger.Enabled)
            {
                var isOnBattery = Forms.SystemInformation.PowerStatus.PowerLineStatus == Forms.PowerLineStatus.Offline;
                var procNames = snapshot.Processes.Select(p => p.Name);
                var triggeredMode = _autoTriggerService.EvaluateTrigger(_appSettings.AutoTrigger, procNames, isOnBattery);
                if (triggeredMode.HasValue)
                {
                    TxtAutoTriggerStatus.Text = $"[{DateTime.Now:HH:mm:ss}] Otomatik tetiklendi: {triggeredMode.Value}";
                    _ = ApplyWorkModeFromUiAsync(triggeredMode.Value, showTrayBalloon: true);
                }
            }

            // v7.0 Pillar 6: Periodic Custom Live Widgets refresh (every 15s while Monitor tab is visible)
            if (PanelMonitor.Visibility == Visibility.Visible &&
                _customWidgets.Count > 0 &&
                !_customWidgetsRefreshing &&
                (DateTime.UtcNow - _lastCustomWidgetRefreshUtc).TotalSeconds >= 15)
            {
                _ = RefreshCustomWidgetsAsync();
            }
        }
        catch (OperationCanceledException)
        {
            // Expected on shutdown or overlap
        }
        catch
        {
            // Keep UI responsive on transient telemetry errors
        }
        finally
        {
            _monitorUpdating = false;
        }
    }

    private void SortPill_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || sender is not RadioButton { Tag: string tag })
            return;

        _currentSortField = tag switch
        {
            "Cpu" => ProcessSortField.Cpu,
            "Ram" => ProcessSortField.Ram,
            "Gpu" => ProcessSortField.Gpu,
            "Name" => ProcessSortField.Name,
            "Pid" => ProcessSortField.Pid,
            _ => ProcessSortField.Cpu
        };

        ApplyProcessSortAndFilter();
    }

    private void BtnSortDirection_Click(object sender, RoutedEventArgs e)
    {
        _sortDescending = !_sortDescending;
        BtnSortDirection.Content = _sortDescending ? "Azalan ↓" : "Artan ↑";
        ApplyProcessSortAndFilter();
    }

    private void UpdateMonitorSparklines()
    {
        if (CanvasSparkCpu is null)
            return;

        static (double W, double H) Measure(Canvas canvas) =>
            (canvas.ActualWidth > 10 ? canvas.ActualWidth : 180d,
             canvas.ActualHeight > 6 ? canvas.ActualHeight : 28d);

        var (wCpu, hCpu) = Measure(CanvasSparkCpu);
        SparkCpu.Points = TelemetryHistoryService.GetNormalizedPoints(_telemetryHistory.CpuHistory, wCpu, hCpu, 100.0);

        var (wRam, hRam) = Measure(CanvasSparkRam);
        SparkRam.Points = TelemetryHistoryService.GetNormalizedPoints(_telemetryHistory.RamHistory, wRam, hRam, 100.0);

        var (wGpu, hGpu) = Measure(CanvasSparkGpu);
        SparkGpu.Points = TelemetryHistoryService.GetNormalizedPoints(_telemetryHistory.GpuHistory, wGpu, hGpu, 100.0);

        var (wTemp, hTemp) = Measure(CanvasSparkDiskTemp);
        SparkDiskTemp.Points = TelemetryHistoryService.GetNormalizedPoints(_telemetryHistory.GpuTempHistory, wTemp, hTemp, 100.0);
    }

    private void MonitorCards_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateMonitorSparklines();
    }

    private static int NormalizeRefreshInterval(int intervalMs)
    {
        return intervalMs switch
        {
            <= 1500 => 1000,
            >= 3500 => 5000,
            _ => 2000
        };
    }

    private void ApplyRefreshIntervalToCombo(int intervalMs)
    {
        _applyingSettings = true;
        try
        {
            CmbRefreshInterval.SelectedIndex = intervalMs switch
            {
                1000 => 0,
                5000 => 2,
                _ => 1
            };
        }
        finally
        {
            _applyingSettings = false;
        }
    }

    private void UpdateMonitorSubtitle()
    {
        if (TxtMonitorSubtitle is null)
            return;

        if (_monitorPaused)
        {
            TxtMonitorSubtitle.Text = "Otomatik yenileme duraklatıldı • Devam etmek için 'Devam Et' butonuna tıklayın";
            return;
        }

        var sec = Math.Max(1, _appSettings.RefreshIntervalMs / 1000);
        TxtMonitorSubtitle.Text = $"{sec} saniyede bir otomatik yenilenir • Canlı CPU, RAM, GPU, Sıcaklık sparkline ve süreç telemetrisi";
    }

    private void CmbRefreshInterval_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_applyingSettings || !IsLoaded || _monitorTimer is null)
            return;

        if (CmbRefreshInterval.SelectedItem is ComboBoxItem { Tag: string tagStr } &&
            int.TryParse(tagStr, out var intervalMs))
        {
            intervalMs = NormalizeRefreshInterval(intervalMs);
            _appSettings.RefreshIntervalMs = intervalMs;
            _monitorTimer.Interval = TimeSpan.FromMilliseconds(intervalMs);
            _settingsService.Save(_appSettings);
            UpdateMonitorSubtitle();
        }
    }

    private async void BtnToggleRefresh_Click(object sender, RoutedEventArgs e)
    {
        _monitorPaused = !_monitorPaused;
        if (_monitorPaused)
        {
            _monitorTimer.Stop();
            BtnToggleRefresh.Content = "▶ Devam Et";
            UpdateMonitorSubtitle();
        }
        else
        {
            BtnToggleRefresh.Content = "⏸ Duraklat";
            UpdateMonitorSubtitle();
            _monitorTimer.Start();
            await RefreshSystemMonitorAsync();
        }
    }

    private void TxtProcFilter_TextChanged(object sender, TextChangedEventArgs e)
    {
        ApplyProcessSortAndFilter();
    }

    private void ApplyProcessSortAndFilter()
    {
        var filter = TxtProcFilter.Text.Trim();
        var selectedPid = (GridProcesses.SelectedItem as ProcessRowViewModel)?.Pid;

        IEnumerable<ProcessMetric> view = _latestProcesses;
        if (!string.IsNullOrWhiteSpace(filter))
        {
            view = view.Where(p =>
                p.Name.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
                p.Pid.ToString().Contains(filter, StringComparison.OrdinalIgnoreCase));
        }

        var sorted = SystemMonitorService.SortProcesses(view, _currentSortField, _sortDescending);
        var totalFiltered = sorted.Count;
        var rows = sorted
            .Take(100)
            .Select(m => new ProcessRowViewModel { Metric = m })
            .ToList();

        GridProcesses.ItemsSource = rows;
        TxtProcessCount.Text = string.IsNullOrWhiteSpace(filter)
            ? $"Toplam {_latestProcesses.Count} süreç (ilk {rows.Count})"
            : $"{totalFiltered} eşleşme / {_latestProcesses.Count} süreç";

        if (selectedPid.HasValue)
        {
            var match = rows.FirstOrDefault(p => p.Pid == selectedPid.Value);
            if (match is not null)
                GridProcesses.SelectedItem = match;
        }
    }

    private void BtnOpenProcessFolder_Click(object sender, RoutedEventArgs e)
    {
        if (GridProcesses.SelectedItem is not ProcessRowViewModel proc)
        {
            MessageBox.Show("Klasörünü açmak istediğiniz süreci listeden seçin.", "Bilgi", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (string.IsNullOrWhiteSpace(proc.ExecutablePath) || !File.Exists(proc.ExecutablePath))
        {
            TxtMonitorSubtitle.Text = $"'{proc.Name}' (PID: {proc.Pid}) korumalı bir sistem süreci olduğu için dosya yoluna erişilemedi.";
            return;
        }

        _rustService.OpenInExplorer(proc.ExecutablePath);
        TxtMonitorSubtitle.Text = $"Explorer'da açıldı: {proc.ExecutablePath}";
    }

    private void BtnSetProcessPriority_Click(object sender, RoutedEventArgs e)
    {
        if (GridProcesses.SelectedItem is not ProcessRowViewModel proc)
        {
            MessageBox.Show("Lütfen önceliğini değiştirmek istediğiniz süreci listeden seçin.", "Bilgi", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var tag = (CmbProcessPriority.SelectedItem as ComboBoxItem)?.Tag as string;
        var priority = tag switch
        {
            "BelowNormal" => ProcessPriorityClass.BelowNormal,
            "High" => ProcessPriorityClass.High,
            _ => ProcessPriorityClass.Normal
        };

        var (ok, msg) = AutomationService.SetProcessPriority(proc.Pid, priority);
        TxtMonitorSubtitle.Text = msg;
        if (!ok)
        {
            if (!ElevationService.IsAdministrator() && IsAccessDeniedMessage(msg))
            {
                PromptAndRelaunchElevated($"'{proc.Name}' CPU Önceliği Uygula", GetActiveTabIndex());
                return;
            }

            MessageBox.Show(msg, "Öncelik Değiştirilemedi", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async void BtnKillProcess_Click(object sender, RoutedEventArgs e)
    {
        if (GridProcesses.SelectedItem is not ProcessRowViewModel proc)
        {
            MessageBox.Show("Lütfen sonlandırmak istediğiniz süreci listeden seçin.", "Bilgi", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var confirm = MessageBox.Show(
            $"'{proc.Name}' (PID: {proc.Pid}) sürecini sonlandırmak istediğinize emin misiniz?",
            "Görevi Sonlandır",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (confirm != MessageBoxResult.Yes)
            return;

        var (ok, msg) = SystemMonitorService.TerminateProcess(proc.Pid);
        TxtMonitorSubtitle.Text = msg;
        if (ok)
        {
            await RefreshSystemMonitorAsync();
        }
        else
        {
            if (!ElevationService.IsAdministrator() && IsAccessDeniedMessage(msg))
            {
                PromptAndRelaunchElevated($"'{proc.Name}' Görevini Sonlandır", GetActiveTabIndex());
                return;
            }

            MessageBox.Show(msg, "Hata", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    // ==================== RAM CLEANER (MEM REDUCT MOTORU) ====================

    private void InitializeRamCleanerControls()
    {
        var isElevated = _memoryCleaner.IsCurrentProcessElevated();
        TxtRamCleanerModeBadge.Text = isElevated ? "Yönetici Modu (NT API)" : "Standart Mod (Kullanıcı API)";
        TxtRamCleanerModeBadge.Foreground = (Brush)FindResource(isElevated ? "AccentGreenBrush" : "AccentTealBrush");

        _memReductPath = MemoryCleanerService.FindMemReductExecutable();
        BtnOpenMemReduct.IsEnabled = !string.IsNullOrWhiteSpace(_memReductPath);
        BtnOpenMemReduct.ToolTip = BtnOpenMemReduct.IsEnabled
            ? $"Mem Reduct aç: {_memReductPath}"
            : "Mem Reduct kurulu bulunamadı";

        _applyingSettings = true;
        try
        {
            ChkAutoCleanRam.IsChecked = _appSettings.AutoCleanRamEnabled;
            CmbAutoCleanThreshold.SelectedIndex = _appSettings.AutoCleanRamThresholdPercent switch
            {
                <= 75 => 0,
                <= 80 => 1,
                <= 85 => 2,
                _ => 3
            };
        }
        finally
        {
            _applyingSettings = false;
        }
    }

    private RamCleanOptions BuildSelectedRamOptions()
    {
        return new RamCleanOptions
        {
            WorkingSets = ChkRamWorkingSets.IsChecked == true,
            StandbyList = ChkRamStandby.IsChecked == true,
            LowPriorityStandby = ChkRamLowStandby.IsChecked == true,
            ModifiedPageList = ChkRamModified.IsChecked == true
        };
    }

    private async void BtnMonitorCleanRam_Click(object sender, RoutedEventArgs e)
    {
        await ExecuteRamCleanAsync(BuildSelectedRamOptions(), isAuto: false);
    }

    private async void BtnRamQuickClean_Click(object sender, RoutedEventArgs e)
    {
        await ExecuteRamCleanAsync(RamCleanOptions.Quick, isAuto: false);
    }

    private async void BtnRamDeepClean_Click(object sender, RoutedEventArgs e)
    {
        if (!ElevationService.IsAdministrator())
        {
            if (!PromptAndRelaunchElevated("Derin RAM Temizle", GetActiveTabIndex()))
            {
                TxtRamCleanerResult.Text = "Derin RAM temizliği için Yönetici izni gerekir. Hızlı Temizle standart modda çalışabilir.";
            }
            return;
        }

        await ExecuteRamCleanAsync(RamCleanOptions.Deep, isAuto: false);
    }

    private async void BtnRamCustomClean_Click(object sender, RoutedEventArgs e)
    {
        await ExecuteRamCleanAsync(BuildSelectedRamOptions(), isAuto: false);
    }

    private void BtnOpenMemReduct_Click(object sender, RoutedEventArgs e)
    {
        var path = _memReductPath ?? MemoryCleanerService.FindMemReductExecutable();
        _memReductPath = path;

        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            BtnOpenMemReduct.IsEnabled = false;
            TxtRamCleanerResult.Text = "Mem Reduct yürütülebilir dosyası bulunamadı.";
            return;
        }

        try
        {
            _rustService.LaunchDetached(path);
            TxtRamCleanerResult.Text = $"Mem Reduct başlatıldı: {path}";
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Mem Reduct açılamadı: {ex.Message}", "Hata", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void ChkAutoCleanRam_Changed(object sender, RoutedEventArgs e)
    {
        if (_applyingSettings || !IsLoaded)
            return;

        _appSettings.AutoCleanRamEnabled = ChkAutoCleanRam.IsChecked == true;
        _settingsService.Save(_appSettings);
        TxtRamCleanerResult.Text = _appSettings.AutoCleanRamEnabled
            ? $"Otomatik RAM temizleme etkin (Eşik: %{_appSettings.AutoCleanRamThresholdPercent}, min 60 sn aralık)."
            : "Otomatik RAM temizleme devre dışı bırakıldı.";
    }

    private void CmbAutoCleanThreshold_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_applyingSettings || !IsLoaded)
            return;

        if (CmbAutoCleanThreshold.SelectedItem is ComboBoxItem { Tag: string tagStr } &&
            int.TryParse(tagStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out var threshold))
        {
            _appSettings.AutoCleanRamThresholdPercent = threshold;
            _settingsService.Save(_appSettings);
            if (_appSettings.AutoCleanRamEnabled)
            {
                TxtRamCleanerResult.Text = $"Otomatik RAM temizleme eşiği %{threshold} olarak kaydedildi.";
            }
        }
    }

    private async Task RunAutoRamCleanAsync()
    {
        try
        {
            await ExecuteRamCleanAsync(RamCleanOptions.Quick, isAuto: true);
        }
        catch
        {
            // Keep background auto-clean completely silent on transient errors
        }
    }

    private async Task ExecuteRamCleanAsync(RamCleanOptions options, bool isAuto, bool showTrayBalloon = false)
    {
        if (_ramCleaning)
            return;

        _ramCleaning = true;
        SetRamCleanerButtonsEnabled(false);

        if (!isAuto)
        {
            TxtMonitorRamFeedback.Text = "RAM temizleniyor...";
            TxtMonitorRamFeedback.Foreground = (Brush)FindResource("AccentTealBrush");
            TxtMonitorRamFeedback.Visibility = Visibility.Visible;
            TxtRamCleanerResult.Text = "RAM temizleniyor...";
        }

        try
        {
            var result = await _memoryCleaner.CleanAsync(options);
            var timestamp = DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture);

            TxtMonitorRamFeedback.Text = isAuto
                ? $"[Oto-Temizlik {timestamp}] {result.Summary}"
                : result.Summary;
            TxtMonitorRamFeedback.Foreground = (Brush)FindResource(result.Success ? "AccentGreenBrush" : "AccentPeachBrush");
            TxtMonitorRamFeedback.Visibility = Visibility.Visible;

            var stepsText = result.AppliedSteps.Count > 0
                ? $" • {string.Join(", ", result.AppliedSteps)}"
                : string.Empty;

            TxtRamCleanerResult.Text = result.Success
                ? $"{(isAuto ? "[Oto] " : string.Empty)}{timestamp} • {result.BeforeUsedGb:0.0} → {result.AfterUsedGb:0.0} GB (%{result.BeforePercent:0.0} → %{result.AfterPercent:0.0}) | +{result.FreedMb:N0} MB kazanıldı{stepsText}"
                : result.Summary;

            if (!isAuto)
            {
                TxtMaintenanceStatus.Text = result.Summary;
            }

            if (showTrayBalloon && _notifyIcon is not null)
            {
                var balloonText = result.Success
                    ? $"+{result.FreedMb:N0} MB kazanıldı ({result.BeforeUsedGb:0.0} → {result.AfterUsedGb:0.0} GB)"
                    : result.Summary;
                _notifyIcon.ShowBalloonTip(2500, "⚡ Hızlı RAM Temizliği", balloonText, Forms.ToolTipIcon.Info);
            }
        }
        catch (Exception ex)
        {
            if (!isAuto)
            {
                TxtMonitorRamFeedback.Text = $"RAM temizleme hatası: {ex.Message}";
                TxtMonitorRamFeedback.Foreground = (Brush)FindResource("AccentRedBrush");
                TxtMonitorRamFeedback.Visibility = Visibility.Visible;
                TxtRamCleanerResult.Text = $"RAM temizleme hatası: {ex.Message}";
            }
        }
        finally
        {
            _ramCleaning = false;
            SetRamCleanerButtonsEnabled(true);
        }

        await RefreshSystemMonitorAsync(force: true);
    }

    private void SetRamCleanerButtonsEnabled(bool enabled)
    {
        BtnMonitorCleanRam.IsEnabled = enabled;
        BtnRamQuickClean.IsEnabled = enabled;
        BtnRamDeepClean.IsEnabled = enabled;
        BtnRamCustomClean.IsEnabled = enabled;
        _miniHudWindow?.SetRamCleaning(!enabled);
    }

    // ==================== TAB 4: ARŞİV (ouch) ====================

    private void PanelArchive_DragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            e.Effects = DragDropEffects.Copy;
            e.Handled = true;
        }
        else
        {
            e.Effects = DragDropEffects.None;
        }
    }

    private void PanelArchive_Drop(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop))
            return;

        if (e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } droppedPaths)
        {
            var first = droppedPaths[0];
            TxtArchiveSource.Text = first;
            var parent = Path.GetDirectoryName(first.TrimEnd('\\'));
            if (!string.IsNullOrEmpty(parent))
                TxtArchiveOutput.Text = parent;

            AppendArchiveLog($"[SÜRÜKLE-BIRAK] Kaynak seçildi: {first}");
            e.Handled = true;
        }
    }

    private void BtnPickArchiveFile_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Kaynak Dosya veya Arşiv Seçin",
            Filter = "Tüm Dosyalar (*.*)|*.*|Arşivler (*.zip;*.7z;*.tar.zst;*.tar.gz;*.rar)|*.zip;*.7z;*.tar.zst;*.tar.gz;*.rar"
        };
        if (dialog.ShowDialog(this) == true)
        {
            TxtArchiveSource.Text = dialog.FileName;
            var parent = Path.GetDirectoryName(dialog.FileName);
            if (!string.IsNullOrEmpty(parent))
                TxtArchiveOutput.Text = parent;
        }
    }

    private void BtnPickArchiveFolder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Sıkıştırılacak Klasörü Seçin"
        };
        if (dialog.ShowDialog(this) == true)
        {
            TxtArchiveSource.Text = dialog.FolderName;
            var parent = Path.GetDirectoryName(dialog.FolderName);
            if (!string.IsNullOrEmpty(parent))
                TxtArchiveOutput.Text = parent;
        }
    }

    private void BtnPickArchiveOutput_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Çıktı Klasörünü Seçin"
        };
        if (dialog.ShowDialog(this) == true)
        {
            TxtArchiveOutput.Text = dialog.FolderName;
        }
    }

    private void BtnOpenArchiveOutput_Click(object sender, RoutedEventArgs e)
    {
        var outputDir = TxtArchiveOutput.Text.Trim();
        if (string.IsNullOrWhiteSpace(outputDir) || !Directory.Exists(outputDir))
        {
            AppendArchiveLog("[UYARI] Geçerli bir çıktı klasörü bulunamadı.");
            return;
        }

        _rustService.OpenInExplorer(outputDir);
    }

    private async void BtnOuchDecompress_Click(object sender, RoutedEventArgs e)
    {
        var source = TxtArchiveSource.Text.Trim();
        var outputDir = TxtArchiveOutput.Text.Trim();

        if (!File.Exists(source))
        {
            AppendArchiveLog("[HATA] Arşiv açmak için geçerli bir arşiv dosyası seçmelisiniz.");
            return;
        }

        if (string.IsNullOrWhiteSpace(outputDir))
            outputDir = Path.GetDirectoryName(source) ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        Directory.CreateDirectory(outputDir);

        SetArchiveButtonsEnabled(false);
        AppendArchiveLog($"> ouch d -y -A -d \"{outputDir}\" \"{source}\"");

        try
        {
            var exitCode = await _rustService.RunStreamingAsync(
                "ouch",
                ["d", "-y", "-A", "-d", outputDir, source],
                line => Dispatcher.Invoke(() => AppendArchiveLog(line)),
                err => Dispatcher.Invoke(() => AppendArchiveLog(err)));

            AppendArchiveLog(exitCode == 0
                ? $"[BAŞARILI] Arşiv başarıyla açıldı: {outputDir}"
                : $"[HATA] ouch çıkış kodu: {exitCode}");
        }
        catch (Exception ex)
        {
            AppendArchiveLog($"[HATA] {ex.Message}");
        }
        finally
        {
            SetArchiveButtonsEnabled(true);
        }
    }

    private async void BtnOuchCompress_Click(object sender, RoutedEventArgs e)
    {
        var source = TxtArchiveSource.Text.Trim();
        var outputDir = TxtArchiveOutput.Text.Trim();
        var format = (CmbArchiveFormat.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? ".zip";

        if (!File.Exists(source) && !Directory.Exists(source))
        {
            AppendArchiveLog("[HATA] Sıkıştırmak için geçerli bir kaynak dosya veya klasör seçin.");
            return;
        }

        if (string.IsNullOrWhiteSpace(outputDir))
            outputDir = Path.GetDirectoryName(source) ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        Directory.CreateDirectory(outputDir);

        var baseName = Path.GetFileName(source.TrimEnd('\\'));
        if (string.IsNullOrWhiteSpace(baseName))
            baseName = "arsiv";

        var outputArchive = Path.Combine(outputDir, baseName + format);

        SetArchiveButtonsEnabled(false);
        AppendArchiveLog($"> ouch c -y -A \"{source}\" \"{outputArchive}\"");

        try
        {
            var exitCode = await _rustService.RunStreamingAsync(
                "ouch",
                ["c", "-y", "-A", source, outputArchive],
                line => Dispatcher.Invoke(() => AppendArchiveLog(line)),
                err => Dispatcher.Invoke(() => AppendArchiveLog(err)));

            AppendArchiveLog(exitCode == 0
                ? $"[BAŞARILI] Arşiv oluşturuldu: {outputArchive}"
                : $"[HATA] ouch çıkış kodu: {exitCode}");
        }
        catch (Exception ex)
        {
            AppendArchiveLog($"[HATA] {ex.Message}");
        }
        finally
        {
            SetArchiveButtonsEnabled(true);
        }
    }

    private async void BtnOuchList_Click(object sender, RoutedEventArgs e)
    {
        var source = TxtArchiveSource.Text.Trim();
        if (!File.Exists(source))
        {
            AppendArchiveLog("[HATA] İçeriği listelemek için geçerli bir arşiv dosyası seçin.");
            return;
        }

        SetArchiveButtonsEnabled(false);
        AppendArchiveLog($"> ouch list \"{source}\"");

        try
        {
            var exitCode = await _rustService.RunStreamingAsync(
                "ouch",
                ["list", source],
                line => Dispatcher.Invoke(() => AppendArchiveLog(line)),
                err => Dispatcher.Invoke(() => AppendArchiveLog(err)));

            AppendArchiveLog(exitCode == 0
                ? "[BAŞARILI] Arşiv içeriği listelendi."
                : $"[HATA] ouch list çıkış kodu: {exitCode}");
        }
        catch (Exception ex)
        {
            AppendArchiveLog($"[HATA] {ex.Message}");
        }
        finally
        {
            SetArchiveButtonsEnabled(true);
        }
    }

    private void BtnClearArchiveLog_Click(object sender, RoutedEventArgs e)
    {
        TxtArchiveLog.Clear();
    }

    private void SetArchiveButtonsEnabled(bool enabled)
    {
        BtnOuchCompress.IsEnabled = enabled;
        BtnOuchDecompress.IsEnabled = enabled;
        BtnOuchList.IsEnabled = enabled;
    }

    private void AppendArchiveLog(string text)
    {
        if (string.IsNullOrEmpty(text))
            return;

        if (!string.IsNullOrEmpty(TxtArchiveLog.Text))
            TxtArchiveLog.AppendText(Environment.NewLine);

        TxtArchiveLog.AppendText($"[{DateTime.Now:HH:mm:ss}] {text}");
        TxtArchiveLog.ScrollToEnd();
    }

    // ==================== TAB 5: AĞ & API (gping + xh) ====================

    private void BtnPingPreset_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string host })
        {
            TxtPingHost.Text = host;
            LaunchGping();
        }
    }

    private void TxtPingHost_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            LaunchGping();
        }
    }

    private void BtnRunGping_Click(object sender, RoutedEventArgs e)
    {
        LaunchGping();
    }

    private void LaunchGping()
    {
        var host = TxtPingHost.Text.Trim();
        if (string.IsNullOrWhiteSpace(host))
        {
            TxtHttpStatus.Text = "Hata: Geçerli bir ping hedefi girin.";
            return;
        }

        try
        {
            var targets = host.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            _rustService.LaunchInAlacritty("gping", targets);
            TxtHttpStatus.Text = $"gping başlatıldı: {host}";
        }
        catch (Exception ex)
        {
            MessageBox.Show($"gping başlatılamadı: {ex.Message}", "Hata", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void BtnRunTrippy_Click(object sender, RoutedEventArgs e)
    {
        var raw = TxtPingHost.Text.Trim();
        var host = raw.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
        if (string.IsNullOrWhiteSpace(host))
        {
            TxtHttpStatus.Text = "Hata: Geçerli bir hedef host girin.";
            return;
        }

        try
        {
            _rustService.LaunchInAlacritty("trip", host);
            TxtHttpStatus.Text = $"trippy (trip) başlatıldı: {host}";
        }
        catch (Exception ex)
        {
            MessageBox.Show($"trippy (trip) başlatılamadı: {ex.Message}", "Hata", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void BtnPickMiniserveFolder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "LAN Üzerinden Paylaşılacak Klasörü Seçin",
            InitialDirectory = Directory.Exists(TxtMiniserveFolder.Text)
                ? TxtMiniserveFolder.Text
                : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
        };
        if (dialog.ShowDialog(this) == true)
        {
            TxtMiniserveFolder.Text = dialog.FolderName;
        }
    }

    private void BtnStartMiniserve_Click(object sender, RoutedEventArgs e)
    {
        var folder = TxtMiniserveFolder.Text.Trim();
        var portText = TxtMiniservePort.Text.Trim();

        if (!Directory.Exists(folder))
        {
            MessageBox.Show("Lütfen paylaşılacak geçerli bir klasör seçin.", "Uyarı", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (!int.TryParse(portText, out var port) || port is < 1 or > 65535)
        {
            MessageBox.Show("Geçerli bir port numarası girin (1 - 65535).", "Uyarı", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            _rustService.LaunchInAlacritty("miniserve", "-q", "-p", port.ToString(CultureInfo.InvariantCulture), folder);
            TxtHttpStatus.Text = $"miniserve başlatıldı: http://localhost:{port} ({Path.GetFileName(folder)})";
        }
        catch (Exception ex)
        {
            MessageBox.Show($"miniserve başlatılamadı: {ex.Message}", "Hata", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void BtnHttpPreset_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string url })
        {
            CmbHttpMethod.SelectedIndex = 0; // GET
            TxtHttpUrl.Text = url;
            await ExecuteHttpRequestAsync();
        }
    }

    private async void TxtHttpUrl_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            await ExecuteHttpRequestAsync();
        }
    }

    private async void BtnSendHttp_Click(object sender, RoutedEventArgs e)
    {
        await ExecuteHttpRequestAsync();
    }

    private void BtnClearHttpOutput_Click(object sender, RoutedEventArgs e)
    {
        TxtHttpOutput.Clear();
        SetHttpStatusBadge("HAZIR", isSuccess: null);
        TxtHttpStatus.Text = "0 ms";
    }

    private void BtnCopyHttpOutput_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrEmpty(TxtHttpOutput.Text))
        {
            Clipboard.SetText(TxtHttpOutput.Text);
            TxtHttpStatus.Text = "Yanıt panoya kopyalandı";
        }
    }

    private void SetHttpStatusBadge(string text, bool? isSuccess)
    {
        TxtHttpStatusBadge.Text = text;
        if (isSuccess == true)
        {
            BorderHttpStatusBadge.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#1F3A2B"));
            TxtHttpStatusBadge.Foreground = (Brush)FindResource("AccentGreenBrush");
        }
        else if (isSuccess == false)
        {
            BorderHttpStatusBadge.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#3D2634"));
            TxtHttpStatusBadge.Foreground = (Brush)FindResource("AccentRedBrush");
        }
        else
        {
            BorderHttpStatusBadge.Background = (Brush)FindResource("Surface0Brush");
            TxtHttpStatusBadge.Foreground = (Brush)FindResource("TextSubtextBrush");
        }
    }

    private async Task ExecuteHttpRequestAsync()
    {
        var url = TxtHttpUrl.Text.Trim();
        var method = (CmbHttpMethod.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "GET";
        var body = TxtHttpBody.Text.Trim();
        var rawHeaders = TxtHttpHeaders.Text;

        if (string.IsNullOrWhiteSpace(url))
        {
            SetHttpStatusBadge("HATA", isSuccess: false);
            TxtHttpStatus.Text = "Geçerli bir URL girin.";
            return;
        }

        BtnSendHttp.IsEnabled = false;
        SetHttpStatusBadge("GÖNDERİLİYOR...", isSuccess: null);
        TxtHttpStatus.Text = $"{method} isteği...";
        TxtHttpOutput.Text = $"> xh {method} {url}{Environment.NewLine}İstek gönderiliyor...";

        var sw = Stopwatch.StartNew();
        try
        {
            var args = new List<string>
            {
                "--print=hb",
                "--pretty=format",
                "--timeout=20",
                method,
                url
            };

            // Custom HTTP headers (Key: Value per line)
            var hasContentType = false;
            if (!string.IsNullOrWhiteSpace(rawHeaders))
            {
                foreach (var line in rawHeaders.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
                {
                    var colonIdx = line.IndexOf(':');
                    if (colonIdx <= 0)
                        continue;

                    var key = line[..colonIdx].Trim();
                    var val = line[(colonIdx + 1)..].Trim();
                    if (string.IsNullOrWhiteSpace(key))
                        continue;

                    if (key.Equals("Content-Type", StringComparison.OrdinalIgnoreCase))
                        hasContentType = true;

                    args.Add($"{key}:{val}");
                }
            }

            if (!string.IsNullOrWhiteSpace(body) &&
                (method.Equals("POST", StringComparison.OrdinalIgnoreCase) ||
                 method.Equals("PUT", StringComparison.OrdinalIgnoreCase)))
            {
                args.Add("--raw");
                args.Add(body);
                if (!hasContentType)
                    args.Add("Content-Type:application/json");
            }

            var (exitCode, stdout, stderr) = await _rustService.RunCaptureAsync("xh", args);
            sw.Stop();

            var combined = string.IsNullOrWhiteSpace(stderr)
                ? stdout
                : string.IsNullOrWhiteSpace(stdout)
                    ? stderr
                    : $"{stdout.TrimEnd()}{Environment.NewLine}{Environment.NewLine}[stderr]{Environment.NewLine}{stderr.TrimEnd()}";

            TxtHttpOutput.Text = string.IsNullOrWhiteSpace(combined) ? "(yanıt gövdesi boş)" : combined.TrimEnd();

            // Parse HTTP status code from first line
            var firstLine = stdout.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim() ?? string.Empty;
            var statusMatch = HttpStatusLineRegex.Match(firstLine);
            if (statusMatch.Success && int.TryParse(statusMatch.Groups["code"].Value, out var statusCode))
            {
                var reason = statusMatch.Groups["reason"].Value.Trim();
                var label = string.IsNullOrEmpty(reason) ? $"HTTP {statusCode}" : $"{statusCode} {reason}";
                SetHttpStatusBadge(label, isSuccess: statusCode is >= 200 and < 400);
            }
            else
            {
                SetHttpStatusBadge(exitCode == 0 ? "200 OK" : $"ERR {exitCode}", isSuccess: exitCode == 0);
            }

            TxtHttpStatus.Text = $"{sw.ElapsedMilliseconds} ms";
        }
        catch (Exception ex)
        {
            sw.Stop();
            TxtHttpOutput.Text = $"HTTP istek hatası: {ex.Message}";
            SetHttpStatusBadge("HATA", isSuccess: false);
            TxtHttpStatus.Text = $"{sw.ElapsedMilliseconds} ms";
        }
        finally
        {
            BtnSendHttp.IsEnabled = true;
        }
    }

    // ==================== TAB 6: GELİŞTİRİCİ (Git + tokei + hyperfine + sd + delta) ====================

    private async void BtnRefreshGitRepos_Click(object sender, RoutedEventArgs e)
    {
        await RefreshGitReposAsync();
    }

    private async Task RefreshGitReposAsync(string? preservePath = null)
    {
        if (_gitWorkspaceLoading)
            return;

        _gitWorkspaceLoading = true;
        _gitCts?.Cancel();
        _gitCts = new CancellationTokenSource();
        var ct = _gitCts.Token;

        var selectedPath = preservePath ?? (GridGitRepos.SelectedItem as GitRepoRowViewModel)?.Path;
        BtnRefreshGitRepos.IsEnabled = false;
        TxtGitWorkspaceStatus.Text = "Git depoları taranıyor...";
        TxtGitRepoCountBadge.Text = "Taranıyor...";

        var sw = Stopwatch.StartNew();
        try
        {
            var repos = await _gitWorkspaceService.DiscoverReposAsync(ct: ct);
            sw.Stop();

            if (ct.IsCancellationRequested)
                return;

            var cleanBrush = Application.Current?.TryFindResource("AccentGreenBrush") as Brush ?? Brushes.LightGreen;
            var dirtyBrush = Application.Current?.TryFindResource("AccentPeachBrush") as Brush ?? Brushes.SandyBrown;

            _gitRepos.Clear();
            foreach (var repo in repos)
            {
                _gitRepos.Add(new GitRepoRowViewModel
                {
                    Name = repo.Name,
                    Path = repo.Path,
                    Branch = repo.Branch,
                    ChangedFilesCount = repo.ChangedFilesCount,
                    IsDirty = repo.IsDirty,
                    StatusText = repo.IsDirty ? $"{repo.ChangedFilesCount} değişiklik" : "Temiz",
                    StatusBrush = repo.IsDirty ? dirtyBrush : cleanBrush,
                    LastCommitMessage = string.IsNullOrWhiteSpace(repo.LastCommitMessage) ? "(commit yok)" : repo.LastCommitMessage,
                    LastCommitRelativeTime = string.IsNullOrWhiteSpace(repo.LastCommitRelativeTime) ? "-" : repo.LastCommitRelativeTime,
                    RemoteUrl = repo.RemoteUrl
                });
            }

            TxtGitRepoCountBadge.Text = $"{_gitRepos.Count} depo";
            if (_gitRepos.Count == 0)
            {
                TxtGitWorkspaceStatus.Text = $"Git deposu bulunamadı ({sw.ElapsedMilliseconds} ms)";
            }
            else
            {
                var dirtyCount = _gitRepos.Count(r => r.IsDirty);
                TxtGitWorkspaceStatus.Text = dirtyCount > 0
                    ? $"{_gitRepos.Count} depo bulundu • {dirtyCount} depoda değişiklik var ({sw.ElapsedMilliseconds} ms)"
                    : $"{_gitRepos.Count} depo bulundu • Tümü temiz ({sw.ElapsedMilliseconds} ms)";

                var toSelect = !string.IsNullOrWhiteSpace(selectedPath)
                    ? _gitRepos.FirstOrDefault(r => string.Equals(r.Path, selectedPath, StringComparison.OrdinalIgnoreCase))
                    : null;
                GridGitRepos.SelectedItem = toSelect ?? _gitRepos[0];
            }
        }
        catch (OperationCanceledException)
        {
            // Superseded by newer refresh
        }
        catch (Exception ex)
        {
            TxtGitRepoCountBadge.Text = "Hata";
            TxtGitWorkspaceStatus.Text = $"Depo tarama hatası: {ex.Message}";
        }
        finally
        {
            _gitWorkspaceLoading = false;
            BtnRefreshGitRepos.IsEnabled = true;
        }
    }

    private GitRepoRowViewModel? GetSelectedGitRepo()
    {
        if (GridGitRepos.SelectedItem is GitRepoRowViewModel repo)
            return repo;

        TxtGitWorkspaceStatus.Text = "Lütfen önce listeden bir Git deposu seçin.";
        return null;
    }

    private void GridGitRepos_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (GridGitRepos.SelectedItem is GitRepoRowViewModel repo)
        {
            TxtGitWorkspaceStatus.Text = $"Seçili: {repo.Path}";
            TxtGitUiFolder.Text = repo.Path;
        }
    }

    private void GridGitRepos_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (GridGitRepos.SelectedItem is GitRepoRowViewModel repo)
        {
            try
            {
                _rustService.OpenInZed(repo.Path);
                TxtGitWorkspaceStatus.Text = $"Zed'de açıldı: {repo.Name}";
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Zed başlatılamadı: {ex.Message}", "Hata", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }

    private void BtnGitOpenZed_Click(object sender, RoutedEventArgs e)
    {
        var repo = GetSelectedGitRepo();
        if (repo is null)
            return;

        try
        {
            _rustService.OpenInZed(repo.Path);
            TxtGitWorkspaceStatus.Text = $"Zed'de açıldı: {repo.Name}";
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Zed başlatılamadı: {ex.Message}", "Hata", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void BtnGitOpenGitUi_Click(object sender, RoutedEventArgs e)
    {
        var repo = GetSelectedGitRepo();
        if (repo is null)
            return;

        try
        {
            _rustService.LaunchInAlacritty("gitui", "-d", repo.Path);
            TxtGitWorkspaceStatus.Text = $"GitUI açıldı: {repo.Name}";
        }
        catch (Exception ex)
        {
            MessageBox.Show($"GitUI başlatılamadı: {ex.Message}", "Hata", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void BtnGitOpenLazygit_Click(object sender, RoutedEventArgs e)
    {
        var repo = GetSelectedGitRepo();
        if (repo is null)
            return;

        try
        {
            _rustService.LaunchInAlacritty("lazygit", "-p", repo.Path);
            TxtGitWorkspaceStatus.Text = $"Lazygit açıldı: {repo.Name}";
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Lazygit başlatılamadı: {ex.Message}", "Hata", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void BtnGitOpenAlacritty_Click(object sender, RoutedEventArgs e)
    {
        var repo = GetSelectedGitRepo();
        if (repo is null)
            return;

        try
        {
            _rustService.LaunchDetached(
                _rustService.GetAlacrittyExecutablePath(),
                $"--working-directory \"{repo.Path}\"",
                repo.Path);
            TxtGitWorkspaceStatus.Text = $"Alacritty açıldı: {repo.Name}";
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Alacritty başlatılamadı: {ex.Message}", "Hata", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void BtnGitRunStatus_Click(object sender, RoutedEventArgs e)
    {
        await RunSelectedGitCommandAsync("status -sb", "git status -sb");
    }

    private async void BtnGitRunLog_Click(object sender, RoutedEventArgs e)
    {
        await RunSelectedGitCommandAsync("log -n 15 --oneline --decorate", "git log -n 15");
    }

    private async void BtnGitRunPull_Click(object sender, RoutedEventArgs e)
    {
        await RunSelectedGitCommandAsync("pull", "git pull", refreshAfter: true);
    }

    private void BtnCloseGitOutput_Click(object sender, RoutedEventArgs e)
    {
        BorderGitOutput.Visibility = Visibility.Collapsed;
    }

    private async Task RunSelectedGitCommandAsync(string arguments, string label, bool refreshAfter = false)
    {
        var repo = GetSelectedGitRepo();
        if (repo is null || _gitCommandRunning)
            return;

        _gitCommandRunning = true;
        BtnGitRunStatus.IsEnabled = false;
        BtnGitRunLog.IsEnabled = false;
        BtnGitRunPull.IsEnabled = false;

        BorderGitOutput.Visibility = Visibility.Visible;
        TxtGitOutputTitle.Text = $"{repo.Name} — {label}";
        TxtGitOutput.Text = $"> {label}{Environment.NewLine}Çalıştırılıyor...";
        TxtGitWorkspaceStatus.Text = $"{repo.Name}: {label} çalıştırılıyor...";

        var sw = Stopwatch.StartNew();
        try
        {
            var output = await _gitWorkspaceService.RunGitCommandAsync(repo.Path, arguments);
            sw.Stop();

            TxtGitOutput.Text = output;
            TxtGitWorkspaceStatus.Text = $"{repo.Name}: {label} tamamlandı ({sw.ElapsedMilliseconds} ms)";
        }
        catch (Exception ex)
        {
            TxtGitOutput.Text = $"Hata: {ex.Message}";
            TxtGitWorkspaceStatus.Text = $"{repo.Name}: {label} başarısız";
        }
        finally
        {
            _gitCommandRunning = false;
            BtnGitRunStatus.IsEnabled = true;
            BtnGitRunLog.IsEnabled = true;
            BtnGitRunPull.IsEnabled = true;
        }

        if (refreshAfter)
        {
            await RefreshGitReposAsync(preservePath: repo.Path);
        }
    }

    private void BtnPickTokeiFolder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Kod Analizi Klasörünü Seçin",
            InitialDirectory = Directory.Exists(TxtTokeiFolder.Text)
                ? TxtTokeiFolder.Text
                : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
        };
        if (dialog.ShowDialog(this) == true)
        {
            TxtTokeiFolder.Text = dialog.FolderName;
        }
    }

    private async void BtnRunTokei_Click(object sender, RoutedEventArgs e)
    {
        var folder = TxtTokeiFolder.Text.Trim();
        if (!Directory.Exists(folder))
        {
            TxtDevStatus.Text = "Hata: Geçerli bir proje klasörü seçin.";
            return;
        }

        BtnRunTokei.IsEnabled = false;
        TxtDevStatus.Text = "tokei analiz ediyor...";
        TxtDevOutput.Text = $"> tokei \"{folder}\"{Environment.NewLine}Taranıyor...";

        var sw = Stopwatch.StartNew();
        try
        {
            var (exitCode, stdout, stderr) = await _rustService.RunCaptureAsync("tokei", [folder], workingDirectory: folder);
            sw.Stop();

            var text = !string.IsNullOrWhiteSpace(stdout) ? stdout : stderr;
            TxtDevOutput.Text = string.IsNullOrWhiteSpace(text) ? "(sonuç bulunamadı)" : text.TrimEnd();
            TxtDevStatus.Text = exitCode == 0
                ? $"tokei tamamlandı ({sw.ElapsedMilliseconds} ms)"
                : $"tokei çıkış kodu: {exitCode}";
        }
        catch (Exception ex)
        {
            TxtDevOutput.Text = $"tokei hatası: {ex.Message}";
            TxtDevStatus.Text = "Hata oluştu";
        }
        finally
        {
            BtnRunTokei.IsEnabled = true;
        }
    }

    private async void BtnRunHyperfine_Click(object sender, RoutedEventArgs e)
    {
        var cmd1 = TxtBenchCmd1.Text.Trim();
        var cmd2 = TxtBenchCmd2.Text.Trim();

        if (string.IsNullOrWhiteSpace(cmd1))
        {
            TxtDevStatus.Text = "Hata: En az 1 komut girin.";
            return;
        }

        BtnRunHyperfine.IsEnabled = false;
        TxtDevStatus.Text = "hyperfine hız testi çalışıyor...";
        TxtDevOutput.Text = string.IsNullOrWhiteSpace(cmd2)
            ? $"> hyperfine \"{cmd1}\"{Environment.NewLine}Benchmark çalıştırılıyor..."
            : $"> hyperfine \"{cmd1}\" \"{cmd2}\"{Environment.NewLine}Karşılaştırma çalıştırılıyor...";

        var sw = Stopwatch.StartNew();
        try
        {
            var args = new List<string>
            {
                "--style=basic",
                "--warmup", "1",
                "--runs", "5",
                cmd1
            };

            if (!string.IsNullOrWhiteSpace(cmd2))
            {
                args.Add(cmd2);
            }

            var (exitCode, stdout, stderr) = await _rustService.RunCaptureAsync("hyperfine", args);
            sw.Stop();

            var combined = string.IsNullOrWhiteSpace(stderr)
                ? stdout
                : string.IsNullOrWhiteSpace(stdout)
                    ? stderr
                    : $"{stdout.TrimEnd()}{Environment.NewLine}{stderr.TrimEnd()}";

            TxtDevOutput.Text = string.IsNullOrWhiteSpace(combined) ? "(çıktı yok)" : combined.TrimEnd();
            TxtDevStatus.Text = exitCode == 0
                ? $"hyperfine tamamlandı ({sw.ElapsedMilliseconds} ms)"
                : $"hyperfine çıkış kodu: {exitCode}";
        }
        catch (Exception ex)
        {
            TxtDevOutput.Text = $"hyperfine hatası: {ex.Message}";
            TxtDevStatus.Text = "Hata oluştu";
        }
        finally
        {
            BtnRunHyperfine.IsEnabled = true;
        }
    }

    private void BtnPickSdFile_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Bul & Değiştir Uygulanacak Dosyayı Seçin",
            Filter = "Tüm Dosyalar (*.*)|*.*"
        };
        if (dialog.ShowDialog(this) == true)
        {
            TxtSdFile.Text = dialog.FileName;
        }
    }

    private async void BtnPreviewSd_Click(object sender, RoutedEventArgs e)
    {
        await RunSdAsync(previewOnly: true);
    }

    private async void BtnApplySd_Click(object sender, RoutedEventArgs e)
    {
        await RunSdAsync(previewOnly: false);
    }

    private async Task RunSdAsync(bool previewOnly)
    {
        var file = TxtSdFile.Text.Trim();
        var find = TxtSdFind.Text;
        var replace = TxtSdReplace.Text;

        if (!File.Exists(file))
        {
            TxtDevStatus.Text = "Hata: Geçerli bir hedef dosya seçin.";
            return;
        }

        if (string.IsNullOrEmpty(find))
        {
            TxtDevStatus.Text = "Hata: Aranacak metin veya regex desenini girin.";
            return;
        }

        BtnPreviewSd.IsEnabled = false;
        BtnApplySd.IsEnabled = false;
        TxtDevStatus.Text = previewOnly ? "sd önizleme oluşturuluyor..." : "sd değişiklik uygulanıyor...";

        try
        {
            string? backupPath = null;
            if (!previewOnly && ChkSdBackup.IsChecked == true)
            {
                backupPath = file + ".bak";
                File.Copy(file, backupPath, overwrite: true);
            }

            var args = previewOnly
                ? new[] { "-p", find, replace, file }
                : new[] { find, replace, file };

            var (exitCode, stdout, stderr) = await _rustService.RunCaptureAsync("sd", args);

            if (exitCode == 0)
            {
                if (previewOnly)
                {
                    TxtDevOutput.Text = string.IsNullOrWhiteSpace(stdout) ? "(değişiklik önizlemesi boş)" : stdout.TrimEnd();
                    TxtDevStatus.Text = "sd önizleme hazır";
                }
                else
                {
                    var backupInfo = backupPath is not null
                        ? $"{Environment.NewLine}Yedek alındı: {backupPath}"
                        : string.Empty;
                    TxtDevOutput.Text = $"[BAŞARILI] sd değişikliği dosyaya uygulandı:{Environment.NewLine}{file}{Environment.NewLine}Desen: '{find}' → '{replace}'{backupInfo}";
                    TxtDevStatus.Text = "sd başarıyla uygulandı";
                }
            }
            else
            {
                TxtDevOutput.Text = $"[HATA] sd çıkış kodu: {exitCode}{Environment.NewLine}{stderr.TrimEnd()}";
                TxtDevStatus.Text = "sd hatası";
            }
        }
        catch (Exception ex)
        {
            TxtDevOutput.Text = $"sd hatası: {ex.Message}";
            TxtDevStatus.Text = "Hata oluştu";
        }
        finally
        {
            BtnPreviewSd.IsEnabled = true;
            BtnApplySd.IsEnabled = true;
        }
    }

    private void BtnPickDeltaFileA_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Karşılaştırılacak 1. Dosyayı (A) Seçin",
            Filter = "Tüm Dosyalar (*.*)|*.*"
        };
        if (dialog.ShowDialog(this) == true)
        {
            TxtDeltaFileA.Text = dialog.FileName;
        }
    }

    private void BtnPickDeltaFileB_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Karşılaştırılacak 2. Dosyayı (B) Seçin",
            Filter = "Tüm Dosyalar (*.*)|*.*"
        };
        if (dialog.ShowDialog(this) == true)
        {
            TxtDeltaFileB.Text = dialog.FileName;
        }
    }

    private async void BtnRunDelta_Click(object sender, RoutedEventArgs e)
    {
        var fileA = TxtDeltaFileA.Text.Trim();
        var fileB = TxtDeltaFileB.Text.Trim();

        if (!File.Exists(fileA) || !File.Exists(fileB))
        {
            TxtDevStatus.Text = "Hata: Karşılaştırmak için geçerli A ve B dosyalarını seçin.";
            return;
        }

        BtnRunDelta.IsEnabled = false;
        TxtDevStatus.Text = "delta ile karşılaştırılıyor...";
        TxtDevOutput.Text = $"> delta \"{fileA}\" \"{fileB}\"{Environment.NewLine}Karşılaştırılıyor...";

        var sw = Stopwatch.StartNew();
        try
        {
            var args = new[] { "--paging=never", "--no-gitconfig", fileA, fileB };
            var (exitCode, stdout, stderr) = await _rustService.RunCaptureAsync("delta", args);
            sw.Stop();

            var cleanOut = AnsiEscapeRegex.Replace(stdout, string.Empty).TrimEnd();
            var cleanErr = AnsiEscapeRegex.Replace(stderr, string.Empty).TrimEnd();

            if (exitCode is 0 or 1)
            {
                TxtDevOutput.Text = string.IsNullOrWhiteSpace(cleanOut)
                    ? "(İki dosya tamamen aynı — fark bulunamadı)"
                    : cleanOut;
                TxtDevStatus.Text = $"delta tamamlandı ({sw.ElapsedMilliseconds} ms)";
            }
            else
            {
                TxtDevOutput.Text = string.IsNullOrWhiteSpace(cleanErr)
                    ? $"delta çıkış kodu: {exitCode}"
                    : cleanErr;
                TxtDevStatus.Text = $"delta çıkış kodu: {exitCode}";
            }
        }
        catch (Exception ex)
        {
            TxtDevOutput.Text = $"delta hatası: {ex.Message}";
            TxtDevStatus.Text = "Hata oluştu";
        }
        finally
        {
            BtnRunDelta.IsEnabled = true;
        }
    }

    private void BtnDeltaAlacritty_Click(object sender, RoutedEventArgs e)
    {
        var fileA = TxtDeltaFileA.Text.Trim();
        var fileB = TxtDeltaFileB.Text.Trim();

        if (!File.Exists(fileA) || !File.Exists(fileB))
        {
            TxtDevStatus.Text = "Hata: Alacritty'de açmak için geçerli A ve B dosyalarını seçin.";
            return;
        }

        try
        {
            var escapedA = fileA.Replace("'", "''");
            var escapedB = fileB.Replace("'", "''");
            var psCmd = $"delta --paging=never '{escapedA}' '{escapedB}'";
            _rustService.LaunchInAlacritty("powershell.exe", "-NoExit", "-NoProfile", "-Command", psCmd);
            TxtDevStatus.Text = "delta Alacritty'de açıldı";
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Alacritty ile delta başlatılamadı: {ex.Message}", "Hata", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void BtnPickGitUiFolder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "GitUI İçin Depo Klasörünü Seçin",
            InitialDirectory = Directory.Exists(TxtGitUiFolder.Text)
                ? TxtGitUiFolder.Text
                : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
        };
        if (dialog.ShowDialog(this) == true)
        {
            TxtGitUiFolder.Text = dialog.FolderName;
        }
    }

    private void BtnLaunchGitUi_Click(object sender, RoutedEventArgs e)
    {
        var folder = TxtGitUiFolder.Text.Trim();
        if (!Directory.Exists(folder))
        {
            TxtDevStatus.Text = "Hata: GitUI için geçerli bir klasör seçin.";
            return;
        }

        try
        {
            _rustService.LaunchInAlacritty("gitui", "-d", folder);
            TxtDevStatus.Text = $"GitUI açıldı: {folder}";
        }
        catch (Exception ex)
        {
            MessageBox.Show($"GitUI başlatılamadı: {ex.Message}", "Hata", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void BtnPickHexylFile_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Hex Görüntülenecek Dosyayı Seçin",
            Filter = "Tüm Dosyalar (*.*)|*.*"
        };
        if (dialog.ShowDialog(this) == true)
        {
            TxtHexylFile.Text = dialog.FileName;
        }
    }

    private async void BtnRunHexyl_Click(object sender, RoutedEventArgs e)
    {
        var file = TxtHexylFile.Text.Trim();
        if (!File.Exists(file))
        {
            TxtDevStatus.Text = "Hata: Hex görüntülemek için geçerli bir dosya seçin.";
            return;
        }

        BtnRunHexyl.IsEnabled = false;
        TxtDevStatus.Text = "hexyl ile hex dökümü alınıyor...";
        TxtDevOutput.Text = $"> hexyl --color=never -n 1024 \"{file}\"{Environment.NewLine}Yükleniyor...";

        var sw = Stopwatch.StartNew();
        try
        {
            var args = new[] { "--color=never", "-n", "1024", file };
            var (exitCode, stdout, stderr) = await _rustService.RunCaptureAsync("hexyl", args);
            sw.Stop();

            var text = !string.IsNullOrWhiteSpace(stdout) ? stdout : stderr;
            TxtDevOutput.Text = string.IsNullOrWhiteSpace(text) ? "(dosya boş)" : text.TrimEnd();
            TxtDevStatus.Text = exitCode == 0
                ? $"hexyl tamamlandı — ilk 1024 bayt ({sw.ElapsedMilliseconds} ms)"
                : $"hexyl çıkış kodu: {exitCode}";
        }
        catch (Exception ex)
        {
            TxtDevOutput.Text = $"hexyl hatası: {ex.Message}";
            TxtDevStatus.Text = "Hata oluştu";
        }
        finally
        {
            BtnRunHexyl.IsEnabled = true;
        }
    }

    private void BtnCopyDevOutput_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrEmpty(TxtDevOutput.Text))
        {
            Clipboard.SetText(TxtDevOutput.Text);
            TxtDevStatus.Text = "Çıktı panoya kopyalandı";
        }
    }

    private void BtnClearDevOutput_Click(object sender, RoutedEventArgs e)
    {
        TxtDevOutput.Clear();
        TxtDevStatus.Text = "Temizlendi";
    }

    // ==================== TAB 7: SİSTEM BAKIM & PORTLAR ====================

    private async void BtnRefreshMaintenanceAll_Click(object sender, RoutedEventArgs e)
    {
        await RefreshMaintenanceTabAsync();
    }

    private async Task RefreshMaintenanceTabAsync()
    {
        TxtMaintenanceStatus.Text = "Donanım sağlığı, sistem bakım verileri ve açık portlar güncelleniyor...";
        LoadPowerPlans();
        LoadStartupApps();
        LoadPathEntries();
        LoadDnsAdapters();
        await Task.WhenAll(
            RefreshHardwareHealthAsync(),
            ScanCleanableAsync(),
            ScanDeepCleanTargetsAsync(),
            RefreshListeningPortsAsync(),
            RefreshBlockedAppsAsync());
        TxtMaintenanceStatus.Text = $"Son güncelleme: {DateTime.Now:HH:mm:ss} • Donanım özeti, güç planları, temizlik taraması, derin temizlik, başlangıç ve açık portlar hazır.";
    }

    private async Task RefreshHardwareHealthAsync()
    {
        try
        {
            var hw = await _optimizerService.GetHardwareHealthAsync();

            // Pill 1: Pil / Güç
            if (hw.BatteryStatus.StartsWith("Pil Yok", StringComparison.OrdinalIgnoreCase))
            {
                TxtHwBatteryValue.Text = hw.PowerSource;
                TxtHwBatterySub.Text = hw.BatteryStatus;
            }
            else
            {
                TxtHwBatteryValue.Text = $"%{hw.BatteryPercent} • {hw.PowerSource}";
                TxtHwBatterySub.Text = hw.BatteryStatus;
            }

            // Pill 2: Aktif Ağ & IP
            TxtHwNetworkValue.Text = hw.LocalIp == "-"
                ? hw.ActiveAdapter
                : $"{hw.ActiveAdapter} • {hw.LocalIp}";
            TxtHwNetworkSub.Text = $"DNS: {hw.DnsServers}";

            // Pill 3: Gecikme (1.1.1.1 & 8.8.8.8)
            var cfText = hw.PingCloudflareMs >= 0 ? $"{hw.PingCloudflareMs} ms" : "N/A";
            var gText = hw.PingGoogleMs >= 0 ? $"{hw.PingGoogleMs} ms" : "N/A";
            TxtHwPingValue.Text = $"1.1.1.1: {cfText} • 8.8.8.8: {gText}";
            TxtHwPingSub.Text = hw.PingCloudflareMs >= 0 || hw.PingGoogleMs >= 0
                ? "Cloudflare & Google DNS erişilebilir"
                : "İnternet ping yanıtı alınamadı";

            // Pill 4: SSD C: Durumu
            var ssdParts = hw.SsdHealth.Split('•', 2, StringSplitOptions.TrimEntries);
            if (ssdParts.Length == 2)
            {
                TxtHwSsdValue.Text = ssdParts[1];
                TxtHwSsdSub.Text = ssdParts[0];
            }
            else
            {
                TxtHwSsdValue.Text = hw.SsdHealth;
                TxtHwSsdSub.Text = "Yerel sistem diski (C:)";
            }
        }
        catch (Exception ex)
        {
            TxtHwBatteryValue.Text = "Hata";
            TxtHwBatterySub.Text = ex.Message;
        }
    }

    private void LoadPowerPlans()
    {
        try
        {
            var plans = _optimizerService.GetPowerPlans();
            var activeBg = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#24314A"));
            var inactiveBg = (Brush)FindResource("Surface0Brush");
            var activeBorder = (Brush)FindResource("AccentBlueBrush");
            var inactiveBorder = (Brush)FindResource("Surface1Brush");
            var activeDot = (Brush)FindResource("AccentGreenBrush");
            var inactiveDot = (Brush)FindResource("TextMutedBrush");

            var rows = plans.Select(p => new PowerPlanRowViewModel
            {
                Guid = p.Guid,
                Name = p.Name,
                IsActive = p.IsActive,
                StatusDot = p.IsActive ? "●" : "○",
                DotBrush = p.IsActive ? activeDot : inactiveDot,
                BorderBrush = p.IsActive ? activeBorder : inactiveBorder,
                BackgroundBrush = p.IsActive ? activeBg : inactiveBg
            }).ToList();

            ListPowerPlans.ItemsSource = rows;
            var activePlan = plans.FirstOrDefault(p => p.IsActive);
            TxtPowerPlanStatus.Text = activePlan is not null
                ? $"Aktif güç planı: {activePlan.Name}"
                : $"Toplam {plans.Count} güç planı bulundu.";
        }
        catch (Exception ex)
        {
            TxtPowerPlanStatus.Text = $"Güç planları okunamadı: {ex.Message}";
        }
    }

    private void BtnRefreshPowerPlans_Click(object sender, RoutedEventArgs e)
    {
        LoadPowerPlans();
    }

    private async void BtnSelectPowerPlan_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string guid })
            return;

        TxtPowerPlanStatus.Text = "Güç planı değiştiriliyor...";
        var (ok, msg) = await _optimizerService.SetPowerPlanAsync(guid);
        TxtPowerPlanStatus.Text = msg;
        LoadPowerPlans();
        if (!ok)
        {
            MessageBox.Show(msg, "Güç Planı Hatası", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async void BtnScanCleanable_Click(object sender, RoutedEventArgs e)
    {
        await ScanCleanableAsync();
    }

    private async Task ScanCleanableAsync()
    {
        BtnScanCleanable.IsEnabled = false;
        TxtCleanupTotalBadge.Text = "Taranıyor...";
        try
        {
            var scan = await _optimizerService.ScanCleanableAsync();
            TxtCleanupTotalBadge.Text = $"{scan.TotalMb:N1} MB ({scan.TotalFiles:N0} dosya)";
            TxtCleanupBreakdown.Text =
                $"%TEMP%: {scan.TempMb:N1} MB • WinTemp: {scan.WindowsTempMb:N1} MB • " +
                $"CrashDumps: {scan.CrashDumpsMb:N1} MB • WER: {scan.WerMb:N1} MB • npm-cache: {scan.NpmCacheMb:N1} MB";
            TxtCleanupStatus.Text = $"Tarama tamamlandı ({DateTime.Now:HH:mm:ss}).";
        }
        catch (Exception ex)
        {
            TxtCleanupTotalBadge.Text = "Hata";
            TxtCleanupStatus.Text = $"Tarama hatası: {ex.Message}";
        }
        finally
        {
            BtnScanCleanable.IsEnabled = true;
        }
    }

    private async void BtnRunQuickClean_Click(object sender, RoutedEventArgs e)
    {
        BtnRunQuickClean.IsEnabled = false;
        BtnScanCleanable.IsEnabled = false;
        TxtCleanupStatus.Text = "Temizlik ve DNS önbelleği sıfırlama çalışıyor...";
        try
        {
            var summary = await _optimizerService.RunQuickCleanAsync();
            TxtCleanupStatus.Text = summary;
            await ScanCleanableAsync();
        }
        catch (Exception ex)
        {
            TxtCleanupStatus.Text = $"Temizlik hatası: {ex.Message}";
        }
        finally
        {
            BtnRunQuickClean.IsEnabled = true;
            BtnScanCleanable.IsEnabled = true;
        }
    }

    private async void BtnRunSsdTrim_Click(object sender, RoutedEventArgs e)
    {
        BtnRunSsdTrim.IsEnabled = false;
        TxtCleanupStatus.Text = "C: sürücüsü için SSD TRIM (ReTrim) çalıştırılıyor...";
        try
        {
            var summary = await _optimizerService.RunSsdTrimAsync();
            TxtCleanupStatus.Text = summary;
        }
        catch (Exception ex)
        {
            TxtCleanupStatus.Text = $"SSD TRIM hatası: {ex.Message}";
        }
        finally
        {
            BtnRunSsdTrim.IsEnabled = true;
        }
    }

    private async void BtnScanDeepClean_Click(object sender, RoutedEventArgs e)
    {
        await ScanDeepCleanTargetsAsync();
    }

    private async Task ScanDeepCleanTargetsAsync()
    {
        if (_deepCleanBusy)
            return;

        _deepCleanBusy = true;
        BtnScanDeepClean.IsEnabled = false;
        BtnRunDeepClean.IsEnabled = false;
        TxtDeepCleanTotalBadge.Text = "Taranıyor...";
        TxtDeepCleanStatus.Text = "Derin sistem önbellek klasörleri ölçülüyor...";

        try
        {
            var previousSelections = _deepCleanTargets.ToDictionary(
                t => t.Id,
                t => t.IsSelected,
                StringComparer.OrdinalIgnoreCase);

            var scanned = await _optimizerService.ScanDeepCleanTargetsAsync();

            _deepCleanTargets.Clear();
            double totalMb = 0;
            foreach (var item in scanned)
            {
                var isSelected = previousSelections.TryGetValue(item.Id, out var prev)
                    ? prev
                    : item.IsSelected;

                totalMb += item.SizeMb;
                _deepCleanTargets.Add(new DeepCleanTargetViewModel
                {
                    Id = item.Id,
                    Name = item.Name,
                    PathOrTool = item.PathOrTool,
                    SizeMb = item.SizeMb,
                    IsSelected = isSelected,
                    RequiresAdmin = item.RequiresAdmin,
                    Description = item.Description
                });
            }

            TxtDeepCleanTotalBadge.Text = $"{totalMb:N1} MB ölçülebilir";
            TxtDeepCleanStatus.Text = $"Tarama tamamlandı ({DateTime.Now:HH:mm:ss}) • {scanned.Count} güvenli hedef listelendi. Temizlemek istediklerinizi seçin.";
        }
        catch (Exception ex)
        {
            TxtDeepCleanTotalBadge.Text = "Hata";
            TxtDeepCleanStatus.Text = $"Derin tarama hatası: {ex.Message}";
        }
        finally
        {
            BtnScanDeepClean.IsEnabled = true;
            BtnRunDeepClean.IsEnabled = true;
            _deepCleanBusy = false;
        }
    }

    private async void BtnRunDeepClean_Click(object sender, RoutedEventArgs e)
    {
        if (_deepCleanBusy)
            return;

        var selected = _deepCleanTargets.Where(t => t.IsSelected).ToList();
        if (selected.Count == 0)
        {
            MessageBox.Show(
                "Lütfen temizlemek istediğiniz en az bir hedefi işaretleyin.",
                "Derin Sistem Temizliği",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        var needsUac = selected.Any(t => t.RequiresAdmin) && !ElevationService.IsAdministrator();
        var includesWinSxs = selected.Any(t => t.Id.Equals("winsxs", StringComparison.OrdinalIgnoreCase));

        var confirmBuilder = new StringBuilder();
        confirmBuilder.AppendLine("Aşağıdaki güvenli Windows önbellek hedefleri temizlenecek:");
        confirmBuilder.AppendLine();
        foreach (var item in selected)
        {
            confirmBuilder.AppendLine($"• {item.Name} ({item.SizeBadgeText})");
        }

        if (needsUac)
        {
            confirmBuilder.AppendLine();
            confirmBuilder.AppendLine("Not: Yönetici korumalı hedefler için resmi Windows UAC onay penceresi açılacaktır.");
        }

        if (includesWinSxs)
        {
            confirmBuilder.AppendLine();
            confirmBuilder.AppendLine("Not: WinSxS (Resmi DISM) temizliği 1–5 dakika sürebilir.");
        }

        confirmBuilder.AppendLine();
        confirmBuilder.Append("Devam etmek istiyor musunuz?");

        var confirm = MessageBox.Show(
            confirmBuilder.ToString(),
            "Derin Sistem Temizliği Onayı",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (confirm != MessageBoxResult.Yes)
            return;

        _deepCleanBusy = true;
        BtnScanDeepClean.IsEnabled = false;
        BtnRunDeepClean.IsEnabled = false;
        TxtDeepCleanStatus.Text = includesWinSxs
            ? "Derin sistem temizliği çalışıyor (DISM dahil olduğu için birkaç dakika sürebilir)..."
            : "Derin sistem temizliği çalışıyor...";

        string? resultSummary = null;
        try
        {
            var selectedIds = selected.Select(t => t.Id).ToList();
            var (_, summary) = await _optimizerService.RunDeepCleanAsync(selectedIds);
            resultSummary = summary;
            TxtDeepCleanStatus.Text = summary;
        }
        catch (Exception ex)
        {
            TxtDeepCleanStatus.Text = $"Derin temizlik hatası: {ex.Message}";
        }
        finally
        {
            BtnScanDeepClean.IsEnabled = true;
            BtnRunDeepClean.IsEnabled = true;
            _deepCleanBusy = false;
        }

        if (!string.IsNullOrWhiteSpace(resultSummary))
        {
            await Task.WhenAll(ScanDeepCleanTargetsAsync(), RefreshHardwareHealthAsync());
            TxtDeepCleanStatus.Text = resultSummary;
        }
    }

    private void LoadStartupApps()
    {
        try
        {
            var apps = _optimizerService.GetStartupApps();
            var enabledBrush = (Brush)FindResource("AccentGreenBrush");
            var disabledBrush = (Brush)FindResource("AccentRedBrush");

            var rows = apps.Select(a => new StartupAppRowViewModel
            {
                Name = a.Name,
                Command = a.Command,
                IsEnabled = a.IsEnabled,
                StatusText = a.IsEnabled ? "Etkin" : "Kapalı",
                StatusBrush = a.IsEnabled ? enabledBrush : disabledBrush
            }).ToList();

            GridStartupApps.ItemsSource = rows;
            TxtStartupCount.Text = $"({rows.Count})";
        }
        catch (Exception ex)
        {
            TxtMaintenanceStatus.Text = $"Başlangıç uygulamaları okunamadı: {ex.Message}";
        }
    }

    private void BtnRefreshStartupApps_Click(object sender, RoutedEventArgs e)
    {
        LoadStartupApps();
    }

    private void BtnToggleStartupApp_Click(object sender, RoutedEventArgs e)
    {
        if (GridStartupApps.SelectedItem is not StartupAppRowViewModel app)
        {
            MessageBox.Show("Durumunu değiştirmek istediğiniz başlangıç uygulamasını seçin.", "Bilgi", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var (ok, msg) = _optimizerService.SetStartupAppEnabled(app.Name, !app.IsEnabled);
        TxtMaintenanceStatus.Text = msg;
        if (ok)
        {
            LoadStartupApps();
        }
        else
        {
            MessageBox.Show(msg, "Hata", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void BtnRefreshPorts_Click(object sender, RoutedEventArgs e)
    {
        await RefreshListeningPortsAsync();
    }

    private async Task RefreshListeningPortsAsync()
    {
        BtnRefreshPorts.IsEnabled = false;
        try
        {
            _allListeningPorts = await _optimizerService.GetListeningPortsAsync();
            ApplyPortFilter();
        }
        catch (Exception ex)
        {
            TxtMaintenanceStatus.Text = $"Açık portlar okunamadı: {ex.Message}";
        }
        finally
        {
            BtnRefreshPorts.IsEnabled = true;
        }
    }

    private void TxtPortFilter_TextChanged(object sender, TextChangedEventArgs e)
    {
        ApplyPortFilter();
    }

    private void ApplyPortFilter()
    {
        var filter = TxtPortFilter.Text.Trim();
        IEnumerable<ListeningPortInfo> view = _allListeningPorts;
        if (!string.IsNullOrWhiteSpace(filter))
        {
            view = view.Where(p =>
                p.Port.ToString(CultureInfo.InvariantCulture).Contains(filter, StringComparison.OrdinalIgnoreCase) ||
                p.LocalAddress.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
                p.ProcessName.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
                p.Pid.ToString(CultureInfo.InvariantCulture).Contains(filter, StringComparison.OrdinalIgnoreCase));
        }

        var list = view.ToList();
        GridListeningPorts.ItemsSource = list;
        TxtPortsCount.Text = string.IsNullOrWhiteSpace(filter)
            ? $"({list.Count})"
            : $"({list.Count} / {_allListeningPorts.Count})";
    }

    private async void BtnKillPortProcess_Click(object sender, RoutedEventArgs e)
    {
        if (GridListeningPorts.SelectedItem is not ListeningPortInfo portInfo)
        {
            MessageBox.Show("Sonlandırmak istediğiniz porta ait süreci listeden seçin.", "Bilgi", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var confirm = MessageBox.Show(
            $"Port {portInfo.Port} üzerinde dinleyen '{portInfo.ProcessName}' (PID: {portInfo.Pid}) sürecini sonlandırmak istediğinize emin misiniz?",
            "Süreci Sonlandır",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (confirm != MessageBoxResult.Yes)
            return;

        var (ok, msg) = SystemMonitorService.TerminateProcess(portInfo.Pid);
        TxtMaintenanceStatus.Text = msg;
        if (ok)
        {
            await RefreshListeningPortsAsync();
        }
        else
        {
            if (!ElevationService.IsAdministrator() && IsAccessDeniedMessage(msg))
            {
                PromptAndRelaunchElevated($"Port {portInfo.Port} Sürecini Sonlandır", GetActiveTabIndex());
                return;
            }

            MessageBox.Show(msg, "Hata", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    // ==================== TAB 8: YEREL AI HUB (LM Studio & Ollama) ====================

    private async void BtnRefreshLocalAi_Click(object sender, RoutedEventArgs e)
    {
        await RefreshLocalAiStatusAsync();
    }

    private async Task RefreshLocalAiStatusAsync()
    {
        BtnRefreshLocalAi.IsEnabled = false;
        TxtAiPromptStatus.Text = "Sunucular kontrol ediliyor...";

        try
        {
            var status = await _optimizerService.CheckLocalAiAsync();
            _latestLocalAiStatus = status;

            var greenBrush = (Brush)FindResource("AccentGreenBrush");
            var mutedBrush = (Brush)FindResource("TextMutedBrush");
            var surfaceBrush = (Brush)FindResource("Surface0Brush");
            var runningBg = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#1F3A2B"));

            // LM Studio UI
            TxtLmStudioInstalled.Text = status.LmStudioInstalled ? "Kurulu ✓" : "Kurulu Değil";
            TxtLmStudioInstalled.Foreground = status.LmStudioInstalled ? greenBrush : mutedBrush;
            TxtLmStudioRunning.Text = status.LmStudioRunning ? "● Çalışıyor" : "Kapalı";
            TxtLmStudioRunning.Foreground = status.LmStudioRunning ? greenBrush : mutedBrush;
            BorderLmStudioRunning.Background = status.LmStudioRunning ? runningBg : surfaceBrush;
            TxtLmStudioModels.Text = status.LmStudioRunning
                ? (status.LmStudioModels.Count > 0
                    ? $"Algılanan modeller ({status.LmStudioModels.Count}): {string.Join(", ", status.LmStudioModels)}"
                    : "Sunucu açık, ancak henüz yüklü model yok.")
                : "Sunucu kapalı (LM Studio içinde Local Server'ı başlatın).";

            // Ollama UI
            TxtOllamaInstalled.Text = status.OllamaInstalled ? "Kurulu ✓" : "Kurulu Değil";
            TxtOllamaInstalled.Foreground = status.OllamaInstalled ? greenBrush : mutedBrush;
            TxtOllamaRunning.Text = status.OllamaRunning ? "● Çalışıyor" : "Kapalı";
            TxtOllamaRunning.Foreground = status.OllamaRunning ? greenBrush : mutedBrush;
            BorderOllamaRunning.Background = status.OllamaRunning ? runningBg : surfaceBrush;
            TxtOllamaModels.Text = status.OllamaRunning
                ? (status.OllamaModels.Count > 0
                    ? $"Algılanan modeller ({status.OllamaModels.Count}): {string.Join(", ", status.OllamaModels)}"
                    : "Sunucu açık, yüklü model bulunamadı (ollama pull <model>).")
                : "Sunucu kapalı ('Ollama Sunucuyu Başlat' ile başlatabilirsiniz).";

            // Populate model selector
            var models = new List<string>();
            models.AddRange(status.LmStudioModels);
            foreach (var m in status.OllamaModels)
            {
                if (!models.Contains(m, StringComparer.OrdinalIgnoreCase))
                    models.Add(m);
            }

            var prevSelected = CmbAiModel.SelectedItem as string;
            CmbAiModel.ItemsSource = models.Count > 0 ? models : new List<string> { "(Aktif model yok)" };
            if (prevSelected is not null && models.Contains(prevSelected, StringComparer.OrdinalIgnoreCase))
            {
                CmbAiModel.SelectedItem = prevSelected;
            }
            else
            {
                CmbAiModel.SelectedIndex = 0;
            }

            TxtAiPromptStatus.Text = (status.LmStudioRunning || status.OllamaRunning)
                ? $"Hazır • {models.Count} model algılandı"
                : "Aktif yerel AI sunucusu bulunamadı";
        }
        catch (Exception ex)
        {
            TxtAiPromptStatus.Text = $"Durum hatası: {ex.Message}";
        }
        finally
        {
            BtnRefreshLocalAi.IsEnabled = true;
        }
    }

    private void BtnOpenLmStudio_Click(object sender, RoutedEventArgs e)
    {
        LaunchLmStudioSafe(showNotFoundDialog: true);
    }

    private void BtnStartOllama_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            _rustService.LaunchInAlacritty("ollama", "serve");
            TxtAiPromptStatus.Text = "Ollama sunucusu Alacritty içinde başlatıldı (ollama serve).";
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Ollama başlatılamadı: {ex.Message}", "Hata", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void TxtAiPrompt_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            await ExecuteLocalAiPromptAsync();
        }
    }

    private async void BtnSendAiPrompt_Click(object sender, RoutedEventArgs e)
    {
        await ExecuteLocalAiPromptAsync();
    }

    private void BtnClearAiResponse_Click(object sender, RoutedEventArgs e)
    {
        TxtAiResponse.Clear();
        TxtAiPromptStatus.Text = "Temizlendi";
    }

    private async Task ExecuteLocalAiPromptAsync()
    {
        var prompt = TxtAiPrompt.Text.Trim();
        if (string.IsNullOrWhiteSpace(prompt))
        {
            TxtAiPromptStatus.Text = "Lütfen bir istem (prompt) girin.";
            return;
        }

        if (_latestLocalAiStatus is null)
        {
            await RefreshLocalAiStatusAsync();
        }

        var providerTag = (CmbAiProvider.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "auto";
        var useLmStudio = providerTag switch
        {
            "lmstudio" => true,
            "ollama" => false,
            _ => _latestLocalAiStatus?.LmStudioRunning == true
        };

        if (providerTag == "auto" && _latestLocalAiStatus?.LmStudioRunning != true && _latestLocalAiStatus?.OllamaRunning != true)
        {
            TxtAiResponse.Text = "Çalışan bir yerel AI sunucusu bulunamadı.\nLM Studio (port 1234) veya Ollama (port 11434) sunucusunu başlatıp 'Durumu Yenile' butonuna tıklayın.";
            TxtAiPromptStatus.Text = "Sunucu kapalı";
            return;
        }

        var selectedModel = CmbAiModel.SelectedItem as string;
        if (string.IsNullOrWhiteSpace(selectedModel) || selectedModel.StartsWith('('))
        {
            selectedModel = useLmStudio
                ? (_latestLocalAiStatus?.LmStudioModels.FirstOrDefault() ?? "local-model")
                : (_latestLocalAiStatus?.OllamaModels.FirstOrDefault() ?? "llama3");
        }

        BtnSendAiPrompt.IsEnabled = false;
        var providerName = useLmStudio ? "LM Studio" : "Ollama";
        TxtAiPromptStatus.Text = $"{providerName} ({selectedModel}) yanıt üretiyor...";
        TxtAiResponse.Text = $"[{providerName} • {selectedModel}] İstek gönderiliyor...";

        var sw = Stopwatch.StartNew();
        try
        {
            string replyText;
            if (useLmStudio)
            {
                var payload = JsonSerializer.Serialize(new
                {
                    model = selectedModel,
                    messages = new[] { new { role = "user", content = prompt } },
                    temperature = 0.7
                });
                using var content = new StringContent(payload, Encoding.UTF8, "application/json");
                using var resp = await LocalAiHttpClient.PostAsync("http://127.0.0.1:1234/v1/chat/completions", content);
                var body = await resp.Content.ReadAsStringAsync();

                if (!resp.IsSuccessStatusCode)
                {
                    TxtAiResponse.Text = $"LM Studio HTTP {(int)resp.StatusCode} hatası:\n{body}";
                    TxtAiPromptStatus.Text = $"Hata ({sw.ElapsedMilliseconds} ms)";
                    return;
                }

                using var doc = JsonDocument.Parse(body);
                replyText = doc.RootElement
                    .GetProperty("choices")[0]
                    .GetProperty("message")
                    .GetProperty("content")
                    .GetString() ?? "(boş yanıt)";
            }
            else
            {
                var payload = JsonSerializer.Serialize(new
                {
                    model = selectedModel,
                    prompt,
                    stream = false
                });
                using var content = new StringContent(payload, Encoding.UTF8, "application/json");
                using var resp = await LocalAiHttpClient.PostAsync("http://127.0.0.1:11434/api/generate", content);
                var body = await resp.Content.ReadAsStringAsync();

                if (!resp.IsSuccessStatusCode)
                {
                    TxtAiResponse.Text = $"Ollama HTTP {(int)resp.StatusCode} hatası:\n{body}";
                    TxtAiPromptStatus.Text = $"Hata ({sw.ElapsedMilliseconds} ms)";
                    return;
                }

                using var doc = JsonDocument.Parse(body);
                replyText = doc.RootElement.TryGetProperty("response", out var respEl)
                    ? (respEl.GetString() ?? "(boş yanıt)")
                    : body;
            }

            sw.Stop();
            TxtAiResponse.Text = replyText.Trim();
            TxtAiPromptStatus.Text = $"{providerName} tamamlandı ({sw.ElapsedMilliseconds} ms)";
        }
        catch (Exception ex)
        {
            sw.Stop();
            TxtAiResponse.Text = $"{providerName} bağlantı hatası: {ex.Message}\nSunucunun çalıştığından ve bir modelin yüklü olduğundan emin olun.";
            TxtAiPromptStatus.Text = $"Bağlantı hatası ({sw.ElapsedMilliseconds} ms)";
        }
        finally
        {
            BtnSendAiPrompt.IsEnabled = true;
        }
    }

    // ==================== TAB 9: ARAÇLAR & TERMİNAL ====================

    private void BtnLaunchZed_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            _rustService.LaunchDetached(_rustService.GetZedExecutablePath());
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Zed başlatılamadı: {ex.Message}", "Hata", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void BtnLaunchAlacritty_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            _rustService.LaunchDetached(_rustService.GetAlacrittyExecutablePath());
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Alacritty başlatılamadı: {ex.Message}", "Hata", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void BtnLaunchYazi_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            _rustService.LaunchInAlacritty("yazi");
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Yazi başlatılamadı: {ex.Message}", "Hata", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void BtnLaunchBtm_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            _rustService.LaunchInAlacritty("btm");
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Bottom (btm) başlatılamadı: {ex.Message}", "Hata", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void BtnLaunchProcs_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            _rustService.LaunchInAlacritty("procs", "--watch");
        }
        catch (Exception ex)
        {
            MessageBox.Show($"procs başlatılamadı: {ex.Message}", "Hata", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void BtnToolStarship_Click(object sender, RoutedEventArgs e)
    {
        TxtQuickCmd.Text = "starship --version";
        await ExecuteQuickCommandAsync();
    }

    private void BtnToolGping_Click(object sender, RoutedEventArgs e)
    {
        NavNetwork.IsChecked = true;
    }

    private void BtnToolXh_Click(object sender, RoutedEventArgs e)
    {
        NavNetwork.IsChecked = true;
    }

    private void BtnToolTokei_Click(object sender, RoutedEventArgs e)
    {
        NavDev.IsChecked = true;
    }

    private void BtnToolHyperfine_Click(object sender, RoutedEventArgs e)
    {
        NavDev.IsChecked = true;
    }

    private void BtnToolDelta_Click(object sender, RoutedEventArgs e)
    {
        NavDev.IsChecked = true;
    }

    private void BtnToolSd_Click(object sender, RoutedEventArgs e)
    {
        NavDev.IsChecked = true;
    }

    private void BtnLaunchNu_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            _rustService.LaunchInAlacritty("nu");
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Nushell (nu) başlatılamadı: {ex.Message}", "Hata", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void BtnLaunchLocalSend_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var exePath = File.Exists(LocalSendExecutablePath)
                ? LocalSendExecutablePath
                : _rustService.ResolveExecutable("localsend_app");

            if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
            {
                MessageBox.Show(
                    $"LocalSend bulunamadı:\n{LocalSendExecutablePath}",
                    "LocalSend",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }

            _rustService.LaunchDetached(exePath);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"LocalSend başlatılamadı: {ex.Message}", "Hata", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void BtnLaunchLazygit_Click(object sender, RoutedEventArgs e)
    {
        var workDir = TxtQuickCmdWorkDir.Text.Trim();
        try
        {
            if (Directory.Exists(workDir))
            {
                _rustService.LaunchInAlacritty("lazygit", "-p", workDir);
            }
            else
            {
                _rustService.LaunchInAlacritty("lazygit");
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Lazygit başlatılamadı: {ex.Message}", "Hata", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void BtnLaunchGlow_Click(object sender, RoutedEventArgs e)
    {
        var workDir = TxtQuickCmdWorkDir.Text.Trim();
        try
        {
            if (Directory.Exists(workDir))
            {
                _rustService.LaunchInAlacritty("glow", workDir);
            }
            else
            {
                _rustService.LaunchInAlacritty("glow");
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Glow başlatılamadı: {ex.Message}", "Hata", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void BtnToolGitUi_Click(object sender, RoutedEventArgs e)
    {
        var workDir = TxtQuickCmdWorkDir.Text.Trim();
        if (!Directory.Exists(workDir))
            workDir = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        try
        {
            _rustService.LaunchInAlacritty("gitui", "-d", workDir);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"GitUI başlatılamadı: {ex.Message}", "Hata", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void BtnToolMiniserve_Click(object sender, RoutedEventArgs e)
    {
        NavNetwork.IsChecked = true;
    }

    private void BtnToolTrip_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            _rustService.LaunchInAlacritty("trip", "1.1.1.1");
        }
        catch (Exception ex)
        {
            MessageBox.Show($"trippy (trip) başlatılamadı: {ex.Message}", "Hata", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void BtnToolHexyl_Click(object sender, RoutedEventArgs e)
    {
        NavDev.IsChecked = true;
    }

    private void BtnOpenAlacrittyConfig_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var cfg = _rustService.GetAlacrittyConfigPath();
            _rustService.OpenInZed(cfg);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"alacritty.toml açılamadı: {ex.Message}", "Hata", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void BtnOpenUserFolder_Click(object sender, RoutedEventArgs e)
    {
        _rustService.OpenInExplorer(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
    }

    private void BtnPickQuickCmdDir_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Terminal Çalışma Dizinini Seçin",
            InitialDirectory = Directory.Exists(TxtQuickCmdWorkDir.Text)
                ? TxtQuickCmdWorkDir.Text
                : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
        };
        if (dialog.ShowDialog(this) == true)
        {
            TxtQuickCmdWorkDir.Text = dialog.FolderName;
        }
    }

    private async void BtnActivateStarship_Click(object sender, RoutedEventArgs e)
    {
        BtnActivateStarship.IsEnabled = false;
        TxtQuickCmdOutput.Text = "PowerShell profili ($PROFILE) kontrol ediliyor...";

        try
        {
            const string starshipLine = "Invoke-Expression (&starship init powershell)";
            var (_, profileOut) = await _rustService.RunShellCommandAsync("Write-Output $PROFILE");
            var profilePath = profileOut
                .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
                .FirstOrDefault()?.Trim();

            if (string.IsNullOrWhiteSpace(profilePath))
            {
                var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                profilePath = Path.Combine(docs, "WindowsPowerShell", "Microsoft.PowerShell_profile.ps1");
            }

            var profileDir = Path.GetDirectoryName(profilePath);
            if (!string.IsNullOrEmpty(profileDir))
                Directory.CreateDirectory(profileDir);

            var existing = File.Exists(profilePath)
                ? await File.ReadAllTextAsync(profilePath, Encoding.UTF8)
                : string.Empty;

            if (existing.Contains("starship init powershell", StringComparison.OrdinalIgnoreCase))
            {
                TxtQuickCmdOutput.Text =
                    $"[ZATEN AKTİF] Starship PowerShell profilinde zaten yapılandırılmış.{Environment.NewLine}" +
                    $"Profil: {profilePath}";
            }
            else
            {
                var toAppend = (string.IsNullOrEmpty(existing) || existing.EndsWith('\n') ? string.Empty : Environment.NewLine)
                               + starshipLine + Environment.NewLine;
                await File.AppendAllTextAsync(profilePath, toAppend, Encoding.UTF8);

                TxtQuickCmdOutput.Text =
                    $"[BAŞARILI] Starship PowerShell profiline eklendi!{Environment.NewLine}" +
                    $"Profil: {profilePath}{Environment.NewLine}" +
                    $"Eklenen satır: {starshipLine}{Environment.NewLine}" +
                    $"Yeni bir PowerShell / Alacritty penceresi açtığınızda Starship otomatik aktif olur.";
            }
        }
        catch (Exception ex)
        {
            TxtQuickCmdOutput.Text = $"Starship aktivasyon hatası: {ex.Message}";
        }
        finally
        {
            BtnActivateStarship.IsEnabled = true;
        }
    }

    private async void BtnQuickSystemClean_Click(object sender, RoutedEventArgs e)
    {
        BtnQuickSystemClean.IsEnabled = false;
        TxtQuickCmdOutput.Text = "Hızlı sistem temizliği başlatıldı (%TEMP% + DNS önbelleği)...";

        try
        {
            var (deletedFiles, deletedDirs, freedBytes, skipped) = await Task.Run(() =>
            {
                var tempPath = Path.GetTempPath();
                int filesDeleted = 0;
                int dirsDeleted = 0;
                int itemsSkipped = 0;
                long bytesFreed = 0;

                if (Directory.Exists(tempPath))
                {
                    foreach (var file in Directory.EnumerateFiles(tempPath))
                    {
                        try
                        {
                            var len = new FileInfo(file).Length;
                            File.Delete(file);
                            filesDeleted++;
                            bytesFreed += len;
                        }
                        catch
                        {
                            itemsSkipped++;
                        }
                    }

                    foreach (var dir in Directory.EnumerateDirectories(tempPath))
                    {
                        try
                        {
                            Directory.Delete(dir, recursive: true);
                            dirsDeleted++;
                        }
                        catch
                        {
                            itemsSkipped++;
                        }
                    }
                }

                return (filesDeleted, dirsDeleted, bytesFreed, itemsSkipped);
            });

            string dnsSummary;
            string dnsText = string.Empty;
            if (!ElevationService.IsAdministrator())
            {
                var elevatedDns = await ElevationService.RunElevatedProcessAsync("ipconfig.exe", "/flushdns");
                dnsSummary = elevatedDns.Ok
                    ? "Başarılı (Yönetici)"
                    : elevatedDns.Cancelled
                        ? "İptal edildi (UAC reddedildi)"
                        : elevatedDns.Output;
            }
            else
            {
                var (dnsExit, dnsOut, dnsErr) = await _rustService.RunCaptureAsync("ipconfig", ["/flushdns"]);
                dnsSummary = dnsExit == 0 ? "Başarılı" : $"Çıkış kodu {dnsExit}";
                dnsText = !string.IsNullOrWhiteSpace(dnsOut) ? dnsOut.Trim() : dnsErr.Trim();
            }

            var freedMb = freedBytes / (1024d * 1024d);

            var sb = new StringBuilder();
            sb.AppendLine("[BAŞARILI] Hızlı Sistem Temizliği Tamamlandı");
            sb.AppendLine(new string('─', 56));
            sb.AppendLine($"• %TEMP% Silinen dosya   : {deletedFiles}");
            sb.AppendLine($"• %TEMP% Silinen klasör  : {deletedDirs}");
            sb.AppendLine($"• Kazanılan alan         : {freedMb:N2} MB");
            sb.AppendLine($"• Kullanımda (atlanan)   : {skipped}");
            sb.AppendLine($"• ipconfig /flushdns     : {dnsSummary}");

            if (!string.IsNullOrWhiteSpace(dnsText))
            {
                sb.AppendLine();
                sb.AppendLine(dnsText);
            }

            TxtQuickCmdOutput.Text = sb.ToString().TrimEnd();
        }
        catch (Exception ex)
        {
            TxtQuickCmdOutput.Text = $"Sistem temizliği hatası: {ex.Message}";
        }
        finally
        {
            BtnQuickSystemClean.IsEnabled = true;
        }
    }

    private async void BtnPresetCmd_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string cmd })
        {
            TxtQuickCmd.Text = cmd;
            await ExecuteQuickCommandAsync();
        }
    }

    private async void TxtQuickCmd_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            await ExecuteQuickCommandAsync();
        }
        else if (e.Key == Key.Up)
        {
            if (_cmdHistory.Count == 0)
                return;

            e.Handled = true;
            if (_cmdHistoryIndex < 0)
                _cmdHistoryIndex = _cmdHistory.Count - 1;
            else if (_cmdHistoryIndex > 0)
                _cmdHistoryIndex--;

            TxtQuickCmd.Text = _cmdHistory[_cmdHistoryIndex];
            TxtQuickCmd.CaretIndex = TxtQuickCmd.Text.Length;
        }
        else if (e.Key == Key.Down)
        {
            if (_cmdHistory.Count == 0 || _cmdHistoryIndex < 0)
                return;

            e.Handled = true;
            if (_cmdHistoryIndex < _cmdHistory.Count - 1)
            {
                _cmdHistoryIndex++;
                TxtQuickCmd.Text = _cmdHistory[_cmdHistoryIndex];
            }
            else
            {
                _cmdHistoryIndex = -1;
                TxtQuickCmd.Text = string.Empty;
            }
            TxtQuickCmd.CaretIndex = TxtQuickCmd.Text.Length;
        }
    }

    private async void BtnRunQuickCmd_Click(object sender, RoutedEventArgs e)
    {
        await ExecuteQuickCommandAsync();
    }

    private async Task ExecuteQuickCommandAsync()
    {
        var cmd = TxtQuickCmd.Text.Trim();
        if (string.IsNullOrWhiteSpace(cmd))
            return;

        if (_cmdHistory.Count == 0 || !string.Equals(_cmdHistory[^1], cmd, StringComparison.Ordinal))
        {
            _cmdHistory.Add(cmd);
        }
        _cmdHistoryIndex = -1;
        SettingsService.RecordCommandHistory(_appSettings, cmd);
        _settingsService.Save(_appSettings);

        var workDir = TxtQuickCmdWorkDir.Text.Trim();
        if (!Directory.Exists(workDir))
            workDir = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        BtnRunQuickCmd.IsEnabled = false;
        TxtQuickCmdOutput.Text = $"> [{workDir}] {cmd}{Environment.NewLine}Çalıştırılıyor...";

        try
        {
            var (exitCode, output) = await _rustService.RunShellCommandAsync(cmd, workingDirectory: workDir);
            TxtQuickCmdOutput.Text = $"> {cmd}  (çıkış kodu: {exitCode}){Environment.NewLine}{new string('─', 60)}{Environment.NewLine}{(string.IsNullOrWhiteSpace(output) ? "(çıktı yok)" : output)}";
        }
        catch (Exception ex)
        {
            TxtQuickCmdOutput.Text = $"Komut hatası: {ex.Message}";
        }
        finally
        {
            BtnRunQuickCmd.IsEnabled = true;
        }
    }

    // ==================== SYSTEM TRAY, GLOBAL HOTKEY & MINI-HUD (v4.2) ====================

    private void InitializeAppPreferenceControls()
    {
        var regEnabled = IsStartWithWindowsRegistered();
        if (_appSettings.StartWithWindows != regEnabled)
        {
            _appSettings.StartWithWindows = regEnabled;
        }

        _applyingSettings = true;
        try
        {
            ChkMinimizeToTray.IsChecked = _appSettings.MinimizeToTrayOnClose;
            ChkStartWithWindows.IsChecked = _appSettings.StartWithWindows;
            ChkShowMiniHudOnStart.IsChecked = _appSettings.ShowMiniHudOnStart;
            ChkHideMiniHudInFullscreen.IsChecked = _appSettings.HideMiniHudInFullscreen;
            CmbTheme.SelectedItem = ThemeService.CurrentTheme;
        }
        finally
        {
            _applyingSettings = false;
        }
    }

    private void CmbTheme_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_applyingSettings)
            return;

        if (CmbTheme.SelectedItem is not string selectedTheme || string.IsNullOrWhiteSpace(selectedTheme))
            return;

        ThemeService.ApplyTheme(selectedTheme);
        if (!string.Equals(_appSettings.ThemeName, ThemeService.CurrentTheme, StringComparison.Ordinal))
        {
            _appSettings.ThemeName = ThemeService.CurrentTheme;
            _settingsService.Save(_appSettings);
        }
    }

    private void InitializeAppIconAndTray()
    {
        try
        {
            _trayIcon = LoadAppIconOrFallback();
            var wpfIcon = Imaging.CreateBitmapSourceFromHIcon(
                _trayIcon.Handle,
                Int32Rect.Empty,
                BitmapSizeOptions.FromEmptyOptions());
            wpfIcon.Freeze();
            Icon = wpfIcon;

            var menu = new Forms.ContextMenuStrip
            {
                Renderer = new CatppuccinMenuRenderer(),
                ShowImageMargin = false
            };

            var itemOpen = new Forms.ToolStripMenuItem("Pencereyi Aç");
            itemOpen.Click += (_, _) => Dispatcher.Invoke(RestoreMainWindow);

            var itemHud = new Forms.ToolStripMenuItem("Mini-HUD Göster/Gizle");
            itemHud.Click += (_, _) => Dispatcher.Invoke(ToggleMiniHud);

            var itemRam = new Forms.ToolStripMenuItem("⚡ Hızlı RAM Temizle");
            itemRam.Click += (_, _) => Dispatcher.Invoke(() => _ = ExecuteRamCleanAsync(RamCleanOptions.Quick, isAuto: false, showTrayBalloon: true));

            var itemScreenOcr = new Forms.ToolStripMenuItem("📷 Ekran OCR (Ctrl+Shift+O)");
            itemScreenOcr.Click += (_, _) => Dispatcher.Invoke(() => _ = RunScreenOcrFlowAsync());

            var itemEyedropper = new Forms.ToolStripMenuItem("🎨 Renk Seçici (Ctrl+Shift+C)");
            itemEyedropper.Click += (_, _) => Dispatcher.Invoke(RunScreenEyedropperFlow);

            _trayAwakeMenu = new Forms.ToolStripMenuItem("☕ Uyanık Tut: Kapalı");
            _trayAwakeOff = new Forms.ToolStripMenuItem("Kapalı");
            _trayAwakeOff.Click += (_, _) => Dispatcher.Invoke(() => SetAwakeModeFromUi(AwakeMode.Off));
            _trayAwake30m = new Forms.ToolStripMenuItem("30 dk");
            _trayAwake30m.Click += (_, _) => Dispatcher.Invoke(() => SetAwakeModeFromUi(AwakeMode.Minutes30));
            _trayAwake2h = new Forms.ToolStripMenuItem("2 saat");
            _trayAwake2h.Click += (_, _) => Dispatcher.Invoke(() => SetAwakeModeFromUi(AwakeMode.Hours2));
            _trayAwakeIndef = new Forms.ToolStripMenuItem("Süresiz");
            _trayAwakeIndef.Click += (_, _) => Dispatcher.Invoke(() => SetAwakeModeFromUi(AwakeMode.Indefinite));
            foreach (var sub in new[] { _trayAwakeOff, _trayAwake30m, _trayAwake2h, _trayAwakeIndef })
            {
                sub.ForeColor = Drawing.Color.FromArgb(205, 214, 244);
                _trayAwakeMenu.DropDownItems.Add(sub);
            }
            if (_trayAwakeMenu.DropDown is Forms.ToolStripDropDownMenu dd)
            {
                dd.Renderer = new CatppuccinMenuRenderer();
                dd.ShowImageMargin = false;
            }

            var itemGamingMode = new Forms.ToolStripMenuItem("🎮 Oyun Modu");
            itemGamingMode.Click += (_, _) => Dispatcher.Invoke(() => _ = ApplyWorkModeFromUiAsync(WorkMode.GamingBoost, showTrayBalloon: true));

            var itemQuietMode = new Forms.ToolStripMenuItem("🔋 Sessiz Mod");
            itemQuietMode.Click += (_, _) => Dispatcher.Invoke(() => _ = ApplyWorkModeFromUiAsync(WorkMode.QuietBattery, showTrayBalloon: true));

            var itemZed = new Forms.ToolStripMenuItem("Zed Aç");
            itemZed.Click += (_, _) => Dispatcher.Invoke(() =>
            {
                try { _rustService.LaunchDetached(_rustService.GetZedExecutablePath()); } catch { }
            });

            var itemAlacritty = new Forms.ToolStripMenuItem("Alacritty Aç");
            itemAlacritty.Click += (_, _) => Dispatcher.Invoke(() =>
            {
                try { _rustService.LaunchDetached(_rustService.GetAlacrittyExecutablePath()); } catch { }
            });

            var itemYazi = new Forms.ToolStripMenuItem("Yazi Aç");
            itemYazi.Click += (_, _) => Dispatcher.Invoke(() =>
            {
                try { _rustService.LaunchInAlacritty("yazi"); } catch { }
            });

            var itemLmStudio = new Forms.ToolStripMenuItem("LM Studio Aç");
            itemLmStudio.Click += (_, _) => Dispatcher.Invoke(() => LaunchLmStudioSafe(showNotFoundDialog: false));

            var isAdmin = ElevationService.IsAdministrator();
            var itemElevate = new Forms.ToolStripMenuItem(
                isAdmin ? "🛡 Yönetici Yetkisi Aktif" : "🛡 Yönetici Olarak Yeniden Başlat")
            {
                Enabled = !isAdmin
            };
            if (!isAdmin)
            {
                itemElevate.Click += (_, _) => Dispatcher.Invoke(() => RelaunchAsAdministrator(GetActiveTabIndex()));
            }

            var itemExit = new Forms.ToolStripMenuItem("Çıkış");
            itemExit.Click += (_, _) => Dispatcher.Invoke(ExitApplicationExplicitly);

            menu.Items.Add(itemOpen);
            menu.Items.Add(itemHud);
            menu.Items.Add(itemRam);
            menu.Items.Add(itemScreenOcr);
            menu.Items.Add(itemEyedropper);
            menu.Items.Add(_trayAwakeMenu);
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add(itemGamingMode);
            menu.Items.Add(itemQuietMode);
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add(itemZed);
            menu.Items.Add(itemAlacritty);
            menu.Items.Add(itemYazi);
            menu.Items.Add(itemLmStudio);
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add(itemElevate);
            menu.Items.Add(itemExit);

            foreach (Forms.ToolStripItem item in menu.Items)
            {
                if (item is Forms.ToolStripMenuItem menuItem)
                {
                    menuItem.ForeColor = Drawing.Color.FromArgb(205, 214, 244);
                }
            }

            _notifyIcon = new Forms.NotifyIcon
            {
                Icon = _trayIcon,
                Text = "Rust Komuta Merkezi",
                ContextMenuStrip = menu,
                Visible = true
            };

            _notifyIcon.DoubleClick += (_, _) => Dispatcher.Invoke(ToggleMainWindowFromTray);
        }
        catch
        {
            // Keep application usable even if tray initialization fails in restricted environments
        }
    }

    private static Drawing.Icon LoadAppIconOrFallback()
    {
        try
        {
            var exePath = Environment.ProcessPath;
            if (!string.IsNullOrWhiteSpace(exePath) && File.Exists(exePath))
            {
                var extracted = Drawing.Icon.ExtractAssociatedIcon(exePath);
                if (extracted is not null)
                    return extracted;
            }

            var icoPath = Path.Combine(AppContext.BaseDirectory, "Assets", "app.ico");
            if (File.Exists(icoPath))
            {
                return new Drawing.Icon(icoPath);
            }
        }
        catch
        {
            // Fall back to programmatically drawn icon
        }

        return CreateCatppuccinAppIcon();
    }

    private static Drawing.Icon CreateCatppuccinAppIcon()
    {
        using var bmp = new Drawing.Bitmap(32, 32, Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (var g = Drawing.Graphics.FromImage(bmp))
        {
            g.SmoothingMode = Drawing2D.SmoothingMode.AntiAlias;
            g.TextRenderingHint = Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            g.Clear(Drawing.Color.Transparent);

            using var bgPath = CreateRoundedRectPath(new Drawing.RectangleF(1.5f, 1.5f, 29f, 29f), 7f);
            using var bgBrush = new Drawing2D.LinearGradientBrush(
                new Drawing.PointF(0, 0),
                new Drawing.PointF(32, 32),
                Drawing.Color.FromArgb(36, 39, 58),
                Drawing.Color.FromArgb(24, 24, 37));
            g.FillPath(bgBrush, bgPath);

            using var borderPen = new Drawing.Pen(Drawing.Color.FromArgb(137, 180, 250), 2f);
            g.DrawPath(borderPen, bgPath);

            using var font = new Drawing.Font("Segoe UI", 16f, Drawing.FontStyle.Bold, Drawing.GraphicsUnit.Pixel);
            using var textBrush = new Drawing.SolidBrush(Drawing.Color.FromArgb(205, 214, 244));
            using var sf = new Drawing.StringFormat
            {
                Alignment = Drawing.StringAlignment.Center,
                LineAlignment = Drawing.StringAlignment.Center
            };
            g.DrawString("R", font, textBrush, new Drawing.RectangleF(0.5f, 1.5f, 29f, 30f), sf);

            using var accentDotBrush = new Drawing.SolidBrush(Drawing.Color.FromArgb(148, 226, 213));
            g.FillEllipse(accentDotBrush, 21.5f, 20.5f, 5.5f, 5.5f);
        }

        IntPtr hIcon = bmp.GetHicon();
        try
        {
            using var tempIcon = Drawing.Icon.FromHandle(hIcon);
            return (Drawing.Icon)tempIcon.Clone();
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }

    private static Drawing2D.GraphicsPath CreateRoundedRectPath(Drawing.RectangleF bounds, float radius)
    {
        var path = new Drawing2D.GraphicsPath();
        float d = radius * 2f;
        path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
        path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
        path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
        path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_HOTKEY)
        {
            var id = wParam.ToInt32();
            if (id == HOTKEY_ID)
            {
                RestoreMainWindow();
                handled = true;
            }
            else if (id == HOTKEY_ID_OCR)
            {
                _ = RunScreenOcrFlowAsync();
                handled = true;
            }
            else if (id == HOTKEY_ID_EYEDROPPER)
            {
                RunScreenEyedropperFlow();
                handled = true;
            }
        }
        else if (msg == ClipboardHistoryService.WM_CLIPBOARDUPDATE)
        {
            _clipboardHistoryService.OnClipboardUpdate();
            handled = true;
        }

        return IntPtr.Zero;
    }

    private void ToggleMainWindowFromTray()
    {
        if (IsVisible && WindowState != WindowState.Minimized)
        {
            Hide();
        }
        else
        {
            RestoreMainWindow();
        }
    }

    private void RestoreMainWindow()
    {
        if (!IsVisible)
        {
            Show();
        }

        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        var wasTopmost = Topmost;
        Topmost = true;
        Activate();
        Topmost = wasTopmost;
        Focus();
    }

    private void ExitApplicationExplicitly()
    {
        _isExplicitExit = true;
        Application.Current.Shutdown();
    }

    private void UpdateTrayAndHudTelemetry(MonitorSnapshot snapshot)
    {
        if (_notifyIcon is not null)
        {
            var downStr = SystemMonitorService.FormatNetworkSpeed(snapshot.NetworkDownKbps);
            var upStr = SystemMonitorService.FormatNetworkSpeed(snapshot.NetworkUpKbps);
            var tip = $"RCC | CPU {snapshot.CpuPercent:0}% RAM {snapshot.RamPercent:0}% | ↓{downStr} ↑{upStr}";
            if (tip.Length > 63)
                tip = tip[..63];
            _notifyIcon.Text = tip;
        }

        if (_miniHudWindow is { IsVisible: true })
        {
            _miniHudWindow.UpdateTelemetry(snapshot);
        }
    }

    private void BtnToggleMiniHud_Click(object sender, RoutedEventArgs e)
    {
        ToggleMiniHud();
    }

    private void ToggleMiniHud()
    {
        _miniHudAutoHiddenForFullscreen = false;
        if (_miniHudWindow is { IsVisible: true })
        {
            _miniHudWindow.Hide();
            UpdateMiniHudToggleButtonVisual();
        }
        else
        {
            ShowMiniHud();
        }
    }

    private void ShowMiniHud()
    {
        if (_miniHudWindow is null)
        {
            _miniHudWindow = new MiniHudWindow(_settingsService, _appSettings);
            _miniHudWindow.QuickCleanRequested += () =>
            {
                _ = ExecuteRamCleanAsync(RamCleanOptions.Quick, isAuto: false, showTrayBalloon: true);
            };
            _miniHudWindow.RestoreMainRequested += RestoreMainWindow;
            _miniHudWindow.HudHidden += () =>
            {
                _miniHudAutoHiddenForFullscreen = false;
                UpdateMiniHudToggleButtonVisual();
            };
            _miniHudWindow.AwakeCycleRequested += CycleAwakeMode;
        }

        _miniHudWindow.Show();
        _miniHudWindow.SetRamCleaning(_ramCleaning);
        _miniHudWindow.UpdateAwakeState(_awakeService.CurrentMode, _awakeService.GetStatusText());
        if (_latestSnapshot is not null)
        {
            _miniHudWindow.UpdateTelemetry(_latestSnapshot);
        }

        UpdateMiniHudToggleButtonVisual();
    }

    private void UpdateMiniHudToggleButtonVisual()
    {
        var active = _miniHudWindow is { IsVisible: true };
        BtnToggleMiniHud.Content = active ? "● Mini-HUD" : "Mini-HUD";
        BtnToggleMiniHud.BorderBrush = (Brush)FindResource(active ? "AccentBlueBrush" : "Surface1Brush");
        BtnToggleMiniHud.Foreground = (Brush)FindResource(active ? "AccentBlueBrush" : "TextPrimaryBrush");
    }

    private void LaunchLmStudioSafe(bool showNotFoundDialog)
    {
        var path = _latestLocalAiStatus?.LmStudioPath ?? SystemOptimizerService.FindLmStudioExecutable();
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            if (showNotFoundDialog)
            {
                MessageBox.Show("LM Studio kurulu görünmüyor. https://lmstudio.ai adresinden kurabilirsiniz.", "LM Studio Bulunamadı", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            else
            {
                _notifyIcon?.ShowBalloonTip(2000, "LM Studio Bulunamadı", "LM Studio kurulu görünmüyor.", Forms.ToolTipIcon.Info);
            }
            return;
        }

        try
        {
            _rustService.LaunchDetached(path);
            TxtAiPromptStatus.Text = "LM Studio başlatılıyor...";
        }
        catch (Exception ex)
        {
            if (showNotFoundDialog)
            {
                MessageBox.Show($"LM Studio açılamadı: {ex.Message}", "Hata", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }

    private void ChkMinimizeToTray_Changed(object sender, RoutedEventArgs e)
    {
        if (_applyingSettings || !IsLoaded)
            return;

        _appSettings.MinimizeToTrayOnClose = ChkMinimizeToTray.IsChecked == true;
        _settingsService.Save(_appSettings);
        TxtAppPrefsStatus.Text = _appSettings.MinimizeToTrayOnClose
            ? "Kapatınca tepsiye küçültme aktif"
            : "Kapatınca uygulama tamamen kapanır";
    }

    private void ChkStartWithWindows_Changed(object sender, RoutedEventArgs e)
    {
        if (_applyingSettings || !IsLoaded)
            return;

        var enable = ChkStartWithWindows.IsChecked == true;
        if (SetStartWithWindowsRegistry(enable))
        {
            _appSettings.StartWithWindows = enable;
            _settingsService.Save(_appSettings);
            TxtAppPrefsStatus.Text = enable
                ? "Windows başlangıcına eklendi"
                : "Windows başlangıcından kaldırıldı";
        }
        else
        {
            _applyingSettings = true;
            try
            {
                ChkStartWithWindows.IsChecked = !enable;
            }
            finally
            {
                _applyingSettings = false;
            }
            TxtAppPrefsStatus.Text = "Başlangıç kaydı güncellenemedi";
        }
    }

    private void ChkShowMiniHudOnStart_Changed(object sender, RoutedEventArgs e)
    {
        if (_applyingSettings || !IsLoaded)
            return;

        _appSettings.ShowMiniHudOnStart = ChkShowMiniHudOnStart.IsChecked == true;
        _settingsService.Save(_appSettings);
        TxtAppPrefsStatus.Text = _appSettings.ShowMiniHudOnStart
            ? "Mini-HUD açılışta otomatik gösterilecek"
            : "Açılışta Mini-HUD kapalı";
    }

    private static bool IsStartWithWindowsRegistered()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunRegistryKeyPath, writable: false);
            return key?.GetValue(RunRegistryValueName) is string value && !string.IsNullOrWhiteSpace(value);
        }
        catch
        {
            return false;
        }
    }

    private static bool SetStartWithWindowsRegistry(bool enable)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunRegistryKeyPath, writable: true);
            if (key is null)
                return false;

            if (enable)
            {
                var exePath = Environment.ProcessPath;
                if (string.IsNullOrWhiteSpace(exePath))
                {
                    exePath = Process.GetCurrentProcess().MainModule?.FileName;
                }
                if (string.IsNullOrWhiteSpace(exePath))
                    return false;

                key.SetValue(RunRegistryValueName, $"\"{exePath}\"", RegistryValueKind.String);
            }
            else
            {
                key.DeleteValue(RunRegistryValueName, throwOnMissingValue: false);
            }

            return true;
        }
        catch
        {
            return false;
        }
    }

    private void CleanupTrayAndHotkey()
    {
        _clipboardHistoryService.Detach();

        if (_hwndSource is not null)
        {
            if (_hotkeyRegistered)
            {
                UnregisterHotKey(_hwndSource.Handle, HOTKEY_ID);
                _hotkeyRegistered = false;
            }
            if (_hotkeyOcrRegistered)
            {
                UnregisterHotKey(_hwndSource.Handle, HOTKEY_ID_OCR);
                _hotkeyOcrRegistered = false;
            }
            if (_hotkeyEyedropperRegistered)
            {
                UnregisterHotKey(_hwndSource.Handle, HOTKEY_ID_EYEDROPPER);
                _hotkeyEyedropperRegistered = false;
            }
            _hwndSource.RemoveHook(WndProc);
            _hwndSource = null;
        }

        if (_miniHudWindow is not null)
        {
            try
            {
                _miniHudWindow.Close();
            }
            catch
            {
                // Ignore during shutdown
            }
            _miniHudWindow = null;
        }

        if (_notifyIcon is not null)
        {
            _notifyIcon.Visible = false;
            _notifyIcon.ContextMenuStrip?.Dispose();
            _notifyIcon.Dispose();
            _notifyIcon = null;
        }

        if (_trayIcon is not null)
        {
            _trayIcon.Dispose();
            _trayIcon = null;
        }
    }

    // ==================== TAB 10: PAKET & MEDYA ====================

    private void SetWingetBusyState(bool busy)
    {
        _wingetBusy = busy;
        BtnScanWingetUpgrades.IsEnabled = !busy;
        BtnRefreshCatalog.IsEnabled = !busy;
        BtnUpgradeSelectedPkg.IsEnabled = !busy && GridWingetUpgrades.SelectedItem is WingetUpgradeItem;

        for (var i = 0; i < _curatedApps.Count; i++)
        {
            var item = _curatedApps[i];
            if (item.CanInstall != (!busy && !item.IsInstalled))
            {
                _curatedApps[i] = item.WithCanInstall(!busy && !item.IsInstalled);
            }
        }
    }

    private void AppendWingetLog(string message)
    {
        var stamp = DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
        if (string.IsNullOrWhiteSpace(TxtWingetOutput.Text) ||
            TxtWingetOutput.Text.StartsWith("Winget işlem günlüğü", StringComparison.Ordinal))
        {
            TxtWingetOutput.Text = $"[{stamp}] {message}";
        }
        else
        {
            TxtWingetOutput.AppendText(Environment.NewLine + $"[{stamp}] {message}");
        }
        TxtWingetOutput.ScrollToEnd();
    }

    private void GridWingetUpgrades_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        BtnUpgradeSelectedPkg.IsEnabled = !_wingetBusy && GridWingetUpgrades.SelectedItem is WingetUpgradeItem;
    }

    private async void BtnScanWingetUpgrades_Click(object sender, RoutedEventArgs e)
    {
        if (_wingetBusy)
            return;

        _wingetCts?.Cancel();
        _wingetCts = new CancellationTokenSource();
        var ct = _wingetCts.Token;

        SetWingetBusyState(true);
        TxtWingetUpgradeCount.Text = "Taranıyor...";
        TxtWingetUpgradeCount.Foreground = (Brush)FindResource("AccentYellowBrush");
        AppendWingetLog("Winget güncellemeleri taranıyor...");

        try
        {
            var items = await _wingetService.GetUpgradablePackagesAsync(ct);
            _wingetUpgrades.Clear();
            foreach (var item in items)
            {
                _wingetUpgrades.Add(item);
            }

            if (items.Count == 0)
            {
                TxtWingetUpgradeCount.Text = "0 güncelleme • Güncel";
                TxtWingetUpgradeCount.Foreground = (Brush)FindResource("AccentGreenBrush");
                AppendWingetLog("Tüm winget paketleri güncel.");
            }
            else
            {
                TxtWingetUpgradeCount.Text = $"{items.Count} güncelleme";
                TxtWingetUpgradeCount.Foreground = (Brush)FindResource("AccentPeachBrush");
                AppendWingetLog($"{items.Count} adet güncellenebilir paket bulundu.");
            }
        }
        catch (OperationCanceledException)
        {
            TxtWingetUpgradeCount.Text = "İptal edildi";
            TxtWingetUpgradeCount.Foreground = (Brush)FindResource("TextMutedBrush");
        }
        catch (Exception ex)
        {
            TxtWingetUpgradeCount.Text = "Tarama hatası";
            TxtWingetUpgradeCount.Foreground = (Brush)FindResource("AccentRedBrush");
            AppendWingetLog($"Tarama hatası: {ex.Message}");
        }
        finally
        {
            SetWingetBusyState(false);
        }
    }

    private async void BtnUpgradeSelectedPkg_Click(object sender, RoutedEventArgs e)
    {
        if (_wingetBusy || GridWingetUpgrades.SelectedItem is not WingetUpgradeItem selected)
            return;

        _wingetCts?.Cancel();
        _wingetCts = new CancellationTokenSource();
        var ct = _wingetCts.Token;

        SetWingetBusyState(true);
        AppendWingetLog($"Yükseltiliyor: {selected.Name} ({selected.Id}) {selected.CurrentVersion} → {selected.AvailableVersion}");

        try
        {
            var (ok, output) = await _wingetService.UpgradePackageAsync(selected.Id, ct);
            if (!string.IsNullOrWhiteSpace(output))
            {
                AppendWingetLog(output);
            }

            if (ok)
            {
                AppendWingetLog($"Başarıyla güncellendi: {selected.Name}");
                _wingetUpgrades.Remove(selected);
                TxtWingetUpgradeCount.Text = _wingetUpgrades.Count == 0
                    ? "0 güncelleme • Güncel"
                    : $"{_wingetUpgrades.Count} güncelleme";
                TxtWingetUpgradeCount.Foreground = (Brush)FindResource(_wingetUpgrades.Count == 0 ? "AccentGreenBrush" : "AccentPeachBrush");
            }
            else
            {
                AppendWingetLog($"Güncelleme tamamlanamadı: {selected.Id}");
            }
        }
        catch (OperationCanceledException)
        {
            AppendWingetLog("Yükseltme iptal edildi.");
        }
        catch (Exception ex)
        {
            AppendWingetLog($"Yükseltme hatası: {ex.Message}");
        }
        finally
        {
            SetWingetBusyState(false);
        }
    }

    private async Task RefreshCuratedCatalogAsync()
    {
        TxtCatalogSummary.Text = "Kontrol ediliyor...";
        try
        {
            var catalog = await Task.Run(() => _wingetService.GetCuratedCatalog(_rustService));
            _curatedApps.Clear();
            var installedCount = 0;
            foreach (var app in catalog)
            {
                if (app.IsInstalled)
                    installedCount++;

                _curatedApps.Add(new CuratedAppCardViewModel
                {
                    Name = app.Name,
                    Id = app.Id,
                    Category = app.Category,
                    Description = app.Description,
                    IsInstalled = app.IsInstalled,
                    CanInstall = !_wingetBusy && !app.IsInstalled
                });
            }

            TxtCatalogSummary.Text = $"{installedCount} / {catalog.Count} Kurulu";
        }
        catch (Exception ex)
        {
            TxtCatalogSummary.Text = "Katalog hatası";
            AppendWingetLog($"Mağaza durumu okunamadı: {ex.Message}");
        }
    }

    private async void BtnRefreshCatalog_Click(object sender, RoutedEventArgs e)
    {
        await RefreshCuratedCatalogAsync();
    }

    private async void BtnInstallCuratedApp_Click(object sender, RoutedEventArgs e)
    {
        if (_wingetBusy || sender is not Button { Tag: string pkgId } || string.IsNullOrWhiteSpace(pkgId))
            return;

        _wingetCts?.Cancel();
        _wingetCts = new CancellationTokenSource();
        var ct = _wingetCts.Token;

        SetWingetBusyState(true);
        AppendWingetLog($"Kuruluyor: {pkgId} (winget --scope machine --silent)...");

        try
        {
            var (ok, output) = await _wingetService.InstallPackageAsync(pkgId, ct);
            if (!string.IsNullOrWhiteSpace(output))
            {
                AppendWingetLog(output);
            }

            AppendWingetLog(ok
                ? $"Kurulum tamamlandı: {pkgId}"
                : $"Kurulum başarısız oldu: {pkgId}");
        }
        catch (OperationCanceledException)
        {
            AppendWingetLog("Kurulum iptal edildi.");
        }
        catch (Exception ex)
        {
            AppendWingetLog($"Kurulum hatası: {ex.Message}");
        }
        finally
        {
            SetWingetBusyState(false);
            await RefreshCuratedCatalogAsync();
        }
    }

    // ---- Card 3: FFmpeg Hızlı Dönüştürücü ----

    private string ResolvePreferredFfmpegPath()
    {
        const string wingetFfmpeg = @"C:\Program Files\WinGet\Links\ffmpeg.exe";
        if (File.Exists(wingetFfmpeg))
            return wingetFfmpeg;

        return _rustService.ResolveExecutable("ffmpeg") ?? "ffmpeg";
    }

    private void DropZoneFfmpeg_DragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            e.Effects = DragDropEffects.Copy;
            DropZoneFfmpeg.BorderBrush = (Brush)FindResource("AccentBlueBrush");
        }
        else
        {
            e.Effects = DragDropEffects.None;
        }
        e.Handled = true;
    }

    private void DropZoneFfmpeg_DragLeave(object sender, DragEventArgs e)
    {
        DropZoneFfmpeg.BorderBrush = (Brush)FindResource("Surface1Brush");
    }

    private void DropZoneFfmpeg_Drop(object sender, DragEventArgs e)
    {
        DropZoneFfmpeg.BorderBrush = (Brush)FindResource("Surface1Brush");
        if (e.Data.GetDataPresent(DataFormats.FileDrop) &&
            e.Data.GetData(DataFormats.FileDrop) is string[] files &&
            files.Length > 0 &&
            File.Exists(files[0]))
        {
            TxtFfmpegSource.Text = files[0];
            TxtFfmpegStatus.Text = $"Seçildi: {Path.GetFileName(files[0])}";
            TxtFfmpegStatus.Foreground = (Brush)FindResource("AccentBlueBrush");
        }
        e.Handled = true;
    }

    private void BtnPickFfmpegSource_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Dönüştürülecek Medya Dosyasını Seçin",
            Filter = "Medya Dosyaları|*.mp4;*.mkv;*.mov;*.avi;*.webm;*.wmv;*.mp3;*.wav;*.flac;*.m4a;*.ogg;*.aac;*.png;*.jpg;*.jpeg;*.webp;*.bmp;*.gif|Tüm Dosyalar|*.*"
        };

        if (dialog.ShowDialog(this) == true)
        {
            TxtFfmpegSource.Text = dialog.FileName;
            TxtFfmpegStatus.Text = $"Seçildi: {Path.GetFileName(dialog.FileName)}";
            TxtFfmpegStatus.Foreground = (Brush)FindResource("AccentBlueBrush");
        }
    }

    private async void BtnRunFfmpeg_Click(object sender, RoutedEventArgs e)
    {
        var sourcePath = TxtFfmpegSource.Text.Trim().Trim('"');
        if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath))
        {
            TxtFfmpegStatus.Text = "Geçerli bir kaynak dosya seçin";
            TxtFfmpegStatus.Foreground = (Brush)FindResource("AccentRedBrush");
            return;
        }

        var formatTag = (CmbFfmpegFormat.SelectedItem as ComboBoxItem)?.Tag as string ?? "mp4";
        var sourceDir = Path.GetDirectoryName(sourcePath) ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var baseName = Path.GetFileNameWithoutExtension(sourcePath);
        var sourceExt = Path.GetExtension(sourcePath).TrimStart('.');
        var targetExt = formatTag;

        var outFileName = string.Equals(sourceExt, targetExt, StringComparison.OrdinalIgnoreCase)
            ? $"{baseName}_converted.{targetExt}"
            : $"{baseName}.{targetExt}";
        var outputPath = Path.Combine(sourceDir, outFileName);

        var args = formatTag switch
        {
            "mp4" => new[] { "-y", "-nostdin", "-i", sourcePath, "-c:v", "libx264", "-preset", "medium", "-crf", "23", "-c:a", "aac", "-b:a", "192k", "-movflags", "+faststart", outputPath },
            "mp3" => new[] { "-y", "-nostdin", "-i", sourcePath, "-vn", "-c:a", "libmp3lame", "-b:a", "320k", outputPath },
            "wav" => new[] { "-y", "-nostdin", "-i", sourcePath, "-vn", "-c:a", "pcm_s16le", outputPath },
            "gif" => new[] { "-y", "-nostdin", "-i", sourcePath, "-vf", "fps=15,scale=640:-1:flags=lanczos", "-loop", "0", outputPath },
            "webp" => new[] { "-y", "-nostdin", "-i", sourcePath, "-c:v", "libwebp", "-q:v", "85", outputPath },
            "png" => new[] { "-y", "-nostdin", "-i", sourcePath, "-vframes", "1", outputPath },
            _ => new[] { "-y", "-nostdin", "-i", sourcePath, outputPath }
        };

        var ffmpegExe = ResolvePreferredFfmpegPath();

        _ffmpegCts?.Cancel();
        _ffmpegCts = new CancellationTokenSource();
        var ct = _ffmpegCts.Token;

        BtnRunFfmpeg.IsEnabled = false;
        BtnStopFfmpeg.IsEnabled = true;
        TxtFfmpegStatus.Text = $"Dönüştürülüyor → {Path.GetFileName(outputPath)}";
        TxtFfmpegStatus.Foreground = (Brush)FindResource("AccentYellowBrush");
        TxtFfmpegOutput.Text = $"> \"{ffmpegExe}\" → {Path.GetFileName(outputPath)}{Environment.NewLine}";

        var lines = new Queue<string>();
        void PushLine(string line)
        {
            if (string.IsNullOrWhiteSpace(line))
                return;

            Dispatcher.BeginInvoke(() =>
            {
                lines.Enqueue(line);
                while (lines.Count > 60)
                    lines.Dequeue();

                TxtFfmpegOutput.Text = string.Join(Environment.NewLine, lines);
                TxtFfmpegOutput.ScrollToEnd();
            });
        }

        try
        {
            var exitCode = await _rustService.RunStreamingAsync(
                ffmpegExe,
                args,
                PushLine,
                PushLine,
                sourceDir,
                cancellationToken: ct);

            if (ct.IsCancellationRequested)
            {
                TxtFfmpegStatus.Text = "Dönüştürme durduruldu";
                TxtFfmpegStatus.Foreground = (Brush)FindResource("TextMutedBrush");
            }
            else if (exitCode == 0 && File.Exists(outputPath))
            {
                _lastFfmpegOutputPath = outputPath;
                TxtFfmpegStatus.Text = $"Tamamlandı: {Path.GetFileName(outputPath)}";
                TxtFfmpegStatus.Foreground = (Brush)FindResource("AccentGreenBrush");
            }
            else
            {
                TxtFfmpegStatus.Text = $"Hata kodu: {exitCode}";
                TxtFfmpegStatus.Foreground = (Brush)FindResource("AccentRedBrush");
            }
        }
        catch (Exception ex)
        {
            TxtFfmpegStatus.Text = "FFmpeg çalıştırılamadı";
            TxtFfmpegStatus.Foreground = (Brush)FindResource("AccentRedBrush");
            TxtFfmpegOutput.Text = $"Hata: {ex.Message}";
        }
        finally
        {
            BtnRunFfmpeg.IsEnabled = true;
            BtnStopFfmpeg.IsEnabled = false;
        }
    }

    private void BtnStopFfmpeg_Click(object sender, RoutedEventArgs e)
    {
        _ffmpegCts?.Cancel();
    }

    private void BtnOpenFfmpegFolder_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(_lastFfmpegOutputPath) && File.Exists(_lastFfmpegOutputPath))
        {
            _rustService.OpenInExplorer(_lastFfmpegOutputPath);
            return;
        }

        var sourcePath = TxtFfmpegSource.Text.Trim().Trim('"');
        if (!string.IsNullOrWhiteSpace(sourcePath) && File.Exists(sourcePath))
        {
            _rustService.OpenInExplorer(sourcePath);
            return;
        }

        var downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        _rustService.OpenInExplorer(downloads);
    }

    // ---- Card 4: yt-dlp Hızlı İndirici ----

    private string ResolvePreferredYtDlpPath()
    {
        const string wingetYtDlp = @"C:\Program Files\WinGet\Links\yt-dlp.exe";
        if (File.Exists(wingetYtDlp))
            return wingetYtDlp;

        return _rustService.ResolveExecutable("yt-dlp") ?? "yt-dlp";
    }

    private void BtnPickYtDlpFolder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "yt-dlp İndirme Klasörünü Seçin",
            InitialDirectory = Directory.Exists(TxtYtDlpOutputDir.Text)
                ? TxtYtDlpOutputDir.Text
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads")
        };

        if (dialog.ShowDialog(this) == true)
        {
            TxtYtDlpOutputDir.Text = dialog.FolderName;
        }
    }

    private void BtnOpenYtDlpFolder_Click(object sender, RoutedEventArgs e)
    {
        var dir = TxtYtDlpOutputDir.Text.Trim();
        if (Directory.Exists(dir))
        {
            _rustService.OpenInExplorer(dir);
        }
        else
        {
            var downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
            _rustService.OpenInExplorer(downloads);
        }
    }

    private async void BtnRunYtDlp_Click(object sender, RoutedEventArgs e)
    {
        var url = TxtYtDlpUrl.Text.Trim();
        if (string.IsNullOrWhiteSpace(url) ||
            (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
             !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)))
        {
            TxtYtDlpStatus.Text = "Geçerli bir http(s) URL girin";
            TxtYtDlpStatus.Foreground = (Brush)FindResource("AccentRedBrush");
            return;
        }

        var outputDir = TxtYtDlpOutputDir.Text.Trim();
        if (string.IsNullOrWhiteSpace(outputDir))
        {
            outputDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
            TxtYtDlpOutputDir.Text = outputDir;
        }

        try
        {
            Directory.CreateDirectory(outputDir);
        }
        catch (Exception ex)
        {
            TxtYtDlpStatus.Text = "Klasör oluşturulamadı";
            TxtYtDlpStatus.Foreground = (Brush)FindResource("AccentRedBrush");
            TxtYtDlpOutput.Text = ex.Message;
            return;
        }

        var modeTag = (CmbYtDlpMode.SelectedItem as ComboBoxItem)?.Tag as string ?? "mp4";
        var ytDlpExe = ResolvePreferredYtDlpPath();
        var args = new List<string>
        {
            "--newline",
            "--no-color"
        };

        const string wingetFfmpeg = @"C:\Program Files\WinGet\Links\ffmpeg.exe";
        if (File.Exists(wingetFfmpeg))
        {
            args.Add("--ffmpeg-location");
            args.Add(@"C:\Program Files\WinGet\Links");
        }

        if (string.Equals(modeTag, "mp3", StringComparison.OrdinalIgnoreCase))
        {
            args.Add("-x");
            args.Add("--audio-format");
            args.Add("mp3");
            args.Add("--audio-quality");
            args.Add("0");
        }
        else
        {
            args.Add("-f");
            args.Add("bv*+ba/b");
            args.Add("--merge-output-format");
            args.Add("mp4");
        }

        args.Add("-P");
        args.Add(outputDir);
        args.Add("-o");
        args.Add("%(title)s.%(ext)s");
        args.Add(url);

        _ytDlpCts?.Cancel();
        _ytDlpCts = new CancellationTokenSource();
        var ct = _ytDlpCts.Token;

        BtnRunYtDlp.IsEnabled = false;
        BtnStopYtDlp.IsEnabled = true;
        TxtYtDlpStatus.Text = "İndiriliyor...";
        TxtYtDlpStatus.Foreground = (Brush)FindResource("AccentYellowBrush");
        TxtYtDlpOutput.Text = $"> yt-dlp ({modeTag.ToUpperInvariant()}) → {url}{Environment.NewLine}";

        var lines = new Queue<string>();
        void PushLine(string line)
        {
            if (string.IsNullOrWhiteSpace(line))
                return;

            var cleaned = AnsiEscapeRegex.Replace(line, string.Empty);
            Dispatcher.BeginInvoke(() =>
            {
                lines.Enqueue(cleaned);
                while (lines.Count > 80)
                    lines.Dequeue();

                TxtYtDlpOutput.Text = string.Join(Environment.NewLine, lines);
                TxtYtDlpOutput.ScrollToEnd();
            });
        }

        try
        {
            var exitCode = await _rustService.RunStreamingAsync(
                ytDlpExe,
                args,
                PushLine,
                PushLine,
                outputDir,
                cancellationToken: ct);

            if (ct.IsCancellationRequested)
            {
                TxtYtDlpStatus.Text = "İndirme durduruldu";
                TxtYtDlpStatus.Foreground = (Brush)FindResource("TextMutedBrush");
            }
            else if (exitCode == 0)
            {
                TxtYtDlpStatus.Text = "İndirme tamamlandı ✓";
                TxtYtDlpStatus.Foreground = (Brush)FindResource("AccentGreenBrush");
            }
            else
            {
                TxtYtDlpStatus.Text = $"Hata kodu: {exitCode}";
                TxtYtDlpStatus.Foreground = (Brush)FindResource("AccentRedBrush");
            }
        }
        catch (Exception ex)
        {
            TxtYtDlpStatus.Text = "yt-dlp çalıştırılamadı";
            TxtYtDlpStatus.Foreground = (Brush)FindResource("AccentRedBrush");
            TxtYtDlpOutput.Text = $"Hata: {ex.Message}";
        }
        finally
        {
            BtnRunYtDlp.IsEnabled = true;
            BtnStopYtDlp.IsEnabled = false;
        }
    }

    private void BtnStopYtDlp_Click(object sender, RoutedEventArgs e)
    {
        _ytDlpCts?.Cancel();
    }

    // ---- Card 5: Sistem Özeti (fastfetch) ----

    private string ResolvePreferredFastfetchPath()
    {
        const string wingetFastfetch = @"C:\Program Files\WinGet\Links\fastfetch.exe";
        if (File.Exists(wingetFastfetch))
            return wingetFastfetch;

        return _rustService.ResolveExecutable("fastfetch") ?? "fastfetch";
    }

    private async void BtnRunFastfetch_Click(object sender, RoutedEventArgs e)
    {
        BtnRunFastfetch.IsEnabled = false;
        TxtFastfetchOutput.Text = "fastfetch çalıştırılıyor...";

        try
        {
            var exe = ResolvePreferredFastfetchPath();
            var (exitCode, stdout, stderr) = await _rustService.RunCaptureAsync(
                exe,
                new[] { "--logo", "none", "--pipe" });

            var combined = !string.IsNullOrWhiteSpace(stdout) ? stdout : stderr;
            var cleaned = AnsiEscapeRegex.Replace(combined, string.Empty).Trim();

            TxtFastfetchOutput.Text = !string.IsNullOrWhiteSpace(cleaned)
                ? cleaned
                : (exitCode == 0 ? "Çıktı boş." : $"fastfetch hata kodu {exitCode} ile sonlandı.");
        }
        catch (Exception ex)
        {
            TxtFastfetchOutput.Text = $"fastfetch çalıştırılamadı: {ex.Message}";
        }
        finally
        {
            BtnRunFastfetch.IsEnabled = true;
        }
    }

    private void BtnCopyFastfetch_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(TxtFastfetchOutput.Text))
        {
            Clipboard.SetText(TxtFastfetchOutput.Text);
        }
    }

    // ==================== TAB 11: OTOMASYON (Modlar • Zamanlayıcı • Makrolar) ====================

    private void InitializeAutomationControls()
    {
        _applyingSettings = true;
        try
        {
            _savedMacros.Clear();
            foreach (var macro in _appSettings.SavedMacros)
            {
                _savedMacros.Add(macro);
            }
            UpdateMacroCountText();

            var minutes = _appSettings.ScheduledRamCleanMinutes;
            CmbScheduledRamClean.SelectedIndex = minutes switch
            {
                15 => 1,
                30 => 2,
                60 => 3,
                _ => 0
            };
            ConfigureScheduledRamTimer(minutes);
        }
        finally
        {
            _applyingSettings = false;
        }
    }

    private void UpdateMacroCountText()
    {
        TxtMacroCount.Text = $"{_savedMacros.Count} makro";
    }

    private void SetWorkModeButtonsEnabled(bool enabled)
    {
        BtnWorkModeGaming.IsEnabled = enabled;
        BtnWorkModeDev.IsEnabled = enabled;
        BtnWorkModeQuiet.IsEnabled = enabled;
        BtnWorkModeLocalAi.IsEnabled = enabled;
    }

    private async Task ApplyWorkModeFromUiAsync(WorkMode mode, bool showTrayBalloon = false)
    {
        if (_workModeRunning)
            return;

        _workModeRunning = true;
        SetWorkModeButtonsEnabled(false);

        TxtWorkModeSummary.Text = "Çalışma modu uygulanıyor...";
        TxtWorkModeSummary.Foreground = (Brush)FindResource("AccentTealBrush");
        TxtWorkModeSteps.Text = "Güç planı ve sistem optimizasyon adımları çalıştırılıyor...";

        try
        {
            var result = await _automationService.ApplyWorkModeAsync(mode, _optimizerService, _memoryCleaner);

            if (mode == WorkMode.GamingBoost && ChkGamingOpenMiniHud.IsChecked == true)
            {
                ShowMiniHud();
                result.StepsExecuted.Add("Mini-HUD açıldı.");
            }
            else if (mode == WorkMode.DevWorkspace)
            {
                try
                {
                    _rustService.LaunchDetached(_rustService.GetZedExecutablePath());
                    result.StepsExecuted.Add("Zed editörü başlatıldı.");
                }
                catch (Exception ex)
                {
                    result.StepsExecuted.Add($"Zed başlatılamadı: {ex.Message}");
                }

                try
                {
                    _rustService.LaunchDetached(_rustService.GetAlacrittyExecutablePath());
                    result.StepsExecuted.Add("Alacritty terminali başlatıldı.");
                }
                catch (Exception ex)
                {
                    result.StepsExecuted.Add($"Alacritty başlatılamadı: {ex.Message}");
                }
            }
            else if (mode == WorkMode.LocalAiBoost)
            {
                LaunchLmStudioSafe(showNotFoundDialog: false);
                result.StepsExecuted.Add("LM Studio başlatma isteği gönderildi.");
            }

            var timestamp = DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
            TxtWorkModeSummary.Text = $"[{timestamp}] {result.Summary}";
            TxtWorkModeSummary.Foreground = (Brush)FindResource(result.Success ? "AccentGreenBrush" : "AccentPeachBrush");
            TxtWorkModeSteps.Text = result.StepsExecuted.Count > 0
                ? string.Join(Environment.NewLine, result.StepsExecuted.Select(s => $"• {s}"))
                : "Çalıştırılan adım yok.";

            if (showTrayBalloon)
            {
                _notifyIcon?.ShowBalloonTip(
                    2500,
                    result.ModeName,
                    result.Summary,
                    result.Success ? Forms.ToolTipIcon.Info : Forms.ToolTipIcon.Warning);
            }

            await RefreshSystemMonitorAsync();
        }
        catch (Exception ex)
        {
            TxtWorkModeSummary.Text = $"Çalışma modu uygulanırken hata oluştu: {ex.Message}";
            TxtWorkModeSummary.Foreground = (Brush)FindResource("AccentRedBrush");
            TxtWorkModeSteps.Text = ex.Message;
        }
        finally
        {
            _workModeRunning = false;
            SetWorkModeButtonsEnabled(true);
        }
    }

    private async void BtnWorkModeGaming_Click(object sender, RoutedEventArgs e)
    {
        await ApplyWorkModeFromUiAsync(WorkMode.GamingBoost);
    }

    private async void BtnWorkModeDev_Click(object sender, RoutedEventArgs e)
    {
        await ApplyWorkModeFromUiAsync(WorkMode.DevWorkspace);
    }

    private async void BtnWorkModeQuiet_Click(object sender, RoutedEventArgs e)
    {
        await ApplyWorkModeFromUiAsync(WorkMode.QuietBattery);
    }

    private async void BtnWorkModeLocalAi_Click(object sender, RoutedEventArgs e)
    {
        await ApplyWorkModeFromUiAsync(WorkMode.LocalAiBoost);
    }

    private void CmbScheduledRamClean_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_applyingSettings || !IsLoaded)
            return;

        if (CmbScheduledRamClean.SelectedItem is ComboBoxItem { Tag: string tagStr } &&
            int.TryParse(tagStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out var minutes))
        {
            _appSettings.ScheduledRamCleanMinutes = minutes;
            _settingsService.Save(_appSettings);
            ConfigureScheduledRamTimer(minutes);
        }
    }

    private void ConfigureScheduledRamTimer(int minutes)
    {
        _scheduledRamTimer.Stop();
        if (minutes is 15 or 30 or 60)
        {
            _scheduledRamTimer.Interval = TimeSpan.FromMinutes(minutes);
            _scheduledRamTimer.Start();
            TxtScheduledRamStatus.Text = $"Etkin — Her {minutes} dakikada bir otomatik RAM temizliği çalışacak.";
            TxtScheduledRamStatus.Foreground = (Brush)FindResource("AccentGreenBrush");
        }
        else
        {
            TxtScheduledRamStatus.Text = "Zamanlanmış otomatik bellek temizliği kapalı.";
            TxtScheduledRamStatus.Foreground = (Brush)FindResource("TextSubtextBrush");
        }
    }

    private async Task RunScheduledRamCleanAsync()
    {
        try
        {
            await ExecuteRamCleanAsync(RamCleanOptions.Quick, isAuto: true);
            var timestamp = DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
            if (_appSettings.ScheduledRamCleanMinutes > 0)
            {
                TxtScheduledRamStatus.Text = $"Etkin (Her {_appSettings.ScheduledRamCleanMinutes} dk) • Son çalışma: {timestamp}";
                TxtScheduledRamStatus.Foreground = (Brush)FindResource("AccentGreenBrush");
            }
        }
        catch
        {
            // Keep scheduled background RAM clean silent on transient failures
        }
    }

    private void BtnAddMacro_Click(object sender, RoutedEventArgs e)
    {
        var name = TxtMacroName.Text.Trim();
        var command = TxtMacroCommand.Text.Trim();
        var category = TxtMacroCategory.Text.Trim();
        if (string.IsNullOrWhiteSpace(category))
            category = "Genel";

        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(command))
        {
            MessageBox.Show("Lütfen hem makro adını hem de çalıştırılacak komutu girin.", "Eksik Bilgi", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var item = new SavedMacroItem
        {
            Id = Guid.NewGuid().ToString("N"),
            Name = name,
            Command = command,
            Category = category,
            WorkingDirectory = string.Empty
        };

        _savedMacros.Add(item);
        SyncMacrosToSettings();

        TxtMacroName.Clear();
        TxtMacroCommand.Clear();
        TxtMacroOutput.Text = $"Yeni makro eklendi: {item.Name} ({item.Category})";
    }

    private async void BtnRunMacro_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: SavedMacroItem macro })
            return;

        if (_macroRunning)
        {
            TxtMacroOutput.Text = "Başka bir makro şu anda çalışıyor, lütfen tamamlanmasını bekleyin...";
            return;
        }

        _macroRunning = true;
        var workDir = !string.IsNullOrWhiteSpace(macro.WorkingDirectory) && Directory.Exists(macro.WorkingDirectory)
            ? macro.WorkingDirectory
            : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        TxtMacroOutput.Text = $"> [{macro.Name}] {macro.Command}{Environment.NewLine}Çalıştırılıyor...";

        try
        {
            var (exitCode, output) = await _rustService.RunShellCommandAsync(macro.Command, workingDirectory: workDir);
            var cleaned = AnsiEscapeRegex.Replace(output ?? string.Empty, string.Empty).Trim();
            var timestamp = DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
            TxtMacroOutput.Text =
                $"[{timestamp}] > {macro.Name} (çıkış kodu: {exitCode}){Environment.NewLine}" +
                $"{new string('─', 60)}{Environment.NewLine}" +
                (string.IsNullOrWhiteSpace(cleaned) ? "(çıktı yok)" : cleaned);
        }
        catch (Exception ex)
        {
            TxtMacroOutput.Text = $"Makro çalıştırma hatası ({macro.Name}): {ex.Message}";
        }
        finally
        {
            _macroRunning = false;
        }
    }

    private void BtnDeleteMacro_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: SavedMacroItem macro })
            return;

        _savedMacros.Remove(macro);
        SyncMacrosToSettings();
        TxtMacroOutput.Text = $"Makro silindi: {macro.Name}";
    }

    private void BtnClearMacroOutput_Click(object sender, RoutedEventArgs e)
    {
        TxtMacroOutput.Clear();
    }

    private void SyncMacrosToSettings()
    {
        _appSettings.SavedMacros = _savedMacros.ToList();
        _settingsService.Save(_appSettings);
        UpdateMacroCountText();
    }

    // ==================== TAB 12: HIZLI ARAÇLAR (Mikro Geliştirici Kutusu) ====================

    private void InitializeMicroToolsDefaults()
    {
        TxtPasswordResult.Text = MicroToolsService.GeneratePassword(20, true, true, true, true);
        var nowUnix = DateTimeOffset.Now.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        TxtTimestampInput.Text = nowUnix;
        var ts = MicroToolsService.ConvertTimestamp(nowUnix);
        TxtTimestampOutput.Text = ts.Ok ? ts.Result : ts.Error;
        UpdateHexColorConversion();
        EvaluateRegexLive();
        ExplainCronLive();
    }

    private void BtnGeneratePassword_Click(object sender, RoutedEventArgs e)
    {
        var length = 20;
        if (CmbPasswordLength.SelectedItem is ComboBoxItem { Tag: string tagStr } &&
            int.TryParse(tagStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
        {
            length = parsed;
        }

        var upper = ChkPwdUpper.IsChecked == true;
        var lower = ChkPwdLower.IsChecked == true;
        var digits = ChkPwdDigits.IsChecked == true;
        var symbols = ChkPwdSymbols.IsChecked == true;

        TxtPasswordResult.Text = MicroToolsService.GeneratePassword(length, upper, lower, digits, symbols);
        TxtPasswordStatus.Text = $"{length} karakterli kriptografik şifre üretildi";
        TxtPasswordStatus.Foreground = (Brush)FindResource("AccentGreenBrush");
    }

    private void BtnGenerateUuid_Click(object sender, RoutedEventArgs e)
    {
        TxtPasswordResult.Text = MicroToolsService.GenerateUuid();
        TxtPasswordStatus.Text = "Yeni UUID v4 üretildi";
        TxtPasswordStatus.Foreground = (Brush)FindResource("AccentBlueBrush");
    }

    private void BtnCopyPasswordResult_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(TxtPasswordResult.Text))
            return;

        Clipboard.SetText(TxtPasswordResult.Text);
        TxtPasswordStatus.Text = "Panoya kopyalandı ✓";
        TxtPasswordStatus.Foreground = (Brush)FindResource("AccentTealBrush");
    }

    private void SetTransformBadge(bool ok, string message)
    {
        TxtTransformStatus.Text = message;
        var brush = (Brush)FindResource(ok ? "AccentGreenBrush" : "AccentRedBrush");
        TxtTransformStatus.Foreground = brush;
        BadgeTransformStatus.BorderBrush = brush;
    }

    private void BtnJsonPretty_Click(object sender, RoutedEventArgs e)
    {
        var (ok, output, error) = MicroToolsService.FormatJson(TxtTransformInput.Text, indented: true);
        if (ok)
        {
            TxtTransformOutput.Text = output;
            SetTransformBadge(true, "Geçerli JSON ✓");
        }
        else
        {
            TxtTransformOutput.Text = error;
            SetTransformBadge(false, "Geçersiz JSON ✕");
        }
    }

    private void BtnJsonCompact_Click(object sender, RoutedEventArgs e)
    {
        var (ok, output, error) = MicroToolsService.FormatJson(TxtTransformInput.Text, indented: false);
        if (ok)
        {
            TxtTransformOutput.Text = output;
            SetTransformBadge(true, "JSON Sıkıştırıldı ✓");
        }
        else
        {
            TxtTransformOutput.Text = error;
            SetTransformBadge(false, "Geçersiz JSON ✕");
        }
    }

    private void BtnBase64Encode_Click(object sender, RoutedEventArgs e)
    {
        var encoded = MicroToolsService.Base64Encode(TxtTransformInput.Text);
        TxtTransformOutput.Text = encoded;
        SetTransformBadge(true, "Base64 Kodlandı ✓");
    }

    private void BtnBase64Decode_Click(object sender, RoutedEventArgs e)
    {
        var (ok, output, error) = MicroToolsService.Base64Decode(TxtTransformInput.Text);
        if (ok)
        {
            TxtTransformOutput.Text = output;
            SetTransformBadge(true, "Base64 Çözüldü ✓");
        }
        else
        {
            TxtTransformOutput.Text = error;
            SetTransformBadge(false, "Geçersiz Base64 ✕");
        }
    }

    private void BtnUrlEncode_Click(object sender, RoutedEventArgs e)
    {
        TxtTransformOutput.Text = MicroToolsService.UrlEncode(TxtTransformInput.Text);
        SetTransformBadge(true, "URL Kodlandı ✓");
    }

    private void BtnUrlDecode_Click(object sender, RoutedEventArgs e)
    {
        TxtTransformOutput.Text = MicroToolsService.UrlDecode(TxtTransformInput.Text);
        SetTransformBadge(true, "URL Çözüldü ✓");
    }

    private void BtnCopyTransformOutput_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(TxtTransformOutput.Text))
            return;

        Clipboard.SetText(TxtTransformOutput.Text);
        SetTransformBadge(true, "Panoya kopyalandı ✓");
    }

    private void BorderHashDropZone_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop)
            ? DragDropEffects.Copy
            : DragDropEffects.None;
        e.Handled = true;
    }

    private async void BorderHashDropZone_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0 && File.Exists(files[0]))
        {
            await ComputeFileHashFromUiAsync(files[0]);
        }
    }

    private async void BtnPickHashFile_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Hash hesaplanacak dosyayı seçin",
            Filter = "Tüm Dosyalar (*.*)|*.*"
        };

        if (dialog.ShowDialog(this) == true && File.Exists(dialog.FileName))
        {
            await ComputeFileHashFromUiAsync(dialog.FileName);
        }
    }

    private async Task ComputeFileHashFromUiAsync(string filePath)
    {
        _hashCts?.Cancel();
        _hashCts?.Dispose();
        _hashCts = new CancellationTokenSource();
        var ct = _hashCts.Token;

        TxtHashSourceInfo.Text = $"Hesaplanıyor: {Path.GetFileName(filePath)}...";
        TxtHashSourceInfo.Foreground = (Brush)FindResource("AccentTealBrush");

        try
        {
            var (sha256, sha1, md5) = await MicroToolsService.ComputeFileHashesAsync(filePath, ct);
            TxtHashSha256.Text = sha256;
            TxtHashSha1.Text = sha1;
            TxtHashMd5.Text = md5;
            TxtHashSourceInfo.Text = $"Dosya: {Path.GetFileName(filePath)}";
            TxtHashSourceInfo.Foreground = (Brush)FindResource("AccentGreenBrush");
            UpdateHashComparisonBadge();
        }
        catch (OperationCanceledException)
        {
            // Superseded by a newer file hash request
        }
        catch (Exception ex)
        {
            TxtHashSourceInfo.Text = $"Hata: {ex.Message}";
            TxtHashSourceInfo.Foreground = (Brush)FindResource("AccentRedBrush");
        }
    }

    private void TxtHashTextInput_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!IsLoaded)
            return;

        ComputeTextHashesFromUi();
    }

    private void BtnComputeTextHash_Click(object sender, RoutedEventArgs e)
    {
        ComputeTextHashesFromUi();
    }

    private void ComputeTextHashesFromUi()
    {
        var text = TxtHashTextInput.Text ?? string.Empty;
        var (sha256, sha1, md5) = MicroToolsService.ComputeTextHashes(text);
        TxtHashSha256.Text = sha256;
        TxtHashSha1.Text = sha1;
        TxtHashMd5.Text = md5;
        TxtHashSourceInfo.Text = $"Metin ({text.Length} karakter)";
        TxtHashSourceInfo.Foreground = (Brush)FindResource("AccentBlueBrush");
        UpdateHashComparisonBadge();
    }

    private void BtnCopyHash_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string kind })
            return;

        var value = kind switch
        {
            "SHA256" => TxtHashSha256.Text,
            "SHA1" => TxtHashSha1.Text,
            "MD5" => TxtHashMd5.Text,
            _ => string.Empty
        };

        if (!string.IsNullOrWhiteSpace(value))
        {
            Clipboard.SetText(value);
            TxtHashSourceInfo.Text = $"{kind} panoya kopyalandı ✓";
            TxtHashSourceInfo.Foreground = (Brush)FindResource("AccentTealBrush");
        }
    }

    private void TxtExpectedHash_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!IsLoaded)
            return;

        UpdateHashComparisonBadge();
    }

    private void UpdateHashComparisonBadge()
    {
        var expected = TxtExpectedHash.Text?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(expected))
        {
            TxtHashCompareResult.Text = "Bekleniyor";
            TxtHashCompareResult.Foreground = (Brush)FindResource("TextMutedBrush");
            BadgeHashCompare.BorderBrush = (Brush)FindResource("Surface1Brush");
            return;
        }

        var matched =
            MicroToolsService.CompareHash(TxtHashSha256.Text, expected) ||
            MicroToolsService.CompareHash(TxtHashSha1.Text, expected) ||
            MicroToolsService.CompareHash(TxtHashMd5.Text, expected);

        if (matched)
        {
            TxtHashCompareResult.Text = "Eşleşiyor ✓";
            var green = (Brush)FindResource("AccentGreenBrush");
            TxtHashCompareResult.Foreground = green;
            BadgeHashCompare.BorderBrush = green;
        }
        else
        {
            TxtHashCompareResult.Text = "Eşleşmiyor ✕";
            var red = (Brush)FindResource("AccentRedBrush");
            TxtHashCompareResult.Foreground = red;
            BadgeHashCompare.BorderBrush = red;
        }
    }

    private void BtnTimestampNow_Click(object sender, RoutedEventArgs e)
    {
        TxtTimestampInput.Text = DateTimeOffset.Now.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        ConvertTimestampFromUi();
    }

    private void BtnConvertTimestamp_Click(object sender, RoutedEventArgs e)
    {
        ConvertTimestampFromUi();
    }

    private void ConvertTimestampFromUi()
    {
        var (ok, result, error) = MicroToolsService.ConvertTimestamp(TxtTimestampInput.Text);
        TxtTimestampOutput.Text = ok ? result : error;
        TxtTimestampOutput.Foreground = (Brush)FindResource(ok ? "TextPrimaryBrush" : "AccentRedBrush");
    }

    private void TxtHexColorInput_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!IsLoaded)
            return;

        UpdateHexColorConversion();
    }

    private void BtnConvertHexColor_Click(object sender, RoutedEventArgs e)
    {
        UpdateHexColorConversion();
    }

    private void UpdateHexColorConversion()
    {
        var (ok, r, g, b, cssRgb, cssHsl, error) = MicroToolsService.ConvertHexColor(TxtHexColorInput.Text);
        if (ok)
        {
            BorderColorSwatch.Background = new SolidColorBrush(Color.FromRgb((byte)r, (byte)g, (byte)b));
            TxtColorRgb.Text = cssRgb;
            TxtColorHsl.Text = cssHsl;
            TxtColorStatus.Text = $"Geçerli renk: R={r}, G={g}, B={b}";
            TxtColorStatus.Foreground = (Brush)FindResource("AccentGreenBrush");
        }
        else
        {
            TxtColorStatus.Text = error;
            TxtColorStatus.Foreground = (Brush)FindResource("AccentRedBrush");
        }
    }

    // ==================== QUICK COMMAND PALETTE (Ctrl+K) ====================

    private void InitializeCommandPaletteCommands()
    {
        _allPaletteItems =
        [
            // 10 Navigation Tabs
            new("🔍", "Arama (fd + ripgrep + bat)", "Sekme", "Ctrl+1", "search dosya icerik bul", () => SelectTabByIndex(0)),
            new("💾", "Disk Analizi (dust)", "Sekme", "Ctrl+2", "disk alan boyut tarama", () => SelectTabByIndex(1)),
            new("📊", "Sistem Monitörü (CPU • RAM • GPU)", "Sekme", "Ctrl+3", "monitor cpu ram gpu procs", () => SelectTabByIndex(2)),
            new("📦", "Arşiv (ouch)", "Sekme", "Ctrl+4", "archive zip tar zst", () => SelectTabByIndex(3)),
            new("🌐", "Ağ & API (gping • trip • xh • miniserve)", "Sekme", "Ctrl+5", "network ping http api", () => SelectTabByIndex(4)),
            new("🛠", "Geliştirici (tokei • delta • gitui • hexyl)", "Sekme", "Ctrl+6", "dev git repo benchmark", () => SelectTabByIndex(5)),
            new("🧹", "Sistem Bakım & Portlar", "Sekme", "Ctrl+7", "maintenance guc temizlik port tcp", () => SelectTabByIndex(6)),
            new("🤖", "Yerel AI Hub (LM Studio • Ollama)", "Sekme", "Ctrl+8", "ai llm rtx 4060", () => SelectTabByIndex(7)),
            new("⚡", "Araçlar & Terminal + Pano Geçmişi", "Sekme", "Ctrl+9", "tools terminal clipboard pano", () => SelectTabByIndex(8)),
            new("🧩", "Paket & Medya (winget • ffmpeg • yt-dlp)", "Sekme", "Ctrl+0", "packages media video", () => SelectTabByIndex(9)),
            new("🚀", "Otomasyon (Modlar • Makrolar)", "Sekme", "", "otomasyon automation mod makro macro zamanlayici", () => SelectTabByIndex(10)),
            new("🧰", "Hızlı Araçlar (JSON • Hash • Şifre)", "Sekme", "", "hizli araclar microtools json base64 url hash sha256 sifre uuid renk timestamp", () => SelectTabByIndex(11)),
            new("📂", "Dosya Araçları (Kopya Bul • Toplu Ad)", "Sekme", "", "dosya araclari file tools duplicate yinelenen kopya bul toplu yeniden adlandir bulk rename", () => SelectTabByIndex(12)),

            // 1-Click Work Modes
            new("🎮", "🎮 Oyun Modu", "Mod", "", "oyun gaming boost performans mod", () => _ = ApplyWorkModeFromUiAsync(WorkMode.GamingBoost, showTrayBalloon: true)),
            new("💻", "💻 Geliştirici Modu", "Mod", "", "gelistirici dev workspace zed alacritty mod", () => _ = ApplyWorkModeFromUiAsync(WorkMode.DevWorkspace, showTrayBalloon: true)),
            new("🔋", "🔋 Sessiz & Pil Modu", "Mod", "", "sessiz pil quiet battery tasarruf mod", () => _ = ApplyWorkModeFromUiAsync(WorkMode.QuietBattery, showTrayBalloon: true)),
            new("🤖", "🤖 Yerel AI Modu", "Mod", "", "yerel ai local llm lmstudio boost mod", () => _ = ApplyWorkModeFromUiAsync(WorkMode.LocalAiBoost, showTrayBalloon: true)),

            // Key System Actions
            new("🛡",
                ElevationService.IsAdministrator() ? "🛡 Yönetici Yetkisi Aktif" : "🛡 Yönetici Olarak Yeniden Başlat",
                "Sistem",
                ElevationService.IsAdministrator() ? "Admin" : "UAC",
                "uac admin yonetici elevate restart yeniden baslat yetki",
                () =>
                {
                    if (!ElevationService.IsAdministrator())
                    {
                        RelaunchAsAdministrator(GetActiveTabIndex());
                    }
                }),
            new("⚡", "⚡ RAM Temizle", "Sistem", "", "ram bellek memory clean temizle", () => _ = ExecuteRamCleanAsync(RamCleanOptions.Quick, isAuto: false, showTrayBalloon: true)),
            new("📷", "📷 Ekran OCR (Metin Yakala)", "Ekran", "Ctrl+Shift+O", "ocr ekran metin screen capture yakala", () => _ = RunScreenOcrFlowAsync()),
            new("🎨", "🎨 Renk Seçici (Eyedropper)", "Ekran", "Ctrl+Shift+C", "eyedropper renk secici color picker hex rgb", RunScreenEyedropperFlow),
            new("🪟", "Mini-HUD Göster/Gizle", "Görünüm", "", "hud widget overlay goster gizle", ToggleMiniHud),
            new("🧹", "Temizlik + DNS Flush", "Bakım", "", "temp dns flush clean temizlik", () =>
            {
                SelectTabByIndex(8);
                BtnQuickSystemClean_Click(BtnQuickSystemClean, new RoutedEventArgs());
            }),
            new("💿", "SSD TRIM (C:)", "Bakım", "", "ssd trim retrim disk optimize", () =>
            {
                SelectTabByIndex(6);
                BtnRunSsdTrim_Click(BtnRunSsdTrim, new RoutedEventArgs());
            }),
            new("🖥", "Fastfetch Çalıştır", "Sistem", "", "fastfetch sistem ozeti donanim", () =>
            {
                SelectTabByIndex(9);
                BtnRunFastfetch_Click(BtnRunFastfetch, new RoutedEventArgs());
            }),

            // App & Tool Launchers
            new("⚡", "Zed Aç", "Araç", "", "zed editor kod", () => BtnLaunchZed_Click(this, new RoutedEventArgs())),
            new("🖥", "Alacritty Aç", "Araç", "", "alacritty terminal", () => BtnLaunchAlacritty_Click(this, new RoutedEventArgs())),
            new("📁", "Yazi Aç", "Araç", "", "yazi dosya yoneticisi", () => BtnLaunchYazi_Click(this, new RoutedEventArgs())),
            new("🤖", "LM Studio Aç", "AI", "", "lmstudio llm yapay zeka", () => LaunchLmStudioSafe(showNotFoundDialog: true)),
            new("📤", "LocalSend Aç", "Araç", "", "localsend paylasim lan", () => BtnLaunchLocalSend_Click(this, new RoutedEventArgs())),
            new("📈", "Bottom Aç", "Araç", "", "btm bottom monitor", () => BtnLaunchBtm_Click(this, new RoutedEventArgs())),
            new("⚙", "Procs Aç", "Araç", "", "procs surec process", () => BtnLaunchProcs_Click(this, new RoutedEventArgs())),
            new("🌱", "Lazygit Aç", "Araç", "", "lazygit git tui", () => BtnLaunchLazygit_Click(this, new RoutedEventArgs())),
            new("🐚", "Nushell Aç", "Araç", "", "nu nushell shell", () => BtnLaunchNu_Click(this, new RoutedEventArgs())),

            // Live Themes
            new("🎨", "Tema: Catppuccin Mocha", "Tema", "", "theme catppuccin mocha koyu", () => ApplyThemeFromPalette("Catppuccin Mocha")),
            new("🎨", "Tema: Tokyo Night", "Tema", "", "theme tokyo night mavi", () => ApplyThemeFromPalette("Tokyo Night")),
            new("🎨", "Tema: Nord", "Tema", "", "theme nord buz", () => ApplyThemeFromPalette("Nord")),
            new("🎨", "Tema: Gruvbox Dark", "Tema", "", "theme gruvbox dark retro", () => ApplyThemeFromPalette("Gruvbox Dark"))
        ];
    }

    private void ApplyThemeFromPalette(string themeName)
    {
        ThemeService.ApplyTheme(themeName);
        _applyingSettings = true;
        try
        {
            CmbTheme.SelectedItem = ThemeService.CurrentTheme;
        }
        finally
        {
            _applyingSettings = false;
        }

        if (!string.Equals(_appSettings.ThemeName, ThemeService.CurrentTheme, StringComparison.Ordinal))
        {
            _appSettings.ThemeName = ThemeService.CurrentTheme;
            _settingsService.Save(_appSettings);
        }
    }

    private void BtnOpenCommandPalette_Click(object sender, RoutedEventArgs e)
    {
        OpenCommandPalette();
    }

    private void ToggleCommandPalette()
    {
        if (OverlayCommandPalette.Visibility == Visibility.Visible)
        {
            CloseCommandPalette();
        }
        else
        {
            OpenCommandPalette();
        }
    }

    private void OpenCommandPalette()
    {
        TxtPaletteSearch.Text = string.Empty;
        BorderPaletteAiResult.Visibility = Visibility.Collapsed;
        TxtPaletteAiCommand.Text = string.Empty;
        TxtPaletteAiExplanation.Text = string.Empty;
        FilterCommandPalette(string.Empty);
        OverlayCommandPalette.Visibility = Visibility.Visible;
        Dispatcher.BeginInvoke(() =>
        {
            TxtPaletteSearch.Focus();
            Keyboard.Focus(TxtPaletteSearch);
            TxtPaletteSearch.SelectAll();
        }, DispatcherPriority.Input);
    }

    private void CloseCommandPalette()
    {
        OverlayCommandPalette.Visibility = Visibility.Collapsed;
    }

    private void OverlayCommandPalette_BackdropMouseDown(object sender, MouseButtonEventArgs e)
    {
        CloseCommandPalette();
    }

    private void TxtPaletteSearch_TextChanged(object sender, TextChangedEventArgs e)
    {
        FilterCommandPalette(TxtPaletteSearch.Text);
    }

    private void FilterCommandPalette(string? query)
    {
        var q = query?.Trim() ?? string.Empty;
        _filteredPaletteItems.Clear();

        IEnumerable<CommandPaletteItem> matches;
        if (string.IsNullOrEmpty(q))
        {
            matches = _allPaletteItems;
        }
        else
        {
            var scored = new List<(CommandPaletteItem Item, int Score)>();
            foreach (var item in _allPaletteItems)
            {
                var score = ScorePaletteMatch(item, q);
                if (score > 0)
                {
                    scored.Add((item, score));
                }
            }

            matches = scored
                .OrderByDescending(x => x.Score)
                .Select(x => x.Item);
        }

        foreach (var item in matches)
        {
            _filteredPaletteItems.Add(item);
        }

        if (_filteredPaletteItems.Count > 0)
        {
            ListPaletteItems.SelectedIndex = 0;
            ListPaletteItems.ScrollIntoView(_filteredPaletteItems[0]);
        }

        TxtPaletteCount.Text = $"{_filteredPaletteItems.Count} komut";
    }

    private static int ScorePaletteMatch(CommandPaletteItem item, string query)
    {
        if (item.Title.Contains(query, StringComparison.OrdinalIgnoreCase))
        {
            return item.Title.StartsWith(query, StringComparison.OrdinalIgnoreCase) ? 100 : 80;
        }

        if (item.Category.Contains(query, StringComparison.OrdinalIgnoreCase))
            return 60;

        if (item.Keywords.Contains(query, StringComparison.OrdinalIgnoreCase))
            return 50;

        var combined = $"{item.Title} {item.Category} {item.Keywords}";
        return IsFuzzySubsequence(combined, query) ? 25 : 0;
    }

    private static bool IsFuzzySubsequence(string source, string query)
    {
        var qi = 0;
        for (var si = 0; si < source.Length && qi < query.Length; si++)
        {
            if (char.ToLowerInvariant(source[si]) == char.ToLowerInvariant(query[qi]))
            {
                qi++;
            }
        }
        return qi == query.Length;
    }

    private void TxtPaletteSearch_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Down)
        {
            e.Handled = true;
            MovePaletteSelection(1);
        }
        else if (e.Key == Key.Up)
        {
            e.Handled = true;
            MovePaletteSelection(-1);
        }
        else if (e.Key == Key.Enter)
        {
            e.Handled = true;
            var raw = TxtPaletteSearch.Text.TrimStart();
            if (raw.StartsWith('?'))
            {
                _ = GeneratePaletteAiCommandAsync(raw[1..].Trim());
            }
            else
            {
                ExecuteSelectedPaletteCommand();
            }
        }
        else if (e.Key == Key.Escape)
        {
            e.Handled = true;
            CloseCommandPalette();
        }
    }

    private void MovePaletteSelection(int delta)
    {
        if (_filteredPaletteItems.Count == 0)
            return;

        var idx = ListPaletteItems.SelectedIndex;
        if (idx < 0)
        {
            idx = 0;
        }
        else
        {
            idx = (idx + delta + _filteredPaletteItems.Count) % _filteredPaletteItems.Count;
        }

        ListPaletteItems.SelectedIndex = idx;
        ListPaletteItems.ScrollIntoView(_filteredPaletteItems[idx]);
    }

    private void ListPaletteItems_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (ItemsControl.ContainerFromElement(ListPaletteItems, e.OriginalSource as DependencyObject) is ListBoxItem item &&
            item.DataContext is CommandPaletteItem cmd)
        {
            ListPaletteItems.SelectedItem = cmd;
            ExecuteSelectedPaletteCommand();
        }
    }

    private void ExecuteSelectedPaletteCommand()
    {
        if (ListPaletteItems.SelectedItem is not CommandPaletteItem selected)
            return;

        CloseCommandPalette();
        try
        {
            selected.Execute();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Komut çalıştırılamadı: {ex.Message}", "Komut Paleti", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    // ==================== CLIPBOARD HISTORY CARD ====================

    private void RefreshClipboardHistoryUi()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(RefreshClipboardHistoryUi);
            return;
        }

        var items = _clipboardHistoryService.GetEntries(TxtClipboardSearch.Text);
        _clipboardEntries.Clear();
        foreach (var entry in items)
        {
            _clipboardEntries.Add(entry);
        }

        TxtClipboardCount.Text = $"{_clipboardHistoryService.Count}/{ClipboardHistoryService.MaxEntries}";
        TxtClipboardEmpty.Visibility = _clipboardEntries.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void TxtClipboardSearch_TextChanged(object sender, TextChangedEventArgs e)
    {
        RefreshClipboardHistoryUi();
    }

    private void BtnCopyClipboardItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: ClipboardHistoryEntry entry })
            return;

        if (_clipboardHistoryService.CopyToClipboard(entry.Text))
        {
            TxtClipboardStatus.Text = "Panoya kopyalandı ✓";
        }
        else
        {
            TxtClipboardStatus.Text = "Pano meşgul — tekrar deneyin";
        }
    }

    private void BtnPinClipboardItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: ClipboardHistoryEntry entry })
            return;

        _clipboardHistoryService.TogglePin(entry);
        TxtClipboardStatus.Text = entry.IsPinned ? "Öğe sabitlendi 📌" : "Sabitleme kaldırıldı";
    }

    private void BtnClearClipboardHistory_Click(object sender, RoutedEventArgs e)
    {
        var removed = _clipboardHistoryService.Clear(keepPinned: true);
        TxtClipboardStatus.Text = removed > 0
            ? $"{removed} pano kaydı temizlendi"
            : "Temizlenecek kayıt yok";
    }

    // ==================== FILE TOOLS TAB (DUPLICATES & BULK RENAME) ====================

    private void BtnDupBrowse_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Yinelenen dosyalar için klasör seçin",
            InitialDirectory = Directory.Exists(TxtDupFolder.Text)
                ? TxtDupFolder.Text
                : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
        };

        if (dialog.ShowDialog() == true)
        {
            TxtDupFolder.Text = dialog.FolderName;
        }
    }

    private void BtnDupQuickDownloads_Click(object sender, RoutedEventArgs e)
    {
        TxtDupFolder.Text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
    }

    private void BtnDupQuickDesktop_Click(object sender, RoutedEventArgs e)
    {
        TxtDupFolder.Text = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
    }

    private void BtnDupQuickDocuments_Click(object sender, RoutedEventArgs e)
    {
        TxtDupFolder.Text = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
    }

    private long GetSelectedDupMinSizeBytes()
    {
        if (CmbDupMinSize.SelectedItem is ComboBoxItem item &&
            item.Tag is string tagText &&
            long.TryParse(tagText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var bytes) &&
            bytes > 0)
        {
            return bytes;
        }

        return 1024L;
    }

    private async void BtnDupScan_Click(object sender, RoutedEventArgs e)
    {
        var folder = TxtDupFolder.Text.Trim();
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
        {
            TxtDupStatus.Text = "Geçerli bir klasör seçin.";
            return;
        }

        _dupScanCts?.Cancel();
        _dupScanCts = new CancellationTokenSource();
        var ct = _dupScanCts.Token;

        BtnDupScan.IsEnabled = false;
        BtnDupCancel.IsEnabled = true;
        BtnDupRecycleSelected.IsEnabled = false;
        _duplicateFiles.Clear();
        TxtDupWastedBadge.Text = "Taranıyor...";
        TxtDupStatus.Text = $"'{folder}' SHA-256 ile taranıyor...";

        try
        {
            var minSize = GetSelectedDupMinSizeBytes();
            var groups = await _fileToolsService.FindDuplicatesAsync(folder, minSize, ct);

            long totalWasted = 0;
            foreach (var group in groups)
            {
                totalWasted += group.WastedBytes;
                foreach (var entry in group.Files)
                {
                    _duplicateFiles.Add(entry);
                }
            }

            var wastedMb = totalWasted / (1024d * 1024d);
            TxtDupWastedBadge.Text = wastedMb >= 1024d
                ? $"{wastedMb / 1024d:0.00} GB tasarruf"
                : $"{wastedMb:0.0} MB tasarruf";

            TxtDupStatus.Text = groups.Count == 0
                ? "Yinelenen dosya bulunamadı."
                : $"{groups.Count} grup ({_duplicateFiles.Count} dosya) bulundu • Kopyalar seçili.";
        }
        catch (OperationCanceledException)
        {
            TxtDupWastedBadge.Text = "İptal edildi";
            TxtDupStatus.Text = "Tarama kullanıcı tarafından iptal edildi.";
        }
        catch (Exception ex)
        {
            TxtDupWastedBadge.Text = "Hata";
            TxtDupStatus.Text = $"Tarama hatası: {ex.Message}";
        }
        finally
        {
            BtnDupScan.IsEnabled = true;
            BtnDupCancel.IsEnabled = false;
            BtnDupRecycleSelected.IsEnabled = true;
        }
    }

    private void BtnDupCancel_Click(object sender, RoutedEventArgs e)
    {
        _dupScanCts?.Cancel();
    }

    private void BtnDupRecycleSelected_Click(object sender, RoutedEventArgs e)
    {
        var selected = _duplicateFiles.Where(f => f.IsSelected).ToList();
        if (selected.Count == 0)
        {
            TxtDupStatus.Text = "Taşınacak seçili kopya yok.";
            return;
        }

        var totalBytes = selected.Sum(f => f.FileSizeBytes);
        var confirm = MessageBox.Show(
            $"Seçili {selected.Count} dosya ({FileToolsService.FormatFileSize(totalBytes)}) Geri Dönüşüm Kutusuna taşınacak.\n\nDevam etmek istiyor musunuz?",
            "Geri Dönüşüm Kutusuna Taşı",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (confirm != MessageBoxResult.Yes)
            return;

        var (moved, failed, errors) = _fileToolsService.MoveToRecycleBin(selected.Select(s => s.FullPath));

        foreach (var item in selected)
        {
            if (!File.Exists(item.FullPath))
            {
                _duplicateFiles.Remove(item);
            }
        }

        var remainingWasted = _duplicateFiles
            .GroupBy(f => f.GroupHashShort)
            .Where(g => g.Count() > 1)
            .Sum(g => g.First().FileSizeBytes * (g.Count() - 1));
        TxtDupWastedBadge.Text = $"{remainingWasted / (1024d * 1024d):0.0} MB tasarruf";

        TxtDupStatus.Text = failed == 0
            ? $"{moved} dosya Geri Dönüşüm Kutusuna taşındı ✓"
            : $"{moved} taşındı, {failed} başarısız ({errors.FirstOrDefault() ?? "Hata"})";
    }

    private void BtnRenameBrowse_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Toplu yeniden adlandırma için klasör seçin",
            InitialDirectory = Directory.Exists(TxtRenameFolder.Text)
                ? TxtRenameFolder.Text
                : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
        };

        if (dialog.ShowDialog() == true)
        {
            TxtRenameFolder.Text = dialog.FolderName;
            RefreshBulkRenamePreview();
        }
    }

    private void BtnRenamePreview_Click(object sender, RoutedEventArgs e)
    {
        RefreshBulkRenamePreview();
    }

    private void RefreshBulkRenamePreview()
    {
        var folder = TxtRenameFolder.Text.Trim();
        _renamePreviewItems.Clear();

        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
        {
            TxtRenameStatus.Text = "Geçerli bir klasör seçin";
            return;
        }

        var items = _fileToolsService.PreviewBulkRename(
            folder,
            TxtRenameExtFilter.Text,
            TxtRenameFind.Text,
            TxtRenameReplace.Text,
            TxtRenamePrefix.Text,
            TxtRenameSuffix.Text,
            ChkRenameSequence.IsChecked == true);

        foreach (var item in items)
        {
            _renamePreviewItems.Add(item);
        }

        var changes = items.Count(i => i.HasChange && !i.HasConflict);
        var conflicts = items.Count(i => i.HasConflict);
        TxtRenameStatus.Text = conflicts > 0
            ? $"{items.Count} dosya • {changes} değişecek • {conflicts} çakışma"
            : $"{items.Count} dosya • {changes} değişecek";
    }

    private void BtnRenameApply_Click(object sender, RoutedEventArgs e)
    {
        if (_renamePreviewItems.Count == 0)
        {
            RefreshBulkRenamePreview();
        }

        var actionable = _renamePreviewItems.Where(i => i.HasChange && !i.HasConflict).ToList();
        if (actionable.Count == 0)
        {
            TxtRenameStatus.Text = "Uygulanacak değişiklik yok";
            return;
        }

        var confirm = MessageBox.Show(
            $"{actionable.Count} dosya yeniden adlandırılacak.\n\nDevam etmek istiyor musunuz?",
            "Toplu Yeniden Adlandırma",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (confirm != MessageBoxResult.Yes)
            return;

        var (renamed, failed, errors) = _fileToolsService.ApplyBulkRename(_renamePreviewItems);
        RefreshBulkRenamePreview();

        TxtRenameStatus.Text = failed == 0
            ? $"{renamed} dosya yeniden adlandırıldı ✓"
            : $"{renamed} başarılı, {failed} hata ({errors.FirstOrDefault() ?? "Hata"})";
    }

    // ==================== v7.0 PILLAR 1: AWAKE (CAFFEINE) ====================

    private void CmbAwakeMode_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingAwakeUi || !IsLoaded)
            return;

        var tag = (CmbAwakeMode.SelectedItem as ComboBoxItem)?.Tag as string;
        var mode = tag switch
        {
            "Minutes30" => AwakeMode.Minutes30,
            "Hours2" => AwakeMode.Hours2,
            "Indefinite" => AwakeMode.Indefinite,
            _ => AwakeMode.Off
        };

        SetAwakeModeFromUi(mode);
    }

    private void SetAwakeModeFromUi(AwakeMode mode)
    {
        _awakeService.SetMode(mode);
        SyncAwakeUi();
    }

    private void CycleAwakeMode()
    {
        var next = _awakeService.CurrentMode switch
        {
            AwakeMode.Off => AwakeMode.Minutes30,
            AwakeMode.Minutes30 => AwakeMode.Hours2,
            AwakeMode.Hours2 => AwakeMode.Indefinite,
            _ => AwakeMode.Off
        };
        SetAwakeModeFromUi(next);
    }

    private void SyncAwakeUi()
    {
        var mode = _awakeService.CurrentMode;
        var statusText = _awakeService.GetStatusText();

        _updatingAwakeUi = true;
        try
        {
            CmbAwakeMode.SelectedIndex = mode switch
            {
                AwakeMode.Minutes30 => 1,
                AwakeMode.Hours2 => 2,
                AwakeMode.Indefinite => 3,
                _ => 0
            };
        }
        finally
        {
            _updatingAwakeUi = false;
        }

        TxtAwakeLabel.Foreground = (Brush)FindResource(mode == AwakeMode.Off ? "TextSubtextBrush" : "AccentGreenBrush");
        TxtAwakeLabel.ToolTip = $"Uyanık Tutucu: {statusText}";

        if (_trayAwakeMenu is not null)
        {
            _trayAwakeMenu.Text = $"☕ Uyanık Tut: {statusText}";
            if (_trayAwakeOff is not null) _trayAwakeOff.Checked = mode == AwakeMode.Off;
            if (_trayAwake30m is not null) _trayAwake30m.Checked = mode == AwakeMode.Minutes30;
            if (_trayAwake2h is not null) _trayAwake2h.Checked = mode == AwakeMode.Hours2;
            if (_trayAwakeIndef is not null) _trayAwakeIndef.Checked = mode == AwakeMode.Indefinite;
        }

        _miniHudWindow?.UpdateAwakeState(mode, statusText);
    }

    // ==================== v7.0 PILLAR 1: FILE LOCKSMITH ====================

    private void LocksmithDrop_DragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            e.Effects = DragDropEffects.Copy;
            e.Handled = true;
        }
        else
        {
            e.Effects = DragDropEffects.None;
        }
    }

    private async void LocksmithDrop_Drop(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop))
            return;

        if (e.Data.GetData(DataFormats.FileDrop) is string[] paths && paths.Length > 0)
        {
            TxtLocksmithPath.Text = paths[0];
            await ScanFileLocksmithAsync();
        }
    }

    private async void BtnLocksmithBrowse_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Kilidi Taranacak Dosyayı Seçin",
            CheckFileExists = true,
            Multiselect = false
        };
        if (dlg.ShowDialog(this) == true)
        {
            TxtLocksmithPath.Text = dlg.FileName;
            await ScanFileLocksmithAsync();
        }
    }

    private async void BtnLocksmithScan_Click(object sender, RoutedEventArgs e)
    {
        await ScanFileLocksmithAsync();
    }

    private async Task ScanFileLocksmithAsync()
    {
        var targetPath = TxtLocksmithPath.Text.Trim().Trim('"');
        if (string.IsNullOrWhiteSpace(targetPath))
        {
            TxtLocksmithStatus.Text = "Lütfen kilitli bir dosya veya klasör yolu girin ya da sürükleyin.";
            return;
        }

        BtnLocksmithScan.IsEnabled = false;
        TxtLocksmithStatus.Text = "Kilitleyen süreçler taranıyor...";
        _lockingProcesses.Clear();

        try
        {
            var results = await _fileLocksmithService.FindLockingProcessesAsync(targetPath);
            foreach (var item in results)
            {
                _lockingProcesses.Add(item);
            }

            TxtLocksmithStatus.Text = results.Count == 0
                ? "Bu dosya/klasörü kilitleyen aktif süreç bulunamadı ✓"
                : $"{results.Count} kilitleyen süreç bulundu. Kilidi açmak için bir süreç seçin.";
        }
        catch (Exception ex)
        {
            TxtLocksmithStatus.Text = $"Tarama hatası: {ex.Message}";
        }
        finally
        {
            BtnLocksmithScan.IsEnabled = true;
        }
    }

    private async void BtnLocksmithKill_Click(object sender, RoutedEventArgs e)
    {
        if (GridLockingProcesses.SelectedItem is not LockingProcessInfo info)
        {
            MessageBox.Show("Lütfen kilidi açmak için sonlandırılacak süreci seçin.", "Bilgi", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var confirm = MessageBox.Show(
            $"'{info.ProcessName}' (PID: {info.Pid}) sürecini sonlandırıp dosya kilidini açmak istiyor musunuz?",
            "Dosya Kilidini Aç",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (confirm != MessageBoxResult.Yes)
            return;

        var (ok, msg) = _fileLocksmithService.KillLockingProcess(info.Pid);
        TxtLocksmithStatus.Text = msg;
        if (ok)
        {
            await ScanFileLocksmithAsync();
        }
        else if (!ElevationService.IsAdministrator() && IsAccessDeniedMessage(msg))
        {
            PromptAndRelaunchElevated($"'{info.ProcessName}' Dosya Kilidi Açma", GetActiveTabIndex());
        }
    }

    // ==================== v7.0 PILLAR 1: PATH EDITOR ====================

    private EnvironmentVariableTarget GetSelectedPathTarget() =>
        RadPathMachine.IsChecked == true ? EnvironmentVariableTarget.Machine : EnvironmentVariableTarget.User;

    private void PathScope_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded)
            return;

        LoadPathEntries();
    }

    private void LoadPathEntries()
    {
        var target = GetSelectedPathTarget();
        var entries = _pathEditorService.GetPathEntries(target);
        _pathEntries.Clear();
        foreach (var entry in entries)
        {
            _pathEntries.Add(new PathEntryRowViewModel
            {
                Index = entry.Index,
                Path = entry.Path,
                Exists = entry.Exists,
                IsDuplicate = entry.IsDuplicate
            });
        }

        var missing = _pathEntries.Count(x => !x.Exists);
        var dupes = _pathEntries.Count(x => x.IsDuplicate);
        TxtPathStatus.Text = $"{(target == EnvironmentVariableTarget.Machine ? "Sistem" : "Kullanıcı")} PATH: {_pathEntries.Count} girdi • {missing} kırık • {dupes} tekrar.";
    }

    private void ReindexPathEntries()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < _pathEntries.Count; i++)
        {
            var item = _pathEntries[i];
            var normalized = item.Path.Trim().TrimEnd('\\');
            var expanded = Environment.ExpandEnvironmentVariables(item.Path.Trim());
            var exists = !string.IsNullOrWhiteSpace(expanded) && Directory.Exists(expanded);
            var isDup = !seen.Add(normalized);
            _pathEntries[i] = new PathEntryRowViewModel
            {
                Index = i + 1,
                Path = item.Path.Trim(),
                Exists = exists,
                IsDuplicate = isDup
            };
        }
    }

    private void BtnPathAdd_Click(object sender, RoutedEventArgs e)
    {
        var raw = TxtPathNewEntry.Text.Trim().Trim('"');
        if (string.IsNullOrWhiteSpace(raw))
        {
            TxtPathStatus.Text = "Eklemek için geçerli bir klasör yolu yazın.";
            return;
        }

        _pathEntries.Add(new PathEntryRowViewModel { Path = raw });
        ReindexPathEntries();
        TxtPathNewEntry.Clear();
        TxtPathStatus.Text = $"Eklendi (henüz kaydedilmedi): {raw}";
    }

    private void BtnPathMoveUp_Click(object sender, RoutedEventArgs e)
    {
        var idx = GridPathEntries.SelectedIndex;
        if (idx <= 0 || idx >= _pathEntries.Count)
            return;

        _pathEntries.Move(idx, idx - 1);
        ReindexPathEntries();
        GridPathEntries.SelectedIndex = idx - 1;
    }

    private void BtnPathMoveDown_Click(object sender, RoutedEventArgs e)
    {
        var idx = GridPathEntries.SelectedIndex;
        if (idx < 0 || idx >= _pathEntries.Count - 1)
            return;

        _pathEntries.Move(idx, idx + 1);
        ReindexPathEntries();
        GridPathEntries.SelectedIndex = idx + 1;
    }

    private void BtnPathRemove_Click(object sender, RoutedEventArgs e)
    {
        var idx = GridPathEntries.SelectedIndex;
        if (idx < 0 || idx >= _pathEntries.Count)
            return;

        var removed = _pathEntries[idx].Path;
        _pathEntries.RemoveAt(idx);
        ReindexPathEntries();
        TxtPathStatus.Text = $"Kaldırıldı (kaydetmeyi unutmayın): {removed}";
    }

    private void BtnPathSave_Click(object sender, RoutedEventArgs e)
    {
        var target = GetSelectedPathTarget();
        if (target == EnvironmentVariableTarget.Machine && !ElevationService.IsAdministrator())
        {
            PromptAndRelaunchElevated("Sistem PATH Değişkenini Kaydet", GetActiveTabIndex());
            return;
        }

        var ok = _pathEditorService.SavePathEntries(target, _pathEntries.Select(x => x.Path), out var msg);
        TxtPathStatus.Text = msg;
        if (ok)
        {
            LoadPathEntries();
        }
        else
        {
            MessageBox.Show(msg, "PATH Kaydedilemedi", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void BtnPathBackupJson_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new SaveFileDialog
        {
            Title = "PATH JSON Yedeği Kaydet",
            Filter = "JSON Dosyası (*.json)|*.json",
            FileName = $"PATH-Backup-{DateTime.Now:yyyyMMdd-HHmm}.json"
        };
        if (dlg.ShowDialog(this) != true)
            return;

        try
        {
            var json = _pathEditorService.ExportBackupJson();
            File.WriteAllText(dlg.FileName, json, Encoding.UTF8);
            TxtPathStatus.Text = $"PATH yedeği kaydedildi ✓ ({Path.GetFileName(dlg.FileName)})";
        }
        catch (Exception ex)
        {
            TxtPathStatus.Text = $"Yedekleme hatası: {ex.Message}";
        }
    }

    private void BtnPathRestoreJson_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "PATH JSON Yedeğinden Geri Yükle",
            Filter = "JSON Dosyası (*.json)|*.json"
        };
        if (dlg.ShowDialog(this) != true)
            return;

        try
        {
            var json = File.ReadAllText(dlg.FileName, Encoding.UTF8);
            var (ok, msg) = _pathEditorService.RestoreBackupJson(json);
            TxtPathStatus.Text = msg;
            LoadPathEntries();
            if (!ok)
            {
                MessageBox.Show(msg, "PATH Geri Yükleme", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
        catch (Exception ex)
        {
            TxtPathStatus.Text = $"Geri yükleme hatası: {ex.Message}";
        }
    }

    // ==================== v7.0 PILLAR 1: HOSTS & DNS ====================

    private void LoadDnsAdapters()
    {
        var adapters = _hostsDnsService.GetActiveAdapterNames();
        CmbDnsAdapter.ItemsSource = adapters;
        if (adapters.Count > 0 && CmbDnsAdapter.SelectedIndex < 0)
        {
            CmbDnsAdapter.SelectedIndex = 0;
        }
    }

    private void BtnRefreshDnsAdapters_Click(object sender, RoutedEventArgs e)
    {
        LoadDnsAdapters();
        TxtHostsDnsStatus.Text = $"{CmbDnsAdapter.Items.Count} aktif ağ adaptörü bulundu.";
    }

    private async void BtnApplyHostsProfile_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string profileName })
            return;

        if (!ElevationService.IsAdministrator())
        {
            PromptAndRelaunchElevated($"Hosts Profili ({profileName})", GetActiveTabIndex());
            return;
        }

        TxtHostsDnsStatus.Text = $"Hosts profili uygulanıyor: {profileName}...";
        var (ok, msg) = await _hostsDnsService.ApplyHostsProfileAsync(profileName);
        TxtHostsDnsStatus.Text = msg;
        if (!ok)
        {
            MessageBox.Show(msg, "Hosts Güncellenemedi", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async void BtnApplyDnsProfile_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string dnsProfile })
            return;

        var adapter = CmbDnsAdapter.SelectedItem as string;
        if (string.IsNullOrWhiteSpace(adapter))
        {
            TxtHostsDnsStatus.Text = "Lütfen önce aktif bir ağ adaptörü seçin.";
            return;
        }

        if (!ElevationService.IsAdministrator())
        {
            PromptAndRelaunchElevated($"DNS Profili ({dnsProfile})", GetActiveTabIndex());
            return;
        }

        TxtHostsDnsStatus.Text = $"'{adapter}' için {dnsProfile} DNS uygulanıyor...";
        var (ok, msg) = await _hostsDnsService.SetDnsProfileAsync(adapter, dnsProfile);
        TxtHostsDnsStatus.Text = msg;
        if (!ok)
        {
            MessageBox.Show(msg, "DNS Güncellenemedi", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    // ==================== v7.0 PILLAR 1: FIREWALL KILL-SWITCH ====================

    private async void BtnBlockProcessNetwork_Click(object sender, RoutedEventArgs e)
    {
        if (GridProcesses.SelectedItem is not ProcessRowViewModel proc)
        {
            MessageBox.Show("Lütfen ağ erişimini kesmek istediğiniz süreci listeden seçin.", "Bilgi", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (string.IsNullOrWhiteSpace(proc.ExecutablePath) || !File.Exists(proc.ExecutablePath))
        {
            TxtMonitorSubtitle.Text = $"'{proc.Name}' sürecinin çalıştırılabilir dosya yoluna erişilemedi.";
            return;
        }

        if (!ElevationService.IsAdministrator())
        {
            PromptAndRelaunchElevated($"'{proc.Name}' Ağ Erişimini Kes (Firewall)", GetActiveTabIndex());
            return;
        }

        var confirm = MessageBox.Show(
            $"'{proc.Name}' uygulamasının tüm gelen/giden internet erişimini Windows Güvenlik Duvarı ile kesmek istiyor musunuz?\n\n{proc.ExecutablePath}",
            "Firewall Kill-Switch",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (confirm != MessageBoxResult.Yes)
            return;

        var (ok, msg) = await _firewallService.BlockAppAsync(proc.ExecutablePath, proc.Name);
        TxtMonitorSubtitle.Text = msg;
        TxtFirewallStatus.Text = msg;
        if (ok)
        {
            await RefreshBlockedAppsAsync();
        }
        else
        {
            MessageBox.Show(msg, "Firewall Hatası", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async Task RefreshBlockedAppsAsync()
    {
        try
        {
            var rules = await _firewallService.GetBlockedAppsAsync();
            _blockedApps.Clear();
            foreach (var r in rules)
            {
                _blockedApps.Add(r);
            }
            TxtFirewallStatus.Text = rules.Count == 0
                ? "Şu anda RCC tarafından engellenmiş uygulama yok."
                : $"{rules.Count} güvenlik duvarı engelleme kuralı aktif.";
        }
        catch (Exception ex)
        {
            TxtFirewallStatus.Text = $"Kurallar okunamadı: {ex.Message}";
        }
    }

    private async void BtnRefreshFirewallRules_Click(object sender, RoutedEventArgs e)
    {
        await RefreshBlockedAppsAsync();
    }

    private async void BtnUnblockFirewallApp_Click(object sender, RoutedEventArgs e)
    {
        if (GridBlockedApps.SelectedItem is not BlockedAppRule rule)
        {
            MessageBox.Show("Engelini kaldırmak istediğiniz uygulamayı listeden seçin.", "Bilgi", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (!ElevationService.IsAdministrator())
        {
            PromptAndRelaunchElevated($"'{rule.AppName}' Firewall Engelini Kaldır", GetActiveTabIndex());
            return;
        }

        var (ok, msg) = await _firewallService.UnblockAppAsync(rule.ExecutablePath);
        TxtFirewallStatus.Text = msg;
        if (ok)
        {
            await RefreshBlockedAppsAsync();
        }
        else
        {
            MessageBox.Show(msg, "Engel Kaldırılamadı", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    // ==================== v7.0 PILLAR 2: OTONOM OTOMASYON ====================

    private void InitializeV7AutomationControls()
    {
        _applyingSettings = true;
        try
        {
            ChkAutoTriggerEnabled.IsChecked = _appSettings.AutoTrigger.Enabled;
            ChkAutoTriggerBattery.IsChecked = _appSettings.AutoTrigger.QuietOnBattery;
        }
        finally
        {
            _applyingSettings = false;
        }

        UpdateAutoTriggerInfoText();
        RefreshSavedWorkspacesUi();
    }

    private void UpdateAutoTriggerInfoText()
    {
        var cfg = _appSettings.AutoTrigger;
        var games = cfg.GamingProcesses.Count > 0 ? string.Join(", ", cfg.GamingProcesses.Take(6)) : "-";
        var devs = cfg.DevProcesses.Count > 0 ? string.Join(", ", cfg.DevProcesses.Take(6)) : "-";
        TxtAutoTriggerInfo.Text = $"🎮 Oyun ({cfg.GamingProcesses.Count}): {games} • 💻 Geliştirme ({cfg.DevProcesses.Count}): {devs} • 🔋 Pil: {(cfg.QuietOnBattery ? "Aktif" : "Kapalı")}";
        TxtAutoTriggerStatus.Text = cfg.Enabled
            ? "Aktif — Sistem Monitörü her tikte çalışan uygulamaları ve pil durumunu değerlendirir (120 sn bekleme)."
            : "Kapalı — Açıldığında oyun, geliştirme aracı veya pil durumuna göre çalışma modunu otomatik uygular.";
    }

    private void ChkAutoTrigger_Changed(object sender, RoutedEventArgs e)
    {
        if (_applyingSettings || !IsLoaded)
            return;

        _appSettings.AutoTrigger.Enabled = ChkAutoTriggerEnabled.IsChecked == true;
        _appSettings.AutoTrigger.QuietOnBattery = ChkAutoTriggerBattery.IsChecked == true;
        _settingsService.Save(_appSettings);
        UpdateAutoTriggerInfoText();
    }

    private void BtnOrganizerBrowse_Click(object sender, RoutedEventArgs e)
    {
        using var dlg = new Forms.FolderBrowserDialog
        {
            Description = "Otomatik Düzenlenecek Klasörü Seçin",
            SelectedPath = Directory.Exists(TxtOrganizerFolder.Text) ? TxtOrganizerFolder.Text : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
        };
        if (dlg.ShowDialog() == Forms.DialogResult.OK)
        {
            TxtOrganizerFolder.Text = dlg.SelectedPath;
        }
    }

    private async void BtnOrganizeNow_Click(object sender, RoutedEventArgs e)
    {
        var folder = TxtOrganizerFolder.Text.Trim();
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
        {
            TxtOrganizerStatus.Text = "Geçerli bir klasör seçin.";
            return;
        }

        BtnOrganizeNow.IsEnabled = false;
        TxtOrganizerStatus.Text = "Klasör düzenleniyor...";
        try
        {
            var res = await _folderOrganizerService.OrganizeFolderAsync(
                folder,
                ChkOrgMoveImages.IsChecked == true,
                ChkOrgExtractZips.IsChecked == true,
                ChkOrgRecycleInstallers.IsChecked == true);

            TxtOrganizerStatus.Text = $"Tamamlandı ✓ • {res.MovedImages} görsel taşındı, {res.ExtractedArchives} ZIP açıldı, {res.RecycledOldInstallers} eski kurulum geri dönüşüme gönderildi.";
        }
        catch (Exception ex)
        {
            TxtOrganizerStatus.Text = $"Düzenleme hatası: {ex.Message}";
        }
        finally
        {
            BtnOrganizeNow.IsEnabled = true;
        }
    }

    private void BtnToggleWatchFolder_Click(object sender, RoutedEventArgs e)
    {
        if (_folderOrganizerService.IsWatching)
        {
            _folderOrganizerService.StopWatching();
            BtnToggleWatchFolder.Content = "👁 Canlı İzle";
            TxtOrganizerStatus.Text = "Canlı klasör izleme durduruldu.";
            return;
        }

        var folder = TxtOrganizerFolder.Text.Trim();
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
        {
            TxtOrganizerStatus.Text = "Canlı izleme için geçerli bir klasör seçin.";
            return;
        }

        try
        {
            _folderOrganizerService.StartWatching(
                folder,
                ChkOrgMoveImages.IsChecked == true,
                ChkOrgExtractZips.IsChecked == true,
                ChkOrgRecycleInstallers.IsChecked == true);

            BtnToggleWatchFolder.Content = "⏹ İzlemeyi Durdur";
            TxtOrganizerStatus.Text = $"Canlı izleme aktif: {folder}";
        }
        catch (Exception ex)
        {
            TxtOrganizerStatus.Text = $"İzleme başlatılamadı: {ex.Message}";
        }
    }

    private void OnFolderOrganizedLive(OrganizerRuleResult res)
    {
        Dispatcher.Invoke(() =>
        {
            TxtOrganizerStatus.Text = $"[{DateTime.Now:HH:mm:ss}] Otomatik düzenlendi: {res.MovedImages} görsel, {res.ExtractedArchives} ZIP, {res.RecycledOldInstallers} eski kurulum.";
        });
    }

    private void RefreshSavedWorkspacesUi()
    {
        _savedWorkspaces.Clear();
        foreach (var ws in _appSettings.SavedWorkspaces)
        {
            _savedWorkspaces.Add(new SavedWorkspaceRowViewModel { Workspace = ws });
        }
        TxtWorkspaceStatus.Text = $"{_savedWorkspaces.Count} kayıtlı düzen";
    }

    private void BtnCaptureWorkspace_Click(object sender, RoutedEventArgs e)
    {
        var name = TxtWorkspaceName.Text.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            name = $"Düzen {DateTime.Now:HH:mm}";
        }

        var windows = _workspaceLayoutService.CaptureCurrentWindows();
        if (windows.Count == 0)
        {
            TxtWorkspaceStatus.Text = "Kaydedilecek açık pencere bulunamadı.";
            return;
        }

        _appSettings.SavedWorkspaces.RemoveAll(w => string.Equals(w.Name, name, StringComparison.OrdinalIgnoreCase));
        _appSettings.SavedWorkspaces.Add(new SavedWorkspace
        {
            Name = name,
            Windows = windows
        });
        _settingsService.Save(_appSettings);
        TxtWorkspaceName.Clear();
        RefreshSavedWorkspacesUi();
        TxtWorkspaceStatus.Text = $"'{name}' kaydedildi ({windows.Count} pencere) ✓";
    }

    private async void BtnRestoreWorkspace_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: SavedWorkspaceRowViewModel row })
            return;

        TxtWorkspaceStatus.Text = $"'{row.Name}' geri yükleniyor...";
        var (restored, logs) = await _workspaceLayoutService.RestoreWorkspaceAsync(row.Workspace);
        TxtWorkspaceStatus.Text = $"'{row.Name}': {restored}/{row.Workspace.Windows.Count} pencere konumlandırıldı ✓";
        if (logs.Count > 0)
        {
            TxtWorkModeSteps.Text = string.Join(Environment.NewLine, logs.Take(8));
        }
    }

    private void BtnDeleteWorkspace_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: SavedWorkspaceRowViewModel row })
            return;

        _appSettings.SavedWorkspaces.RemoveAll(w => string.Equals(w.Name, row.Name, StringComparison.OrdinalIgnoreCase));
        _settingsService.Save(_appSettings);
        RefreshSavedWorkspacesUi();
    }

    // ==================== v7.0 PILLAR 6: CILALAR ====================

    private void ChkHideMiniHudInFullscreen_Changed(object sender, RoutedEventArgs e)
    {
        if (_applyingSettings || !IsLoaded)
            return;

        _appSettings.HideMiniHudInFullscreen = ChkHideMiniHudInFullscreen.IsChecked == true;
        _settingsService.Save(_appSettings);
        TxtAppPrefsStatus.Text = _appSettings.HideMiniHudInFullscreen
            ? "Tam ekranda Mini-HUD otomatik gizlenecek"
            : "Tam ekranda Mini-HUD gizleme kapalı";
    }

    private void HandleMiniHudFullscreenAutoHide()
    {
        if (!_appSettings.HideMiniHudInFullscreen)
        {
            if (_miniHudAutoHiddenForFullscreen)
            {
                _miniHudAutoHiddenForFullscreen = false;
                ShowMiniHud();
            }
            return;
        }

        var isFullscreen = CustomWidgetService.IsFullscreenAppActive();
        if (isFullscreen && _miniHudWindow is { IsVisible: true })
        {
            _miniHudAutoHiddenForFullscreen = true;
            _miniHudWindow.Hide();
        }
        else if (!isFullscreen && _miniHudAutoHiddenForFullscreen)
        {
            _miniHudAutoHiddenForFullscreen = false;
            ShowMiniHud();
        }
    }

    private void InitializeCustomWidgets()
    {
        _customWidgets.Clear();
        foreach (var def in _appSettings.CustomWidgets)
        {
            _customWidgets.Add(new CustomWidgetViewModel(def));
        }
        UpdateCustomWidgetsVisibility();
        if (_customWidgets.Count > 0)
        {
            _ = RefreshCustomWidgetsAsync();
        }
    }

    private void UpdateCustomWidgetsVisibility()
    {
        ListCustomWidgets.Visibility = _customWidgets.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        TxtCustomWidgetsStatus.Text = _customWidgets.Count == 0
            ? "Henüz özel kart eklenmedi"
            : $"{_customWidgets.Count} aktif özel widget kartı";
    }

    private void BtnToggleAddCustomWidget_Click(object sender, RoutedEventArgs e)
    {
        BorderAddCustomWidget.Visibility = BorderAddCustomWidget.Visibility == Visibility.Visible
            ? Visibility.Collapsed
            : Visibility.Visible;
        if (BorderAddCustomWidget.Visibility == Visibility.Visible)
        {
            TxtCustomWidgetTitle.Focus();
        }
    }

    private void BtnCancelCustomWidget_Click(object sender, RoutedEventArgs e)
    {
        BorderAddCustomWidget.Visibility = Visibility.Collapsed;
    }

    private async void BtnAddCustomWidget_Click(object sender, RoutedEventArgs e)
    {
        var title = TxtCustomWidgetTitle.Text.Trim();
        var cmd = TxtCustomWidgetCommand.Text.Trim();
        var shell = (CmbCustomWidgetShell.SelectedItem as ComboBoxItem)?.Tag as string ?? "powershell";

        if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(cmd))
        {
            TxtCustomWidgetsStatus.Text = "Başlık ve komut alanları boş olamaz.";
            return;
        }

        var def = new CustomWidgetDef
        {
            Id = Guid.NewGuid().ToString("N"),
            Title = title,
            Shell = shell,
            Command = cmd,
            AccentColor = "#89B4FA"
        };

        _appSettings.CustomWidgets.Add(def);
        _settingsService.Save(_appSettings);
        _customWidgets.Add(new CustomWidgetViewModel(def));

        TxtCustomWidgetTitle.Clear();
        TxtCustomWidgetCommand.Clear();
        BorderAddCustomWidget.Visibility = Visibility.Collapsed;
        UpdateCustomWidgetsVisibility();
        await RefreshCustomWidgetsAsync();
    }

    private void BtnDeleteCustomWidget_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: CustomWidgetViewModel vm })
            return;

        _customWidgets.Remove(vm);
        _appSettings.CustomWidgets.RemoveAll(w => string.Equals(w.Id, vm.Def.Id, StringComparison.Ordinal));
        _settingsService.Save(_appSettings);
        UpdateCustomWidgetsVisibility();
    }

    private async void BtnRefreshCustomWidgets_Click(object sender, RoutedEventArgs e)
    {
        await RefreshCustomWidgetsAsync();
    }

    private async Task RefreshCustomWidgetsAsync()
    {
        if (_customWidgetsRefreshing || _customWidgets.Count == 0)
            return;

        _customWidgetsRefreshing = true;
        _lastCustomWidgetRefreshUtc = DateTime.UtcNow;
        try
        {
            var snapshot = _customWidgets.ToList();
            var tasks = snapshot.Select(async vm =>
            {
                var output = await _customWidgetService.ExecuteWidgetAsync(vm.Def);
                vm.OutputText = string.IsNullOrWhiteSpace(output) ? "(boş)" : output;
            });
            await Task.WhenAll(tasks);
        }
        finally
        {
            _customWidgetsRefreshing = false;
        }
    }

    private async void BtnExportBackupZip_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new SaveFileDialog
        {
            Title = "Yapılandırma Yedeği Dışa Aktar (.zip)",
            Filter = "ZIP Arşivi (*.zip)|*.zip",
            FileName = $"RustCommandCenter-Backup-{DateTime.Now:yyyyMMdd-HHmm}.zip"
        };
        if (dlg.ShowDialog(this) != true)
            return;

        BtnExportBackupZip.IsEnabled = false;
        TxtAppPrefsStatus.Text = "Yedek oluşturuluyor (settings + winget)...";
        try
        {
            _settingsService.Save(_appSettings);
            var (ok, _, msg) = await _backupExportService.ExportBackupZipAsync(dlg.FileName, _settingsService.SettingsFilePath);
            TxtAppPrefsStatus.Text = msg;
            if (!ok)
            {
                MessageBox.Show(msg, "Yedekleme Hatası", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
        finally
        {
            BtnExportBackupZip.IsEnabled = true;
        }
    }

    private async void BtnImportBackupZip_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Yapılandırma Yedeğini İçe Aktar (.zip)",
            Filter = "ZIP Arşivi (*.zip)|*.zip"
        };
        if (dlg.ShowDialog(this) != true)
            return;

        BtnImportBackupZip.IsEnabled = false;
        TxtAppPrefsStatus.Text = "Yedek içe aktarılıyor...";
        try
        {
            var (ok, msg) = await _backupExportService.ImportBackupZipAsync(dlg.FileName, _settingsService.SettingsFilePath);
            TxtAppPrefsStatus.Text = msg;
            if (ok)
            {
                _appSettings = _settingsService.Load();
                ThemeService.ApplyTheme(_appSettings.ThemeName);
                InitializeAppPreferenceControls();
                InitializeAutomationControls();
                InitializeV7AutomationControls();
                InitializeCustomWidgets();
            }
            else
            {
                MessageBox.Show(msg, "İçe Aktarma Hatası", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
        finally
        {
            BtnImportBackupZip.IsEnabled = true;
        }
    }
}

internal sealed class CatppuccinMenuRenderer : Forms.ToolStripProfessionalRenderer
{
    public CatppuccinMenuRenderer() : base(new CatppuccinColorTable())
    {
    }

    protected override void OnRenderItemText(Forms.ToolStripItemTextRenderEventArgs e)
    {
        e.TextColor = e.Item.Selected
            ? Drawing.Color.FromArgb(137, 180, 250)
            : Drawing.Color.FromArgb(205, 214, 244);
        base.OnRenderItemText(e);
    }

    protected override void OnRenderSeparator(Forms.ToolStripSeparatorRenderEventArgs e)
    {
        using var pen = new Drawing.Pen(Drawing.Color.FromArgb(69, 71, 90));
        int y = e.Item.Height / 2;
        e.Graphics.DrawLine(pen, 8, y, e.Item.Width - 8, y);
    }

    private sealed class CatppuccinColorTable : Forms.ProfessionalColorTable
    {
        private static readonly Drawing.Color Bg = Drawing.Color.FromArgb(30, 30, 46);
        private static readonly Drawing.Color Hover = Drawing.Color.FromArgb(49, 50, 68);
        private static readonly Drawing.Color Border = Drawing.Color.FromArgb(69, 71, 90);

        public override Drawing.Color ToolStripDropDownBackground => Bg;
        public override Drawing.Color MenuBorder => Border;
        public override Drawing.Color MenuItemBorder => Hover;
        public override Drawing.Color MenuItemSelected => Hover;
        public override Drawing.Color MenuItemSelectedGradientBegin => Hover;
        public override Drawing.Color MenuItemSelectedGradientEnd => Hover;
        public override Drawing.Color ImageMarginGradientBegin => Bg;
        public override Drawing.Color ImageMarginGradientMiddle => Bg;
        public override Drawing.Color ImageMarginGradientEnd => Bg;
    }
}

public partial class MainWindow
{
    // ==================== V7.0 PILLAR 3: DOCKER, .ENV, SSH, LAN, MICRO-TOOLS ====================

    private async void BtnDockerRefresh_Click(object sender, RoutedEventArgs e)
    {
        await RefreshDockerPanelAsync();
    }

    private async Task RefreshDockerPanelAsync()
    {
        BtnDockerRefresh.IsEnabled = false;
        TxtDockerImagesSummary.Text = "Docker sorgulanıyor...";
        try
        {
            var (available, containers, error) = await _dockerService.GetContainersAsync();
            _dockerContainers.Clear();

            if (!available)
            {
                TxtDockerImagesSummary.Text = string.IsNullOrWhiteSpace(error)
                    ? "Docker CLI/Daemon kullanılamıyor."
                    : error;
                return;
            }

            foreach (var c in containers)
            {
                _dockerContainers.Add(c);
            }

            var images = await _dockerService.GetImagesAsync();
            var runningCount = containers.Count(c => c.IsRunning);
            TxtDockerImagesSummary.Text = $"{containers.Count} konteyner ({runningCount} çalışıyor)  •  {images.Count} yerel imaj";
        }
        catch (Exception ex)
        {
            TxtDockerImagesSummary.Text = $"Docker hatası: {ex.Message}";
        }
        finally
        {
            BtnDockerRefresh.IsEnabled = true;
        }
    }

    private async void BtnDockerStart_Click(object sender, RoutedEventArgs e)
    {
        await RunDockerContainerActionAsync(start: true);
    }

    private async void BtnDockerStop_Click(object sender, RoutedEventArgs e)
    {
        await RunDockerContainerActionAsync(start: false);
    }

    private async Task RunDockerContainerActionAsync(bool start)
    {
        if (GridDockerContainers.SelectedItem is not DockerContainerInfo selected)
        {
            TxtDockerImagesSummary.Text = "Önce listeden bir konteyner seçin.";
            return;
        }

        TxtDockerImagesSummary.Text = start
            ? $"{selected.Name} başlatılıyor..."
            : $"{selected.Name} durduruluyor...";

        var output = await _dockerService.StartOrStopContainerAsync(selected.Id, start);
        TxtDevOutput.Text = $"[docker {(start ? "start" : "stop")} {selected.Name}]\n{output}";
        await RefreshDockerPanelAsync();
    }

    private async void BtnDockerLogs_Click(object sender, RoutedEventArgs e)
    {
        if (GridDockerContainers.SelectedItem is not DockerContainerInfo selected)
        {
            TxtDockerImagesSummary.Text = "Log görüntülemek için bir konteyner seçin.";
            return;
        }

        TxtDockerImagesSummary.Text = $"{selected.Name} logları alınıyor...";
        var logs = await _dockerService.GetContainerLogsAsync(selected.Id, tail: 80);
        TxtDevOutput.Text = $"[docker logs --tail 80 {selected.Name}]\n{logs}";
        TxtDockerImagesSummary.Text = $"{selected.Name} logları çıktı paneline yüklendi ✓";
    }

    private async void BtnDockerPrune_Click(object sender, RoutedEventArgs e)
    {
        var confirm = MessageBox.Show(
            "Kullanılmayan tüm durdurulmuş konteynerler, ağlar ve dangling imajlar silinecek (docker system prune -f). Devam edilsin mi?",
            "Docker System Prune",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (confirm != MessageBoxResult.Yes)
            return;

        BtnDockerPrune.IsEnabled = false;
        try
        {
            var output = await _dockerService.SystemPruneAsync();
            TxtDevOutput.Text = $"[docker system prune -f]\n{output}";
            await RefreshDockerPanelAsync();
        }
        finally
        {
            BtnDockerPrune.IsEnabled = true;
        }
    }

    private void BtnPickEnvFolder_Click(object sender, RoutedEventArgs e)
    {
        using var dialog = new Forms.FolderBrowserDialog
        {
            Description = ".env dosyalarının bulunduğu proje klasörünü seçin",
            UseDescriptionForTitle = true
        };
        if (Directory.Exists(TxtEnvFolder.Text))
            dialog.SelectedPath = TxtEnvFolder.Text;

        if (dialog.ShowDialog() == Forms.DialogResult.OK)
        {
            TxtEnvFolder.Text = dialog.SelectedPath;
            LoadEnvProfilesForFolder(dialog.SelectedPath);
        }
    }

    private void LoadEnvProfilesForFolder(string folder)
    {
        _envProfileUpdating = true;
        try
        {
            CmbEnvProfile.Items.Clear();
            var profiles = _netDevToolsService.FindEnvProfiles(folder);
            if (profiles.Count == 0)
            {
                profiles.Add(".env");
            }

            foreach (var p in profiles)
            {
                CmbEnvProfile.Items.Add(p);
            }

            CmbEnvProfile.SelectedIndex = 0;
        }
        finally
        {
            _envProfileUpdating = false;
        }

        LoadSelectedEnvProfile();
    }

    private void CmbEnvProfile_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_envProfileUpdating || !IsLoaded)
            return;

        LoadSelectedEnvProfile();
    }

    private void LoadSelectedEnvProfile()
    {
        var folder = TxtEnvFolder.Text.Trim();
        var fileName = CmbEnvProfile.SelectedItem?.ToString();
        if (string.IsNullOrWhiteSpace(folder) || string.IsNullOrWhiteSpace(fileName))
            return;

        var fullPath = Path.Combine(folder, fileName);
        _envEntries.Clear();
        if (!File.Exists(fullPath))
        {
            TxtEnvStatus.Text = $"{fileName} henüz yok (Kaydet ile oluşturulabilir)";
            return;
        }

        var entries = _netDevToolsService.ParseEnvFile(fullPath);
        foreach (var entry in entries)
        {
            _envEntries.Add(new EnvEntryRowViewModel(entry));
        }

        var secretCount = entries.Count(x => x.IsSecret);
        TxtEnvStatus.Text = $"{fileName}: {entries.Count} anahtar ({secretCount} gizli)";
    }

    private void BtnActivateEnvProfile_Click(object sender, RoutedEventArgs e)
    {
        var folder = TxtEnvFolder.Text.Trim();
        var profile = CmbEnvProfile.SelectedItem?.ToString();
        if (string.IsNullOrWhiteSpace(folder) || string.IsNullOrWhiteSpace(profile))
        {
            TxtEnvStatus.Text = "Önce klasör ve profil seçin.";
            return;
        }

        try
        {
            _netDevToolsService.SwitchEnvProfile(folder, profile);
            TxtEnvStatus.Text = $"{profile} → .env olarak aktifleştirildi ✓";
        }
        catch (Exception ex)
        {
            TxtEnvStatus.Text = $"Profil geçiş hatası: {ex.Message}";
        }
    }

    private void BtnSaveEnvFile_Click(object sender, RoutedEventArgs e)
    {
        var folder = TxtEnvFolder.Text.Trim();
        var profile = CmbEnvProfile.SelectedItem?.ToString() ?? ".env";
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
        {
            TxtEnvStatus.Text = "Geçerli bir proje klasörü seçin.";
            return;
        }

        try
        {
            var fullPath = Path.Combine(folder, profile);
            var toSave = _envEntries
                .Where(r => !string.IsNullOrWhiteSpace(r.Key))
                .Select(r => new EnvEntry
                {
                    Key = r.Key.Trim(),
                    Value = r.Value ?? string.Empty,
                    IsSecret = NetDevToolsService.IsSecretKey(r.Key)
                })
                .ToList();

            _netDevToolsService.SaveEnvFile(fullPath, toSave);
            TxtEnvStatus.Text = $"{profile} kaydedildi ({toSave.Count} satır) ✓";
        }
        catch (Exception ex)
        {
            TxtEnvStatus.Text = $"Kaydetme hatası: {ex.Message}";
        }
    }

    private void BtnToggleEnvSecret_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: EnvEntryRowViewModel row })
        {
            row.IsRevealed = !row.IsRevealed;
        }
    }

    private void BtnCopyEnvValue_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: EnvEntryRowViewModel row })
        {
            try
            {
                Clipboard.SetText(row.Value ?? string.Empty);
                TxtEnvStatus.Text = $"{row.Key} değeri panoya kopyalandı ✓";
            }
            catch
            {
                TxtEnvStatus.Text = "Pano meşgul — tekrar deneyin.";
            }
        }
    }

    private void InitializeSshProfilesUi()
    {
        _sshProfiles.Clear();
        foreach (var profile in _appSettings.SshProfiles)
        {
            _sshProfiles.Add(profile);
        }
        RefreshActiveSshTunnelsUi();
    }

    private void BtnAddSshProfile_Click(object sender, RoutedEventArgs e)
    {
        var name = TxtSshName.Text.Trim();
        var user = TxtSshUser.Text.Trim();
        var host = TxtSshHost.Text.Trim();
        var forward = TxtSshLocalForward.Text.Trim();
        if (!int.TryParse(TxtSshPort.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var port) || port is < 1 or > 65535)
        {
            port = 22;
        }

        if (string.IsNullOrWhiteSpace(host))
        {
            TxtSshStatus.Text = "Host/IP boş olamaz.";
            return;
        }

        var profile = new SshProfile
        {
            Name = string.IsNullOrWhiteSpace(name) ? host : name,
            User = user,
            Host = host,
            Port = port,
            LocalForward = forward
        };

        _sshProfiles.Add(profile);
        _appSettings.SshProfiles = _sshProfiles.ToList();
        _settingsService.Save(_appSettings);

        TxtSshName.Text = string.Empty;
        TxtSshHost.Text = string.Empty;
        TxtSshLocalForward.Text = string.Empty;
        TxtSshStatus.Text = $"{profile.Name} eklendi ✓";
    }

    private void BtnDeleteSshProfile_Click(object sender, RoutedEventArgs e)
    {
        if (GridSshProfiles.SelectedItem is not SshProfile selected)
        {
            TxtSshStatus.Text = "Silmek için bir SSH profili seçin.";
            return;
        }

        _sshProfiles.Remove(selected);
        _appSettings.SshProfiles = _sshProfiles.ToList();
        _settingsService.Save(_appSettings);
        TxtSshStatus.Text = $"{selected.Name} silindi.";
    }

    private void BtnConnectSshProfile_Click(object sender, RoutedEventArgs e)
    {
        if (GridSshProfiles.SelectedItem is not SshProfile selected)
        {
            TxtSshStatus.Text = "Bağlanmak için bir SSH profili seçin.";
            return;
        }

        try
        {
            var sshCmd = _netDevToolsService.BuildSshCommand(selected);
            var args = sshCmd.StartsWith("ssh ", StringComparison.OrdinalIgnoreCase)
                ? sshCmd[4..].Trim()
                : sshCmd;
            _rustService.LaunchInAlacritty("ssh", args);
            TxtSshStatus.Text = $"Alacritty açıldı: {sshCmd}";
        }
        catch (Exception ex)
        {
            TxtSshStatus.Text = $"SSH başlatılamadı: {ex.Message}";
        }
    }

    private void BtnRefreshSshTunnels_Click(object sender, RoutedEventArgs e)
    {
        RefreshActiveSshTunnelsUi();
    }

    private void RefreshActiveSshTunnelsUi()
    {
        var tunnels = _netDevToolsService.GetActiveSshTunnels();
        TxtActiveSshTunnels.Text = tunnels.Count == 0
            ? "Aktif SSH tüneli tespit edilmedi."
            : $"Aktif Tüneller ({tunnels.Count}): {string.Join("  |  ", tunnels)}";
    }

    private async void BtnScanLan_Click(object sender, RoutedEventArgs e)
    {
        BtnScanLan.IsEnabled = false;
        TxtLanScanStatus.Text = "LAN taranıyor...";
        try
        {
            var devices = await _netDevToolsService.ScanLanAsync();
            _lanDevices.Clear();
            foreach (var d in devices)
            {
                _lanDevices.Add(d);
            }
            TxtLanScanStatus.Text = $"{devices.Count} cihaz bulundu ✓";
        }
        catch (Exception ex)
        {
            TxtLanScanStatus.Text = $"Tarama hatası: {ex.Message}";
        }
        finally
        {
            BtnScanLan.IsEnabled = true;
        }
    }

    private void TxtJwtInput_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!IsLoaded)
            return;
        DecodeJwtLive();
    }

    private void BtnDecodeJwt_Click(object sender, RoutedEventArgs e)
    {
        DecodeJwtLive();
    }

    private void DecodeJwtLive()
    {
        var token = TxtJwtInput.Text.Trim();
        if (string.IsNullOrEmpty(token))
        {
            TxtJwtHeader.Text = string.Empty;
            TxtJwtPayload.Text = string.Empty;
            TxtJwtExpiryStatus.Text = "Token girildiğinde 0 ms anında çözülür";
            TxtJwtExpiryStatus.Foreground = (Brush)FindResource("TextMutedBrush");
            return;
        }

        var (ok, headerJson, payloadJson, expiryStatus, isExpired, error) = MicroToolsService.DecodeJwt(token);
        if (ok)
        {
            TxtJwtHeader.Text = headerJson;
            TxtJwtPayload.Text = payloadJson;
            TxtJwtExpiryStatus.Text = expiryStatus;
            TxtJwtExpiryStatus.Foreground = (Brush)FindResource(isExpired ? "AccentRedBrush" : "AccentGreenBrush");
        }
        else
        {
            TxtJwtHeader.Text = string.Empty;
            TxtJwtPayload.Text = string.Empty;
            TxtJwtExpiryStatus.Text = error;
            TxtJwtExpiryStatus.Foreground = (Brush)FindResource("AccentRedBrush");
        }
    }

    private void RegexInput_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded)
            return;
        EvaluateRegexLive();
    }

    private void EvaluateRegexLive()
    {
        var pattern = TxtRegexPattern.Text ?? string.Empty;
        var input = TxtRegexInput.Text ?? string.Empty;
        var ignoreCase = ChkRegexIgnoreCase.IsChecked == true;
        var (ok, matchCount, details, error) = MicroToolsService.EvaluateRegex(pattern, input, ignoreCase);
        if (ok)
        {
            TxtRegexStatus.Text = $"{matchCount} eşleşme bulundu";
            TxtRegexStatus.Foreground = (Brush)FindResource(matchCount > 0 ? "AccentGreenBrush" : "AccentYellowBrush");
            TxtRegexMatches.Text = details.Count > 0 ? string.Join(Environment.NewLine, details) : "(Eşleşme yok)";
        }
        else
        {
            TxtRegexStatus.Text = error;
            TxtRegexStatus.Foreground = (Brush)FindResource("AccentRedBrush");
            TxtRegexMatches.Text = string.Empty;
        }
    }

    private void TxtCronInput_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!IsLoaded)
            return;
        ExplainCronLive();
    }

    private void BtnExplainCron_Click(object sender, RoutedEventArgs e)
    {
        ExplainCronLive();
    }

    private void ExplainCronLive()
    {
        var (ok, description, next5, error) = MicroToolsService.ExplainCron(TxtCronInput.Text);
        if (ok)
        {
            TxtCronDescription.Text = description;
            TxtCronDescription.Foreground = (Brush)FindResource("AccentTealBrush");
            TxtCronNextRuns.Text = string.Join(
                Environment.NewLine,
                next5.Select((dt, i) => $"{i + 1}. {dt:yyyy-MM-dd HH:mm} ({dt:dddd})"));
        }
        else
        {
            TxtCronDescription.Text = error;
            TxtCronDescription.Foreground = (Brush)FindResource("AccentRedBrush");
            TxtCronNextRuns.Text = string.Empty;
        }
    }

    private void BtnStructuredConvert_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string mode })
            return;

        var input = TxtStructuredInput.Text ?? string.Empty;
        (bool Ok, string Output, string Error) result = mode switch
        {
            "xml2json" => MicroToolsService.XmlToJson(input),
            "json2xml" => MicroToolsService.JsonToXml(input),
            "yaml2json" => MicroToolsService.YamlToJson(input),
            "json2yaml" => MicroToolsService.JsonToYaml(input),
            "sql" => MicroToolsService.FormatSql(input),
            _ => (false, string.Empty, "Bilinmeyen dönüştürme modu.")
        };

        if (result.Ok)
        {
            TxtStructuredOutput.Text = result.Output;
            TxtStructuredStatus.Text = $"Dönüştürme tamamlandı ({mode}) ✓";
            TxtStructuredStatus.Foreground = (Brush)FindResource("AccentGreenBrush");
        }
        else
        {
            TxtStructuredOutput.Text = string.Empty;
            TxtStructuredStatus.Text = result.Error;
            TxtStructuredStatus.Foreground = (Brush)FindResource("AccentRedBrush");
        }
    }

    private void BtnCopyStructuredOutput_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(TxtStructuredOutput.Text))
            return;
        try
        {
            Clipboard.SetText(TxtStructuredOutput.Text);
            TxtStructuredStatus.Text = "Çıktı panoya kopyalandı ✓";
        }
        catch
        {
            TxtStructuredStatus.Text = "Pano meşgul — tekrar deneyin.";
        }
    }

    // ==================== V7.0 PILLAR 4: SCREEN OCR, EYEDROPPER, IMAGE & PDF TOOLBOX ====================

    private async void BtnScreenOcr_Click(object sender, RoutedEventArgs e)
    {
        await RunScreenOcrFlowAsync();
    }

    private async Task RunScreenOcrFlowAsync()
    {
        if (_screenToolActive)
            return;

        _screenToolActive = true;
        try
        {
            var selector = new RegionSelectorWindow();
            selector.ShowDialog();
            if (!selector.SelectedRegion.HasValue)
            {
                TxtScreenCaptureStatus.Text = "Ekran OCR iptal edildi.";
                return;
            }

            TxtScreenCaptureStatus.Text = "OCR metin tanıma çalışıyor...";
            var (ok, text, error) = await _screenCaptureToolsService.CaptureAndOcrAsync(selector.SelectedRegion.Value);
            if (ok && !string.IsNullOrWhiteSpace(text))
            {
                try { Clipboard.SetText(text); } catch { }
                var preview = text.Replace("\r", " ").Replace("\n", " ");
                if (preview.Length > 70)
                    preview = preview[..70] + "...";

                TxtScreenCaptureStatus.Text = $"OCR panoya kopyalandı ✓ — {preview}";
                _notifyIcon?.ShowBalloonTip(2500, "📷 Ekran OCR Tamamlandı", $"Metin panoya kopyalandı:\n{preview}", Forms.ToolTipIcon.Info);
            }
            else
            {
                var msg = string.IsNullOrWhiteSpace(error) ? "Seçili alanda metin bulunamadı." : error;
                TxtScreenCaptureStatus.Text = $"OCR: {msg}";
                _notifyIcon?.ShowBalloonTip(2200, "📷 Ekran OCR", msg, Forms.ToolTipIcon.Warning);
            }
        }
        catch (Exception ex)
        {
            TxtScreenCaptureStatus.Text = $"OCR hatası: {ex.Message}";
        }
        finally
        {
            _screenToolActive = false;
        }
    }

    private void BtnScreenEyedropper_Click(object sender, RoutedEventArgs e)
    {
        RunScreenEyedropperFlow();
    }

    private void RunScreenEyedropperFlow()
    {
        if (_screenToolActive)
            return;

        _screenToolActive = true;
        try
        {
            var picker = new EyedropperWindow();
            picker.ShowDialog();
            if (!picker.SelectedColor.HasValue)
            {
                TxtScreenCaptureStatus.Text = "Renk seçici iptal edildi.";
                return;
            }

            var color = picker.SelectedColor.Value;
            var hex = ScreenCaptureToolsService.FormatColorHex(color);
            var rgb = ScreenCaptureToolsService.FormatColorRgb(color);
            var (_, _, _, _, _, hsl, _) = MicroToolsService.ConvertHexColor(hex);
            var summary = string.IsNullOrWhiteSpace(hsl) ? $"{hex} | {rgb}" : $"{hex} | {rgb} | {hsl}";

            try { Clipboard.SetText(summary); } catch { }

            TxtHexColorInput.Text = hex;
            UpdateHexColorConversion();
            TxtScreenCaptureStatus.Text = $"Renk yakalandı ve Hızlı Araçlar'a aktarıldı ✓ — {summary}";
            _notifyIcon?.ShowBalloonTip(2500, "🎨 Renk Yakalandı", $"{summary}\nPanoya kopyalandı.", Forms.ToolTipIcon.Info);
        }
        catch (Exception ex)
        {
            TxtScreenCaptureStatus.Text = $"Renk seçici hatası: {ex.Message}";
        }
        finally
        {
            _screenToolActive = false;
        }
    }

    private void ImageCompressDropZone_PreviewDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void ImageCompressDropZone_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
        {
            TxtImgCompressPath.Text = files[0];
            TxtImgCompressStatus.Text = $"Seçildi: {Path.GetFileName(files[0])}";
        }
    }

    private void BtnPickImageCompress_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Sıkıştırılacak görseli seçin",
            Filter = "Görseller (*.jpg;*.jpeg;*.png;*.webp;*.bmp)|*.jpg;*.jpeg;*.png;*.webp;*.bmp|Tüm Dosyalar (*.*)|*.*"
        };

        if (dialog.ShowDialog() == true)
        {
            TxtImgCompressPath.Text = dialog.FileName;
            TxtImgCompressStatus.Text = $"Seçildi: {Path.GetFileName(dialog.FileName)}";
        }
    }

    private async void BtnCompressImage_Click(object sender, RoutedEventArgs e)
    {
        var inputPath = TxtImgCompressPath.Text.Trim();
        if (string.IsNullOrWhiteSpace(inputPath) || !File.Exists(inputPath))
        {
            TxtImgCompressStatus.Text = "Geçerli bir görsel dosyası seçin.";
            return;
        }

        if (!int.TryParse(TxtImgMaxWidth.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var maxWidth) || maxWidth < 64)
            maxWidth = 1920;
        if (!int.TryParse(TxtImgQuality.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var quality) || quality is < 10 or > 100)
            quality = 82;

        var stripExif = ChkImgStripExif.IsChecked == true;
        BtnCompressImage.IsEnabled = false;
        TxtImgCompressStatus.Text = "Görsel sıkıştırılıyor...";
        try
        {
            var (ok, beforeBytes, afterBytes, outputPath, msg) =
                await _imagePdfService.CompressAndStripExifAsync(inputPath, maxWidth, quality, stripExif);

            if (ok)
            {
                var beforeKb = beforeBytes / 1024.0;
                var afterKb = afterBytes / 1024.0;
                var savedPct = beforeBytes > 0 ? Math.Max(0, (1.0 - (double)afterBytes / beforeBytes) * 100.0) : 0;
                TxtImgCompressStatus.Text = $"✓ {beforeKb:N1} KB → {afterKb:N1} KB (%{savedPct:N0} tasarruf) • {Path.GetFileName(outputPath)}";
            }
            else
            {
                TxtImgCompressStatus.Text = $"Hata: {msg}";
            }
        }
        catch (Exception ex)
        {
            TxtImgCompressStatus.Text = $"Sıkıştırma hatası: {ex.Message}";
        }
        finally
        {
            BtnCompressImage.IsEnabled = true;
        }
    }

    private void BtnPickPdfFiles_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "PDF dosyalarını seçin",
            Filter = "PDF Dosyaları (*.pdf)|*.pdf",
            Multiselect = true
        };

        if (dialog.ShowDialog() == true && dialog.FileNames.Length > 0)
        {
            _selectedPdfFiles = dialog.FileNames.ToList();
            TxtPdfSelectedFiles.Text = _selectedPdfFiles.Count == 1
                ? _selectedPdfFiles[0]
                : $"{_selectedPdfFiles.Count} PDF seçildi: {string.Join(", ", _selectedPdfFiles.Select(Path.GetFileName))}";
            TxtPdfOutput.Text = $"{_selectedPdfFiles.Count} PDF hazır.";
        }
    }

    private async void BtnPdfMerge_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedPdfFiles.Count < 2)
        {
            TxtPdfOutput.Text = "Birleştirmek için en az 2 PDF seçin.";
            return;
        }

        var dir = Path.GetDirectoryName(_selectedPdfFiles[0]) ?? Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
        var outputPath = Path.Combine(dir, $"birlesik_{DateTime.Now:yyyyMMdd_HHmmss}.pdf");
        TxtPdfOutput.Text = "PDF dosyaları birleştiriliyor...";
        var (ok, outFile, msg) = await _imagePdfService.MergePdfsAsync(_selectedPdfFiles, outputPath);
        TxtPdfOutput.Text = ok ? $"✓ Birleştirildi: {outFile}\n{msg}" : $"Hata: {msg}";
    }

    private async void BtnPdfSplit_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedPdfFiles.Count == 0)
        {
            TxtPdfOutput.Text = "Ayırmak için önce bir PDF seçin.";
            return;
        }

        var src = _selectedPdfFiles[0];
        var outDir = Path.Combine(
            Path.GetDirectoryName(src) ?? Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
            $"{Path.GetFileNameWithoutExtension(src)}_split");
        var range = TxtPdfPageRange.Text.Trim();
        TxtPdfOutput.Text = "PDF ayrılıyor...";
        var (ok, files, msg) = await _imagePdfService.SplitPdfAsync(src, outDir, range);
        TxtPdfOutput.Text = ok
            ? $"✓ {files.Count} dosya oluşturuldu ({outDir})\n{msg}"
            : $"Hata: {msg}";
    }

    private async void BtnPdfCompress_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedPdfFiles.Count == 0)
        {
            TxtPdfOutput.Text = "Sıkıştırmak için önce bir PDF seçin.";
            return;
        }

        var src = _selectedPdfFiles[0];
        var outPath = Path.Combine(
            Path.GetDirectoryName(src) ?? Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
            $"{Path.GetFileNameWithoutExtension(src)}_compressed.pdf");
        TxtPdfOutput.Text = "PDF sıkıştırılıyor...";
        var (ok, beforeBytes, afterBytes, outFile, msg) = await _imagePdfService.CompressPdfAsync(src, outPath);
        TxtPdfOutput.Text = ok
            ? $"✓ {beforeBytes / 1024.0:N1} KB → {afterBytes / 1024.0:N1} KB\n{outFile}\n{msg}"
            : $"Hata: {msg}";
    }

    private async void BtnPdfExtractText_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedPdfFiles.Count == 0)
        {
            TxtPdfOutput.Text = "Metin çıkarmak için önce bir PDF seçin.";
            return;
        }

        TxtPdfOutput.Text = "PDF metni çıkarılıyor...";
        var (ok, text, pageCount, msg) = await _imagePdfService.ExtractPdfTextAsync(_selectedPdfFiles[0]);
        if (ok)
        {
            TxtPdfOutput.Text = $"[{pageCount} sayfa • {msg}]\n{text}";
        }
        else
        {
            TxtPdfOutput.Text = $"Hata: {msg}";
        }
    }

    // ==================== V7.0 PILLAR 5: LOCAL AI PALETTE, CLIPBOARD AI & BENCHMARK ====================

    private async Task GeneratePaletteAiCommandAsync(string prompt)
    {
        if (_paletteAiRunning)
            return;

        if (string.IsNullOrWhiteSpace(prompt))
        {
            BorderPaletteAiResult.Visibility = Visibility.Visible;
            TxtPaletteAiCommand.Text = string.Empty;
            TxtPaletteAiExplanation.Text = "Örnek kullanım: ? 100MB'dan büyük dosyaları bul";
            return;
        }

        _paletteAiRunning = true;
        BorderPaletteAiResult.Visibility = Visibility.Visible;
        TxtPaletteAiCommand.Text = "Yerel AI komut üretiyor...";
        TxtPaletteAiExplanation.Text = $"İstek: {prompt}";
        BtnPaletteAiRun.IsEnabled = false;
        try
        {
            var (ok, command, explanation, error) = await _localAiToolsService.GenerateShellCommandAsync(prompt);
            if (ok && !string.IsNullOrWhiteSpace(command))
            {
                TxtPaletteAiCommand.Text = command;
                TxtPaletteAiExplanation.Text = string.IsNullOrWhiteSpace(explanation)
                    ? "Komut hazır — tek tıkla dahili terminalde çalıştırabilirsiniz."
                    : explanation;
                BtnPaletteAiRun.IsEnabled = true;
            }
            else
            {
                TxtPaletteAiCommand.Text = string.Empty;
                TxtPaletteAiExplanation.Text = string.IsNullOrWhiteSpace(error)
                    ? "Komut üretilemedi (LM Studio veya Ollama çalışıyor mu?)."
                    : error;
            }
        }
        catch (Exception ex)
        {
            TxtPaletteAiCommand.Text = string.Empty;
            TxtPaletteAiExplanation.Text = $"AI hatası: {ex.Message}";
        }
        finally
        {
            _paletteAiRunning = false;
        }
    }

    private async void BtnPaletteAiRun_Click(object sender, RoutedEventArgs e)
    {
        var cmd = TxtPaletteAiCommand.Text.Trim();
        if (string.IsNullOrWhiteSpace(cmd))
            return;

        CloseCommandPalette();
        SelectTabByIndex(8);
        TxtQuickCmd.Text = cmd;
        await ExecuteQuickCommandAsync();
    }

    private void BtnPaletteAiCopy_Click(object sender, RoutedEventArgs e)
    {
        var cmd = TxtPaletteAiCommand.Text.Trim();
        if (string.IsNullOrWhiteSpace(cmd))
            return;

        try
        {
            Clipboard.SetText(cmd);
            TxtPaletteAiExplanation.Text = "Komut panoya kopyalandı ✓";
        }
        catch
        {
            TxtPaletteAiExplanation.Text = "Pano meşgul — tekrar deneyin.";
        }
    }

    private void ClipboardItemCard_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { Tag: ClipboardHistoryEntry entry })
        {
            _selectedClipboardEntry = entry;
            TxtClipboardStatus.Text = $"AI için seçildi: {entry.Preview}";
        }
    }

    private async void BtnClipboardAiAction_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string actionType })
            return;

        var target = _selectedClipboardEntry ?? _clipboardEntries.FirstOrDefault();
        if (target is null || string.IsNullOrWhiteSpace(target.Text))
        {
            TxtClipboardStatus.Text = "Önce pano geçmişinde bir öğe bulunmalı.";
            return;
        }

        var actionTitle = actionType switch
        {
            "explain_error" => "🐞 Hata Analizi",
            "summarize" => "📝 Pano Özeti",
            "translate_tr" => "🇹🇷 Türkçe Çeviri",
            _ => "🤖 Yerel AI"
        };

        BorderClipboardAiResult.Visibility = Visibility.Visible;
        TxtClipboardAiTitle.Text = $"{actionTitle} (Çalışıyor...)";
        TxtClipboardAiOutput.Text = "Yerel AI sunucusundan yanıt bekleniyor...";
        BtnClipAiExplain.IsEnabled = false;
        BtnClipAiSummarize.IsEnabled = false;
        BtnClipAiTranslate.IsEnabled = false;

        try
        {
            var (ok, response, error) = await _localAiToolsService.RunClipboardAiActionAsync(target.Text, actionType);
            TxtClipboardAiTitle.Text = ok ? $"{actionTitle} ✓" : $"{actionTitle} (Hata)";
            TxtClipboardAiOutput.Text = ok ? response : error;
        }
        catch (Exception ex)
        {
            TxtClipboardAiTitle.Text = $"{actionTitle} (Hata)";
            TxtClipboardAiOutput.Text = ex.Message;
        }
        finally
        {
            BtnClipAiExplain.IsEnabled = true;
            BtnClipAiSummarize.IsEnabled = true;
            BtnClipAiTranslate.IsEnabled = true;
        }
    }

    private void BtnCopyClipboardAiResult_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(TxtClipboardAiOutput.Text))
            return;
        try
        {
            Clipboard.SetText(TxtClipboardAiOutput.Text);
            TxtClipboardStatus.Text = "AI yanıtı panoya kopyalandı ✓";
        }
        catch { }
    }

    private void BtnCloseClipboardAiResult_Click(object sender, RoutedEventArgs e)
    {
        BorderClipboardAiResult.Visibility = Visibility.Collapsed;
    }

    private async void BtnRunAiBenchmark_Click(object sender, RoutedEventArgs e)
    {
        if (_aiBenchmarkRunning)
            return;

        _aiBenchmarkRunning = true;
        BtnRunAiBenchmark.IsEnabled = false;
        TxtAiBenchmarkStatus.Text = "Benchmark çalışıyor...";
        try
        {
            var result = await _localAiToolsService.RunModelBenchmarkAsync(_monitorService);
            if (result.Ok)
            {
                TxtBenchProviderModel.Text = $"{result.Provider} / {result.ModelName}";
                TxtBenchTtft.Text = $"{result.TtftMs:N0} ms";
                TxtBenchTps.Text = $"{result.TokensPerSec:N1} tok/s";
                TxtBenchVram.Text = $"{result.VramBeforeMb:N0} → {result.VramPeakMb:N0} MB";
                TxtAiBenchmarkStatus.Text = $"Tamamlandı ({result.GeneratedTokens} tok • {result.TotalTimeMs:N0} ms) ✓";
            }
            else
            {
                TxtAiBenchmarkStatus.Text = result.Error;
            }
        }
        catch (Exception ex)
        {
            TxtAiBenchmarkStatus.Text = $"Benchmark hatası: {ex.Message}";
        }
        finally
        {
            BtnRunAiBenchmark.IsEnabled = true;
            _aiBenchmarkRunning = false;
        }
    }
}

internal sealed class PowerPlanRowViewModel
{
    public string Guid { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public bool IsActive { get; init; }
    public string StatusDot { get; init; } = "○";
    public Brush DotBrush { get; init; } = Brushes.Gray;
    public Brush BorderBrush { get; init; } = Brushes.Gray;
    public Brush BackgroundBrush { get; init; } = Brushes.Transparent;
}

internal sealed class StartupAppRowViewModel
{
    public string Name { get; init; } = string.Empty;
    public string Command { get; init; } = string.Empty;
    public bool IsEnabled { get; init; }
    public string StatusText { get; init; } = string.Empty;
    public Brush StatusBrush { get; init; } = Brushes.White;
}

internal sealed class GitRepoRowViewModel
{
    public string Name { get; init; } = string.Empty;
    public string Path { get; init; } = string.Empty;
    public string Branch { get; init; } = string.Empty;
    public int ChangedFilesCount { get; init; }
    public bool IsDirty { get; init; }
    public string StatusText { get; init; } = string.Empty;
    public Brush StatusBrush { get; init; } = Brushes.LightGreen;
    public string LastCommitMessage { get; init; } = string.Empty;
    public string LastCommitRelativeTime { get; init; } = string.Empty;
    public string RemoteUrl { get; init; } = string.Empty;
}

internal sealed class CuratedAppCardViewModel
{
    public string Name { get; init; } = string.Empty;
    public string Id { get; init; } = string.Empty;
    public string Category { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public bool IsInstalled { get; init; }
    public bool CanInstall { get; init; }
    public Visibility InstalledBadgeVisibility => IsInstalled ? Visibility.Visible : Visibility.Collapsed;
    public Visibility InstallButtonVisibility => IsInstalled ? Visibility.Collapsed : Visibility.Visible;

    public CuratedAppCardViewModel WithCanInstall(bool canInstall) => new()
    {
        Name = Name,
        Id = Id,
        Category = Category,
        Description = Description,
        IsInstalled = IsInstalled,
        CanInstall = canInstall
    };
}

internal sealed class CommandPaletteItem
{
    public CommandPaletteItem(string icon, string title, string category, string shortcutHint, string keywords, Action execute)
    {
        Icon = icon;
        Title = title;
        Category = category;
        ShortcutHint = shortcutHint;
        Keywords = keywords;
        Execute = execute;
    }

    public string Icon { get; }
    public string Title { get; }
    public string Category { get; }
    public string ShortcutHint { get; }
    public string Keywords { get; }
    public Action Execute { get; }
    public Visibility ShortcutVisibility => string.IsNullOrWhiteSpace(ShortcutHint) ? Visibility.Collapsed : Visibility.Visible;
}

internal sealed class DeepCleanTargetViewModel
{
    public string Id { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string PathOrTool { get; init; } = string.Empty;
    public double SizeMb { get; init; }
    public bool IsSelected { get; set; }
    public bool RequiresAdmin { get; init; }
    public string Description { get; init; } = string.Empty;

    public Visibility AdminBadgeVisibility => RequiresAdmin ? Visibility.Visible : Visibility.Collapsed;
    public string SizeBadgeText => Id.Equals("winsxs", StringComparison.OrdinalIgnoreCase) && SizeMb <= 0
        ? "DISM (1-5 dk)"
        : $"{SizeMb:N1} MB";
}

internal sealed class PathEntryRowViewModel
{
    public int Index { get; init; }
    public string Path { get; init; } = string.Empty;
    public bool Exists { get; init; }
    public bool IsDuplicate { get; init; }
    public string StatusText => !Exists ? "✕ Yok" : IsDuplicate ? "⚠ Kopya" : "✓ Mevcut";
}

internal sealed class SavedWorkspaceRowViewModel
{
    public SavedWorkspace Workspace { get; init; } = new();
    public string Name => Workspace.Name;
    public string WindowCountText => $"{Workspace.Windows.Count} pencere";
}

internal sealed class CustomWidgetViewModel : System.ComponentModel.INotifyPropertyChanged
{
    private string _outputText = "Yükleniyor...";

    public CustomWidgetViewModel(CustomWidgetDef def)
    {
        Def = def;
    }

    public CustomWidgetDef Def { get; }
    public string Title => Def.Title;

    public string OutputText
    {
        get => _outputText;
        set
        {
            if (string.Equals(_outputText, value, StringComparison.Ordinal))
                return;
            _outputText = value;
            PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(OutputText)));
        }
    }

    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
}

internal sealed class EnvEntryRowViewModel : System.ComponentModel.INotifyPropertyChanged
{
    private string _key = string.Empty;
    private string _value = string.Empty;
    private bool _isSecret;
    private bool _isRevealed;

    public EnvEntryRowViewModel()
    {
    }

    public EnvEntryRowViewModel(EnvEntry entry)
    {
        _key = entry.Key;
        _value = entry.Value;
        _isSecret = entry.IsSecret;
        _isRevealed = !entry.IsSecret;
    }

    public string Key
    {
        get => _key;
        set
        {
            if (string.Equals(_key, value, StringComparison.Ordinal))
                return;
            _key = value;
            _isSecret = NetDevToolsService.IsSecretKey(_key);
            if (!_isSecret)
                _isRevealed = true;
            NotifyAll();
        }
    }

    public string Value
    {
        get => _value;
        set
        {
            if (string.Equals(_value, value, StringComparison.Ordinal))
                return;
            _value = value;
            NotifyAll();
        }
    }

    public bool IsSecret => _isSecret;

    public bool IsRevealed
    {
        get => _isRevealed;
        set
        {
            if (_isRevealed == value)
                return;
            _isRevealed = value;
            NotifyAll();
        }
    }

    public string DisplayValue
    {
        get => _isSecret && !_isRevealed ? "••••••" : _value;
        set
        {
            if (string.Equals(value, "••••••", StringComparison.Ordinal))
                return;
            _value = value ?? string.Empty;
            NotifyAll();
        }
    }

    public string RevealButtonLabel => _isSecret && !_isRevealed ? "Göster" : "Gizle";

    private void NotifyAll()
    {
        PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(Key)));
        PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(Value)));
        PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(DisplayValue)));
        PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(RevealButtonLabel)));
    }

    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
}
