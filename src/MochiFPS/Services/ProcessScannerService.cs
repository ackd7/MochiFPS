using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace MochiFPS.Services;

public sealed class RunningProcessInfo
{
    public int Pid { get; set; }
    public string ProcessName { get; set; } = string.Empty;
    public string WindowTitle { get; set; } = string.Empty;
    public double MemoryMb { get; set; }
    public bool IsBlacklisted { get; set; }

    public string DisplaySubtitle => string.IsNullOrWhiteSpace(WindowTitle)
        ? $"PID {Pid} · {MemoryMb:F0} MB"
        : $"{WindowTitle} · {MemoryMb:F0} MB";
}

public static class ProcessScannerService
{
    public static List<RunningProcessInfo> GetRunningProcesses(SettingsService settings)
    {
        var map = new Dictionary<string, RunningProcessInfo>(StringComparer.OrdinalIgnoreCase);

        foreach (var proc in Process.GetProcesses())
        {
            try
            {
                if (proc.Id <= 4) continue;
                string name = proc.ProcessName;
                if (string.IsNullOrWhiteSpace(name)) continue;

                string title = string.Empty;
                try { title = proc.MainWindowTitle; } catch { }

                double memMb = 0;
                try { memMb = proc.WorkingSet64 / (1024.0 * 1024.0); } catch { }

                // Prefer processes with a visible window or higher memory usage
                if (map.TryGetValue(name, out var existing))
                {
                    existing.MemoryMb += memMb;
                    if (string.IsNullOrWhiteSpace(existing.WindowTitle) && !string.IsNullOrWhiteSpace(title))
                    {
                        existing.WindowTitle = title;
                        existing.Pid = proc.Id;
                    }
                }
                else
                {
                    map[name] = new RunningProcessInfo
                    {
                        Pid = proc.Id,
                        ProcessName = name,
                        WindowTitle = title,
                        MemoryMb = memMb,
                        IsBlacklisted = settings.IsBlacklisted(name)
                    };
                }
            }
            catch
            {
                // Skip protected system processes
            }
            finally
            {
                proc.Dispose();
            }
        }

        return map.Values
            .OrderByDescending(p => !string.IsNullOrWhiteSpace(p.WindowTitle))
            .ThenByDescending(p => p.MemoryMb)
            .ToList();
    }
}
