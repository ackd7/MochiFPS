using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using MochiFPS.Controls;
using MochiFPS.Models;
using MochiFPS.Services;

namespace MochiFPS.Windows;

public partial class MainWindow : Window
{
    private readonly SettingsService _settings;
    private readonly HardwareMonitorService _hwService;
    private readonly FpsMonitorService _fpsService;
    private readonly AutoStartService _autoStartService;

    private readonly Queue<double> _cpuPowerHistory = new(60);
    private readonly Queue<double> _gpuPowerHistory = new(60);
    private readonly Queue<string> _timeLabels = new(60);
    private List<RunningProcessInfo> _allRunningProcesses = new();
    private bool _isInitializingUi = true;
    private bool _allowRealClose;

    public MainWindow(
        SettingsService settings,
        HardwareMonitorService hwService,
        FpsMonitorService fpsService,
        AutoStartService autoStartService)
    {
        InitializeComponent();
        _settings = settings;
        _hwService = hwService;
        _fpsService = fpsService;
        _autoStartService = autoStartService;

        SourceInitialized += (_, _) => NativeMethods.ApplyLiquidGlassBackdrop(this, enableAcrylic: false);
        IsVisibleChanged += (_, _) => _hwService.SetDashboardVisible(IsVisible);
        Closing += OnWindowClosing;

        LoadSettingsIntoUi();
        RefreshBlacklistUi();
        RefreshHistoryUi();

        _settings.HistoryChanged += () => Dispatcher.Invoke(RefreshHistoryUi);
        _hwService.SnapshotUpdated += snap => Dispatcher.BeginInvoke(() => UpdateHardwareUi(snap));
        _fpsService.SnapshotUpdated += snap => Dispatcher.BeginInvoke(() => UpdateFpsUi(snap));

        _isInitializingUi = false;
    }

    public void ForceClose()
    {
        _allowRealClose = true;
        Close();
    }

