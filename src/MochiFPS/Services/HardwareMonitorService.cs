using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using LibreHardwareMonitor.Hardware;
using MochiFPS.Models;

namespace MochiFPS.Services;

public sealed class HardwareMonitorService : IDisposable
{
    private sealed class UpdateVisitor : IVisitor
    {
        public void VisitComputer(IComputer computer) => computer.Traverse(this);

        public void VisitHardware(IHardware hardware)
        {
            hardware.Update();
            foreach (var sub in hardware.SubHardware)
                sub.Accept(this);
        }

        public void VisitSensor(ISensor sensor) { }
        public void VisitParameter(IParameter parameter) { }
    }

    private readonly SettingsService _settings;
    private readonly UpdateVisitor _visitor = new();
    private readonly object _computerLock = new();
    private Computer? _computer;
    private CancellationTokenSource? _cts;
    private Task? _loopTask;

    private volatile bool _isDashboardVisible;
    private volatile bool _isGameActive;
    private volatile bool _isOsdAlwaysVisible;

    public HardwareSnapshot Latest { get; private set; } = new();
    public event Action<HardwareSnapshot>? SnapshotUpdated;

    public HardwareMonitorService(SettingsService settings)
    {
        _settings = settings;
        _isOsdAlwaysVisible = settings.Current.OsdEnabled && !settings.Current.OsdShowOnlyInGame;
        _settings.SettingsChanged += s =>
        {
            _isOsdAlwaysVisible = s.OsdEnabled && !s.OsdShowOnlyInGame;
        };
    }

    public void SetDashboardVisible(bool visible) => _isDashboardVisible = visible;
    public void SetGameActive(bool active) => _isGameActive = active;

    public void Start()
    {
        if (_cts != null) return;
        _cts = new CancellationTokenSource();

        _loopTask = Task.Run(() => PollLoopAsync(_cts.Token));
    }

    private void EnsureInitialized()
    {
        if (_computer != null) return;
        lock (_computerLock)
        {
            if (_computer != null) return;
            try
            {
                var comp = new Computer
                {
                    IsCpuEnabled = true,
                    IsGpuEnabled = true,
                    IsMemoryEnabled = true,
                    IsMotherboardEnabled = true,
                    IsStorageEnabled = true,
                    IsControllerEnabled = false,
                    IsNetworkEnabled = false,
                    IsBatteryEnabled = false
                };
                comp.Open();
                _computer = comp;
            }
            catch
            {
                // Hardware access may fail in restricted environments; stay resilient
            }
        }
    }

