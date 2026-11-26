using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using Microsoft.Win32;
using MochiFPS.Controls;
using MochiFPS.Models;
using MochiFPS.Services;

namespace MochiFPS.Windows;

public partial class MainWindow : Window
{
    private sealed class HistoryListItem
    {
        public required GameSessionReport Report { get; init; }
        public bool IsSelected { get; init; }
    }

    private readonly SettingsService _settings;
    private readonly HardwareMonitorService _hwService;
    private readonly FpsMonitorService _fpsService;
    private readonly AutoStartService _autoStartService;

    private readonly Queue<double> _cpuPowerHistory = new(60);
    private readonly Queue<double> _gpuPowerHistory = new(60);
    private readonly Queue<double> _cpuTempHistory = new(60);
    private readonly Queue<double> _gpuTempHistory = new(60);
    private readonly Queue<string> _timeLabels = new(60);

    private List<RunningProcessInfo> _allRunningProcesses = new();
    private GameSessionReport? _selectedHistoryReport;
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
        UpdateOsdPreview();

        _settings.SettingsChanged += s => Dispatcher.BeginInvoke(() => SyncExternalSettings(s));
        _settings.HistoryChanged += () => Dispatcher.Invoke(RefreshHistoryUi);
        _hwService.SnapshotUpdated += snap => Dispatcher.BeginInvoke(() => UpdateHardwareUi(snap));
        _fpsService.SnapshotUpdated += snap => Dispatcher.BeginInvoke(() => UpdateFpsUi(snap));

