using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using MochiFPS.Controls;
using MochiFPS.Models;
using MochiFPS.Services;

namespace MochiFPS.Windows;

public partial class SessionSummaryWindow : Window
{
    private readonly GameSessionReport _report;

    public SessionSummaryWindow(GameSessionReport report)
    {
        InitializeComponent();
        _report = report;

        SourceInitialized += (_, _) => NativeMethods.ApplyLiquidGlassBackdrop(this, enableAcrylic: false);
        PopulateSummary();
        RenderChart();
    }

    private void PopulateSummary()
    {
        TxtDateTime.Text = _report.FormattedStartTime;
        TxtGameTitle.Text = string.IsNullOrWhiteSpace(_report.DisplayName) ? _report.ProcessName : _report.DisplayName;
        TxtSubtitle.Text = $"进程：{_report.ProcessName}.exe · 游玩时长：{_report.FormattedDuration}";

        TxtAvgFps.Text = $"{_report.AverageFps:F1}";
        TxtFpsMinMax.Text = $"最低 {_report.MinFps:F0} / 最高 {_report.MaxFps:F0}";

        TxtOnePctLow.Text = $"{_report.OnePercentLowFps:F1}";
        TxtAvgFrameTime.Text = $"平均帧时间 {_report.AverageFrameTimeMs:F1} ms";

        TxtAvgPower.Text = $"{_report.AverageTotalPowerW:F0}";
        TxtPeakPowerEnergy.Text = $"峰值 {_report.PeakTotalPowerW:F0}W · 耗电 {_report.EstimatedEnergyWh:F2} Wh";

        TxtGpuTempSummary.Text = $"GPU {_report.AverageGpuTempC:F0}°C / {_report.PeakGpuTempC:F0}°C";
        TxtCpuTempSummary.Text = $"CPU {_report.AverageCpuTempC:F0}°C / {_report.PeakCpuTempC:F0}°C";

        TxtCpuPowerDetail.Text = $"CPU 功耗：平均 {_report.AverageCpuPowerW:F1} W · 峰值 {_report.PeakCpuPowerW:F1} W";
        TxtGpuPowerDetail.Text = $"GPU 功耗：平均 {_report.AverageGpuPowerW:F1} W · 峰值 {_report.PeakGpuPowerW:F1} W";
    }

    private void ChartTab_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        RenderChart();
    }

    private void RenderChart()
    {
        if (ReportChart == null) return;

        var labels = _report.Timeline.Select(s =>
        {
            var ts = TimeSpan.FromSeconds(s.ElapsedSeconds);
            return ts.TotalHours >= 1 ? ts.ToString(@"h\:mm\:ss") : ts.ToString(@"mm\:ss");
        }).ToList();

        if (TabFps.IsChecked == true)
        {
            TxtChartLegend.Text = "● 实时帧率 (FPS)";
            ReportChart.SetData(new List<ChartSeriesData>
            {
                new()
                {
                    Name = "FPS",
                    Unit = "FPS",
                    StrokeColor = System.Windows.Media.Color.FromRgb(52, 211, 153),
                    Values = _report.Timeline.Select(s => s.Fps).ToList()
                }
            }, labels);
        }
        else if (TabPower.IsChecked == true)
        {
            TxtChartLegend.Text = "● GPU 功耗 (紫)   ● CPU 功耗 (青)";
            ReportChart.SetData(new List<ChartSeriesData>
            {
                new()
                {
                    Name = "GPU 功耗",
                    Unit = "W",
                    StrokeColor = System.Windows.Media.Color.FromRgb(167, 139, 250),
                    Values = _report.Timeline.Select(s => (double)s.GpuPowerW).ToList()
                },
                new()
                {
                    Name = "CPU 功耗",
                    Unit = "W",
                    StrokeColor = System.Windows.Media.Color.FromRgb(56, 189, 248),
                    Values = _report.Timeline.Select(s => (double)s.CpuPowerW).ToList()
                }
            }, labels);
        }
        else
        {
            TxtChartLegend.Text = "● GPU 温度 (珊瑚)   ● CPU 温度 (琥珀)";
            ReportChart.SetData(new List<ChartSeriesData>
            {
                new()
                {
                    Name = "GPU 温度",
                    Unit = "°C",
                    StrokeColor = System.Windows.Media.Color.FromRgb(251, 113, 133),
                    Values = _report.Timeline.Select(s => (double)s.GpuTempC).ToList()
                },
                new()
                {
                    Name = "CPU 温度",
                    Unit = "°C",
                    StrokeColor = System.Windows.Media.Color.FromRgb(251, 191, 36),
                    Values = _report.Timeline.Select(s => (double)s.CpuTempC).ToList()
                }
            }, labels);
        }
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed)
            DragMove();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