    private async Task PollLoopAsync(CancellationToken ct)
    {
        // Initial read so dashboard has immediate data on launch
        EnsureInitialized();
        TrySampleAndBroadcast();

        while (!ct.IsCancellationRequested)
        {
            int intervalMs = Math.Clamp(_settings.Current.PollingIntervalMs, 500, 5000);
            try
            {
                await Task.Delay(intervalMs, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            // Ultra-low background footprint: skip hardware sensor polling completely
            // when minimized to tray, no game is active, and OSD is hidden.
            if (!_isDashboardVisible && !_isGameActive && !_isOsdAlwaysVisible)
                continue;

            EnsureInitialized();
            TrySampleAndBroadcast();
        }
    }

    private void TrySampleAndBroadcast()
    {
        HardwareSnapshot? snapshot = null;
        lock (_computerLock)
        {
            if (_computer == null) return;
            try
            {
                _computer.Accept(_visitor);
                snapshot = BuildSnapshot(_computer);
            }
            catch
            {
                return;
            }
        }

        if (snapshot != null)
        {
            Latest = snapshot;
            SnapshotUpdated?.Invoke(snapshot);
        }
    }

    private static HardwareSnapshot BuildSnapshot(Computer computer)
    {
        var snap = new HardwareSnapshot { Timestamp = DateTime.Now };
        var allSensors = new List<SensorReading>();

        // Track best discrete GPU if both iGPU and dGPU exist
        IHardware? primaryGpu = null;
        int bestGpuScore = -1;

        foreach (var hw in computer.Hardware)
        {
            CollectAllSensors(hw, allSensors);

            switch (hw.HardwareType)
            {
                case HardwareType.Cpu:
                    snap.CpuName = hw.Name;
                    snap.CpuTempC = PickSensorValue(hw, SensorType.Temperature,
                        "Package", "Core (Tctl/Tdie)", "Tctl/Tdie", "Core Average", "Core Max", "CPU Package");
                    snap.CpuPowerW = PickSensorValue(hw, SensorType.Power,
                        "CPU Package", "Package", "CPU Cores", "Core");
                    snap.CpuLoadPercent = PickSensorValue(hw, SensorType.Load, "CPU Total");
                    snap.CpuClockMhz = PickSensorValue(hw, SensorType.Clock, "Core #1", "CPU Core #1", "Core Average");
                    break;

                case HardwareType.GpuNvidia:
                case HardwareType.GpuAmd:
                case HardwareType.GpuIntel:
                    int score = ScoreGpu(hw);
                    if (score > bestGpuScore)
                    {
                        bestGpuScore = score;
                        primaryGpu = hw;
                    }
                    break;

                case HardwareType.Memory:
                    float used = PickSensorValue(hw, SensorType.Data, "Memory Used");
                    float avail = PickSensorValue(hw, SensorType.Data, "Memory Available");
                    if (used > 0 || avail > 0)
                    {
                        snap.RamUsedGb = used;
                        snap.RamTotalGb = used + avail;
                    }
                    break;
            }
        }

        if (primaryGpu != null)
        {
            snap.GpuName = primaryGpu.Name;
            snap.GpuTempC = PickSensorValue(primaryGpu, SensorType.Temperature,
                "GPU Core", "GPU VR", "GPU");
            snap.GpuHotspotTempC = PickSensorValue(primaryGpu, SensorType.Temperature,
                "GPU Hot Spot", "Hot Spot", "Hotspot");
            snap.GpuPowerW = PickSensorValue(primaryGpu, SensorType.Power,
                "GPU Package", "GPU Power", "GPU Core", "Total Board Power", "Package");
            snap.GpuLoadPercent = PickSensorValue(primaryGpu, SensorType.Load,
                "GPU Core", "D3D 3D");
            snap.GpuClockMhz = PickSensorValue(primaryGpu, SensorType.Clock,
                "GPU Core", "GPU Shader");
            snap.GpuMemoryUsedMb = PickSensorValue(primaryGpu, SensorType.SmallData, "GPU Memory Used");
            snap.GpuMemoryTotalMb = PickSensorValue(primaryGpu, SensorType.SmallData, "GPU Memory Total");
        }

        snap.AllSensors = allSensors;
        return snap;
    }

    private static int ScoreGpu(IHardware hw)
    {
        // Prefer discrete GPUs (NVIDIA / AMD) or whichever GPU has higher active power/load
        int score = hw.HardwareType switch
        {
            HardwareType.GpuNvidia => 100,
            HardwareType.GpuAmd => 90,
            HardwareType.GpuIntel => 50,
            _ => 10
        };

        float power = PickSensorValue(hw, SensorType.Power, "GPU Package", "GPU Power", "GPU Core");
        float load = PickSensorValue(hw, SensorType.Load, "GPU Core", "D3D 3D");
        if (power > 15f) score += 40;
        if (load > 10f) score += 20;
        return score;
    }

    private static void CollectAllSensors(IHardware hw, List<SensorReading> target)
    {
        string category = hw.HardwareType switch
        {
            HardwareType.Cpu => "处理器",
            HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel => "显卡",
            HardwareType.Memory => "内存",
            HardwareType.Motherboard or HardwareType.SuperIO => "主板",
            HardwareType.Storage => "硬盘",
            _ => "硬件"
        };

        void ExtractFrom(IHardware node)
        {
            foreach (var s in node.Sensors)
            {
                if (!s.Value.HasValue || float.IsNaN(s.Value.Value) || float.IsInfinity(s.Value.Value))
                    continue;

                if (s.SensorType == SensorType.Temperature && s.Value.Value > 0 && s.Value.Value < 150)
                {
                    target.Add(new SensorReading
                    {
                        HardwareName = hw.Name,
                        HardwareCategory = category,
                        SensorName = s.Name,
                        SensorCategory = "温度",
                        Value = s.Value.Value,
                        Unit = "°C"
                    });
                }
                else if (s.SensorType == SensorType.Power && s.Value.Value >= 0 && s.Value.Value < 1500)
                {
                    target.Add(new SensorReading
                    {
                        HardwareName = hw.Name,
                        HardwareCategory = category,
                        SensorName = s.Name,
                        SensorCategory = "功耗",
                        Value = s.Value.Value,
                        Unit = "W"
                    });
                }
            }

            foreach (var sub in node.SubHardware)
                ExtractFrom(sub);
        }

        ExtractFrom(hw);
    }

    private static float PickSensorValue(IHardware hw, SensorType type, params string[] preferredNames)
    {
        var sensors = hw.Sensors
            .Where(s => s.SensorType == type && s.Value.HasValue && !float.IsNaN(s.Value.Value))
            .ToList();

        if (sensors.Count == 0)
        {
            foreach (var sub in hw.SubHardware)
            {
                sensors.AddRange(sub.Sensors.Where(s => s.SensorType == type && s.Value.HasValue && !float.IsNaN(s.Value.Value)));
            }
        }

        if (sensors.Count == 0) return 0f;

        foreach (string name in preferredNames)
        {
            var exact = sensors.FirstOrDefault(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (exact?.Value != null) return exact.Value.Value;
        }

        foreach (string name in preferredNames)
        {
            var partial = sensors.FirstOrDefault(s => s.Name.Contains(name, StringComparison.OrdinalIgnoreCase));
            if (partial?.Value != null) return partial.Value.Value;
        }

        return sensors[0].Value ?? 0f;
    }

    public void Dispose()
    {
        try
        {
            _cts?.Cancel();
            _loopTask?.Wait(1500);
        }
        catch
        {
            // Ignore shutdown wait timeout
        }
        finally
        {
            _cts?.Dispose();
            _cts = null;
        }

        lock (_computerLock)
        {
            try
            {
                _computer?.Close();
            }
            catch
            {
                // Ignore close failure
            }
            _computer = null;
        }
    }
}
