using System.Diagnostics;
using System.Runtime.Versioning;
using PcControlCenter.Core.Platform;
using PcControlCenter.Platform.Windows.Native;

namespace PcControlCenter.Platform.Windows;

[SupportedOSPlatform("windows")]
public sealed class WindowsApplicationService : IApplicationService
{
    private IReadOnlyList<AppEntry>? _installed;
    private DateTimeOffset _scannedAt;

    private static readonly string[] SourceOrder = { "startmenu", "store", "desktop", "apppaths", "registry" };
    private readonly object _scanLock = new();

    /// <summary>Last scan errors per source (diagnostics); a failing source never hides the others.</summary>
    public IReadOnlyDictionary<string, string> ScanErrors { get; private set; } = new Dictionary<string, string>();

    public IReadOnlyList<AppEntry> GetInstalledApplications(bool refresh = false)
    {
        lock (_scanLock)
        {
            if (!refresh && _installed is not null && DateTimeOffset.UtcNow - _scannedAt < TimeSpan.FromMinutes(10)) return _installed;
            // A forced refresh within a few seconds of the last one would scan the same state again.
            if (refresh && _installed is not null && DateTimeOffset.UtcNow - _scannedAt < TimeSpan.FromSeconds(5)) return _installed;
            var errors = new Dictionary<string, string>();
            var all = AppDiscovery.Scan((source, e) => errors[source] = e.Message);
            ScanErrors = errors;
            _installed = all
                .OrderBy(a => Array.IndexOf(SourceOrder, a.Source) is var i && i >= 0 ? i : 99)
                .GroupBy(a => a.Id).Select(g => g.First())
                .OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase).ToList();
            _scannedAt = DateTimeOffset.UtcNow;
            return _installed;
        }
    }

    public void Launch(AppEntry app)
    {
        var target = Environment.ExpandEnvironmentVariables(app.Target);
        var isUri = target.Contains(':') && !Path.IsPathFullyQualified(target);
        if (!isUri && Path.IsPathFullyQualified(target) && !File.Exists(target)) throw new FileNotFoundException($"{app.Name} is not installed at {target}");
        // Arguments only come from the trusted catalog, never from the request.
        using var _ = Process.Start(new ProcessStartInfo { FileName = target, Arguments = app.Arguments ?? "", UseShellExecute = true });
    }

    /// <summary>
    /// Asks the windows to close, like the X button. An app that keeps its window after that (it is asking whether to
    /// save) is left alone and reported with a negative number; only <paramref name="force"/> kills it.
    /// </summary>
    public int Close(string processName, bool force)
    {
        var processes = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(processName));
        try
        {
            if (force) return processes.Count(Kill);
            var windowed = processes.Where(HasWindow).ToList();
            if (windowed.Count == 0) return processes.Count(Kill); // background only: there is nothing to ask
            foreach (var p in windowed) { try { p.CloseMainWindow(); } catch (InvalidOperationException) { /* already exited */ } }
            var clock = Stopwatch.StartNew();
            while (clock.ElapsedMilliseconds < 3000 && windowed.Any(HasWindow)) Thread.Sleep(100);
            var open = windowed.Count(HasWindow);
            if (open > 0) return -open;
            // The windows are gone: what is left of the app (tray icon, helpers) ends too.
            foreach (var p in processes) Kill(p);
            return windowed.Count;
        }
        finally { foreach (var p in processes) p.Dispose(); }
    }

    private static bool HasWindow(Process p)
    {
        try { p.Refresh(); return !p.HasExited && p.MainWindowHandle != IntPtr.Zero; }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { return false; }
    }

    private static bool Kill(Process p)
    {
        try { p.Kill(entireProcessTree: true); return true; }
        catch (InvalidOperationException) { return false; /* already exited */ }
        catch (System.ComponentModel.Win32Exception) { return false; /* access denied (elevated process) */ }
    }

    public IReadOnlyList<ProcessSnapshot> GetProcesses() => ProcessSampler.Sample();
}

/// <summary>Samples CPU time twice to compute per-process CPU percentage.</summary>
public static class ProcessSampler
{
    public static IReadOnlyList<ProcessSnapshot> Sample(int intervalMs = 400)
    {
        var first = new Dictionary<int, TimeSpan>();
        foreach (var p in Process.GetProcesses()) { try { first[p.Id] = p.TotalProcessorTime; } catch (Exception) { } finally { p.Dispose(); } }
        var sw = Stopwatch.StartNew();
        Thread.Sleep(intervalMs);
        var elapsed = sw.Elapsed.TotalMilliseconds * Environment.ProcessorCount;
        var result = new List<ProcessSnapshot>();
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                try
                {
                    var cpu = first.TryGetValue(p.Id, out var t0) ? (p.TotalProcessorTime - t0).TotalMilliseconds / elapsed * 100 : 0;
                    string? title = null;
                    if (OperatingSystem.IsWindows()) { try { title = string.IsNullOrEmpty(p.MainWindowTitle) ? null : p.MainWindowTitle; } catch (InvalidOperationException) { } }
                    result.Add(new ProcessSnapshot(p.Id, p.ProcessName, p.WorkingSet64, Math.Max(0, cpu), title));
                }
                catch (Exception) { /* process exited or access denied */ }
            }
        }
        return result;
    }
}

