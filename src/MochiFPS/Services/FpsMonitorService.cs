using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Diagnostics.Tracing;
using Microsoft.Diagnostics.Tracing.Session;
using MochiFPS.Models;

namespace MochiFPS.Services;

/// <summary>
/// Zero-injection, anti-cheat-safe FPS monitor using Windows ETW (DXGI / D3D9 / DxgKrnl)
/// modeled after PresentMon / GamePP, with automatic process blacklist filtering
/// and game session start/end lifecycle events.
/// </summary>
public sealed class FpsMonitorService : IDisposable
{
    private const string EtwSessionName = "MochiFPS-ETW-FrameSession";

    // Official Windows ETW Provider GUIDs used by PresentMon
    private static readonly Guid DxgiProviderGuid = new("ca11c036-0102-4a2d-a6ad-f03cfed5d3c9");
    private static readonly Guid D3D9ProviderGuid = new("783aca0a-790e-4d7f-8451-aa850511c6b9");
    private static readonly Guid DxgKrnlProviderGuid = new("802ec45a-1e99-4b83-9920-87c98277ba9d");

    // DXGI Present_Start = 42, D3D9 Present_Start = 1, DxgKrnl Present/Flip events
    private const int DxgiPresentStartId = 42;
    private const int D3D9PresentStartId = 1;
    private const int DxgKrnlPresentId = 184;
    private const int DxgKrnlFlipId = 168;

    private sealed class ProcessFrameBuffer
    {
        public readonly object Sync = new();
        public readonly Queue<double> TimestampsMs = new(512);
        public readonly Queue<double> FrameTimesMs = new(1024);
        public double LastTimestampMs = -1;
        public long LastSeenTickMs;
        public bool UsedDxgiOrD3D9;
    }

    private readonly SettingsService _settings;
    private readonly int _selfPid = Environment.ProcessId;
    private readonly ConcurrentDictionary<int, ProcessFrameBuffer> _buffers = new();
    private readonly ConcurrentDictionary<int, string> _pidNameCache = new();

    private TraceEventSession? _etwSession;
    private Thread? _etwThread;
    private CancellationTokenSource? _cts;
    private Task? _evalTask;

    private int _activeGamePid;
    private IntPtr _activeGameHwnd;
    private string _activeGameName = string.Empty;
    private string _activeGameTitle = string.Empty;
    private long _activeGameLastFrameTickMs;
    private int _consecutiveActiveTicks;
    private int _candidatePid;

    public FpsSnapshot Latest { get; private set; } = new();
    public bool IsEtwRunning { get; private set; }
    public string? EtwError { get; private set; }

    public event Action<FpsSnapshot>? SnapshotUpdated;
    public event Action<int, string, string>? GameSessionStarted;
    public event Action<int, string, string>? GameSessionEnded;

    public FpsMonitorService(SettingsService settings)
    {
        _settings = settings;
        _settings.SettingsChanged += OnSettingsChanged;
    }

    private void OnSettingsChanged(AppSettings settings)
    {
        // If user just blacklisted the currently tracked process, stop tracking it immediately
        if (_activeGamePid > 0 && _settings.IsBlacklisted(_activeGameName))
        {
            EndActiveSession();
        }
    }

    public void Start()
    {
        if (_cts != null) return;
        _cts = new CancellationTokenSource();

        StartEtwSession();
        _evalTask = Task.Run(() => EvaluationLoopAsync(_cts.Token));
    }

    private void StartEtwSession()
    {
        try
        {
            // Clean up any orphaned session from a previous crash
            try
            {
                using var existing = TraceEventSession.GetActiveSession(EtwSessionName);
                existing?.Stop(noThrow: true);
            }
            catch
            {
                // No existing session
            }

            _etwSession = new TraceEventSession(EtwSessionName)
            {
                StopOnDispose = true
            };

            // Enable DXGI, D3D9, and DxgKrnl (keyword 0x1 = Base/Present events to keep CPU overhead tiny)
            _etwSession.EnableProvider(DxgiProviderGuid, TraceEventLevel.Always, 0xFFFFFFFFFFFFFFFF);
            _etwSession.EnableProvider(D3D9ProviderGuid, TraceEventLevel.Always, 0xFFFFFFFFFFFFFFFF);
            _etwSession.EnableProvider(DxgKrnlProviderGuid, TraceEventLevel.Informational, 0x1);

            _etwSession.Source.Dynamic.All += OnEtwEvent;

            _etwThread = new Thread(() =>
            {
                try
                {
                    IsEtwRunning = true;
                    _etwSession?.Source.Process();
                }
                catch (Exception ex)
                {
                    EtwError = ex.Message;
                }
                finally
                {
                    IsEtwRunning = false;
                }
            })
            {
                Name = "MochiFPS-ETW-Listener",
                IsBackground = true,
                Priority = ThreadPriority.BelowNormal
            };
            _etwThread.Start();
        }
        catch (Exception ex)
        {
            EtwError = $"ETW 启动失败（请以管理员权限运行）：{ex.Message}";
            IsEtwRunning = false;
        }
    }

