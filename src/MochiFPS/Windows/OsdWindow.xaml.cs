using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using MochiFPS.Models;
using MochiFPS.Services;

namespace MochiFPS.Windows;

public partial class OsdWindow : Window
{
    private static readonly System.Windows.Media.Color MintColor = System.Windows.Media.Color.FromRgb(52, 211, 153);
    private static readonly System.Windows.Media.Color AmberColor = System.Windows.Media.Color.FromRgb(251, 191, 36);
    private static readonly System.Windows.Media.Color CoralColor = System.Windows.Media.Color.FromRgb(251, 113, 133);
    private static readonly System.Windows.Media.Color IdleColor = System.Windows.Media.Color.FromRgb(148, 163, 184);

    private static readonly SolidColorBrush MintBrush = CreateFrozenBrush(MintColor);
    private static readonly SolidColorBrush AmberBrush = CreateFrozenBrush(AmberColor);
    private static readonly SolidColorBrush CoralBrush = CreateFrozenBrush(CoralColor);
    private static readonly SolidColorBrush IdleBrush = CreateFrozenBrush(IdleColor);

    private static SolidColorBrush CreateFrozenBrush(System.Windows.Media.Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    private readonly SettingsService _settings;
    private readonly DispatcherTimer _followTimer;
    private readonly int _selfPid = Environment.ProcessId;

    private bool _isGameActive;
    private int _activeGamePid;
    private IntPtr _activeGameHwnd;
    private bool _isDragging;

    public OsdWindow(SettingsService settings)
    {
        InitializeComponent();
        _settings = settings;

        // 30Hz lightweight tracker that runs ONLY while a game window is active
        _followTimer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(33)
        };
        _followTimer.Tick += OnFollowTimerTick;

        SourceInitialized += (_, _) =>
        {
            NativeMethods.ConfigureOsdWindowStyles(this, _settings.Current.OsdLocked);
            ApplySettings(_settings.Current);
        };

        SizeChanged += (_, _) =>
        {
            if (IsVisible && !_isDragging)
                PositionWindow(_settings.Current);
        };

        MouseLeftButtonDown += OnOsdMouseDown;
        MouseLeftButtonUp += OnOsdMouseUp;

        _settings.SettingsChanged += s => Dispatcher.Invoke(() => ApplySettings(s));
    }

