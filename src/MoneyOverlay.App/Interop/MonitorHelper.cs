using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace MoneyOverlay.App.Interop;

/// <summary>
/// Physical pixel bounds and metadata for a display monitor.
/// Coordinates can be negative on secondary monitors positioned left of or above the primary display.
/// </summary>
public sealed record MonitorBounds(
    string DeviceName,
    string FriendlyName,
    bool IsPrimary,
    Win32OverlayInterop.RECT WorkAreaPx,
    Win32OverlayInterop.RECT BoundsPx)
{
    public int WorkWidthPx => WorkAreaPx.Width;
    public int WorkHeightPx => WorkAreaPx.Height;
    public int WidthPx => BoundsPx.Width;
    public int HeightPx => BoundsPx.Height;

    public override string ToString() => FriendlyName;
}

/// <summary>
/// Win32 multi-monitor enumeration, DPI transform helpers, 9-preset anchoring, and virtual-screen clamping.
/// Pure WPF/Win32 — zero dependency on WinForms or System.Drawing.
/// </summary>
public static class MonitorHelper
{
    private const uint MONITOR_DEFAULTTONULL = 0x00000000;
    private const uint MONITOR_DEFAULTTOPRIMARY = 0x00000001;
    private const uint MONITOR_DEFAULTTONEAREST = 0x00000002;
    private const uint MONITORINFOF_PRIMARY = 0x00000001;
    private const int CCHDEVICENAME = 32;

