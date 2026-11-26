using System;
using System.Collections.Generic;

namespace MochiFPS.Models;

public sealed class SensorReading
{
    public string HardwareName { get; set; } = string.Empty;
    public string HardwareCategory { get; set; } = string.Empty;
    public string SensorName { get; set; } = string.Empty;
    public string SensorCategory { get; set; } = string.Empty; // Temperature / Power / Load
    public float Value { get; set; }
    public string Unit { get; set; } = string.Empty;

    public string FormattedValue => Unit switch
    {
        "°C" => $"{Value:F0} °C",
        "W" => $"{Value:F1} W",
        "%" => $"{Value:F0} %",
        "MHz" => $"{Value:F0} MHz",
        _ => $"{Value:F1} {Unit}"
    };
}

public sealed class HardwareSnapshot
{
    public DateTime Timestamp { get; set; } = DateTime.Now;

    public string CpuName { get; set; } = "CPU";
    public float CpuTempC { get; set; }
    public float CpuPowerW { get; set; }
    public float CpuLoadPercent { get; set; }
    public float CpuClockMhz { get; set; }

    public string GpuName { get; set; } = "GPU";
    public float GpuTempC { get; set; }
    public float GpuHotspotTempC { get; set; }
    public float GpuPowerW { get; set; }
    public float GpuLoadPercent { get; set; }
    public float GpuClockMhz { get; set; }
    public float GpuMemoryUsedMb { get; set; }
    public float GpuMemoryTotalMb { get; set; }

    public float RamUsedGb { get; set; }
    public float RamTotalGb { get; set; }

    public float TotalPowerW => CpuPowerW + GpuPowerW;

    public List<SensorReading> AllSensors { get; set; } = new();
}