    private void OnOsdMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (_settings.Current.OsdLocked) return;
        _isDragging = true;
        try
        {
            DragMove();
            PersistDraggedPosition();
        }
        catch
        {
            // Ignore drag interruption
        }
        finally
        {
            _isDragging = false;
        }
    }

    private void OnOsdMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_settings.Current.OsdLocked) return;
        _isDragging = false;
        PersistDraggedPosition();
    }

    private void PersistDraggedPosition()
    {
        var s = _settings.Current;
        s.OsdPosition = OsdCornerPosition.Custom;

        if (s.OsdFollowGameWindow && _isGameActive && TryGetActiveGameBoundsDip(out Rect gameRect))
        {
            s.OsdRelativeOffsetX = Math.Round(Left - gameRect.Left, 1);
            s.OsdRelativeOffsetY = Math.Round(Top - gameRect.Top, 1);
        }
        else
        {
            s.OsdCustomX = Math.Round(Left, 1);
            s.OsdCustomY = Math.Round(Top, 1);
        }

        _settings.Save();
    }

    public void ApplySettings(AppSettings s)
    {
        Opacity = Math.Clamp(s.OsdOpacity, 0.35, 1.0);
        OsdScaleTransform.ScaleX = s.OsdScale;
        OsdScaleTransform.ScaleY = s.OsdScale;

        DragHintBar.Visibility = s.OsdLocked ? Visibility.Collapsed : Visibility.Visible;
        NativeMethods.ConfigureOsdWindowStyles(this, s.OsdLocked);

        ApplyVisualStyle(s);
        ApplyMetricVisibilities(s);

        UpdateLayout();
        UpdateFollowTimerState(s);
        PositionWindow(s);
        UpdateVisibility(s);
    }

    private void ApplyVisualStyle(AppSettings s)
    {
        bool isCompact = s.OsdStyle == OsdVisualStyle.MochiCompact;
        bool isClassicRtss = s.OsdStyle == OsdVisualStyle.AfterburnerClassic;

        AfterburnerPanel.Visibility = isCompact ? Visibility.Collapsed : Visibility.Visible;
        CompactPanel.Visibility = isCompact ? Visibility.Visible : Visibility.Collapsed;

        if (isClassicRtss)
        {
            // Authentic MSI Afterburner / RTSS transparent floating look with crisp dark shadow
            GlassCard.Background = System.Windows.Media.Brushes.Transparent;
            GlassCard.EnableSpecularRim = false;
            GlassCard.BorderThickness = 0;
            GlassCard.Padding = new Thickness(4, 2, 4, 2);
            AfterburnerPanel.Effect = (Effect)FindResource("RtssTextShadow");
            FpsDivider.Background = new SolidColorBrush(System.Windows.Media.Color.FromArgb(75, 255, 255, 255));
            SparklineHost.Background = new SolidColorBrush(System.Windows.Media.Color.FromArgb(110, 0, 0, 0));

            // Classic RTSS vibrant orange-purple / cyan palette
            LblGpu.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(251, 146, 60));
            LblVram.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(253, 186, 116));
            LblCpu.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(56, 189, 248));
            LblRam.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(250, 204, 21));
        }
        else
        {
            // Liquid Glass G2 Squircle (AfterburnerGlass or MochiCompact)
            GlassCard.Background = new SolidColorBrush(System.Windows.Media.Color.FromArgb(206, 10, 14, 23));
            GlassCard.EnableSpecularRim = true;
            GlassCard.BorderThickness = 1.1;
            GlassCard.CornerRadius = isCompact ? 18 : 16;
            GlassCard.Padding = isCompact ? new Thickness(14, 7, 14, 7) : new Thickness(12, 9, 12, 9);
            AfterburnerPanel.Effect = null;
            FpsDivider.Background = new SolidColorBrush(System.Windows.Media.Color.FromArgb(34, 255, 255, 255));
            SparklineHost.Background = new SolidColorBrush(System.Windows.Media.Color.FromArgb(46, 0, 0, 0));

            LblGpu.Foreground = (System.Windows.Media.Brush)FindResource("AccentPurpleBrush");
            LblVram.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(192, 132, 252));
            LblCpu.Foreground = (System.Windows.Media.Brush)FindResource("AccentCyanBrush");
            LblRam.Foreground = (System.Windows.Media.Brush)FindResource("AccentAmberBrush");
        }
    }

    private void ApplyMetricVisibilities(AppSettings s)
    {
        bool showGpu = s.OsdShowGpuTemp || s.OsdShowGpuLoad || s.OsdShowGpuPower || s.OsdShowGpuClock;
        RowGpu.Visibility = showGpu ? Visibility.Visible : Visibility.Collapsed;
        TxtGpuTemp.Visibility = s.OsdShowGpuTemp ? Visibility.Visible : Visibility.Collapsed;
        TxtGpuLoad.Visibility = s.OsdShowGpuLoad ? Visibility.Visible : Visibility.Collapsed;
        TxtGpuPower.Visibility = s.OsdShowGpuPower ? Visibility.Visible : Visibility.Collapsed;
        TxtGpuClock.Visibility = s.OsdShowGpuClock ? Visibility.Visible : Visibility.Collapsed;

        RowVram.Visibility = s.OsdShowVramUsage ? Visibility.Visible : Visibility.Collapsed;

        bool showCpu = s.OsdShowCpuTemp || s.OsdShowCpuLoad || s.OsdShowCpuPower;
        RowCpu.Visibility = showCpu ? Visibility.Visible : Visibility.Collapsed;
        TxtCpuTemp.Visibility = s.OsdShowCpuTemp ? Visibility.Visible : Visibility.Collapsed;
        TxtCpuLoad.Visibility = s.OsdShowCpuLoad ? Visibility.Visible : Visibility.Collapsed;
        TxtCpuPower.Visibility = s.OsdShowCpuPower ? Visibility.Visible : Visibility.Collapsed;

        RowRam.Visibility = s.OsdShowRamUsage ? Visibility.Visible : Visibility.Collapsed;

        bool anyHardware = showGpu || s.OsdShowVramUsage || showCpu || s.OsdShowRamUsage;
        bool anyFps = s.OsdShowFps || s.OsdShowOnePercentLow || s.OsdShowFrameTime;
        RowFps.Visibility = anyFps ? Visibility.Visible : Visibility.Collapsed;
        TxtFps.Visibility = s.OsdShowFps ? Visibility.Visible : Visibility.Collapsed;
        TxtOnePctLow.Visibility = s.OsdShowOnePercentLow ? Visibility.Visible : Visibility.Collapsed;
        TxtFrameTime.Visibility = s.OsdShowFrameTime ? Visibility.Visible : Visibility.Collapsed;

        FpsDivider.Visibility = (anyHardware && (anyFps || s.OsdShowSparkline)) ? Visibility.Visible : Visibility.Collapsed;
        SparklineHost.Visibility = s.OsdShowSparkline ? Visibility.Visible : Visibility.Collapsed;
        TxtCompactOnePct.Visibility = s.OsdShowOnePercentLow ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateFollowTimerState(AppSettings s)
    {
        bool needTracking = s.OsdEnabled && s.OsdFollowGameWindow && _isGameActive && _activeGamePid > 0;
        if (needTracking && !_followTimer.IsEnabled)
            _followTimer.Start();
        else if (!needTracking && _followTimer.IsEnabled)
            _followTimer.Stop();
    }

    private void OnFollowTimerTick(object? sender, EventArgs e)
    {
        if (_isDragging) return;
        var s = _settings.Current;
        if (!s.OsdEnabled || !_isGameActive || _activeGamePid <= 0)
        {
            _followTimer.Stop();
            return;
        }

        // Re-resolve HWND if the game recreated its window (e.g. fullscreen/windowed toggle)
        if (_activeGameHwnd == IntPtr.Zero || !NativeMethods.IsWindow(_activeGameHwnd))
        {
            _activeGameHwnd = NativeMethods.FindMainWindowForProcess(_activeGamePid);
        }

        // Hide if game window is minimized or hidden
        if (_activeGameHwnd == IntPtr.Zero || !NativeMethods.IsWindowVisible(_activeGameHwnd) || NativeMethods.IsIconic(_activeGameHwnd))
        {
            if (IsVisible && s.OsdLocked) Hide();
            return;
        }

        // Hide when user Alt+Tabs away from the game (if enabled and locked)
        if (s.OsdHideWhenGameUnfocused && s.OsdLocked)
        {
            IntPtr fg = NativeMethods.GetForegroundWindow();
            int fgPid = NativeMethods.GetWindowProcessId(fg);
            if (fgPid != _activeGamePid && fgPid != _selfPid)
            {
                if (IsVisible) Hide();
                return;
            }
        }

        if (!IsVisible)
        {
            Show();
            NativeMethods.EnsureOsdTopmost(this);
        }
        PositionWindow(s);
    }

    private bool TryGetActiveGameBoundsDip(out Rect gameRectDip)
    {
        gameRectDip = Rect.Empty;
        if (_activeGameHwnd == IntPtr.Zero || !NativeMethods.IsWindow(_activeGameHwnd))
        {
            if (_activeGamePid > 0)
                _activeGameHwnd = NativeMethods.FindMainWindowForProcess(_activeGamePid);
        }

        if (_activeGameHwnd == IntPtr.Zero) return false;

        if (!NativeMethods.TryGetWindowClientBoundsPixels(_activeGameHwnd, out Rect boundsPx))
            return false;

        gameRectDip = NativeMethods.ConvertPixelsToDips(this, boundsPx);
        return gameRectDip.Width >= 120 && gameRectDip.Height >= 80;
    }

    private void PositionWindow(AppSettings s)
    {
        double w = ActualWidth > 0 ? ActualWidth : 230;
        double h = ActualHeight > 0 ? ActualHeight : 130;
        double mx = Math.Clamp(s.OsdMarginX, 0, 120);
        double my = Math.Clamp(s.OsdMarginY, 0, 120);

        double targetLeft;
        double targetTop;

        if (s.OsdFollowGameWindow && _isGameActive && TryGetActiveGameBoundsDip(out Rect gameRect))
        {
            switch (s.OsdPosition)
            {
                case OsdCornerPosition.TopRight:
                    targetLeft = gameRect.Right - w - mx;
                    targetTop = gameRect.Top + my;
                    break;
                case OsdCornerPosition.BottomLeft:
                    targetLeft = gameRect.Left + mx;
                    targetTop = gameRect.Bottom - h - my;
                    break;
                case OsdCornerPosition.BottomRight:
                    targetLeft = gameRect.Right - w - mx;
                    targetTop = gameRect.Bottom - h - my;
                    break;
                case OsdCornerPosition.Custom:
                    targetLeft = gameRect.Left + s.OsdRelativeOffsetX;
                    targetTop = gameRect.Top + s.OsdRelativeOffsetY;
                    break;
                case OsdCornerPosition.TopLeft:
                default:
                    targetLeft = gameRect.Left + mx;
                    targetTop = gameRect.Top + my;
                    break;
            }

            // Clamp cleanly within the game window client area
            double minX = gameRect.Left;
            double maxX = Math.Max(minX, gameRect.Right - w);
            double minY = gameRect.Top;
            double maxY = Math.Max(minY, gameRect.Bottom - h);
            targetLeft = Math.Clamp(targetLeft, minX, maxX);
            targetTop = Math.Clamp(targetTop, minY, maxY);
        }
        else
        {
            // Fallback to screen work area (when desktop preview / non-follow mode is used)
            var workArea = SystemParameters.WorkArea;
            switch (s.OsdPosition)
            {
                case OsdCornerPosition.TopRight:
                    targetLeft = workArea.Right - w - mx;
                    targetTop = workArea.Top + my;
                    break;
                case OsdCornerPosition.BottomLeft:
                    targetLeft = workArea.Left + mx;
                    targetTop = workArea.Bottom - h - my;
                    break;
                case OsdCornerPosition.BottomRight:
                    targetLeft = workArea.Right - w - mx;
                    targetTop = workArea.Bottom - h - my;
                    break;
                case OsdCornerPosition.Custom:
                    double minX = SystemParameters.VirtualScreenLeft;
                    double maxX = Math.Max(minX, SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - w);
                    double minY = SystemParameters.VirtualScreenTop;
                    double maxY = Math.Max(minY, SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - h);
                    targetLeft = Math.Clamp(s.OsdCustomX, minX, maxX);
                    targetTop = Math.Clamp(s.OsdCustomY, minY, maxY);
                    break;
                case OsdCornerPosition.TopLeft:
                default:
                    targetLeft = workArea.Left + mx;
                    targetTop = workArea.Top + my;
                    break;
            }
        }

        if (Math.Abs(Left - targetLeft) > 0.5 || double.IsNaN(Left))
            Left = targetLeft;
        if (Math.Abs(Top - targetTop) > 0.5 || double.IsNaN(Top))
            Top = targetTop;
    }

    private void UpdateVisibility(AppSettings s)
    {
        bool shouldShow = s.OsdEnabled && (!s.OsdShowOnlyInGame || _isGameActive || !s.OsdLocked);
        if (shouldShow && s.OsdFollowGameWindow && _isGameActive && s.OsdLocked)
        {
            if (_activeGameHwnd != IntPtr.Zero && NativeMethods.IsIconic(_activeGameHwnd))
                shouldShow = false;
        }

        if (shouldShow)
        {
            if (!IsVisible)
            {
                Show();
                NativeMethods.EnsureOsdTopmost(this);
            }
        }
        else
        {
            if (IsVisible) Hide();
        }
    }

    public void UpdateFps(FpsSnapshot fps)
    {
        bool wasActive = _isGameActive;
        _isGameActive = fps.IsGameActive;
        _activeGamePid = fps.IsGameActive ? fps.ProcessId : 0;
        if (fps.IsGameActive && fps.WindowHandle != IntPtr.Zero)
            _activeGameHwnd = fps.WindowHandle;
        else if (!fps.IsGameActive)
            _activeGameHwnd = IntPtr.Zero;

        var s = _settings.Current;
        if (wasActive != _isGameActive)
        {
            UpdateFollowTimerState(s);
        }

        UpdateVisibility(s);
        if (!IsVisible) return;

        if (s.OsdFollowGameWindow && _isGameActive && !_isDragging)
        {
            PositionWindow(s);
        }

        if (fps.IsGameActive && fps.CurrentFps > 0)
        {
            var color = fps.CurrentFps >= 60 ? MintColor : fps.CurrentFps >= 30 ? AmberColor : CoralColor;
            var brush = fps.CurrentFps >= 60 ? MintBrush : fps.CurrentFps >= 30 ? AmberBrush : CoralBrush;

            TxtFps.Text = $"{fps.CurrentFps:F0}";
            TxtFps.Foreground = brush;
            TxtOnePctLow.Text = $"1% {fps.OnePercentLowFps:F0}";
            TxtFrameTime.Text = $"{fps.FrameTimeMs:F1}ms";
            Sparkline.Update(fps.RecentFrameTimesMs, color);

            TxtCompactFps.Text = $"{fps.CurrentFps:F0} FPS";
            TxtCompactFps.Foreground = brush;
            TxtCompactOnePct.Text = $"1% {fps.OnePercentLowFps:F0}";
        }
        else
        {
            TxtFps.Text = "--";
            TxtFps.Foreground = IdleBrush;
            TxtOnePctLow.Text = "等待游戏";
            TxtFrameTime.Text = "--ms";
            Sparkline.Update(Array.Empty<double>(), IdleColor);

            TxtCompactFps.Text = "-- FPS";
            TxtCompactFps.Foreground = IdleBrush;
            TxtCompactOnePct.Text = "待机";
        }
    }

    public void UpdateHardware(HardwareSnapshot hw)
    {
        if (!IsVisible) return;

        TxtGpuTemp.Text = hw.GpuTempC > 0 ? $"{hw.GpuTempC:F0}°C" : "--°C";
        TxtGpuLoad.Text = hw.GpuLoadPercent > 0 ? $"{hw.GpuLoadPercent:F0}%" : "--%";
        TxtGpuPower.Text = hw.GpuPowerW > 0 ? $"{hw.GpuPowerW:F0}W" : "--W";
        TxtGpuClock.Text = hw.GpuClockMhz > 0 ? $"{hw.GpuClockMhz:F0}MHz" : "----MHz";

        TxtVram.Text = hw.GpuMemoryTotalMb > 0
            ? $"{hw.GpuMemoryUsedMb / 1024.0:F1} / {hw.GpuMemoryTotalMb / 1024.0:F1} GB"
            : "-- / -- GB";

        TxtCpuTemp.Text = hw.CpuTempC > 0 ? $"{hw.CpuTempC:F0}°C" : "--°C";
        TxtCpuLoad.Text = hw.CpuLoadPercent > 0 ? $"{hw.CpuLoadPercent:F0}%" : "--%";
        TxtCpuPower.Text = hw.CpuPowerW > 0 ? $"{hw.CpuPowerW:F0}W" : "--W";

        TxtRam.Text = hw.RamTotalGb > 0
            ? $"{hw.RamUsedGb:F1} / {hw.RamTotalGb:F0} GB"
            : "-- / -- GB";

        TxtCompactGpu.Text = hw.GpuTempC > 0
            ? $"{hw.GpuTempC:F0}°C {hw.GpuPowerW:F0}W"
            : "--°C --W";
        TxtCompactCpu.Text = hw.CpuTempC > 0
            ? $"{hw.CpuTempC:F0}°C {hw.CpuPowerW:F0}W"
            : "--°C --W";
    }

    protected override void OnClosed(EventArgs e)
    {
        _followTimer.Stop();
        base.OnClosed(e);
    }
}
