using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace MochiFPS.Services;

internal static class NativeMethods
{
    private const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWA_SYSTEMBACKDROP_TYPE = 38;

    private const int DWMWCP_ROUND = 2;
    private const int DWMSBT_TRANSIENTWINDOW = 3; // Acrylic glass backdrop on Windows 11

    public const int GWL_EXSTYLE = -20;
    public const int WS_EX_TRANSPARENT = 0x00000020;
    public const int WS_EX_TOOLWINDOW = 0x00000080;
    public const int WS_EX_NOACTIVATE = 0x08000000;

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;

        public int Width => Right - Left;
        public int Height => Bottom - Top;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT
    {
        public int X;
        public int Y;
    }

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out RECT pvAttribute, int cbAttribute);

    [DllImport("user32.dll", EntryPoint = "GetWindowLong")]
    private static extern int GetWindowLong32(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtr")]
    private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLong")]
    private static extern int SetWindowLong32(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtr")]
    private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll")]
    public static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", SetLastError = true)]
    public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool IsWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetClientRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ClientToScreen(IntPtr hWnd, ref POINT lpPoint);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    public static IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex) =>
        IntPtr.Size == 8 ? GetWindowLongPtr64(hWnd, nIndex) : new IntPtr(GetWindowLong32(hWnd, nIndex));

    public static IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong) =>
        IntPtr.Size == 8 ? SetWindowLongPtr64(hWnd, nIndex, dwNewLong) : new IntPtr(SetWindowLong32(hWnd, nIndex, dwNewLong.ToInt32()));

    public static string GetForegroundWindowTitle(IntPtr hWnd)
    {
        if (hWnd == IntPtr.Zero) return string.Empty;
        var sb = new StringBuilder(256);
        int len = GetWindowText(hWnd, sb, sb.Capacity);
        return len > 0 ? sb.ToString() : string.Empty;
    }

    public static int GetWindowProcessId(IntPtr hWnd)
    {
        if (hWnd == IntPtr.Zero) return 0;
        GetWindowThreadProcessId(hWnd, out uint pid);
        return (int)pid;
    }

    /// <summary>
    /// Finds the primary visible rendering window for a game process.
    /// Prefers the current foreground window if it belongs to the target PID,
    /// otherwise selects the largest visible top-level window for that PID.
    /// </summary>
    public static IntPtr FindMainWindowForProcess(int pid)
    {
        if (pid <= 0) return IntPtr.Zero;

        IntPtr fg = GetForegroundWindow();
        if (fg != IntPtr.Zero && IsWindowVisible(fg) && !IsIconic(fg) && GetWindowProcessId(fg) == pid)
        {
            if (TryGetWindowClientBoundsPixels(fg, out var fgRect) && fgRect.Width >= 200 && fgRect.Height >= 150)
                return fg;
        }

        IntPtr bestHwnd = IntPtr.Zero;
        long bestArea = 0;

        EnumWindows((hWnd, _) =>
        {
            if (!IsWindowVisible(hWnd) || IsIconic(hWnd))
                return true;

            if (GetWindowProcessId(hWnd) != pid)
                return true;

            if (TryGetWindowClientBoundsPixels(hWnd, out var rect))
            {
                long area = (long)rect.Width * (long)rect.Height;
                if (area > bestArea && rect.Width >= 200 && rect.Height >= 150)
                {
                    bestArea = area;
                    bestHwnd = hWnd;
                }
            }
            return true;
        }, IntPtr.Zero);

        return bestHwnd;
    }

    /// <summary>
    /// Gets the screen-space client rectangle of a window in physical pixels,
    /// excluding window titlebars and borders so the OSD sits cleanly inside the game viewport.
    /// </summary>
    public static bool TryGetWindowClientBoundsPixels(IntPtr hWnd, out Rect boundsPx)
    {
        boundsPx = Rect.Empty;
        if (hWnd == IntPtr.Zero || !IsWindow(hWnd) || !IsWindowVisible(hWnd) || IsIconic(hWnd))
            return false;

        if (GetClientRect(hWnd, out RECT clientRect) && clientRect.Width > 0 && clientRect.Height > 0)
        {
            var topLeft = new POINT { X = clientRect.Left, Y = clientRect.Top };
            var bottomRight = new POINT { X = clientRect.Right, Y = clientRect.Bottom };
            if (ClientToScreen(hWnd, ref topLeft) && ClientToScreen(hWnd, ref bottomRight))
            {
                int w = bottomRight.X - topLeft.X;
                int h = bottomRight.Y - topLeft.Y;
                if (w > 0 && h > 0)
                {
                    boundsPx = new Rect(topLeft.X, topLeft.Y, w, h);
                    return true;
                }
            }
        }

        // Fallback to DWM extended frame bounds or standard GetWindowRect
        if (DwmGetWindowAttribute(hWnd, DWMWA_EXTENDED_FRAME_BOUNDS, out RECT dwmRect, Marshal.SizeOf<RECT>()) == 0
            && dwmRect.Width > 0 && dwmRect.Height > 0)
        {
            boundsPx = new Rect(dwmRect.Left, dwmRect.Top, dwmRect.Width, dwmRect.Height);
            return true;
        }

        if (GetWindowRect(hWnd, out RECT winRect) && winRect.Width > 0 && winRect.Height > 0)
        {
            boundsPx = new Rect(winRect.Left, winRect.Top, winRect.Width, winRect.Height);
            return true;
        }

        return false;
    }

    /// <summary>
    /// Converts a physical-pixel Rect into WPF device-independent pixels (DIPs)
    /// accurately respecting per-monitor DPI scaling.
    /// </summary>
    public static Rect ConvertPixelsToDips(Visual visual, Rect pixelRect)
    {
        var source = PresentationSource.FromVisual(visual);
        if (source?.CompositionTarget != null)
        {
            Matrix m = source.CompositionTarget.TransformFromDevice;
            var tl = m.Transform(new System.Windows.Point(pixelRect.Left, pixelRect.Top));
            var br = m.Transform(new System.Windows.Point(pixelRect.Right, pixelRect.Bottom));
            return new Rect(tl, br);
        }

        var dpi = VisualTreeHelper.GetDpi(visual);
        double sx = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
        double sy = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0;
        return new Rect(
            pixelRect.Left / sx,
            pixelRect.Top / sy,
            pixelRect.Width / sx,
            pixelRect.Height / sy);
    }

    public static void ApplyLiquidGlassBackdrop(Window window, bool enableAcrylic = true)
    {
        try
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return;

            int darkMode = 1;
            DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref darkMode, sizeof(int));

            int corner = DWMWCP_ROUND;
            DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref corner, sizeof(int));

            if (enableAcrylic && OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22621))
            {
                int backdrop = DWMSBT_TRANSIENTWINDOW;
                DwmSetWindowAttribute(hwnd, DWMWA_SYSTEMBACKDROP_TYPE, ref backdrop, sizeof(int));
            }
        }
        catch
        {
            // Fallback gracefully on older Windows 10 builds where DWMWA_SYSTEMBACKDROP_TYPE is unavailable
        }
    }

    private static readonly IntPtr HWND_TOPMOST = new(-1);
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOACTIVATE = 0x0010;

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    public static void EnsureOsdTopmost(Window window)
    {
        try
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return;
            SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        }
        catch
        {
            // Ignore on failure
        }
    }

    public static void ConfigureOsdWindowStyles(Window window, bool clickThrough)
    {
        try
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return;

            long exStyle = GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64();
            exStyle |= WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;

            if (clickThrough)
                exStyle |= WS_EX_TRANSPARENT;
            else
                exStyle &= ~WS_EX_TRANSPARENT;

            SetWindowLongPtr(hwnd, GWL_EXSTYLE, new IntPtr(exStyle));
        }
        catch
        {
            // Ignore on failure
        }
    }
}
