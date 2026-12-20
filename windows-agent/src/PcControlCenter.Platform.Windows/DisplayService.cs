using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using PcControlCenter.Core.Platform;

namespace PcControlCenter.Platform.Windows;

/// <summary>
/// Monitors (EnumDisplayMonitors/GetMonitorInfo/GetDpiForMonitor) and window placement (SetWindowPos/ShowWindow).
/// The agent is per-monitor DPI aware, so every value is in physical pixels. Windows 10/11 draw invisible resize
/// borders around a window: positions are measured and applied on the visible frame (DWMWA_EXTENDED_FRAME_BOUNDS),
/// so windows line up with the screen edges. Elevated windows (run as administrator) cannot be moved by a normal
/// process: Place returns false for them.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsDisplayService : IDisplayService
{
    public bool IsSupported => true;

    public IReadOnlyList<MonitorInfo> Monitors()
    {
        var list = new List<MonitorInfo>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (h, _, _, _) =>
        {
            var info = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
            if (!GetMonitorInfoW(h, ref info)) return true;
            var dpi = GetDpiForMonitor(h, 0, out var dx, out _) == 0 ? (int)dx : 96;
            list.Add(new MonitorInfo(info.szDevice, ToRect(info.rcMonitor), ToRect(info.rcWork), (info.dwFlags & MONITORINFOF_PRIMARY) != 0, dpi));
            return true;
        }, IntPtr.Zero);
        return list.OrderByDescending(m => m.Primary).ThenBy(m => m.Bounds.X).ThenBy(m => m.Bounds.Y).ToList();
    }

    public PixelRect? WindowBounds(long handle)
    {
        var h = new IntPtr(handle);
        if (!IsWindow(h)) return null;
        if (DwmGetWindowAttribute(h, DWMWA_EXTENDED_FRAME_BOUNDS, out var frame, Marshal.SizeOf<RECT>()) == 0) return ToRect(frame);
        return GetWindowRect(h, out var r) ? ToRect(r) : null;
    }

    public bool Place(long handle, PixelRect target, WindowShowState state)
    {
        var h = new IntPtr(handle);
        if (!IsWindow(h)) return false;
        // Restore first: a maximized or minimized window ignores SetWindowPos for its normal position.
        if (IsIconic(h) || IsZoomed(h)) ShowWindow(h, SW_RESTORE);
        // Grow the requested visible frame by the invisible borders, measured on this window.
        var (l, t, r, b) = (0, 0, 0, 0);
        if (GetWindowRect(h, out var outer) && DwmGetWindowAttribute(h, DWMWA_EXTENDED_FRAME_BOUNDS, out var frame, Marshal.SizeOf<RECT>()) == 0)
            (l, t, r, b) = (frame.Left - outer.Left, frame.Top - outer.Top, outer.Right - frame.Right, outer.Bottom - frame.Bottom);
        var ok = SetWindowPos(h, IntPtr.Zero, target.X - l, target.Y - t, target.Width + l + r, target.Height + t + b, SWP_NOZORDER | SWP_NOACTIVATE);
        if (!ok) return false;
        if (state == WindowShowState.Maximized) ShowWindow(h, SW_MAXIMIZE); // maximizes on the monitor it was just moved to
        else if (state == WindowShowState.Minimized) ShowWindow(h, SW_MINIMIZE);
        return true;
    }

    private static PixelRect ToRect(RECT r) => new(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);

    private const uint MONITORINFOF_PRIMARY = 1, SWP_NOZORDER = 0x0004, SWP_NOACTIVATE = 0x0010;
    private const int SW_MAXIMIZE = 3, SW_MINIMIZE = 6, SW_RESTORE = 9, DWMWA_EXTENDED_FRAME_BOUNDS = 9;

    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MONITORINFOEX
    {
        public int cbSize; public RECT rcMonitor; public RECT rcWork; public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szDevice;
    }

    private delegate bool MonitorEnumProc(IntPtr monitor, IntPtr hdc, IntPtr rect, IntPtr data);

    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc cb, IntPtr data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetMonitorInfoW(IntPtr monitor, ref MONITORINFOEX info);
    [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint dpiX, out uint dpiY);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr h, int attr, out RECT value, int size);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsZoomed(IntPtr h);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
}