    private void OnEtwEvent(TraceEvent data)
    {
        int pid = data.ProcessID;
        if (pid <= 4 || pid == _selfPid) return;

        bool isDxgi = data.ProviderGuid == DxgiProviderGuid && (int)data.ID == DxgiPresentStartId;
        bool isD3D9 = data.ProviderGuid == D3D9ProviderGuid && (int)data.ID == D3D9PresentStartId;
        bool isDxgKrnl = data.ProviderGuid == DxgKrnlProviderGuid &&
                         ((int)data.ID == DxgKrnlPresentId || (int)data.ID == DxgKrnlFlipId);

        if (!isDxgi && !isD3D9 && !isDxgKrnl) return;

        string procName = ResolveProcessName(pid, data.ProcessName);
        if (string.IsNullOrEmpty(procName) || _settings.IsBlacklisted(procName))
            return;

        var buf = _buffers.GetOrAdd(pid, _ => new ProcessFrameBuffer());
        double tsMs = data.TimeStampRelativeMSec;
        long nowTick = Environment.TickCount64;

        lock (buf.Sync)
        {
            if (isDxgi || isD3D9)
            {
                buf.UsedDxgiOrD3D9 = true;
            }
            else if (buf.UsedDxgiOrD3D9)
            {
                // Avoid double-counting frames when DXGI/D3D9 already reported Present for this PID
                return;
            }

            if (buf.LastTimestampMs >= 0)
            {
                double dt = tsMs - buf.LastTimestampMs;
                // Filter out duplicate/sub-0.3ms bursts or huge pause spikes
                if (dt < 0.35) return;
                if (dt <= 500.0)
                {
                    buf.FrameTimesMs.Enqueue(dt);
                    while (buf.FrameTimesMs.Count > 600)
                        buf.FrameTimesMs.Dequeue();
                }
            }

            buf.LastTimestampMs = tsMs;
            buf.LastSeenTickMs = nowTick;
            buf.TimestampsMs.Enqueue(tsMs);

            // Keep 2.5 seconds of timestamps for responsive FPS calculation
            while (buf.TimestampsMs.Count > 0 && tsMs - buf.TimestampsMs.Peek() > 2500.0)
                buf.TimestampsMs.Dequeue();
        }
    }

    private string ResolveProcessName(int pid, string? etwName)
    {
        if (_pidNameCache.TryGetValue(pid, out var cached))
            return cached;

        string name = string.Empty;
        if (!string.IsNullOrWhiteSpace(etwName))
        {
            name = SettingsService.NormalizeProcessName(etwName);
        }
        else
        {
            try
            {
                using var p = Process.GetProcessById(pid);
                name = SettingsService.NormalizeProcessName(p.ProcessName);
            }
            catch
            {
                return string.Empty;
            }
        }

        if (!string.IsNullOrEmpty(name))
            _pidNameCache[pid] = name;

        return name;
    }

