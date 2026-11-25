using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using MochiFPS.Models;
using MochiFPS.Services;

namespace MochiFPS.Windows;

public partial class OsdWindow : Window
{
    private readonly SettingsService _settings;
    private bool _isGameActive;

    public OsdWindow(SettingsService settings)
    {
        InitializeComponent();
        _settings = settings;

        SourceInitialized += (_, _) =>
        {
            NativeMethods.ConfigureOsdWindowStyles(this, _settings.Current.OsdLocked);
            ApplySettings(_settings.Current);
        };

        MouseLeftButtonDown += OnOsdMouseDown;
        MouseLeftButtonUp += OnOsdMouseUp;

        _settings.SettingsChanged += s => Dispatcher.Invoke(() => ApplySettings(s));
    }

    private void OnOsdMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (_settings.Current.OsdLocked) return;
        try
        {
            DragMove();
            _settings.Current.OsdPosition = OsdCornerPosition.Custom;
            _settings.Current.OsdCustomX = Left;
            _settings.Current.OsdCustomY = Top;
            _settings.Save();
        }
        catch
        {
            // Ignore drag interruption
        }
    }

    private void OnOsdMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_settings.Current.OsdLocked) return;
        _settings.Current.OsdCustomX = Left;
        _settings.Current.OsdCustomY = Top;
    }

    public void ApplySettings(AppSettings s)
    {
        Opacity = Math.Clamp(s.OsdOpacity, 0.35, 1.0);
        OsdScaleTransform.ScaleX = s.OsdScale;
        OsdScaleTransform.ScaleY = s.OsdScale;

        DragHintBar.Visibility = s.OsdLocked ? Visibility.Collapsed : Visibility.Visible;
        NativeMethods.ConfigureOsdWindowStyles(this, s.OsdLocked);

        FpsRow.Visibility = s.OsdShowFps ? Visibility.Visible : Visibility.Collapsed;
        TxtOnePctLow.Visibility = s.OsdShowOnePercentLow ? Visibility.Visible : Visibility.Collapsed;
        TxtFrameTime.Visibility = s.OsdShowFrameTime ? Visibility.Visible : Visibility.Collapsed;
        Sparkline.Visibility = s.OsdShowSparkline ? Visibility.Visible : Visibility.Collapsed;

        bool showCpu = s.OsdShowCpuTemp || s.OsdShowCpuPower;
        bool showGpu = s.OsdShowGpuTemp || s.OsdShowGpuPower;
        CpuMetricBox.Visibility = showCpu ? Visibility.Visible : Visibility.Collapsed;
        GpuMetricBox.Visibility = showGpu ? Visibility.Visible : Visibility.Collapsed;
        TxtCpuTemp.Visibility = s.OsdShowCpuTemp ? Visibility.Visible : Visibility.Collapsed;
        TxtCpuPower.Visibility = s.OsdShowCpuPower ? Visibility.Visible : Visibility.Collapsed;
        TxtGpuTemp.Visibility = s.OsdShowGpuTemp ? Visibility.Visible : Visibility.Collapsed;
        TxtGpuPower.Visibility = s.OsdShowGpuPower ? Visibility.Visible : Visibility.Collapsed;

        HardwareMetricsPanel.Visibility = (showCpu || showGpu) ? Visibility.Visible : Visibility.Collapsed;
        MetricsDivider.Visibility = (s.OsdShowFps && (showCpu || showGpu)) ? Visibility.Visible : Visibility.Collapsed;
        RamMetricBox.Visibility = s.OsdShowRamUsage ? Visibility.Visible : Visibility.Collapsed;

        UpdateLayout();
        PositionWindow(s);
        UpdateVisibility(s);
    }

    private void PositionWindow(AppSettings s)
    {
        var workArea = SystemParameters.WorkArea;
        const double margin = 20;
        double w = ActualWidth > 0 ? ActualWidth : 220;
        double h = ActualHeight > 0 ? ActualHeight : 96;

        switch (s.OsdPosition)
        {
            case OsdCornerPosition.TopLeft:
                Left = workArea.Left + margin;
                Top = workArea.Top + margin;
                break;
            case OsdCornerPosition.TopRight:
                Left = workArea.Right - w - margin;
                Top = workArea.Top + margin;
                break;
            case OsdCornerPosition.BottomLeft:
                Left = workArea.Left + margin;
                Top = workArea.Bottom - h - margin;
                break;
            case OsdCornerPosition.BottomRight:
                Left = workArea.Right - w - margin;
                Top = workArea.Bottom - h - margin;
                break;
            case OsdCornerPosition.Custom:
                double minX = SystemParameters.VirtualScreenLeft;
                double maxX = Math.Max(minX, SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - w);
                double minY = SystemParameters.VirtualScreenTop;
                double maxY = Math.Max(minY, SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - h);
                Left = Math.Clamp(s.OsdCustomX, minX, maxX);
                Top = Math.Clamp(s.OsdCustomY, minY, maxY);
                break;
        }
    }

    private void UpdateVisibility(AppSettings s)
    {
        bool shouldShow = s.OsdEnabled && (!s.OsdShowOnlyInGame || _isGameActive || !s.OsdLocked);
        if (shouldShow)
        {
            if (!IsVisible) Show();
        }
        else
        {
            if (IsVisible) Hide();
        }
    }

    public void UpdateFps(FpsSnapshot fps)
    {
        _isGameActive = fps.IsGameActive;
        UpdateVisibility(_settings.Current);

        if (!IsVisible) return;

        if (fps.IsGameActive && fps.CurrentFps > 0)
        {
            TxtFps.Text = $"{fps.CurrentFps:F0}";
            var color = fps.CurrentFps >= 60
                ? System.Windows.Media.Color.FromRgb(52, 211, 153)
                : fps.CurrentFps >= 30
                    ? System.Windows.Media.Color.FromRgb(251, 191, 36)
                    : System.Windows.Media.Color.FromRgb(251, 113, 133);

            TxtFps.Foreground = new SolidColorBrush(color);
            TxtOnePctLow.Text = $"1% Low {fps.OnePercentLowFps:F0}";
            TxtFrameTime.Text = $"{fps.FrameTimeMs:F1} ms";
            Sparkline.Update(fps.RecentFrameTimesMs, color);
        }
        else
        {
            TxtFps.Text = "--";
            TxtFps.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(148, 163, 184));
            TxtOnePctLow.Text = "等待游戏";
            TxtFrameTime.Text = "-- ms";
            Sparkline.Update(Array.Empty<double>(), System.Windows.Media.Color.FromRgb(148, 163, 184));
        }
    }

    public void UpdateHardware(HardwareSnapshot hw)
    {
        if (!IsVisible) return;

        TxtCpuTemp.Text = hw.CpuTempC > 0 ? $"{hw.CpuTempC:F0}°C" : "--°C";
        TxtCpuPower.Text = hw.CpuPowerW > 0 ? $"{hw.CpuPowerW:F0}W" : "--W";
        TxtGpuTemp.Text = hw.GpuTempC > 0 ? $"{hw.GpuTempC:F0}°C" : "--°C";
        TxtGpuPower.Text = hw.GpuPowerW > 0 ? $"{hw.GpuPowerW:F0}W" : "--W";
        TxtRam.Text = hw.RamTotalGb > 0 ? $"{hw.RamUsedGb:F1} / {hw.RamTotalGb:F0} GB" : "-- GB";
    }
}
