using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using PcControlCenter.Core.Platform;
using SkiaSharp;

namespace PcControlCenter.Platform.Windows;

/// <summary>
/// One picture (GDI BitBlt) of the monitor with the active window, as JPEG in memory: nothing is written to disk. The
/// agent is per-monitor DPI aware, so sizes are physical pixels. The lock screen and UAC prompts cannot be captured.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsScreenCapture : IScreenCapture
{
    public bool IsSupported => true;

    public byte[]? CaptureActiveMonitor(int maxSide)
    {
        var monitor = MonitorFromWindow(GetForegroundWindow(), MONITOR_DEFAULTTOPRIMARY);
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfoW(monitor, ref info)) return null;
        var (x, y) = (info.rcMonitor.Left, info.rcMonitor.Top);
        var (w, h) = (info.rcMonitor.Right - x, info.rcMonitor.Bottom - y);
        if (w <= 0 || h <= 0) return null;

        var screen = GetDC(IntPtr.Zero);
        if (screen == IntPtr.Zero) return null;
        var memory = CreateCompatibleDC(screen);
        var header = new BITMAPINFOHEADER { biSize = Marshal.SizeOf<BITMAPINFOHEADER>(), biWidth = w, biHeight = -h, biPlanes = 1, biBitCount = 32 };
        var section = CreateDIBSection(screen, ref header, 0, out var pixels, IntPtr.Zero, 0);
        try
        {
            if (memory == IntPtr.Zero || section == IntPtr.Zero) return null;
            var previous = SelectObject(memory, section);
            var ok = BitBlt(memory, 0, 0, w, h, screen, x, y, SRCCOPY | CAPTUREBLT);
            SelectObject(memory, previous);
            if (!ok) return null;

            using var full = new SKBitmap();
            if (!full.InstallPixels(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Opaque), pixels, w * 4)) return null;
            var k = Math.Min(1f, maxSide / (float)Math.Max(w, h));
            using var small = k < 1
                ? full.Resize(new SKImageInfo((int)(w * k), (int)(h * k), SKColorType.Bgra8888, SKAlphaType.Opaque), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear))
                : full.Copy();
            if (small is null) return null;
            using var image = SKImage.FromBitmap(small);
            using var data = image.Encode(SKEncodedImageFormat.Jpeg, 90);
            return data?.ToArray();
        }
        finally
        {
            if (section != IntPtr.Zero) DeleteObject(section);
            if (memory != IntPtr.Zero) DeleteDC(memory);
            ReleaseDC(IntPtr.Zero, screen);
        }
    }

    private const uint MONITOR_DEFAULTTOPRIMARY = 1, SRCCOPY = 0x00CC0020, CAPTUREBLT = 0x40000000;

    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct MONITORINFO { public int cbSize; public RECT rcMonitor; public RECT rcWork; public uint dwFlags; }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public int biSize, biWidth, biHeight;
        public short biPlanes, biBitCount;
        public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant;
    }

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr h, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetMonitorInfoW(IntPtr monitor, ref MONITORINFO info);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateDIBSection(IntPtr dc, ref BITMAPINFOHEADER header, uint usage, out IntPtr bits, IntPtr section, uint offset);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [DllImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool BitBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, uint rop);
    [DllImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool DeleteDC(IntPtr dc);
}
