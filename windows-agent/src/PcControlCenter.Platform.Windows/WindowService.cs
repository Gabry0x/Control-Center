using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using PcControlCenter.Core.Platform;

namespace PcControlCenter.Platform.Windows;

/// <summary>
/// Top-level windows through user32: the same set Alt+Tab shows (visible, titled, not tool windows, not owned).
/// Bringing a window to the front from a background process needs the usual Alt-key nudge, otherwise Windows only
/// flashes the taskbar button.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsWindowService : IWindowService
{
    public bool IsSupported => true;

    public IReadOnlyList<WindowInfo> List()
    {
        var result = new List<WindowInfo>();
        var names = new Dictionary<uint, string>();
        EnumWindows((h, _) =>
        {
            if (!IsWindowVisible(h) || GetWindow(h, GW_OWNER) != IntPtr.Zero) return true;
            if ((GetWindowLongPtrW(h, GWL_EXSTYLE).ToInt64() & WS_EX_TOOLWINDOW) != 0) return true;
            var len = GetWindowTextLengthW(h);
            if (len == 0) return true;
            var sb = new StringBuilder(len + 1);
            GetWindowTextW(h, sb, sb.Capacity);
            GetWindowThreadProcessId(h, out var pid);
            if (!names.TryGetValue(pid, out var name))
            {
                try { using var p = Process.GetProcessById((int)pid); name = p.ProcessName; } catch (ArgumentException) { name = ""; }
                names[pid] = name;
            }
            result.Add(new WindowInfo(h.ToInt64(), (int)pid, name, sb.ToString(), IsIconic(h), IsZoomed(h)));
            return true;
        }, IntPtr.Zero);
        return result;
    }

    public bool Apply(long handle, WindowCommand command)
    {
        var h = new IntPtr(handle);
        if (!IsWindow(h)) return false;
        switch (command)
        {
            case WindowCommand.Minimize: return ShowWindow(h, SW_MINIMIZE) || IsIconic(h);
            case WindowCommand.Maximize: ShowWindow(h, SW_MAXIMIZE); return Focus(h);
            case WindowCommand.Restore: ShowWindow(h, SW_RESTORE); return Focus(h);
            case WindowCommand.Close: return PostMessageW(h, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
            default:
                if (IsIconic(h)) ShowWindow(h, SW_RESTORE);
                return Focus(h);
        }
    }

    private static bool Focus(IntPtr h)
    {
        // Windows lets a process take the foreground only right after user input; a synthetic Alt press satisfies that.
        keybd_event(VK_MENU, 0, 0, UIntPtr.Zero);
        keybd_event(VK_MENU, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
        BringWindowToTop(h);
        return SetForegroundWindow(h);
    }

    private const int GW_OWNER = 4, GWL_EXSTYLE = -20, SW_MAXIMIZE = 3, SW_MINIMIZE = 6, SW_RESTORE = 9;
    private const long WS_EX_TOOLWINDOW = 0x80;
    private const uint WM_CLOSE = 0x0010, KEYEVENTF_KEYUP = 0x2;
    private const byte VK_MENU = 0x12;

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool EnumWindows(EnumWindowsProc cb, IntPtr lParam);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsZoomed(IntPtr h);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] private static extern IntPtr GetWindowLongPtrW(IntPtr h, int index);
    [DllImport("user32.dll")] private static extern int GetWindowTextLengthW(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextW(IntPtr h, StringBuilder text, int max);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool BringWindowToTop(IntPtr h);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool PostMessageW(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] private static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
}
