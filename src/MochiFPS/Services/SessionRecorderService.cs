using System;
using System.Collections.Generic;
using System.Linq;
using MochiFPS.Models;

namespace MochiFPS.Services;

/// <summary>
/// Records per-second FPS, frametime, power, and temperature telemetry during a game session
/// and compiles a complete post-game report upon game exit.
/// </summary>
public sealed class SessionRecorderService : IDisposable
{
    private const int MaxTimelinePoints = 900;

    private readonly SettingsService _settings;
    private readonly FpsMonitorService _fpsService;
    private readonly HardwareMonitorService _hwService;
    private readonly object _sync = new();

    private bool _recording;
    private string _processName = string.Empty;
    private string _displayName = string.Empty;
    private DateTime _startTime;
    private DateTime _lastSampleTime;
    private readonly List<SessionSample> _samples = new(256);
    private readonly List<double> _allFpsSamples = new(256);

    public event Action<GameSessionReport>? SessionReportReady;

    public SessionRecorderService(
        SettingsService settings,
        FpsMonitorService fpsService,
        HardwareMonitorService hwService)
    {
        _settings = settings;
        _fpsService = fpsService;
        _hwService = hwService;

        _fpsService.GameSessionStarted += OnGameStarted;
        _fpsService.GameSessionEnded += OnGameEnded;
        _fpsService.SnapshotUpdated += OnFpsTick;
    }

    private void OnGameStarted(int pid, string processName, string windowTitle)
    {
        lock (_sync)
        {
            _recording = true;
            _processName = processName;
            _displayName = string.IsNullOrWhiteSpace(windowTitle) ? processName : windowTitle;
            _startTime = DateTime.Now;
            _lastSampleTime = DateTime.MinValue;
            _samples.Clear();
            _allFpsSamples.Clear();
        }

        _hwService.SetGameActive(true);
    }

    private void OnFpsTick(FpsSnapshot fps)
    {
        if (!fps.IsGameActive) return;

        lock (_sync)
        {
            if (!_recording) return;
            var now = DateTime.Now;
            if ((now - _lastSampleTime).TotalMilliseconds < 950) return;

            _lastSampleTime = now;
            var hw = _hwService.Latest;

            if (fps.CurrentFps > 0.5)
                _allFpsSamples.Add(fps.CurrentFps);

            _samples.Add(new SessionSample
            {
                ElapsedSeconds = Math.Round((now - _startTime).TotalSeconds, 1),
                Fps = fps.CurrentFps,
                FrameTimeMs = fps.FrameTimeMs,
                CpuTempC = hw.CpuTempC,
                CpuPowerW = hw.CpuPowerW,
                GpuTempC = hw.GpuTempC,
                GpuPowerW = hw.GpuPowerW
            });

            // Keep memory tiny even during 6-hour gaming marathons by downsampling 2:1
            if (_samples.Count > MaxTimelinePoints)
            {
                DownsampleInPlace(_samples);
            }
        }
    }

    private void OnGameEnded(int pid, string processName, string windowTitle)
    {
        _hwService.SetGameActive(false);

        GameSessionReport? report = null;
        lock (_sync)
        {
            if (!_recording) return;
            _recording = false;

            var endTime = DateTime.Now;
            double durationSec = (endTime - _startTime).TotalSeconds;
            int minDuration = Math.Max(3, _settings.Current.MinSessionDurationSeconds);

            if (durationSec >= minDuration && _samples.Count >= 3)
            {
                report = CompileReport(endTime, durationSec);
            }
        }

        if (report != null)
        {
            _settings.AddSessionReport(report);
            if (_settings.Current.ShowPostGameSummary)
            {
                SessionReportReady?.Invoke(report);
            }
        }
    }