    private delegate bool MonitorEnumProc(
        IntPtr hMonitor,
        IntPtr hdcMonitor,
        ref Win32OverlayInterop.RECT lprcMonitor,
        IntPtr dwData);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MONITORINFOEXW
    {
        public int cbSize;
        public Win32OverlayInterop.RECT rcMonitor;
        public Win32OverlayInterop.RECT rcWork;
        public uint dwFlags;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = CCHDEVICENAME)]
        public string szDevice;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplayMonitors(
        IntPtr hdc,
        IntPtr lprcClip,
        MonitorEnumProc lpfnEnum,
        IntPtr dwData);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfoW(IntPtr hMonitor, ref MONITORINFOEXW lpmi);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(Win32OverlayInterop.POINT pt, uint dwFlags);

    /// <summary>
    /// Enumerates all connected monitors sorted with the primary monitor first, then left-to-right.
    /// </summary>
    public static IReadOnlyList<MonitorBounds> GetAllMonitors()
    {
        var results = new List<MonitorBounds>();
        int index = 0;

        bool Callback(IntPtr hMonitor, IntPtr hdcMonitor, ref Win32OverlayInterop.RECT lprcMonitor, IntPtr dwData)
        {
            var info = new MONITORINFOEXW
            {
                cbSize = Marshal.SizeOf<MONITORINFOEXW>(),
                szDevice = string.Empty
            };

            if (GetMonitorInfoW(hMonitor, ref info))
            {
                index++;
                bool isPrimary = (info.dwFlags & MONITORINFOF_PRIMARY) != 0;
                string device = string.IsNullOrWhiteSpace(info.szDevice)
                    ? $"\\\\.\\DISPLAY{index}"
                    : info.szDevice;
                string suffix = isPrimary ? " (Principal)" : string.Empty;
                string friendly = $"Pantalla {index}{suffix} — {info.rcMonitor.Width}×{info.rcMonitor.Height}";

                results.Add(new MonitorBounds(
                    DeviceName: device,
                    FriendlyName: friendly,
                    IsPrimary: isPrimary,
                    WorkAreaPx: info.rcWork,
                    BoundsPx: info.rcMonitor));
            }

            return true;
        }

        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, Callback, IntPtr.Zero);

        if (results.Count == 0)
        {
            // Safe fallback using WPF primary screen parameters
            int w = Math.Max(1, (int)Math.Round(SystemParameters.PrimaryScreenWidth));
            int h = Math.Max(1, (int)Math.Round(SystemParameters.PrimaryScreenHeight));
            var rect = new Win32OverlayInterop.RECT { Left = 0, Top = 0, Right = w, Bottom = h };
            results.Add(new MonitorBounds("\\\\.\\DISPLAY1", $"Pantalla 1 (Principal) — {w}×{h}", true, rect, rect));
            return results;
        }

        return results
            .OrderByDescending(m => m.IsPrimary)
            .ThenBy(m => m.BoundsPx.Left)
            .ThenBy(m => m.BoundsPx.Top)
            .Select((m, i) =>
            {
                string suffix = m.IsPrimary ? " (Principal)" : string.Empty;
                string friendly = $"Pantalla {i + 1}{suffix} — {m.BoundsPx.Width}×{m.BoundsPx.Height}";
                return m with { FriendlyName = friendly };
            })
            .ToList();
    }

    public static MonitorBounds GetPrimaryMonitor()
    {
        var all = GetAllMonitors();
        return all.FirstOrDefault(m => m.IsPrimary) ?? all[0];
    }

    public static MonitorBounds GetMonitorByDeviceName(string? deviceName)
    {
        var all = GetAllMonitors();
        if (!string.IsNullOrWhiteSpace(deviceName))
        {
            var match = all.FirstOrDefault(m =>
                string.Equals(m.DeviceName, deviceName, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
                return match;
        }

        return all.FirstOrDefault(m => m.IsPrimary) ?? all[0];
    }

    public static MonitorBounds GetMonitorForWindow(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        var hwnd = new WindowInteropHelper(window).Handle;
        return GetMonitorForWindow(hwnd);
    }

    public static MonitorBounds GetMonitorForWindow(IntPtr hWnd)
    {
        if (hWnd == IntPtr.Zero)
            return GetPrimaryMonitor();

        IntPtr hMonitor = MonitorFromWindow(hWnd, MONITOR_DEFAULTTONEAREST);
        return FromHandleOrPrimary(hMonitor);
    }

    public static MonitorBounds GetMonitorForPointPx(int xPx, int yPx)
    {
        var pt = new Win32OverlayInterop.POINT { X = xPx, Y = yPx };
        IntPtr hMonitor = MonitorFromPoint(pt, MONITOR_DEFAULTTONEAREST);
        return FromHandleOrPrimary(hMonitor);
    }

    public static MonitorBounds GetMonitorContainingDipPoint(double dipX, double dipY, Matrix transformToDevice)
    {
        Point px = transformToDevice.Transform(new Point(dipX, dipY));
        return GetMonitorForPointPx((int)Math.Round(px.X), (int)Math.Round(px.Y));
    }

    /// <summary>
    /// Returns the TransformFromDevice matrix (physical px → WPF DIPs) for the given visual.
    /// Falls back to identity if PresentationSource is not yet attached.
    /// </summary>
    public static Matrix GetTransformFromDevice(Visual? visual)
    {
        if (visual is not null)
        {
            var source = PresentationSource.FromVisual(visual);
            if (source?.CompositionTarget is not null)
                return source.CompositionTarget.TransformFromDevice;
        }

        return Matrix.Identity;
    }

    /// <summary>
    /// Returns the TransformToDevice matrix (WPF DIPs → physical px) for the given visual.
    /// Falls back to identity if PresentationSource is not yet attached.
    /// </summary>
    public static Matrix GetTransformToDevice(Visual? visual)
    {
        if (visual is not null)
        {
            var source = PresentationSource.FromVisual(visual);
            if (source?.CompositionTarget is not null)
                return source.CompositionTarget.TransformToDevice;
        }

        return Matrix.Identity;
    }

    /// <summary>
    /// Converts a physical pixel coordinate point to WPF DIPs using the provided TransformFromDevice matrix.
    /// </summary>
    public static Point PixelsToDip(int xPx, int yPx, Matrix transformFromDevice) =>
        transformFromDevice.Transform(new Point(xPx, yPx));

    /// <summary>
    /// Computes the WPF DIP top-left position for one of the 9 anchor presets inside a monitor's work area.
    /// Handles negative coordinates on secondary monitors seamlessly.
    /// </summary>
    public static Point ComputeAnchorPosition(
        string? preset,
        double windowWidthDip,
        double windowHeightDip,
        MonitorBounds monitor,
        double paddingDip,
        Matrix transformFromDevice)
    {
        ArgumentNullException.ThrowIfNull(monitor);

        // Convert monitor physical work-area corners to WPF DIPs.
        Point topLeft = transformFromDevice.Transform(new Point(monitor.WorkAreaPx.Left, monitor.WorkAreaPx.Top));
        Point bottomRight = transformFromDevice.Transform(new Point(monitor.WorkAreaPx.Right, monitor.WorkAreaPx.Bottom));

        double left = topLeft.X;
        double top = topLeft.Y;
        double right = bottomRight.X;
        double bottom = bottomRight.Y;
        double width = Math.Max(0, right - left);
        double height = Math.Max(0, bottom - top);

        double pad = Math.Max(0, paddingDip);
        double winW = Math.Max(0, windowWidthDip);
        double winH = Math.Max(0, windowHeightDip);

        string normalized = (preset ?? "TopRight").Trim();

        double x = normalized switch
        {
            "TopLeft" or "MiddleLeft" or "BottomLeft" => left + pad,
            "TopCenter" or "MiddleCenter" or "Center" or "BottomCenter" => left + (width - winW) / 2.0,
            _ => right - winW - pad // TopRight, MiddleRight, BottomRight
        };

        double y = normalized switch
        {
            "BottomLeft" or "BottomCenter" or "BottomRight" => bottom - winH - pad,
            "MiddleLeft" or "MiddleCenter" or "Center" or "MiddleRight" => top + (height - winH) / 2.0,
            _ => top + pad // TopLeft, TopCenter, TopRight
        };

        return EnsureVisibleOnVirtualScreen(x, y, winW, winH, transformFromDevice);
    }

    /// <summary>
    /// Clamps a candidate DIP window rectangle so it always remains visible on the union of all monitors.
    /// Preserves negative coordinates on secondary monitors when valid.
    /// </summary>
    public static Point EnsureVisibleOnVirtualScreen(
        double xDip,
        double yDip,
        double windowWidthDip,
        double windowHeightDip,
        Matrix transformFromDevice)
    {
        var monitors = GetAllMonitors();
        double minLeft = double.MaxValue;
        double minTop = double.MaxValue;
        double maxRight = double.MinValue;
        double maxBottom = double.MinValue;

        foreach (var m in monitors)
        {
            Point tl = transformFromDevice.Transform(new Point(m.WorkAreaPx.Left, m.WorkAreaPx.Top));
            Point br = transformFromDevice.Transform(new Point(m.WorkAreaPx.Right, m.WorkAreaPx.Bottom));
            minLeft = Math.Min(minLeft, tl.X);
            minTop = Math.Min(minTop, tl.Y);
            maxRight = Math.Max(maxRight, br.X);
            maxBottom = Math.Max(maxBottom, br.Y);
        }

        if (minLeft > maxRight || minTop > maxBottom)
            return new Point(xDip, yDip);

        double maxX = Math.Max(minLeft, maxRight - Math.Max(40, windowWidthDip));
        double maxY = Math.Max(minTop, maxBottom - Math.Max(28, windowHeightDip));

        double clampedX = Math.Clamp(xDip, minLeft, maxX);
        double clampedY = Math.Clamp(yDip, minTop, maxY);

        return new Point(clampedX, clampedY);
    }

    /// <summary>
    /// Computes the bounding union of all monitors in physical pixels (supports negative coordinates).
    /// </summary>
    public static Win32OverlayInterop.RECT GetVirtualScreenBoundsPx()
    {
        var monitors = GetAllMonitors();
        int left = monitors.Min(m => m.BoundsPx.Left);
        int top = monitors.Min(m => m.BoundsPx.Top);
        int right = monitors.Max(m => m.BoundsPx.Right);
        int bottom = monitors.Max(m => m.BoundsPx.Bottom);

        return new Win32OverlayInterop.RECT { Left = left, Top = top, Right = right, Bottom = bottom };
    }

    private static MonitorBounds FromHandleOrPrimary(IntPtr hMonitor)
    {
        if (hMonitor != IntPtr.Zero)
        {
            var info = new MONITORINFOEXW
            {
                cbSize = Marshal.SizeOf<MONITORINFOEXW>(),
                szDevice = string.Empty
            };

            if (GetMonitorInfoW(hMonitor, ref info))
            {
                var all = GetAllMonitors();
                var match = all.FirstOrDefault(m =>
                    string.Equals(m.DeviceName, info.szDevice, StringComparison.OrdinalIgnoreCase));
                if (match is not null)
                    return match;

                bool isPrimary = (info.dwFlags & MONITORINFOF_PRIMARY) != 0;
                return new MonitorBounds(
                    DeviceName: info.szDevice,
                    FriendlyName: isPrimary
                        ? $"Pantalla Principal — {info.rcMonitor.Width}×{info.rcMonitor.Height}"
                        : $"Pantalla — {info.rcMonitor.Width}×{info.rcMonitor.Height}",
                    IsPrimary: isPrimary,
                    WorkAreaPx: info.rcWork,
                    BoundsPx: info.rcMonitor);
            }
        }

        return GetPrimaryMonitor();
    }
}
