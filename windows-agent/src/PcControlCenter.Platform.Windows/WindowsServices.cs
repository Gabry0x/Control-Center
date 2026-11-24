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

    public IReadOnlyList<AppEntry> GetInstalledApplications(bool refresh = false)
    {
        if (!refresh && _installed is not null && DateTimeOffset.UtcNow - _scannedAt < TimeSpan.FromMinutes(10)) return _installed;
        var roots = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu),
            Environment.GetFolderPath(Environment.SpecialFolder.StartMenu),
        };
        var list = new List<AppEntry>();
        foreach (var root in roots.Where(Directory.Exists))
        {
            foreach (var lnk in SafeEnumerate(root, "*.lnk"))
            {
                var name = Path.GetFileNameWithoutExtension(lnk);
                if (name.Contains("uninstall", StringComparison.OrdinalIgnoreCase) || name.Contains("readme", StringComparison.OrdinalIgnoreCase)) continue;
                var id = new string(name.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
                list.Add(new AppEntry(id, name, lnk, ProcessName: null, Source: "startmenu"));
            }
        }
        _installed = list.GroupBy(a => a.Id).Select(g => g.First()).OrderBy(a => a.Name).ToList();
        _scannedAt = DateTimeOffset.UtcNow;
        return _installed;
    }

    private static IEnumerable<string> SafeEnumerate(string root, string pattern)
    {
        try { return Directory.EnumerateFiles(root, pattern, new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, MaxRecursionDepth = 4 }).ToList(); }
        catch (IOException) { return Array.Empty<string>(); }
    }

    public void Launch(AppEntry app)
    {
        var target = Environment.ExpandEnvironmentVariables(app.Target);
        var isUri = target.Contains(':') && !Path.IsPathFullyQualified(target);
        if (!isUri && Path.IsPathFullyQualified(target) && !File.Exists(target)) throw new FileNotFoundException($"{app.Name} is not installed at {target}");
        // Arguments only come from the trusted catalog, never from the request.
        using var _ = Process.Start(new ProcessStartInfo { FileName = target, Arguments = app.Arguments ?? "", UseShellExecute = true });
    }

    public int Close(string processName, bool force)
    {
        var name = Path.GetFileNameWithoutExtension(processName);
        var count = 0;
        foreach (var p in Process.GetProcessesByName(name))
        {
            using (p)
            {
                try
                {
                    if (force || !p.CloseMainWindow() || !p.WaitForExit(3000)) p.Kill(entireProcessTree: true);
                    count++;
                }
                catch (InvalidOperationException) { /* already exited */ }
                catch (System.ComponentModel.Win32Exception) { /* access denied (elevated process) */ }
            }
        }
        return count;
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

public sealed class GitRunner : IGitRunner
{
    public async Task<CommandOutput> RunAsync(string repositoryPath, IReadOnlyList<string> arguments, CancellationToken ct)
    {
        var psi = new ProcessStartInfo
        {
            FileName = "git", UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
        };
        psi.ArgumentList.Add("-C");
        psi.ArgumentList.Add(repositoryPath);
        foreach (var a in arguments) psi.ArgumentList.Add(a);
        psi.Environment["GIT_TERMINAL_PROMPT"] = "0"; // never block waiting for credentials
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("git is not installed");
        var stdout = p.StandardOutput.ReadToEndAsync(ct);
        var stderr = p.StandardError.ReadToEndAsync(ct);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromMinutes(2));
        try { await p.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException) { try { p.Kill(true); } catch (InvalidOperationException) { } throw; }
        return new CommandOutput(p.ExitCode, await stdout, await stderr);
    }
}
