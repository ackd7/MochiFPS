using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using MochiFPS.Models;

namespace MochiFPS.Services;

public sealed class SettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly string _appDataDir;
    private readonly string _settingsPath;
    private readonly string _sessionsPath;
    private readonly object _sync = new();

    public AppSettings Current { get; private set; }
    public List<GameSessionReport> SessionHistory { get; private set; }

    public event Action<AppSettings>? SettingsChanged;
    public event Action? HistoryChanged;

    public SettingsService()
    {
        _appDataDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "MochiFPS");
        Directory.CreateDirectory(_appDataDir);

        _settingsPath = Path.Combine(_appDataDir, "settings.json");
        _sessionsPath = Path.Combine(_appDataDir, "sessions.json");

        Current = LoadSettings();
        SessionHistory = LoadSessions();
    }

    private AppSettings LoadSettings()
    {
        try
        {
            if (File.Exists(_settingsPath))
            {
                string json = File.ReadAllText(_settingsPath);
                var loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
                if (loaded != null)
                {
                    loaded.ProcessBlacklist ??= AppSettings.CreateDefaultBlacklist();
                    loaded.PollingIntervalMs = Math.Clamp(loaded.PollingIntervalMs, 500, 5000);
                    loaded.AutoStartDelaySeconds = Math.Clamp(loaded.AutoStartDelaySeconds, 0, 600);
                    loaded.OsdOpacity = Math.Clamp(loaded.OsdOpacity, 0.35, 1.0);
                    loaded.OsdScale = Math.Clamp(loaded.OsdScale, 0.75, 1.6);
                    loaded.OsdMarginX = Math.Clamp(loaded.OsdMarginX, 0, 120);
                    loaded.OsdMarginY = Math.Clamp(loaded.OsdMarginY, 0, 120);
                    return loaded;
                }
            }
        }
        catch
        {
            // Fall back to default settings if corrupted
        }

        return new AppSettings();
    }

    public void Save()
    {
        lock (_sync)
        {
            try
            {
                string json = JsonSerializer.Serialize(Current, JsonOptions);
                File.WriteAllText(_settingsPath, json);
            }
            catch
            {
                // Ignore disk errors
            }
        }

        SettingsChanged?.Invoke(Current);
    }

    public bool IsBlacklisted(string processName)
    {
        if (string.IsNullOrWhiteSpace(processName)) return true;
        string normalized = NormalizeProcessName(processName);
        lock (_sync)
        {
            return Current.ProcessBlacklist.Any(
                item => string.Equals(NormalizeProcessName(item), normalized, StringComparison.OrdinalIgnoreCase));
        }
    }

    public bool AddToBlacklist(string processName)
    {
        string normalized = NormalizeProcessName(processName);
        if (string.IsNullOrWhiteSpace(normalized)) return false;

        lock (_sync)
        {
            if (Current.ProcessBlacklist.Any(x => string.Equals(NormalizeProcessName(x), normalized, StringComparison.OrdinalIgnoreCase)))
                return false;

            Current.ProcessBlacklist.Add(normalized);
            Current.ProcessBlacklist.Sort(StringComparer.OrdinalIgnoreCase);
        }

        Save();
        return true;
    }

    public bool RemoveFromBlacklist(string processName)
    {
        string normalized = NormalizeProcessName(processName);
        bool removed;
        lock (_sync)
        {
            removed = Current.ProcessBlacklist.RemoveAll(
                x => string.Equals(NormalizeProcessName(x), normalized, StringComparison.OrdinalIgnoreCase)) > 0;
        }

        if (removed) Save();
        return removed;
    }

    public void ResetBlacklistToDefault()
    {
        lock (_sync)
        {
            Current.ProcessBlacklist = AppSettings.CreateDefaultBlacklist();
        }
        Save();
    }

    public static string NormalizeProcessName(string name)
    {
        string trimmed = name.Trim();
        if (trimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            trimmed = trimmed[..^4];
        return trimmed;
    }

    private List<GameSessionReport> LoadSessions()
    {
        try
        {
            if (File.Exists(_sessionsPath))
            {
                string json = File.ReadAllText(_sessionsPath);
                var list = JsonSerializer.Deserialize<List<GameSessionReport>>(json, JsonOptions);
                if (list != null) return list;
            }
        }
        catch
        {
            // Ignore corrupted history
        }

        return new List<GameSessionReport>();
    }

    private void PersistSessionsLocked()
    {
        try
        {
            string json = JsonSerializer.Serialize(SessionHistory, JsonOptions);
            File.WriteAllText(_sessionsPath, json);
        }
        catch
        {
            // Ignore disk write failure
        }
    }

    public void AddSessionReport(GameSessionReport report)
    {
        lock (_sync)
        {
            SessionHistory.Insert(0, report);
            if (SessionHistory.Count > 200)
                SessionHistory.RemoveRange(200, SessionHistory.Count - 200);

            PersistSessionsLocked();
        }

        HistoryChanged?.Invoke();
    }

    public void DeleteSessionReport(string reportId)
    {
        bool changed;
        lock (_sync)
        {
            changed = SessionHistory.RemoveAll(r => r.Id == reportId) > 0;
            if (changed)
                PersistSessionsLocked();
        }

        if (changed) HistoryChanged?.Invoke();
    }

    public void ClearSessionHistory()
    {
        lock (_sync)
        {
            if (SessionHistory.Count == 0) return;
            SessionHistory.Clear();
            PersistSessionsLocked();
        }

        HistoryChanged?.Invoke();
    }

    public static void ExportSessionToCsv(GameSessionReport report, string filePath)
    {
        var lines = new List<string>(report.Timeline.Count + 2)
        {
            "ElapsedSeconds,FPS,FrameTimeMs,CpuTempC,CpuPowerW,GpuTempC,GpuPowerW,TotalPowerW"
        };

        foreach (var s in report.Timeline)
        {
            lines.Add(string.Join(",",
                s.ElapsedSeconds.ToString("F1"),
                s.Fps.ToString("F1"),
                s.FrameTimeMs.ToString("F2"),
                s.CpuTempC.ToString("F1"),
                s.CpuPowerW.ToString("F1"),
                s.GpuTempC.ToString("F1"),
                s.GpuPowerW.ToString("F1"),
                s.TotalPowerW.ToString("F1")));
        }

        File.WriteAllLines(filePath, lines);
    }
}
