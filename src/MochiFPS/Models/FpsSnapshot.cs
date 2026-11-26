using System;

namespace MochiFPS.Models;

public sealed class FpsSnapshot
{
    public DateTime Timestamp { get; set; } = DateTime.Now;
    public int ProcessId { get; set; }
    public IntPtr WindowHandle { get; set; }
    public string ProcessName { get; set; } = string.Empty;
    public string WindowTitle { get; set; } = string.Empty;
    public bool IsGameActive { get; set; }

    public double CurrentFps { get; set; }
    public double OnePercentLowFps { get; set; }
    public double PointOnePercentLowFps { get; set; }
    public double FrameTimeMs { get; set; }

    public double[] RecentFrameTimesMs { get; set; } = Array.Empty<double>();
}