        _isInitializingUi = false;
    }

    private void SyncExternalSettings(AppSettings s)
    {
        _isInitializingUi = true;
        try
        {
            ChkOsdEnabled.IsChecked = s.OsdEnabled;
            BtnToggleOsdLock.Content = s.OsdLocked ? "解锁拖动位置" : "锁定并恢复穿透";
            CornerTopLeft.IsChecked = s.OsdPosition == OsdCornerPosition.TopLeft;
            CornerTopRight.IsChecked = s.OsdPosition == OsdCornerPosition.TopRight;
            CornerBottomLeft.IsChecked = s.OsdPosition == OsdCornerPosition.BottomLeft;
            CornerBottomRight.IsChecked = s.OsdPosition == OsdCornerPosition.BottomRight;
        }
        finally
        {
            _isInitializingUi = false;
        }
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
        ChkOsdFollowWindow.IsChecked = s.OsdFollowGameWindow;
        ChkOsdHideUnfocused.IsChecked = s.OsdHideWhenGameUnfocused;
        ChkOsdOnlyInGame.IsChecked = s.OsdShowOnlyInGame;

        StyleAfterburnerGlass.IsChecked = s.OsdStyle == OsdVisualStyle.AfterburnerGlass;
        StyleAfterburnerClassic.IsChecked = s.OsdStyle == OsdVisualStyle.AfterburnerClassic;
        StyleMochiCompact.IsChecked = s.OsdStyle == OsdVisualStyle.MochiCompact;

        CornerTopLeft.IsChecked = s.OsdPosition == OsdCornerPosition.TopLeft;
        CornerTopRight.IsChecked = s.OsdPosition == OsdCornerPosition.TopRight;
        CornerBottomLeft.IsChecked = s.OsdPosition == OsdCornerPosition.BottomLeft;
        CornerBottomRight.IsChecked = s.OsdPosition == OsdCornerPosition.BottomRight;

        SliderOsdOpacity.Value = s.OsdOpacity;
        TxtOsdOpacityVal.Text = $"{s.OsdOpacity * 100:F0}%";
        SliderOsdScale.Value = s.OsdScale;
        TxtOsdScaleVal.Text = $"{s.OsdScale * 100:F0}%";
        SliderOsdMargin.Value = Math.Clamp(s.OsdMarginX, 0, 64);
        TxtOsdMarginVal.Text = $"{s.OsdMarginX:F0}px";
        BtnToggleOsdLock.Content = s.OsdLocked ? "解锁拖动位置" : "锁定并恢复穿透";

        ChkShowFps.IsChecked = s.OsdShowFps;
        ChkShowOnePct.IsChecked = s.OsdShowOnePercentLow;
        ChkShowFrameTime.IsChecked = s.OsdShowFrameTime;
        ChkShowSparkline.IsChecked = s.OsdShowSparkline;
        ChkShowGpuTemp.IsChecked = s.OsdShowGpuTemp;
        ChkShowGpuLoad.IsChecked = s.OsdShowGpuLoad;
        ChkShowGpuPower.IsChecked = s.OsdShowGpuPower;
        ChkShowGpuClock.IsChecked = s.OsdShowGpuClock;
        ChkShowVram.IsChecked = s.OsdShowVramUsage;
        ChkShowCpuTemp.IsChecked = s.OsdShowCpuTemp;
        ChkShowCpuLoad.IsChecked = s.OsdShowCpuLoad;
        ChkShowCpuPower.IsChecked = s.OsdShowCpuPower;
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

    // --- Dashboard Updates ---
    private void UpdateHardwareUi(HardwareSnapshot hw)
    {
        if (!IsVisible) return;

        TxtCpuName.Text = hw.CpuName;
        TxtDashCpuTemp.Text = hw.CpuTempC > 0 ? $"{hw.CpuTempC:F0} °C" : "-- °C";
        TxtDashCpuPower.Text = hw.CpuPowerW > 0 ? $"{hw.CpuPowerW:F1} W" : "-- W";
        TxtDashCpuLoad.Text = $"{hw.CpuLoadPercent:F0}%";
        BarCpuLoadScale.ScaleX = Math.Clamp(hw.CpuLoadPercent / 100.0, 0, 1);

        TxtGpuName.Text = hw.GpuName;
        TxtDashGpuTemp.Text = hw.GpuTempC > 0 ? $"{hw.GpuTempC:F0} °C" : "-- °C";
        TxtDashGpuPower.Text = hw.GpuPowerW > 0 ? $"{hw.GpuPowerW:F1} W" : "-- W";
        TxtDashGpuLoad.Text = $"{hw.GpuLoadPercent:F0}%";
        BarGpuLoadScale.ScaleX = Math.Clamp(hw.GpuLoadPercent / 100.0, 0, 1);

        TxtDashRam.Text = hw.RamTotalGb > 0 ? $"{hw.RamUsedGb:F1} / {hw.RamTotalGb:F0} GB" : "-- / -- GB";
        TxtDashGpuVram.Text = hw.GpuMemoryTotalMb > 0
            ? $"显存 {hw.GpuMemoryUsedMb / 1024.0:F1} / {hw.GpuMemoryTotalMb / 1024.0:F1} GB"
            : "显存信息待读取";
        double ramRatio = hw.RamTotalGb > 0 ? hw.RamUsedGb / hw.RamTotalGb : 0;
        BarRamLoadScale.ScaleX = Math.Clamp(ramRatio, 0, 1);

        TxtDashTotalPower.Text = hw.TotalPowerW > 0 ? $"{hw.TotalPowerW:F0} W" : "-- W";
        SensorList.ItemsSource = hw.AllSensors;

        _cpuPowerHistory.Enqueue(hw.CpuPowerW);
        _gpuPowerHistory.Enqueue(hw.GpuPowerW);
        _cpuTempHistory.Enqueue(hw.CpuTempC);
        _gpuTempHistory.Enqueue(hw.GpuTempC);
        _timeLabels.Enqueue(hw.Timestamp.ToString("HH:mm:ss"));

        while (_cpuPowerHistory.Count > 45) _cpuPowerHistory.Dequeue();
        while (_gpuPowerHistory.Count > 45) _gpuPowerHistory.Dequeue();
        while (_cpuTempHistory.Count > 45) _cpuTempHistory.Dequeue();
        while (_gpuTempHistory.Count > 45) _gpuTempHistory.Dequeue();
        while (_timeLabels.Count > 45) _timeLabels.Dequeue();

        RenderDashboardChart();

        double memMb = Process.GetCurrentProcess().WorkingSet64 / (1024.0 * 1024.0);
        TxtMemoryFootprint.Text = $"当前占用约 {memMb:F0} MB";
    }

    private void DashChartTab_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        RenderDashboardChart();
    }

    private void RenderDashboardChart()
    {
        if (LivePowerChart == null) return;

        if (DashTabTemp.IsChecked == true)
        {
            TxtDashChartLegend.Text = "● GPU 温度 (珊瑚)   ● CPU 温度 (琥珀)";
            LivePowerChart.SetData(new List<ChartSeriesData>
            {
                new()
                {
                    Name = "GPU 温度",
                    Unit = "°C",
                    StrokeColor = System.Windows.Media.Color.FromRgb(251, 113, 133),
                    Values = _gpuTempHistory.ToList()
                },
                new()
                {
                    Name = "CPU 温度",
                    Unit = "°C",
                    StrokeColor = System.Windows.Media.Color.FromRgb(251, 191, 36),
                    Values = _cpuTempHistory.ToList()
                }
            }, _timeLabels.ToList());
        }
        else
        {
            TxtDashChartLegend.Text = "● GPU 功耗 (紫)   ● CPU 功耗 (青)";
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
        }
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
            DashSparkline.Update(fps.RecentFrameTimesMs, System.Windows.Media.Color.FromRgb(52, 211, 153));
        }
        else
        {
            BadgeGameState.Background = new SolidColorBrush(System.Windows.Media.Color.FromArgb(52, 52, 211, 153));
            TxtGameStateBadge.Text = "待机监测中";
            TxtGameStateBadge.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(110, 231, 183));
            TxtActiveGameName.Text = "启动任意游戏后自动贴合游戏窗口显示 OSD";

            TxtDashFps.Text = "--";
            TxtDashOnePct.Text = "-- FPS";
            TxtDashFrameTime.Text = "-- ms";
            DashSparkline.Update(Array.Empty<double>(), System.Windows.Media.Color.FromRgb(148, 163, 184));
        }
    }

    // --- Navigation with Mochi Spring-Fade Transition ---
    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;

        PageDashboard.Visibility = Visibility.Collapsed;
        PageOsd.Visibility = Visibility.Collapsed;
        PageHistory.Visibility = Visibility.Collapsed;
        PageBlacklist.Visibility = Visibility.Collapsed;
        PageSettings.Visibility = Visibility.Collapsed;

        if (NavDashboard.IsChecked == true)
        {
            TxtPageTitle.Text = "实时概览";
            TxtPageSubtitle.Text = "实时硬件与帧率监控";
            ShowPageWithAnimation(PageDashboard, PageDashboardTransform);
        }
        else if (NavOsd.IsChecked == true)
        {
            TxtPageTitle.Text = "游戏悬浮窗 (OSD)";
            TxtPageSubtitle.Text = "MSI Afterburner 风格 · 动态跟随游戏窗口";
            UpdateOsdPreview();
            ShowPageWithAnimation(PageOsd, PageOsdTransform);
        }
        else if (NavHistory.IsChecked == true)
        {
            TxtPageTitle.Text = "历史数据";
            TxtPageSubtitle.Text = "游玩记录统计、帧率与功耗曲线回溯";
            RefreshHistoryUi();
            ShowPageWithAnimation(PageHistory, PageHistoryTransform);
        }
        else if (NavBlacklist.IsChecked == true)
        {
            TxtPageTitle.Text = "进程黑名单";
            TxtPageSubtitle.Text = "过滤非游戏应用，避免误触发 OSD";
            RefreshRunningProcesses();
            ShowPageWithAnimation(PageBlacklist, PageBlacklistTransform);
        }
        else if (NavSettings.IsChecked == true)
        {
            TxtPageTitle.Text = "启动与设置";
            TxtPageSubtitle.Text = "开机延迟自启与采样频率配置";
            ShowPageWithAnimation(PageSettings, PageSettingsTransform);
        }
    }

    private static void ShowPageWithAnimation(UIElement page, TranslateTransform transform)
    {
        page.Visibility = Visibility.Visible;
        page.Opacity = 0;
        transform.Y = 10;

        var fadeIn = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        var slideUp = new DoubleAnimation(10, 0, TimeSpan.FromMilliseconds(220))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };

        page.BeginAnimation(OpacityProperty, fadeIn);
        transform.BeginAnimation(TranslateTransform.YProperty, slideUp);
    }

    // --- OSD Settings & Live Preview Handlers ---
    private void OsdSetting_Changed(object sender, RoutedEventArgs e)
    {
        if (_isInitializingUi) return;
        var s = _settings.Current;
        s.OsdEnabled = ChkOsdEnabled.IsChecked == true;
        s.OsdFollowGameWindow = ChkOsdFollowWindow.IsChecked == true;
        s.OsdHideWhenGameUnfocused = ChkOsdHideUnfocused.IsChecked == true;
        s.OsdShowOnlyInGame = ChkOsdOnlyInGame.IsChecked == true;

        s.OsdShowFps = ChkShowFps.IsChecked == true;
        s.OsdShowOnePercentLow = ChkShowOnePct.IsChecked == true;
        s.OsdShowFrameTime = ChkShowFrameTime.IsChecked == true;
        s.OsdShowSparkline = ChkShowSparkline.IsChecked == true;
        s.OsdShowGpuTemp = ChkShowGpuTemp.IsChecked == true;
        s.OsdShowGpuLoad = ChkShowGpuLoad.IsChecked == true;
        s.OsdShowGpuPower = ChkShowGpuPower.IsChecked == true;
        s.OsdShowGpuClock = ChkShowGpuClock.IsChecked == true;
        s.OsdShowVramUsage = ChkShowVram.IsChecked == true;
        s.OsdShowCpuTemp = ChkShowCpuTemp.IsChecked == true;
        s.OsdShowCpuLoad = ChkShowCpuLoad.IsChecked == true;
        s.OsdShowCpuPower = ChkShowCpuPower.IsChecked == true;
        s.OsdShowRamUsage = ChkShowRam.IsChecked == true;

        _settings.Save();
        UpdateOsdPreview();
    }

    private void OsdStyle_Checked(object sender, RoutedEventArgs e)
    {
        if (_isInitializingUi || !IsLoaded) return;
        var s = _settings.Current;
        if (StyleAfterburnerClassic.IsChecked == true)
            s.OsdStyle = OsdVisualStyle.AfterburnerClassic;
        else if (StyleMochiCompact.IsChecked == true)
            s.OsdStyle = OsdVisualStyle.MochiCompact;
        else
            s.OsdStyle = OsdVisualStyle.AfterburnerGlass;

        _settings.Save();
        UpdateOsdPreview();
    }

    private void OsdCorner_Checked(object sender, RoutedEventArgs e)
    {
        if (_isInitializingUi || !IsLoaded) return;
        if (sender is System.Windows.Controls.RadioButton rb && rb.Tag is string tag &&
            Enum.TryParse<OsdCornerPosition>(tag, out var pos))
        {
            _settings.Current.OsdPosition = pos;
            _settings.Save();
            UpdateOsdPreview();
        }
    }

    private void OsdSlider_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_isInitializingUi || !IsLoaded) return;
        var s = _settings.Current;
        s.OsdOpacity = Math.Round(SliderOsdOpacity.Value, 2);
        s.OsdScale = Math.Round(SliderOsdScale.Value, 2);
        s.OsdMarginX = Math.Round(SliderOsdMargin.Value);
        s.OsdMarginY = Math.Round(SliderOsdMargin.Value);

        TxtOsdOpacityVal.Text = $"{s.OsdOpacity * 100:F0}%";
        TxtOsdScaleVal.Text = $"{s.OsdScale * 100:F0}%";
        TxtOsdMarginVal.Text = $"{s.OsdMarginX:F0}px";

        _settings.Save();
        UpdateOsdPreview();
    }

    private void ToggleOsdLock_Click(object sender, RoutedEventArgs e)
    {
        _settings.Current.OsdLocked = !_settings.Current.OsdLocked;
        BtnToggleOsdLock.Content = _settings.Current.OsdLocked ? "解锁拖动位置" : "锁定并恢复穿透";
        _settings.Save();
    }

    private void UpdateOsdPreview()
    {
        if (PreviewOsdCard == null) return;
        var s = _settings.Current;

        PreviewOsdCard.Opacity = Math.Clamp(s.OsdOpacity, 0.4, 1.0);
        double previewMargin = Math.Clamp(s.OsdMarginX * 0.45, 6, 26);
        PreviewOsdCard.Margin = new Thickness(previewMargin);

        switch (s.OsdPosition)
        {
            case OsdCornerPosition.TopRight:
                PreviewOsdCard.HorizontalAlignment = System.Windows.HorizontalAlignment.Right;
                PreviewOsdCard.VerticalAlignment = VerticalAlignment.Top;
                break;
            case OsdCornerPosition.BottomLeft:
                PreviewOsdCard.HorizontalAlignment = System.Windows.HorizontalAlignment.Left;
                PreviewOsdCard.VerticalAlignment = VerticalAlignment.Bottom;
                break;
            case OsdCornerPosition.BottomRight:
                PreviewOsdCard.HorizontalAlignment = System.Windows.HorizontalAlignment.Right;
                PreviewOsdCard.VerticalAlignment = VerticalAlignment.Bottom;
                break;
            default:
                PreviewOsdCard.HorizontalAlignment = System.Windows.HorizontalAlignment.Left;
                PreviewOsdCard.VerticalAlignment = VerticalAlignment.Top;
                break;
        }

        bool isCompact = s.OsdStyle == OsdVisualStyle.MochiCompact;
        bool isClassic = s.OsdStyle == OsdVisualStyle.AfterburnerClassic;

        PreviewAfterburnerRows.Visibility = isCompact ? Visibility.Collapsed : Visibility.Visible;
        PreviewCompactRow.Visibility = isCompact ? Visibility.Visible : Visibility.Collapsed;

        if (isClassic)
        {
            PreviewOsdCard.Background = System.Windows.Media.Brushes.Transparent;
            PreviewOsdCard.EnableSpecularRim = false;
            PreviewOsdCard.BorderThickness = 0;
            PreviewAfterburnerRows.Effect = new DropShadowEffect { BlurRadius = 3, ShadowDepth = 1, Opacity = 0.95, Color = Colors.Black };
            PrevLblGpu.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(251, 146, 60));
            PrevLblVram.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(253, 186, 116));
        }
        else
        {
            PreviewOsdCard.Background = new SolidColorBrush(System.Windows.Media.Color.FromArgb(206, 10, 14, 23));
            PreviewOsdCard.EnableSpecularRim = true;
            PreviewOsdCard.BorderThickness = 1;
            PreviewAfterburnerRows.Effect = null;
            PrevLblGpu.Foreground = (System.Windows.Media.Brush)FindResource("AccentPurpleBrush");
            PrevLblVram.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(192, 132, 252));
        }

        var gpuParts = new List<string>();
        if (s.OsdShowGpuTemp) gpuParts.Add("68°C");
        if (s.OsdShowGpuLoad) gpuParts.Add("97%");
        if (s.OsdShowGpuPower) gpuParts.Add("245W");
        if (s.OsdShowGpuClock) gpuParts.Add("2640MHz");
        PrevRowGpu.Visibility = gpuParts.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        PrevGpuText.Text = string.Join("  ", gpuParts);

        PrevRowVram.Visibility = s.OsdShowVramUsage ? Visibility.Visible : Visibility.Collapsed;

        var cpuParts = new List<string>();
        if (s.OsdShowCpuTemp) cpuParts.Add("64°C");
        if (s.OsdShowCpuLoad) cpuParts.Add("42%");
        if (s.OsdShowCpuPower) cpuParts.Add("68W");
        PrevRowCpu.Visibility = cpuParts.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        PrevCpuText.Text = string.Join("  ", cpuParts);

        PrevRowRam.Visibility = s.OsdShowRamUsage ? Visibility.Visible : Visibility.Collapsed;

        PrevFpsVal.Visibility = s.OsdShowFps ? Visibility.Visible : Visibility.Collapsed;
        PrevOnePct.Visibility = s.OsdShowOnePercentLow ? Visibility.Visible : Visibility.Collapsed;
        PrevFrameTime.Visibility = s.OsdShowFrameTime ? Visibility.Visible : Visibility.Collapsed;
        PrevRowFps.Visibility = (s.OsdShowFps || s.OsdShowOnePercentLow || s.OsdShowFrameTime) ? Visibility.Visible : Visibility.Collapsed;
        PrevSparkHost.Visibility = s.OsdShowSparkline ? Visibility.Visible : Visibility.Collapsed;

        PreviewSparkline.Update(
            new[] { 6.8, 7.1, 6.9, 7.4, 8.2, 6.7, 6.9, 7.0, 9.4, 7.2, 6.8, 6.9, 7.1, 6.8, 7.0, 7.5, 6.9, 6.8 },
            System.Windows.Media.Color.FromRgb(52, 211, 153));
    }

    // --- History Analytics Hub Handlers ---
    private void RefreshHistoryUi()
    {
        var all = _settings.SessionHistory.ToList();

        // Update Aggregate KPI Strip
        TxtHistTotalSessions.Text = $"{all.Count} 场";
        double totalSec = all.Sum(r => r.DurationSeconds);
        var ts = TimeSpan.FromSeconds(totalSec);
        TxtHistTotalTime.Text = ts.TotalHours >= 1
            ? $"{(int)ts.TotalHours}h {ts.Minutes:D2}m"
            : $"{ts.Minutes}m {ts.Seconds:D2}s";

        double overallAvgFps = all.Count > 0 ? all.Average(r => r.AverageFps) : 0;
        TxtHistOverallFps.Text = overallAvgFps > 0 ? $"{overallAvgFps:F1} FPS" : "-- FPS";

        double totalWh = all.Sum(r => r.EstimatedEnergyWh);
        TxtHistTotalEnergy.Text = totalWh >= 1000 ? $"{totalWh / 1000.0:F2} kWh" : $"{totalWh:F2} Wh";

        // Apply Search & Sort
        string query = TxtSearchHistory?.Text?.Trim() ?? string.Empty;
        IEnumerable<GameSessionReport> filtered = all;
        if (!string.IsNullOrEmpty(query))
        {
            filtered = filtered.Where(r =>
                r.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                r.ProcessName.Contains(query, StringComparison.OrdinalIgnoreCase));
        }

        if (SortHistFps?.IsChecked == true)
            filtered = filtered.OrderByDescending(r => r.AverageFps);
        else if (SortHistDuration?.IsChecked == true)
            filtered = filtered.OrderByDescending(r => r.DurationSeconds);
        else
            filtered = filtered.OrderByDescending(r => r.StartTime);

        var list = filtered.ToList();
        HistoryEmptyPanel.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        // Keep selection valid or auto-select the most recent session
        if (_selectedHistoryReport != null && list.Any(r => r.Id == _selectedHistoryReport.Id))
        {
            _selectedHistoryReport = list.First(r => r.Id == _selectedHistoryReport.Id);
            ShowHistoryDetail(_selectedHistoryReport);
        }
        else if (list.Count > 0)
        {
            _selectedHistoryReport = list[0];
            ShowHistoryDetail(_selectedHistoryReport);
        }
        else
        {
            _selectedHistoryReport = null;
            HistoryDetailPanel.Visibility = Visibility.Collapsed;
            TxtHistoryDetailPlaceholder.Visibility = Visibility.Visible;
        }

        string? selectedId = _selectedHistoryReport?.Id;
        HistoryList.ItemsSource = list
            .Select(r => new HistoryListItem { Report = r, IsSelected = r.Id == selectedId })
            .ToList();
    }

    private void SearchHistory_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!IsLoaded) return;
        RefreshHistoryUi();
    }

    private void HistorySort_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        RefreshHistoryUi();
    }

    private void SelectHistorySession_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button btn && btn.Tag is GameSessionReport report)
        {
            _selectedHistoryReport = report;
            RefreshHistoryUi();
        }
    }

    private void ShowHistoryDetail(GameSessionReport report)
    {
        TxtHistoryDetailPlaceholder.Visibility = Visibility.Collapsed;
        HistoryDetailPanel.Visibility = Visibility.Visible;

        TxtDetailTitle.Text = string.IsNullOrWhiteSpace(report.DisplayName) ? report.ProcessName : report.DisplayName;
        TxtDetailMeta.Text = $"{report.ProcessName}.exe · {report.FormattedStartTime} · 时长 {report.FormattedDuration}";

        TxtDetailAvgFps.Text = $"{report.AverageFps:F1} FPS";
        TxtDetailMinMaxFps.Text = $"低 {report.MinFps:F0} / 高 {report.MaxFps:F0}";

        TxtDetailOnePct.Text = $"{report.OnePercentLowFps:F1} FPS";
        TxtDetailFrameTime.Text = $"帧时间 {report.AverageFrameTimeMs:F1} ms";

        TxtDetailPower.Text = $"{report.AverageTotalPowerW:F0} W";
        TxtDetailEnergy.Text = $"峰 {report.PeakTotalPowerW:F0}W · {report.EstimatedEnergyWh:F2}Wh";

        TxtDetailGpuTemp.Text = $"GPU {report.AverageGpuTempC:F0}°C / {report.PeakGpuTempC:F0}°C";
        TxtDetailCpuTemp.Text = $"CPU {report.AverageCpuTempC:F0}°C / {report.PeakCpuTempC:F0}°C";

        RenderHistoryDetailChart();
    }

    private void HistChartTab_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        RenderHistoryDetailChart();
    }

    private void RenderHistoryDetailChart()
    {
        if (_selectedHistoryReport == null || HistoryDetailChart == null) return;
        var report = _selectedHistoryReport;

        var labels = report.Timeline.Select(s =>
        {
            var t = TimeSpan.FromSeconds(s.ElapsedSeconds);
            return t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"mm\:ss");
        }).ToList();

        if (HistTabPower.IsChecked == true)
        {
            TxtHistChartLegend.Text = "● GPU 功耗 (紫)   ● CPU 功耗 (青)";
            HistoryDetailChart.SetData(new List<ChartSeriesData>
            {
                new()
                {
                    Name = "GPU 功耗",
                    Unit = "W",
                    StrokeColor = System.Windows.Media.Color.FromRgb(167, 139, 250),
                    Values = report.Timeline.Select(s => (double)s.GpuPowerW).ToList()
                },
                new()
                {
                    Name = "CPU 功耗",
                    Unit = "W",
                    StrokeColor = System.Windows.Media.Color.FromRgb(56, 189, 248),
                    Values = report.Timeline.Select(s => (double)s.CpuPowerW).ToList()
                }
            }, labels);
        }
        else if (HistTabTemp.IsChecked == true)
        {
            TxtHistChartLegend.Text = "● GPU 温度 (珊瑚)   ● CPU 温度 (琥珀)";
            HistoryDetailChart.SetData(new List<ChartSeriesData>
            {
                new()
                {
                    Name = "GPU 温度",
                    Unit = "°C",
                    StrokeColor = System.Windows.Media.Color.FromRgb(251, 113, 133),
                    Values = report.Timeline.Select(s => (double)s.GpuTempC).ToList()
                },
                new()
                {
                    Name = "CPU 温度",
                    Unit = "°C",
                    StrokeColor = System.Windows.Media.Color.FromRgb(251, 191, 36),
                    Values = report.Timeline.Select(s => (double)s.CpuTempC).ToList()
                }
            }, labels);
        }
        else
        {
            TxtHistChartLegend.Text = "● 实时帧率 (FPS)";
            HistoryDetailChart.SetData(new List<ChartSeriesData>
            {
                new()
                {
                    Name = "FPS",
                    Unit = "FPS",
                    StrokeColor = System.Windows.Media.Color.FromRgb(52, 211, 153),
                    Values = report.Timeline.Select(s => s.Fps).ToList()
                }
            }, labels);
        }
    }

    private void OpenSelectedReportWindow_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedHistoryReport == null) return;
        var win = new SessionSummaryWindow(_selectedHistoryReport);
        win.Show();
    }

    private void ExportSelectedReportCsv_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedHistoryReport == null) return;
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Filter = "CSV 数据表 (*.csv)|*.csv",
            FileName = $"MochiFPS_{_selectedHistoryReport.ProcessName}_{_selectedHistoryReport.StartTime:yyyyMMdd_HHmm}.csv"
        };
        if (dlg.ShowDialog() == true)
        {
            try
            {
                SettingsService.ExportSessionToCsv(_selectedHistoryReport, dlg.FileName);
            }
            catch
            {
                // Ignore export write errors
            }
        }
    }

    private void DeleteSelectedReport_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedHistoryReport == null) return;
        string id = _selectedHistoryReport.Id;
        _selectedHistoryReport = null;
        _settings.DeleteSessionReport(id);
    }

    private void LoadDemoHistory_Click(object sender, RoutedEventArgs e)
    {
        var rng = new Random(42);
        var samples = new List<SessionSample>();
        const int points = 60;
        for (int i = 0; i < points; i++)
        {
            double wave = Math.Sin(i * 0.25) * 14;
            double fps = Math.Clamp(128 + wave + rng.Next(-9, 10), 78, 165);
            samples.Add(new SessionSample
            {
                ElapsedSeconds = i * 30,
                Fps = Math.Round(fps, 1),
                FrameTimeMs = Math.Round(1000.0 / fps, 2),
                GpuTempC = (float)Math.Round(64 + Math.Sin(i * 0.15) * 5 + rng.NextDouble() * 2, 1),
                CpuTempC = (float)Math.Round(60 + Math.Cos(i * 0.12) * 4 + rng.NextDouble() * 2, 1),
                GpuPowerW = (float)Math.Round(235 + Math.Sin(i * 0.2) * 28 + rng.Next(-8, 9), 1),
                CpuPowerW = (float)Math.Round(68 + Math.Cos(i * 0.18) * 10 + rng.Next(-4, 5), 1)
            });
        }

        var demo = new GameSessionReport
        {
            ProcessName = "Cyberpunk2077",
            DisplayName = "Cyberpunk 2077 (示例)",
            StartTime = DateTime.Now.AddMinutes(-35),
            EndTime = DateTime.Now.AddMinutes(-5),
            DurationSeconds = 1800,
            AverageFps = Math.Round(samples.Average(x => x.Fps), 1),
            MinFps = Math.Round(samples.Min(x => x.Fps), 1),
            MaxFps = Math.Round(samples.Max(x => x.Fps), 1),
            OnePercentLowFps = 92.4,
            PointOnePercentLowFps = 79.8,
            AverageFrameTimeMs = 7.8,
            AverageCpuTempC = (float)Math.Round(samples.Average(x => x.CpuTempC), 1),
            PeakCpuTempC = (float)Math.Round(samples.Max(x => x.CpuTempC), 1),
            AverageCpuPowerW = (float)Math.Round(samples.Average(x => x.CpuPowerW), 1),
            PeakCpuPowerW = (float)Math.Round(samples.Max(x => x.CpuPowerW), 1),
            AverageGpuTempC = (float)Math.Round(samples.Average(x => x.GpuTempC), 1),
            PeakGpuTempC = (float)Math.Round(samples.Max(x => x.GpuTempC), 1),
            AverageGpuPowerW = (float)Math.Round(samples.Average(x => x.GpuPowerW), 1),
            PeakGpuPowerW = (float)Math.Round(samples.Max(x => x.GpuPowerW), 1),
            AverageTotalPowerW = (float)Math.Round(samples.Average(x => x.TotalPowerW), 1),
            PeakTotalPowerW = (float)Math.Round(samples.Max(x => x.TotalPowerW), 1),
            EstimatedEnergyWh = Math.Round(samples.Average(x => x.TotalPowerW) * 0.5, 2),
            Timeline = samples
        };

        _settings.AddSessionReport(demo);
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