/// <summary>Keyboard input through SendInput (Enter), used by the WhatsApp integration after the user confirmed.</summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsInputService : IInputService
{
    public bool IsSupported => true;

    public long ForegroundWindow() => GetForegroundWindow().ToInt64();

    public bool PressEnter()
    {
        var inputs = new[]
        {
            new INPUT { type = 1, ki = new KEYBDINPUT { wVk = 0x0D } },
            new INPUT { type = 1, ki = new KEYBDINPUT { wVk = 0x0D, dwFlags = 0x0002 } },
        };
        return SendInput((uint)inputs.Length, inputs, System.Runtime.InteropServices.Marshal.SizeOf<INPUT>()) == inputs.Length;
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct KEYBDINPUT { public ushort wVk; public ushort wScan; public uint dwFlags; public uint time; public IntPtr dwExtraInfo; }

    // INPUT is a union; the keyboard variant is padded to the size of the mouse variant (the largest).
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Explicit)]
    private struct INPUT
    {
        [System.Runtime.InteropServices.FieldOffset(0)] public uint type;
        [System.Runtime.InteropServices.FieldOffset(8)] public KEYBDINPUT ki;
        [System.Runtime.InteropServices.FieldOffset(8)] private MOUSEINPUT mi;
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct MOUSEINPUT { public int dx; public int dy; public uint mouseData; public uint dwFlags; public uint time; public IntPtr dwExtraInfo; }

    [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint count, INPUT[] inputs, int size);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
}

public sealed class ShellOpener : IShellOpener
{
    public void Open(string target)
    {
        var psi = OperatingSystem.IsWindows()
            ? new ProcessStartInfo { FileName = target, UseShellExecute = true }
            : new ProcessStartInfo { FileName = OperatingSystem.IsMacOS() ? "open" : "xdg-open", ArgumentList = { target }, UseShellExecute = false };
        using var _ = Process.Start(psi);
    }
}

[SupportedOSPlatform("windows")]
public sealed class WindowsMediaKeyService : IMediaKeyService
{
    public void Send(MediaKey key)
    {
        var vk = key switch
        {
            MediaKey.PlayPause => NativeMethods.VK_MEDIA_PLAY_PAUSE,
            MediaKey.Next => NativeMethods.VK_MEDIA_NEXT_TRACK,
            MediaKey.Previous => NativeMethods.VK_MEDIA_PREV_TRACK,
            MediaKey.Stop => NativeMethods.VK_MEDIA_STOP,
            MediaKey.VolumeUp => NativeMethods.VK_VOLUME_UP,
            MediaKey.VolumeDown => NativeMethods.VK_VOLUME_DOWN,
            _ => NativeMethods.VK_VOLUME_MUTE,
        };
        NativeMethods.keybd_event(vk, 0, NativeMethods.KEYEVENTF_EXTENDEDKEY, 0);
        NativeMethods.keybd_event(vk, 0, NativeMethods.KEYEVENTF_EXTENDEDKEY | NativeMethods.KEYEVENTF_KEYUP, 0);
    }
}

[SupportedOSPlatform("windows")]
public sealed class WindowsPowerService : IPowerService
{
    private static string ShutdownExe => Path.Combine(Environment.SystemDirectory, "shutdown.exe");

    public void Execute(PowerOperation operation, int delaySeconds)
    {
        switch (operation)
        {
            case PowerOperation.Shutdown: RunShutdown("/s", "/t", delaySeconds.ToString()); break;
            case PowerOperation.Restart: RunShutdown("/r", "/t", delaySeconds.ToString()); break;
            case PowerOperation.Logoff: RunShutdown("/l"); break;
            case PowerOperation.Lock:
                if (!NativeMethods.LockWorkStation()) throw new InvalidOperationException("LockWorkStation failed");
                break;
            case PowerOperation.Sleep:
                if (!NativeMethods.SetSuspendState(false, false, false)) throw new InvalidOperationException("Sleep failed");
                break;
        }
    }

    public void CancelPending() => RunShutdown("/a");

    private static void RunShutdown(params string[] args)
    {
        var psi = new ProcessStartInfo { FileName = ShutdownExe, UseShellExecute = false, CreateNoWindow = true };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        p.WaitForExit(5000);
    }
}
