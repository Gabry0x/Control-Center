using System.Collections.Concurrent;
using System.Drawing;
using System.Drawing.Imaging;
using PcControlCenter.Core.Platform;

namespace PcControlCenter.Agent.Desktop;

/// <summary>
/// Real application icons for the phone (Chrome, Discord, Spotify…): the icon resource of the executable at the
/// requested size, or the shell-associated icon (shortcuts, files). Results are cached per path.
/// </summary>
public sealed class AppIconService : IAppIconService
{
    private readonly ConcurrentDictionary<(string, int), byte[]?> _cache = new(new KeyComparer());

    public bool IsSupported => OperatingSystem.IsWindows();

    public byte[]? GetPng(string path, int size) => _cache.GetOrAdd((path, size), key => Extract(key.Item1, key.Item2));

    private static byte[]? Extract(string path, int size)
    {
        if (!File.Exists(path)) return null;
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

    private sealed class KeyComparer : IEqualityComparer<(string, int)>
    {
        public bool Equals((string, int) a, (string, int) b) => a.Item2 == b.Item2 && string.Equals(a.Item1, b.Item1, StringComparison.OrdinalIgnoreCase);
        public int GetHashCode((string, int) k) => HashCode.Combine(StringComparer.OrdinalIgnoreCase.GetHashCode(k.Item1), k.Item2);
    }
}
