using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using MochiFPS.Services;
using MochiFPS.Windows;
using Forms = System.Windows.Forms;

namespace MochiFPS;

public partial class App : System.Windows.Application
{
    private Mutex? _singleInstanceMutex;
    private SettingsService? _settings;
    private HardwareMonitorService? _hwService;
    private FpsMonitorService? _fpsService;
    private SessionRecorderService? _recorder;
    private AutoStartService? _autoStartService;

    private MainWindow? _mainWindow;
    private OsdWindow? _osdWindow;
    private Forms.NotifyIcon? _trayIcon;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _singleInstanceMutex = new Mutex(true, "MochiFPS_SingleInstance_Mutex_v1", out bool createdNew);
        if (!createdNew)
        {
            Shutdown();
            return;
        }

        bool startMinimized = false;
        int cliDelaySec = 0;

        for (int i = 0; i < e.Args.Length; i++)
        {
            if (e.Args[i].Equals("--minimized", StringComparison.OrdinalIgnoreCase))
                startMinimized = true;
            else if (e.Args[i].Equals("--delay", StringComparison.OrdinalIgnoreCase) &&
                     i + 1 < e.Args.Length &&
                     int.TryParse(e.Args[i + 1], out int parsed))
                cliDelaySec = Math.Clamp(parsed, 0, 600);
        }

        if (cliDelaySec > 0)
        {
            await Task.Delay(TimeSpan.FromSeconds(cliDelaySec));
        }

        _settings = new SettingsService();
        _autoStartService = new AutoStartService();
        _hwService = new HardwareMonitorService(_settings);
        _fpsService = new FpsMonitorService(_settings);
        _recorder = new SessionRecorderService(_settings, _fpsService, _hwService);

        _osdWindow = new OsdWindow(_settings);
        _mainWindow = new MainWindow(_settings, _hwService, _fpsService, _autoStartService);

        _fpsService.SnapshotUpdated += snap => Dispatcher.BeginInvoke(() => _osdWindow?.UpdateFps(snap));
        _hwService.SnapshotUpdated += snap => Dispatcher.BeginInvoke(() => _osdWindow?.UpdateHardware(snap));
        _recorder.SessionReportReady += report => Dispatcher.BeginInvoke(() =>
        {
            var summary = new SessionSummaryWindow(report);
            summary.Show();
            summary.Activate();
        });

        SetupTrayIcon();

        _hwService.Start();
        _fpsService.Start();

        bool shouldHide = startMinimized && _settings.Current.StartMinimizedToTray;
        if (!shouldHide)
        {
            _mainWindow.Show();
            _hwService.SetDashboardVisible(true);
        }
        else
        {
            _hwService.SetDashboardVisible(false);
        }

        // Apply OSD visibility on startup (e.g. if user chose always-on desktop OSD)
        _osdWindow.ApplySettings(_settings.Current);
    }

    private void SetupTrayIcon()
    {
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("打开 MochiFPS 主界面", null, (_, _) => ShowMainWindow());
        menu.Items.Add("显示 / 隐藏悬浮窗", null, (_, _) =>
        {
            if (_settings == null) return;
            _settings.Current.OsdEnabled = !_settings.Current.OsdEnabled;
            _settings.Save();
        });
        menu.Items.Add("解锁 / 锁定悬浮窗位置", null, (_, _) =>
        {
            if (_settings == null) return;
            _settings.Current.OsdLocked = !_settings.Current.OsdLocked;
            _settings.Save();
        });
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("退出 MochiFPS", null, (_, _) => ExitApplication());

        _trayIcon = new Forms.NotifyIcon
        {
            Icon = CreateProgrammaticTrayIcon(),
            Text = "MochiFPS · 游戏帧率与硬件监控",
            ContextMenuStrip = menu,
            Visible = true
        };
        _trayIcon.DoubleClick += (_, _) => ShowMainWindow();
    }

    private void ShowMainWindow()
    {
        if (_mainWindow == null) return;
        if (!_mainWindow.IsVisible)
            _mainWindow.Show();
        if (_mainWindow.WindowState == WindowState.Minimized)
            _mainWindow.WindowState = WindowState.Normal;
        _mainWindow.Activate();
        _hwService?.SetDashboardVisible(true);
    }

    private void ExitApplication()
    {
        try
        {
            _recorder?.Dispose();
            _fpsService?.Dispose();
            _hwService?.Dispose();

            if (_trayIcon != null)
            {
                _trayIcon.Visible = false;
                _trayIcon.Dispose();
                _trayIcon = null;
            }

            _osdWindow?.Close();
            _mainWindow?.ForceClose();
            _singleInstanceMutex?.ReleaseMutex();
            _singleInstanceMutex?.Dispose();
        }
        catch
        {
            // Ensure clean exit even if a handle is already disposed
        }
        finally
        {
            Shutdown();
        }
    }

    private static Icon CreateProgrammaticTrayIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var bg = new LinearGradientBrush(
                new Rectangle(0, 0, 32, 32),
                Color.FromArgb(255, 52, 130, 255),
                Color.FromArgb(255, 56, 189, 248),
                45f);
            g.FillEllipse(bg, 2, 2, 28, 28);

            using var font = new Font("Segoe UI", 13, System.Drawing.FontStyle.Bold, GraphicsUnit.Pixel);
            using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString("M", font, Brushes.White, new RectangleF(0, 0, 32, 32), sf);
        }

        IntPtr hIcon = bmp.GetHicon();
        return Icon.FromHandle(hIcon);
    }
}