    private void OnWindowClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_allowRealClose) return;
        e.Cancel = true;
        Hide();
        _hwService.SetDashboardVisible(false);
    }

    private void LoadSettingsIntoUi()
    {
        var s = _settings.Current;

        ChkOsdEnabled.IsChecked = s.OsdEnabled;
        ChkOsdOnlyInGame.IsChecked = s.OsdShowOnlyInGame;
        SliderOsdOpacity.Value = s.OsdOpacity;
        TxtOsdOpacityVal.Text = $"{s.OsdOpacity * 100:F0}%";
        SliderOsdScale.Value = s.OsdScale;
        TxtOsdScaleVal.Text = $"{s.OsdScale * 100:F0}%";
        BtnToggleOsdLock.Content = s.OsdLocked ? "解锁拖动位置" : "锁定并恢复穿透";

        ChkShowFps.IsChecked = s.OsdShowFps;
        ChkShowOnePct.IsChecked = s.OsdShowOnePercentLow;
        ChkShowFrameTime.IsChecked = s.OsdShowFrameTime;
        ChkShowSparkline.IsChecked = s.OsdShowSparkline;
        ChkShowCpuTemp.IsChecked = s.OsdShowCpuTemp;
        ChkShowCpuPower.IsChecked = s.OsdShowCpuPower;
        ChkShowGpuTemp.IsChecked = s.OsdShowGpuTemp;
        ChkShowGpuPower.IsChecked = s.OsdShowGpuPower;
        ChkShowRam.IsChecked = s.OsdShowRamUsage;

        ChkAutoStart.IsChecked = s.AutoStartEnabled || _autoStartService.IsTaskRegistered();
        SliderBootDelay.Value = Math.Clamp(s.AutoStartDelaySeconds, 0, 300);
        TxtBootDelaySeconds.Text = s.AutoStartDelaySeconds.ToString();

        ChkStartMinimized.IsChecked = s.StartMinimizedToTray;
        ChkShowSummary.IsChecked = s.ShowPostGameSummary;
        SliderMinDuration.Value = Math.Clamp(s.MinSessionDurationSeconds, 5, 120);
        TxtMinDurationVal.Text = $"{s.MinSessionDurationSeconds}s";
        HighlightPollingButton(s.PollingIntervalMs);
    }

    private void UpdateHardwareUi(HardwareSnapshot hw)
    {
        if (!IsVisible) return;

        TxtCpuName.Text = hw.CpuName;
        TxtDashCpuTemp.Text = hw.CpuTempC > 0 ? $"{hw.CpuTempC:F0} °C" : "-- °C";
        TxtDashCpuPower.Text = hw.CpuPowerW > 0 ? $"{hw.CpuPowerW:F1} W" : "-- W";
        TxtDashCpuLoad.Text = $"占用率 {hw.CpuLoadPercent:F0}%";

        TxtGpuName.Text = hw.GpuName;
        TxtDashGpuTemp.Text = hw.GpuTempC > 0 ? $"{hw.GpuTempC:F0} °C" : "-- °C";
        TxtDashGpuPower.Text = hw.GpuPowerW > 0 ? $"{hw.GpuPowerW:F1} W" : "-- W";
        TxtDashGpuLoad.Text = $"占用率 {hw.GpuLoadPercent:F0}%";

        TxtDashRam.Text = hw.RamTotalGb > 0 ? $"{hw.RamUsedGb:F1} / {hw.RamTotalGb:F0} GB" : "-- / -- GB";
        TxtDashGpuVram.Text = hw.GpuMemoryTotalMb > 0
            ? $"显存 {hw.GpuMemoryUsedMb:F0} / {hw.GpuMemoryTotalMb:F0} MB"
            : "显存信息待读取";
        TxtDashTotalPower.Text = hw.TotalPowerW > 0 ? $"{hw.TotalPowerW:F0} W" : "-- W";

        SensorList.ItemsSource = hw.AllSensors;

        _cpuPowerHistory.Enqueue(hw.CpuPowerW);
        _gpuPowerHistory.Enqueue(hw.GpuPowerW);
        _timeLabels.Enqueue(hw.Timestamp.ToString("HH:mm:ss"));
        while (_cpuPowerHistory.Count > 45) _cpuPowerHistory.Dequeue();
        while (_gpuPowerHistory.Count > 45) _gpuPowerHistory.Dequeue();
        while (_timeLabels.Count > 45) _timeLabels.Dequeue();

        LivePowerChart.SetData(new List<ChartSeriesData>
        {
            new()
            {
                Name = "GPU 功耗",
                Unit = "W",
                StrokeColor = System.Windows.Media.Color.FromRgb(167, 139, 250),
                Values = _gpuPowerHistory.ToList()
            },
            new()
            {
                Name = "CPU 功耗",
                Unit = "W",
                StrokeColor = System.Windows.Media.Color.FromRgb(56, 189, 248),
                Values = _cpuPowerHistory.ToList()
            }
        }, _timeLabels.ToList());

        // Update memory footprint indicator
        double memMb = Process.GetCurrentProcess().WorkingSet64 / (1024.0 * 1024.0);
        TxtMemoryFootprint.Text = $"当前占用约 {memMb:F0} MB";
    }

    private void UpdateFpsUi(FpsSnapshot fps)
    {
        if (!IsVisible) return;

        if (_fpsService.IsEtwRunning)
        {
            EtwStatusDot.Fill = (System.Windows.Media.Brush)FindResource("AccentMintBrush");
            TxtEtwStatus.Text = "ETW 引擎运行中";
        }
        else
        {
            EtwStatusDot.Fill = (System.Windows.Media.Brush)FindResource("AccentCoralBrush");
            TxtEtwStatus.Text = "ETW 未启动 (需管理员)";
        }

        if (fps.IsGameActive)
        {
            BadgeGameState.Background = new SolidColorBrush(System.Windows.Media.Color.FromArgb(64, 52, 130, 255));
            TxtGameStateBadge.Text = "正在监测游戏";
            TxtGameStateBadge.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(147, 197, 253));
            TxtActiveGameName.Text = $"{fps.WindowTitle} ({fps.ProcessName}.exe)";

            TxtDashFps.Text = $"{fps.CurrentFps:F0}";
            TxtDashOnePct.Text = $"{fps.OnePercentLowFps:F0} FPS";
            TxtDashFrameTime.Text = $"{fps.FrameTimeMs:F1} ms";
        }
        else
        {
            BadgeGameState.Background = new SolidColorBrush(System.Windows.Media.Color.FromArgb(52, 52, 211, 153));
            TxtGameStateBadge.Text = "待机监测中";
            TxtGameStateBadge.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(110, 231, 183));
            TxtActiveGameName.Text = "启动任意游戏后自动检测帧率与功耗";

            TxtDashFps.Text = "--";
            TxtDashOnePct.Text = "-- FPS";
            TxtDashFrameTime.Text = "-- ms";
        }
    }

    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;

        PageDashboard.Visibility = Visibility.Collapsed;
        PageOsd.Visibility = Visibility.Collapsed;
        PageBlacklist.Visibility = Visibility.Collapsed;
        PageHistory.Visibility = Visibility.Collapsed;
        PageSettings.Visibility = Visibility.Collapsed;

        if (NavDashboard.IsChecked == true)
        {
            TxtPageTitle.Text = "实时概览";
            PageDashboard.Visibility = Visibility.Visible;
        }
        else if (NavOsd.IsChecked == true)
        {
            TxtPageTitle.Text = "游戏悬浮窗 (OSD)";
            PageOsd.Visibility = Visibility.Visible;
        }
        else if (NavBlacklist.IsChecked == true)
        {
            TxtPageTitle.Text = "进程黑名单";
            PageBlacklist.Visibility = Visibility.Visible;
            RefreshRunningProcesses();
        }
        else if (NavHistory.IsChecked == true)
        {
            TxtPageTitle.Text = "游玩记录";
            PageHistory.Visibility = Visibility.Visible;
            RefreshHistoryUi();
        }
        else if (NavSettings.IsChecked == true)
        {
            TxtPageTitle.Text = "启动与设置";
            PageSettings.Visibility = Visibility.Visible;
        }
    }

    // --- OSD Handlers ---
    private void OsdSetting_Changed(object sender, RoutedEventArgs e)
    {
        if (_isInitializingUi) return;
        var s = _settings.Current;
        s.OsdEnabled = ChkOsdEnabled.IsChecked == true;
        s.OsdShowOnlyInGame = ChkOsdOnlyInGame.IsChecked == true;
        s.OsdShowFps = ChkShowFps.IsChecked == true;
        s.OsdShowOnePercentLow = ChkShowOnePct.IsChecked == true;
        s.OsdShowFrameTime = ChkShowFrameTime.IsChecked == true;
        s.OsdShowSparkline = ChkShowSparkline.IsChecked == true;
        s.OsdShowCpuTemp = ChkShowCpuTemp.IsChecked == true;
        s.OsdShowCpuPower = ChkShowCpuPower.IsChecked == true;
        s.OsdShowGpuTemp = ChkShowGpuTemp.IsChecked == true;
        s.OsdShowGpuPower = ChkShowGpuPower.IsChecked == true;
        s.OsdShowRamUsage = ChkShowRam.IsChecked == true;
        _settings.Save();
    }

    private void OsdSlider_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_isInitializingUi) return;
        var s = _settings.Current;
        s.OsdOpacity = Math.Round(SliderOsdOpacity.Value, 2);
        s.OsdScale = Math.Round(SliderOsdScale.Value, 2);
        TxtOsdOpacityVal.Text = $"{s.OsdOpacity * 100:F0}%";
        TxtOsdScaleVal.Text = $"{s.OsdScale * 100:F0}%";
        _settings.Save();
    }

    private void ToggleOsdLock_Click(object sender, RoutedEventArgs e)
    {
        _settings.Current.OsdLocked = !_settings.Current.OsdLocked;
        BtnToggleOsdLock.Content = _settings.Current.OsdLocked ? "解锁拖动位置" : "锁定并恢复穿透";
        _settings.Save();
    }

    private void OsdCorner_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button btn && btn.Tag is string tag &&
            Enum.TryParse<OsdCornerPosition>(tag, out var pos))
        {
            _settings.Current.OsdPosition = pos;
            _settings.Save();
        }
    }

    // --- Blacklist Handlers ---
    private void RefreshBlacklistUi()
    {
        BlacklistItems.ItemsSource = null;
        BlacklistItems.ItemsSource = _settings.Current.ProcessBlacklist.ToList();
    }

    private void RefreshRunningProcesses()
    {
        _allRunningProcesses = ProcessScannerService.GetRunningProcesses(_settings);
        ApplyProcessSearchFilter();
    }

    private void ApplyProcessSearchFilter()
    {
        string q = TxtSearchProcess.Text?.Trim() ?? string.Empty;
        var filtered = _allRunningProcesses
            .Where(p => !p.IsBlacklisted &&
                        (string.IsNullOrEmpty(q) ||
                         p.ProcessName.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                         p.WindowTitle.Contains(q, StringComparison.OrdinalIgnoreCase)))
            .Take(80)
            .ToList();

        RunningProcessList.ItemsSource = filtered;
    }

    private void RefreshProcesses_Click(object sender, RoutedEventArgs e) => RefreshRunningProcesses();
    private void SearchProcess_TextChanged(object sender, TextChangedEventArgs e) => ApplyProcessSearchFilter();

    private void AddManualBlacklist_Click(object sender, RoutedEventArgs e)
    {
        string name = TxtManualBlacklist.Text.Trim();
        if (string.IsNullOrWhiteSpace(name)) return;
        if (_settings.AddToBlacklist(name))
        {
            TxtManualBlacklist.Clear();
            RefreshBlacklistUi();
            RefreshRunningProcesses();
        }
    }

    private void BlacklistRunningProcess_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button btn && btn.Tag is string procName)
        {
            if (_settings.AddToBlacklist(procName))
            {
                RefreshBlacklistUi();
                RefreshRunningProcesses();
            }
        }
    }

    private void RemoveBlacklist_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button btn && btn.Tag is string procName)
        {
            if (_settings.RemoveFromBlacklist(procName))
            {
                RefreshBlacklistUi();
                RefreshRunningProcesses();
            }
        }
    }

    private void ResetBlacklist_Click(object sender, RoutedEventArgs e)
    {
        _settings.ResetBlacklistToDefault();
        RefreshBlacklistUi();
        RefreshRunningProcesses();
    }

    // --- History Handlers ---
    private void RefreshHistoryUi()
    {
        var items = _settings.SessionHistory.ToList();
        HistoryList.ItemsSource = items;
        TxtEmptyHistory.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OpenHistoryReport_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button btn && btn.Tag is GameSessionReport report)
        {
            var win = new SessionSummaryWindow(report);
            win.Show();
        }
    }

    private void DeleteHistoryReport_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button btn && btn.Tag is string id)
        {
            _settings.DeleteSessionReport(id);
        }
    }

    // --- Auto-start & General Settings Handlers ---
    private void AutoStartSwitch_Changed(object sender, RoutedEventArgs e)
    {
        if (_isInitializingUi) return;
        ApplyAutoStartInternal();
    }

    private void SliderBootDelay_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_isInitializingUi || TxtBootDelaySeconds == null) return;
        TxtBootDelaySeconds.Text = ((int)Math.Round(SliderBootDelay.Value)).ToString();
    }

    private void QuickDelay_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button btn && btn.Tag is string s && int.TryParse(s, out int sec))
        {
            SliderBootDelay.Value = sec;
            TxtBootDelaySeconds.Text = sec.ToString();
        }
    }

    private void ApplyAutoStart_Click(object sender, RoutedEventArgs e) => ApplyAutoStartInternal();

    private void ApplyAutoStartInternal()
    {
        bool enabled = ChkAutoStart.IsChecked == true;
        if (!int.TryParse(TxtBootDelaySeconds.Text.Trim(), out int delaySec))
            delaySec = (int)Math.Round(SliderBootDelay.Value);

        delaySec = Math.Clamp(delaySec, 0, 600);
        TxtBootDelaySeconds.Text = delaySec.ToString();
        if (delaySec <= 300) SliderBootDelay.Value = delaySec;

        _settings.Current.AutoStartEnabled = enabled;
        _settings.Current.AutoStartDelaySeconds = delaySec;
        _settings.Save();

        var (success, message) = _autoStartService.ApplyAutoStart(
            enabled,
            delaySec,
            _settings.Current.StartMinimizedToTray);

        TxtAutoStartStatus.Text = message;
        TxtAutoStartStatus.Foreground = success
            ? (System.Windows.Media.Brush)FindResource("AccentMintBrush")
            : (System.Windows.Media.Brush)FindResource("AccentCoralBrush");
    }

    private void GeneralSetting_Changed(object sender, RoutedEventArgs e)
    {
        if (_isInitializingUi) return;
        _settings.Current.StartMinimizedToTray = ChkStartMinimized.IsChecked == true;
        _settings.Current.ShowPostGameSummary = ChkShowSummary.IsChecked == true;
        _settings.Save();

        if (_settings.Current.AutoStartEnabled)
        {
            _autoStartService.ApplyAutoStart(
                true,
                _settings.Current.AutoStartDelaySeconds,
                _settings.Current.StartMinimizedToTray);
        }
    }

    private void GeneralSlider_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_isInitializingUi || TxtMinDurationVal == null) return;
        int sec = (int)Math.Round(SliderMinDuration.Value);
        _settings.Current.MinSessionDurationSeconds = sec;
        TxtMinDurationVal.Text = $"{sec}s";
        _settings.Save();
    }

    private void PollingInterval_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button btn && btn.Tag is string s && int.TryParse(s, out int ms))
        {
            _settings.Current.PollingIntervalMs = ms;
            HighlightPollingButton(ms);
            _settings.Save();
        }
    }

    private void HighlightPollingButton(int ms)
    {
        var accent = (System.Windows.Style)FindResource("MiuixAccentButtonStyle");
        var normal = (System.Windows.Style)FindResource("MiuixPillButtonStyle");
        BtnPoll500.Style = ms == 500 ? accent : normal;
        BtnPoll1000.Style = ms == 1000 ? accent : normal;
        BtnPoll2000.Style = ms == 2000 ? accent : normal;
    }

    // --- Window Chrome ---
    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed)
            DragMove();
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void HideToTray_Click(object sender, RoutedEventArgs e) => Close();
}
