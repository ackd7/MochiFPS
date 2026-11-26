using System.Collections.Generic;

namespace MochiFPS.Models;

public enum OsdCornerPosition
{
    TopLeft,
    TopRight,
    BottomLeft,
    BottomRight,
    Custom
}

public enum OsdVisualStyle
{
    AfterburnerGlass,
    AfterburnerClassic,
    MochiCompact
}

public sealed class AppSettings
{
    // Auto-start & boot delay
    public bool AutoStartEnabled { get; set; } = false;
    public int AutoStartDelaySeconds { get; set; } = 15;
    public bool StartMinimizedToTray { get; set; } = true;

    // Session & monitoring behavior
    public bool ShowPostGameSummary { get; set; } = true;
    public int MinSessionDurationSeconds { get; set; } = 15;
    public int PollingIntervalMs { get; set; } = 1000;

    // OSD overlay behavior & game-window tracking
    public bool OsdEnabled { get; set; } = true;
    public bool OsdShowOnlyInGame { get; set; } = true;
    public bool OsdFollowGameWindow { get; set; } = true;
    public bool OsdHideWhenGameUnfocused { get; set; } = true;
    public OsdVisualStyle OsdStyle { get; set; } = OsdVisualStyle.AfterburnerGlass;
    public OsdCornerPosition OsdPosition { get; set; } = OsdCornerPosition.TopLeft;
    public double OsdMarginX { get; set; } = 16;
    public double OsdMarginY { get; set; } = 16;
    public double OsdCustomX { get; set; } = 24;
    public double OsdCustomY { get; set; } = 24;
    public double OsdRelativeOffsetX { get; set; } = 16;
    public double OsdRelativeOffsetY { get; set; } = 16;
    public double OsdOpacity { get; set; } = 0.90;
    public double OsdScale { get; set; } = 1.0;
    public bool OsdLocked { get; set; } = true;

    // OSD visible metrics (MSI Afterburner style)
    public bool OsdShowFps { get; set; } = true;
    public bool OsdShowOnePercentLow { get; set; } = true;
    public bool OsdShowFrameTime { get; set; } = true;
    public bool OsdShowSparkline { get; set; } = true;
    public bool OsdShowCpuTemp { get; set; } = true;
    public bool OsdShowCpuLoad { get; set; } = true;
    public bool OsdShowCpuPower { get; set; } = true;
    public bool OsdShowGpuTemp { get; set; } = true;
    public bool OsdShowGpuLoad { get; set; } = true;
    public bool OsdShowGpuPower { get; set; } = true;
    public bool OsdShowGpuClock { get; set; } = false;
    public bool OsdShowVramUsage { get; set; } = true;
    public bool OsdShowRamUsage { get; set; } = true;

    // Process blacklist (case-insensitive process names without .exe)
    public List<string> ProcessBlacklist { get; set; } = CreateDefaultBlacklist();

    public static List<string> CreateDefaultBlacklist() => new()
    {
        "dwm",
        "explorer",
        "chrome",
        "msedge",
        "firefox",
        "brave",
        "opera",
        "Code",
        "devenv",
        "rider64",
        "idea64",
        "WeChat",
        "Weixin",
        "QQ",
        "TIM",
        "Discord",
        "Telegram",
        "Spotify",
        "CloudMusic",
        "QQMusic",
        "obs64",
        "Steam",
        "steamwebhelper",
        "EpicGamesLauncher",
        "EADesktop",
        "Battle.net",
        "Taskmgr",
        "SearchHost",
        "ShellExperienceHost",
        "StartMenuExperienceHost",
        "TextInputHost",
        "ApplicationFrameHost",
        "SystemSettings",
        "LockApp",
        "MochiFPS",
        "WindowsTerminal",
        "cmd",
        "powershell",
        "pwsh",
        "wps",
        "WINWORD",
        "EXCEL",
        "POWERPNT",
        "Notion",
        "Bilibili",
        "PotPlayerMini64",
        "vlc",
        "mpv",
        "SnippingTool",
        "ScreenClippingHost",
        "NVIDIA Overlay",
        "RadeonSoftware",
        "RTSS",
        "MSIAfterburner",
        "GamePP"
    };
}
