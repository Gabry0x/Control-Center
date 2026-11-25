using System.Collections.Concurrent;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using PcControlCenter.Core.Platform;

namespace PcControlCenter.Agent.Desktop;

/// <summary>
/// Real application icons for the phone (Chrome, Discord, Spotify…): the icon resource of the executable at the
/// requested size, or the shell-associated icon (shortcuts, files). Store apps (Spotify from the Microsoft Store,
/// WhatsApp…) have no readable icon resource: their "shell:AppsFolder\…" entry, or an executable that cannot be read,
/// is drawn by the shell itself, as in the Start menu. Results are cached per path.
/// </summary>
public sealed class AppIconService : IAppIconService
{
    private readonly ConcurrentDictionary<(string, int), byte[]?> _cache = new(new KeyComparer());

    public bool IsSupported => OperatingSystem.IsWindows();

    public byte[]? GetPng(string path, int size) => _cache.GetOrAdd((path, size), key => Extract(key.Item1, key.Item2));

    private static byte[]? Extract(string path, int size)
    {
        if (path.StartsWith("shell:", StringComparison.OrdinalIgnoreCase)) return ShellImage(path, size);
        if (!File.Exists(path)) return null;
        return FromIconResource(path, size) ?? ShellImage(path, size);
    }

    private static byte[]? FromIconResource(string path, int size)
    {
        try
        {
            // Icon.ExtractIcon picks the best frame for the size (keeps transparency); shortcuts and files without an
            // icon resource fall back to the icon Explorer associates with them.
            using var icon = (path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) ? null : Icon.ExtractIcon(path, 0, size))
                ?? Icon.ExtractAssociatedIcon(path);
            if (icon is null) return null;
            using var bitmap = icon.ToBitmap();
            using var ms = new MemoryStream();
            bitmap.Save(ms, ImageFormat.Png);
            return ms.ToArray();
        }
        catch (Exception e) when (e is ArgumentException or IOException or System.ComponentModel.Win32Exception or System.Runtime.InteropServices.ExternalException)
        {
            return null;
        }
    }

    // ---- shell image (IShellItemImageFactory), on an STA thread like Explorer

    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory { [PreserveSig] int GetImage(NativeSize size, int flags, out IntPtr bitmap); }

    [StructLayout(LayoutKind.Sequential)] private struct NativeSize { public int Width, Height; }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
    private static extern int SHCreateItemFromParsingName(string path, IntPtr bindContext, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory item);

    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr handle);

    private const int SIIGBF_BIGGERSIZEOK = 0x1, SIIGBF_ICONONLY = 0x4;

    private static byte[]? ShellImage(string path, int size)
    {
        if (!OperatingSystem.IsWindows()) return null;
        byte[]? result = null;
        var thread = new Thread(() =>
        {
            try
            {
                var iid = typeof(IShellItemImageFactory).GUID;
                if (SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out var factory) != 0) return;
                try
                {
                    if (factory.GetImage(new NativeSize { Width = size, Height = size }, SIIGBF_ICONONLY | SIIGBF_BIGGERSIZEOK, out var hbitmap) != 0 || hbitmap == IntPtr.Zero) return;
                    try { result = ToPng(hbitmap); } finally { DeleteObject(hbitmap); }
                }
                finally { Marshal.ReleaseComObject(factory); }
            }
            catch (Exception e) when (e is COMException or ArgumentException or ExternalException or InvalidCastException) { }
        }) { IsBackground = true, Name = "Shell icon" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return thread.Join(TimeSpan.FromSeconds(5)) ? result : null;
    }

    /// <summary>The shell's bitmap keeps its alpha channel only if its pixels are reinterpreted as premultiplied ARGB.</summary>
    private static byte[] ToPng(IntPtr hbitmap)
    {
        using var raw = Image.FromHbitmap(hbitmap);
        using var ms = new MemoryStream();
        if (Image.GetPixelFormatSize(raw.PixelFormat) < 32) { raw.Save(ms, ImageFormat.Png); return ms.ToArray(); }
        var data = raw.LockBits(new Rectangle(0, 0, raw.Width, raw.Height), ImageLockMode.ReadOnly, raw.PixelFormat);
        try
        {
            using var view = new Bitmap(data.Width, data.Height, data.Stride, PixelFormat.Format32bppPArgb, data.Scan0);
            using var copy = new Bitmap(view);
            copy.Save(ms, ImageFormat.Png);
        }
        finally { raw.UnlockBits(data); }
        return ms.ToArray();
    }

    private sealed class KeyComparer : IEqualityComparer<(string, int)>
    {
        public bool Equals((string, int) a, (string, int) b) => a.Item2 == b.Item2 && string.Equals(a.Item1, b.Item1, StringComparison.OrdinalIgnoreCase);
        public int GetHashCode((string, int) k) => HashCode.Combine(StringComparer.OrdinalIgnoreCase.GetHashCode(k.Item1), k.Item2);
    }
}
