using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace MoneyOverlay.App.Interop;

/// <summary>
/// Win32 P/Invoke helpers for layered click-through topmost overlays and Windows 11 DWM chrome.
/// </summary>
public static class Win32OverlayInterop
{
    public const int GWL_EXSTYLE = -20;

    public const int WS_EX_LAYERED = 0x00080000;
    public const int WS_EX_TRANSPARENT = 0x00000020;
    public const int WS_EX_TOOLWINDOW = 0x00000080;
    public const int WS_EX_NOACTIVATE = 0x08000000;

    public static readonly IntPtr HWND_TOPMOST = new(-1);
    public static readonly IntPtr HWND_NOTOPMOST = new(-2);

    public const uint SWP_NOSIZE = 0x0001;
    public const uint SWP_NOMOVE = 0x0002;
    public const uint SWP_NOACTIVATE = 0x0010;
    public const uint SWP_SHOWWINDOW = 0x0040;
    public const uint SWP_FRAMECHANGED = 0x0020;
    public const uint SWP_NOOWNERZORDER = 0x0200;

    public const int WM_HOTKEY = 0x0312;
    public const int WM_DISPLAYCHANGE = 0x007E;
    public const int WM_DPICHANGED = 0x02E0;

    // DWM attributes (Windows 10/11)
    public const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    public const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    public const int DWMWA_SYSTEMBACKDROP_TYPE = 38;

    public enum DwmWindowCornerPreference : uint
    {
        Default = 0,
        DoNotRound = 1,
        Round = 2,
        RoundSmall = 3
    }

    public enum DwmSystemBackdropType : uint
    {
        Auto = 0,
        None = 1,
        MainWindow = 2,      // Mica
        TransientWindow = 3, // Acrylic
        TabbedWindow = 4     // Mica Alt
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;

        public readonly int Width => Right - Left;
        public readonly int Height => Bottom - Top;

        public readonly bool Contains(int x, int y) =>
            x >= Left && x < Right && y >= Top && y < Bottom;
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW", SetLastError = true)]
    private static extern int GetWindowLong32(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
    private static extern int SetWindowLong32(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetWindowPos(
        IntPtr hWnd,
        IntPtr hWndInsertAfter,
        int X,
        int Y,
        int cx,
        int cy,
        uint uFlags);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("dwmapi.dll", PreserveSig = true)]
    public static extern int DwmSetWindowAttribute(
        IntPtr hwnd,
        int dwAttribute,
        ref int pvAttribute,
        int cbAttribute);

    public static long GetWindowLong(IntPtr hWnd, int nIndex)
    {
        if (IntPtr.Size == 8)
            return GetWindowLongPtr64(hWnd, nIndex).ToInt64();
        return GetWindowLong32(hWnd, nIndex);
    }

    public static long SetWindowLong(IntPtr hWnd, int nIndex, long dwNewLong)
    {
        if (IntPtr.Size == 8)
            return SetWindowLongPtr64(hWnd, nIndex, new IntPtr(dwNewLong)).ToInt64();
        return SetWindowLong32(hWnd, nIndex, unchecked((int)dwNewLong));
    }

    /// <summary>
    /// Applies layered + toolwindow + optional click-through (WS_EX_TRANSPARENT) styles to an overlay HWND.
    /// </summary>
    public static void ApplyOverlayExtendedStyles(IntPtr hWnd, bool clickThrough, bool noActivate = true)
    {
        if (hWnd == IntPtr.Zero) return;

        long exStyle = GetWindowLong(hWnd, GWL_EXSTYLE);
        exStyle |= WS_EX_LAYERED | WS_EX_TOOLWINDOW;

        if (clickThrough)
            exStyle |= WS_EX_TRANSPARENT;
        else
            exStyle &= ~WS_EX_TRANSPARENT;

        if (noActivate)
            exStyle |= WS_EX_NOACTIVATE;
        else
            exStyle &= ~WS_EX_NOACTIVATE;

        SetWindowLong(hWnd, GWL_EXSTYLE, exStyle);
        SetWindowPos(
            hWnd,
            HWND_TOPMOST,
            0, 0, 0, 0,
            SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOOWNERZORDER | SWP_FRAMECHANGED);
    }

    /// <summary>
    /// Re-asserts HWND_TOPMOST without activating or moving the overlay window.
    /// </summary>
    public static bool EnsureTopMost(IntPtr hWnd)
    {
        if (hWnd == IntPtr.Zero) return false;
        return SetWindowPos(
            hWnd,
            HWND_TOPMOST,
            0, 0, 0, 0,
            SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOOWNERZORDER);
    }

    /// <summary>
    /// Moves the window using physical pixel coordinates while maintaining topmost z-order.
    /// Supports negative coordinates on secondary monitors.
    /// </summary>
    public static bool SetWindowPositionPixels(IntPtr hWnd, int xPx, int yPx)
    {
        if (hWnd == IntPtr.Zero) return false;
        return SetWindowPos(
            hWnd,
            HWND_TOPMOST,
            xPx, yPx, 0, 0,
            SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOOWNERZORDER);
    }

    /// <summary>
    /// Applies Windows 11 immersive dark mode, rounded corners, and optional system backdrop
    /// for standard (non-layered) windows such as DashboardWindow or AlarmPopupWindow.
    /// Do NOT call this with a backdrop on layered transparent overlay windows.
    /// </summary>
    public static void ApplyStandardWindowChrome(
        Window window,
        bool darkMode = true,
        DwmWindowCornerPreference cornerPreference = DwmWindowCornerPreference.Round,
        DwmSystemBackdropType backdropType = DwmSystemBackdropType.MainWindow)
    {
        ArgumentNullException.ThrowIfNull(window);

        var hwnd = new WindowInteropHelper(window).EnsureHandle();
        if (hwnd == IntPtr.Zero) return;

        ApplyStandardWindowChrome(hwnd, darkMode, cornerPreference, backdropType);
    }

    /// <summary>
    /// Applies DWM dark mode, rounded corners, and backdrop directly to a standard window HWND.
    /// </summary>
    public static void ApplyStandardWindowChrome(
        IntPtr hWnd,
        bool darkMode = true,
        DwmWindowCornerPreference cornerPreference = DwmWindowCornerPreference.Round,
        DwmSystemBackdropType backdropType = DwmSystemBackdropType.MainWindow)
    {
        if (hWnd == IntPtr.Zero) return;

        int useDark = darkMode ? 1 : 0;
        _ = DwmSetWindowAttribute(hWnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref useDark, sizeof(int));

        int corners = (int)cornerPreference;
        _ = DwmSetWindowAttribute(hWnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref corners, sizeof(int));

        if (backdropType != DwmSystemBackdropType.Auto)
        {
            int backdrop = (int)backdropType;
            _ = DwmSetWindowAttribute(hWnd, DWMWA_SYSTEMBACKDROP_TYPE, ref backdrop, sizeof(int));
        }
    }

    /// <summary>
    /// Queries the current cursor position in physical screen pixels.
    /// </summary>
    public static bool TryGetCursorPositionPx(out POINT point) => GetCursorPos(out point);
}