    private async Task EvaluationLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(250, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            EvaluateActiveTarget();
            CleanupStaleBuffers();
        }
    }

    private void EvaluateActiveTarget()
    {
        long nowTick = Environment.TickCount64;

        // Check foreground window
        IntPtr fgHwnd = NativeMethods.GetForegroundWindow();
        int fgPid = 0;
        string fgTitle = string.Empty;
        if (fgHwnd != IntPtr.Zero)
        {
            NativeMethods.GetWindowThreadProcessId(fgHwnd, out uint rawPid);
            fgPid = (int)rawPid;
            fgTitle = NativeMethods.GetForegroundWindowTitle(fgHwnd);
        }

        // 1. If we already have an active game session, verify it's still alive
        if (_activeGamePid > 0)
        {
            bool alive = IsProcessAlive(_activeGamePid);
            if (!alive || _settings.IsBlacklisted(_activeGameName))
            {
                EndActiveSession();
            }
            else if (_buffers.TryGetValue(_activeGamePid, out var activeBuf))
            {
                long idleMs = nowTick - Volatile.Read(ref activeBuf.LastSeenTickMs);
                // If user switched away and game stopped presenting for >12 seconds, end session
                if (idleMs > 12000 && fgPid != _activeGamePid)
                {
                    EndActiveSession();
                }
                else
                {
                    _activeGameLastFrameTickMs = nowTick;
                    if (fgPid == _activeGamePid && fgHwnd != IntPtr.Zero)
                    {
                        _activeGameHwnd = fgHwnd;
                        if (!string.IsNullOrWhiteSpace(fgTitle))
                            _activeGameTitle = fgTitle;
                    }
                    else if (_activeGameHwnd == IntPtr.Zero || !NativeMethods.IsWindow(_activeGameHwnd))
                    {
                        _activeGameHwnd = NativeMethods.FindMainWindowForProcess(_activeGamePid);
                    }

                    BroadcastSnapshot(_activeGamePid, _activeGameHwnd, _activeGameName, _activeGameTitle, activeBuf, true);
                    return;
                }
            }
        }

        // 2. Otherwise, check if the foreground window is actively rendering frames (like a game)
        if (fgPid > 4 && fgPid != _selfPid && _buffers.TryGetValue(fgPid, out var fgBuf))
        {
            string name = ResolveProcessName(fgPid, null);
            if (!string.IsNullOrEmpty(name) && !_settings.IsBlacklisted(name))
            {
                long ageMs = nowTick - Volatile.Read(ref fgBuf.LastSeenTickMs);
                int recentFrames = CountRecentFrames(fgBuf, 1000.0);

                // Require sustained rendering (>= 8 FPS for 4 consecutive ticks = 1 second)
                if (ageMs < 1500 && recentFrames >= 8)
                {
                    if (_candidatePid == fgPid)
                    {
                        _consecutiveActiveTicks++;
                    }
                    else
                    {
                        _candidatePid = fgPid;
                        _consecutiveActiveTicks = 1;
                    }

                    if (_consecutiveActiveTicks >= 4)
                    {
                        _activeGamePid = fgPid;
                        _activeGameHwnd = fgHwnd != IntPtr.Zero ? fgHwnd : NativeMethods.FindMainWindowForProcess(fgPid);
                        _activeGameName = name;
                        _activeGameTitle = string.IsNullOrWhiteSpace(fgTitle) ? name : fgTitle;
                        _activeGameLastFrameTickMs = nowTick;

                        GameSessionStarted?.Invoke(_activeGamePid, _activeGameName, _activeGameTitle);
                        BroadcastSnapshot(_activeGamePid, _activeGameHwnd, _activeGameName, _activeGameTitle, fgBuf, true);
                        return;
                    }
                }
                else
                {
                    _consecutiveActiveTicks = 0;
                    _candidatePid = 0;
                }
            }
        }
        else
        {
            _consecutiveActiveTicks = 0;
            _candidatePid = 0;
        }

        // Idle snapshot (no active game)
        var idleSnap = new FpsSnapshot
        {
            Timestamp = DateTime.Now,
            IsGameActive = false
        };
        Latest = idleSnap;
        SnapshotUpdated?.Invoke(idleSnap);
    }

    private void EndActiveSession()
    {
        if (_activeGamePid <= 0) return;

        int endedPid = _activeGamePid;
        string endedName = _activeGameName;
        string endedTitle = _activeGameTitle;

        _activeGamePid = 0;
        _activeGameHwnd = IntPtr.Zero;
        _activeGameName = string.Empty;
        _activeGameTitle = string.Empty;
        _consecutiveActiveTicks = 0;
        _candidatePid = 0;

        GameSessionEnded?.Invoke(endedPid, endedName, endedTitle);

        var idleSnap = new FpsSnapshot { Timestamp = DateTime.Now, IsGameActive = false };
        Latest = idleSnap;
        SnapshotUpdated?.Invoke(idleSnap);
    }

    private static int CountRecentFrames(ProcessFrameBuffer buf, double windowMs)
    {
        lock (buf.Sync)
        {
            if (buf.TimestampsMs.Count < 2) return 0;
            double latest = buf.LastTimestampMs;
            int count = 0;
            foreach (double ts in buf.TimestampsMs)
            {
                if (latest - ts <= windowMs) count++;
            }
            return count;
        }
    }

    private void BroadcastSnapshot(int pid, IntPtr hwnd, string name, string title, ProcessFrameBuffer buf, bool isActive)
    {
        double fps = 0;
        double frameTimeMs = 0;
        double onePercentLow = 0;
        double pointOnePercentLow = 0;
        double[] recentSpark;

        lock (buf.Sync)
        {
            long ageMs = Environment.TickCount64 - buf.LastSeenTickMs;
            if (ageMs < 2000 && buf.TimestampsMs.Count >= 2)
            {
                double latest = buf.LastTimestampMs;
                double firstInWindow = latest;
                int countInWindow = 0;

                foreach (double ts in buf.TimestampsMs)
                {
                    if (latest - ts <= 1000.0)
                    {
                        if (countInWindow == 0) firstInWindow = ts;
                        countInWindow++;
                    }
                }

                double spanMs = latest - firstInWindow;
                if (countInWindow >= 2 && spanMs > 50.0)
                {
                    fps = (countInWindow - 1) * 1000.0 / spanMs;
                    frameTimeMs = 1000.0 / Math.Max(1.0, fps);
                }
            }

            if (buf.FrameTimesMs.Count >= 10)
            {
                var arr = buf.FrameTimesMs.ToArray();
                int take = Math.Min(48, arr.Length);
                recentSpark = new double[take];
                Array.Copy(arr, arr.Length - take, recentSpark, 0, take);

                Array.Sort(arr); // ascending frametimes; worst frames are at the end
                int idx99 = Math.Clamp((int)Math.Floor(arr.Length * 0.99), 0, arr.Length - 1);
                int idx999 = Math.Clamp((int)Math.Floor(arr.Length * 0.999), 0, arr.Length - 1);

                double ft99 = arr[idx99];
                double ft999 = arr[idx999];
                onePercentLow = ft99 > 0.1 ? 1000.0 / ft99 : fps;
                pointOnePercentLow = ft999 > 0.1 ? 1000.0 / ft999 : onePercentLow;
            }
            else
            {
                recentSpark = Array.Empty<double>();
                onePercentLow = fps;
                pointOnePercentLow = fps;
            }
        }

        var snap = new FpsSnapshot
        {
            Timestamp = DateTime.Now,
            ProcessId = pid,
            WindowHandle = hwnd,
            ProcessName = name,
            WindowTitle = title,
            IsGameActive = isActive,
            CurrentFps = Math.Round(fps, 1),
            OnePercentLowFps = Math.Round(Math.Min(onePercentLow, fps > 0 ? fps : onePercentLow), 1),
            PointOnePercentLowFps = Math.Round(Math.Min(pointOnePercentLow, onePercentLow), 1),
            FrameTimeMs = Math.Round(frameTimeMs, 2),
            RecentFrameTimesMs = recentSpark
        };

        Latest = snap;
        SnapshotUpdated?.Invoke(snap);
    }

    private void CleanupStaleBuffers()
    {
        long now = Environment.TickCount64;
        foreach (var kv in _buffers)
        {
            if (kv.Key == _activeGamePid) continue;
            if (now - Volatile.Read(ref kv.Value.LastSeenTickMs) > 15000)
            {
                _buffers.TryRemove(kv.Key, out _);
                _pidNameCache.TryRemove(kv.Key, out _);
            }
        }
    }

    private static bool IsProcessAlive(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            return !p.HasExited;
        }
        catch
        {
            return false;
        }
    }

    public void Dispose()
    {
        try
        {
            _cts?.Cancel();
            _evalTask?.Wait(1000);
        }
        catch
        {
            // Ignore
        }
        finally
        {
            _cts?.Dispose();
            _cts = null;
        }

        try
        {
            _etwSession?.Stop(noThrow: true);
            _etwSession?.Dispose();
            _etwSession = null;
        }
        catch
        {
            // Ignore
        }
    }
}