    private GameSessionReport CompileReport(DateTime endTime, double durationSec)
    {
        var validFps = _allFpsSamples.Where(f => f > 1.0).OrderBy(f => f).ToList();
        double avgFps = validFps.Count > 0 ? validFps.Average() : 0;
        double minFps = validFps.Count > 0 ? validFps[0] : 0;
        double maxFps = validFps.Count > 0 ? validFps[^1] : 0;
        double onePctLow = validFps.Count > 0
            ? validFps[Math.Clamp((int)Math.Floor(validFps.Count * 0.01), 0, validFps.Count - 1)]
            : 0;
        double pointOnePctLow = validFps.Count > 0
            ? validFps[Math.Clamp((int)Math.Floor(validFps.Count * 0.001), 0, validFps.Count - 1)]
            : 0;

        float avgCpuTemp = _samples.Average(s => s.CpuTempC);
        float peakCpuTemp = _samples.Max(s => s.CpuTempC);
        float avgCpuPower = _samples.Average(s => s.CpuPowerW);
        float peakCpuPower = _samples.Max(s => s.CpuPowerW);

        float avgGpuTemp = _samples.Average(s => s.GpuTempC);
        float peakGpuTemp = _samples.Max(s => s.GpuTempC);
        float avgGpuPower = _samples.Average(s => s.GpuPowerW);
        float peakGpuPower = _samples.Max(s => s.GpuPowerW);

        float avgTotalPower = _samples.Average(s => s.TotalPowerW);
        float peakTotalPower = _samples.Max(s => s.TotalPowerW);
        double energyWh = avgTotalPower * (durationSec / 3600.0);

        return new GameSessionReport
        {
            ProcessName = _processName,
            DisplayName = _displayName,
            StartTime = _startTime,
            EndTime = endTime,
            DurationSeconds = Math.Round(durationSec, 1),
            AverageFps = Math.Round(avgFps, 1),
            MinFps = Math.Round(minFps, 1),
            MaxFps = Math.Round(maxFps, 1),
            OnePercentLowFps = Math.Round(onePctLow, 1),
            PointOnePercentLowFps = Math.Round(pointOnePctLow, 1),
            AverageFrameTimeMs = avgFps > 0.1 ? Math.Round(1000.0 / avgFps, 2) : 0,
            AverageCpuTempC = (float)Math.Round(avgCpuTemp, 1),
            PeakCpuTempC = (float)Math.Round(peakCpuTemp, 1),
            AverageCpuPowerW = (float)Math.Round(avgCpuPower, 1),
            PeakCpuPowerW = (float)Math.Round(peakCpuPower, 1),
            AverageGpuTempC = (float)Math.Round(avgGpuTemp, 1),
            PeakGpuTempC = (float)Math.Round(peakGpuTemp, 1),
            AverageGpuPowerW = (float)Math.Round(avgGpuPower, 1),
            PeakGpuPowerW = (float)Math.Round(peakGpuPower, 1),
            AverageTotalPowerW = (float)Math.Round(avgTotalPower, 1),
            PeakTotalPowerW = (float)Math.Round(peakTotalPower, 1),
            EstimatedEnergyWh = Math.Round(energyWh, 2),
            Timeline = new List<SessionSample>(_samples)
        };
    }

    private static void DownsampleInPlace(List<SessionSample> list)
    {
        var reduced = new List<SessionSample>(list.Count / 2 + 1);
        for (int i = 0; i < list.Count; i += 2)
        {
            if (i + 1 < list.Count)
            {
                var a = list[i];
                var b = list[i + 1];
                reduced.Add(new SessionSample
                {
                    ElapsedSeconds = (a.ElapsedSeconds + b.ElapsedSeconds) * 0.5,
                    Fps = (a.Fps + b.Fps) * 0.5,
                    FrameTimeMs = (a.FrameTimeMs + b.FrameTimeMs) * 0.5,
                    CpuTempC = (a.CpuTempC + b.CpuTempC) * 0.5f,
                    CpuPowerW = (a.CpuPowerW + b.CpuPowerW) * 0.5f,
                    GpuTempC = (a.GpuTempC + b.GpuTempC) * 0.5f,
                    GpuPowerW = (a.GpuPowerW + b.GpuPowerW) * 0.5f
                });
            }
            else
            {
                reduced.Add(list[i]);
            }
        }

        list.Clear();
        list.AddRange(reduced);
    }

    public void Dispose()
    {
        _fpsService.GameSessionStarted -= OnGameStarted;
        _fpsService.GameSessionEnded -= OnGameEnded;
        _fpsService.SnapshotUpdated -= OnFpsTick;
    }
}
