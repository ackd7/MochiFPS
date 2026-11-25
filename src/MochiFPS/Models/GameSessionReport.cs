using System;
using System.Collections.Generic;

namespace MochiFPS.Models;

public sealed class SessionSample
{
    public double ElapsedSeconds { get; set; }
    public double Fps { get; set; }
    public double FrameTimeMs { get; set; }
    public float CpuTempC { get; set; }
    public float CpuPowerW { get; set; }
    public float GpuTempC { get; set; }
    public float GpuPowerW { get; set; }
    public float TotalPowerW => CpuPowerW + GpuPowerW;
}

public sealed class GameSessionReport
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string ProcessName { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public DateTime StartTime { get; set; }
    public DateTime EndTime { get; set; }
    public double DurationSeconds { get; set; }

    // FPS statistics
    public double AverageFps { get; set; }
    public double MinFps { get; set; }
    public double MaxFps { get; set; }
    public double OnePercentLowFps { get; set; }
    public double PointOnePercentLowFps { get; set; }
    public double AverageFrameTimeMs { get; set; }

    // Hardware temperature & power statistics
    public float AverageCpuTempC { get; set; }
    public float PeakCpuTempC { get; set; }
    public float AverageCpuPowerW { get; set; }
    public float PeakCpuPowerW { get; set; }

    public float AverageGpuTempC { get; set; }
    public float PeakGpuTempC { get; set; }
    public float AverageGpuPowerW { get; set; }
    public float PeakGpuPowerW { get; set; }

    public float AverageTotalPowerW { get; set; }
    public float PeakTotalPowerW { get; set; }
    public double EstimatedEnergyWh { get; set; }

    public List<SessionSample> Timeline { get; set; } = new();

    public string FormattedDuration
    {
        get
        {
            var ts = TimeSpan.FromSeconds(Math.Max(0, DurationSeconds));
            if (ts.TotalHours >= 1)
                return $"{(int)ts.TotalHours}h {ts.Minutes:D2}m {ts.Seconds:D2}s";
            if (ts.TotalMinutes >= 1)
                return $"{ts.Minutes}m {ts.Seconds:D2}s";
            return $"{ts.Seconds}s";
        }
    }

    public string FormattedStartTime => StartTime.ToString("yyyy-MM-dd HH:mm");
}
