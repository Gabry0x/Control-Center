using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32;
using PcControlCenter.Core.Platform;

namespace PcControlCenter.Platform.Windows;

/// <summary>
/// Finds the applications installed for the current user from every place Windows keeps them, because no single
/// source is complete:
///  - Start menu shortcuts (all users + current user), including .url and ClickOnce .appref-ms;
///  - desktop shortcuts (current user + public desktop);
///  - packaged apps (MSIX/UWP/Store: WhatsApp, Spotify Store, Calculator…) through the shell's AppsFolder, launched by
///    their AppUserModelID — these have no shortcut file at all, which is why "WhatsApp is not installed" was reported;
///  - App Paths registry keys (chrome.exe, winword.exe…);
///  - the Uninstall registry keys (programs whose DisplayIcon is their executable).
/// Every source is independent: one failing (access denied, COM unavailable) does not hide the others.
/// </summary>
[SupportedOSPlatform("windows")]
public static class AppDiscovery
{
    public static IReadOnlyList<AppEntry> Scan(Action<string, Exception>? onError = null)
    {
        var list = new List<AppEntry>();
        void Source(string name, Func<IEnumerable<AppEntry>> scan)
        {
            try { list.AddRange(scan()); }
            catch (Exception e) { onError?.Invoke(name, e); }
        }

        Source("startmenu", () => Shortcuts(new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu),
            Environment.GetFolderPath(Environment.SpecialFolder.StartMenu),
        }, "startmenu", depth: 4));
        Source("desktop", () => Shortcuts(new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),
        }, "desktop", depth: 0));
        Source("store", PackagedApps);
        Source("apppaths", AppPaths);
        Source("registry", UninstallEntries);
        return list;
    }

    public static string Id(string name) => new(name.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());

    private static IEnumerable<AppEntry> Shortcuts(IEnumerable<string> roots, string source, int depth)
    {
        foreach (var root in roots.Where(r => !string.IsNullOrEmpty(r) && Directory.Exists(r)))
        {
            IEnumerable<string> files;
            try
            {
                files = Directory.EnumerateFiles(root, "*.*", new EnumerationOptions { RecurseSubdirectories = depth > 0, IgnoreInaccessible = true, MaxRecursionDepth = Math.Max(depth, 1) })
                    .Where(f => f.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".url", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".appref-ms", StringComparison.OrdinalIgnoreCase))
                    .ToList();
            }
            catch (IOException) { continue; }
            foreach (var file in files)
            {
                var name = Path.GetFileNameWithoutExtension(file);
                if (IsNoise(name)) continue;
                yield return new AppEntry(Id(name), name, file, ProcessName: null, Source: source);
            }
        }
    }

    private static bool IsNoise(string name) =>
        name.Contains("uninstall", StringComparison.OrdinalIgnoreCase) || name.Contains("disinstall", StringComparison.OrdinalIgnoreCase)
        || name.Contains("readme", StringComparison.OrdinalIgnoreCase) || name.Contains("leggimi", StringComparison.OrdinalIgnoreCase)
        || name.Contains("help", StringComparison.OrdinalIgnoreCase) && name.Length < 12 || name.EndsWith(" website", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Shell AppsFolder ("shell:AppsFolder"): lists every Start app, packaged ones with their AppUserModelID
    /// ("5319275A.WhatsAppDesktop_cv1g1gvanyjgm!App"). Read through the Shell.Application automation object on a
    /// short-lived STA thread (no extra dependency, no PowerShell process).
    /// </summary>
    private static IEnumerable<AppEntry> PackagedApps()
    {
        var found = new List<AppEntry>();
        Exception? error = null;
        var thread = new Thread(() =>
        {
            object? shell = null;
            try
            {
                var type = Type.GetTypeFromProgID("Shell.Application") ?? throw new InvalidOperationException("Shell.Application not available");
                shell = Activator.CreateInstance(type)!;
                var folder = Invoke(shell, "NameSpace", "shell:::{4234d49b-0245-4df3-b780-3893943456e1}") ?? throw new InvalidOperationException("AppsFolder not available");
                var items = Invoke(folder, "Items")!;
                var count = (int)Get(items, "Count")!;
                for (var i = 0; i < count; i++)
                {
                    var item = Invoke(items, "Item", i);
                    if (item is null) continue;
                    try
                    {
                        var name = Get(item, "Name") as string;
                        var path = Get(item, "Path") as string;
                        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(path) || IsNoise(name)) continue;
                        // Packaged apps: AUMID "Family!AppId". Desktop apps already come from the shortcuts.
                        if (!path.Contains('!') || path.Contains('\\')) continue;
                        found.Add(new AppEntry(Id(name), name, @"shell:AppsFolder\" + path, ProcessName: null, Source: "store"));
                    }
                    finally { Release(item); }
                }
                Release(items); Release(folder);
            }
            catch (Exception e) { error = e; }
            finally { if (shell is not null) Release(shell); }
        }) { IsBackground = true, Name = "AppsFolder scan" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        if (!thread.Join(TimeSpan.FromSeconds(8))) throw new TimeoutException("AppsFolder scan timed out");
        if (error is not null && found.Count == 0) throw error;
        return found;
    }

    private static object? Invoke(object target, string method, params object[] args) =>
        target.GetType().InvokeMember(method, BindingFlags.InvokeMethod, null, target, args);

    private static object? Get(object target, string property) =>
        target.GetType().InvokeMember(property, BindingFlags.GetProperty, null, target, null);

    private static void Release(object o) { if (Marshal.IsComObject(o)) Marshal.ReleaseComObject(o); }

    private static IEnumerable<AppEntry> AppPaths()
    {
        const string key = @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths";
        foreach (var hive in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            using var root = hive.OpenSubKey(key);
            if (root is null) continue;
            foreach (var exe in root.GetSubKeyNames())
            {
                using var sub = root.OpenSubKey(exe);
                var path = (sub?.GetValue(null) as string)?.Trim('"');
                if (string.IsNullOrWhiteSpace(path)) continue;
                path = Environment.ExpandEnvironmentVariables(path);
                if (!File.Exists(path)) continue;
                var name = Path.GetFileNameWithoutExtension(exe);
                string display = name;
                try { display = System.Diagnostics.FileVersionInfo.GetVersionInfo(path).FileDescription is { Length: > 0 and < 60 } d ? d : name; }
                catch (Exception) { }
                yield return new AppEntry(Id(name), display, path, ProcessName: name, Source: "apppaths");
                if (Id(display) != Id(name)) yield return new AppEntry(Id(display), display, path, ProcessName: name, Source: "apppaths");
            }
        }
    }

    private static IEnumerable<AppEntry> UninstallEntries()
    {
        var paths = new[] { @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall" };
        foreach (var hive in new[] { Registry.CurrentUser, Registry.LocalMachine })
        foreach (var p in paths)
        {
            using var root = hive.OpenSubKey(p);
            if (root is null) continue;
            foreach (var id in root.GetSubKeyNames())
            {
                using var sub = root.OpenSubKey(id);
                if (sub is null) continue;
                if (sub.GetValue("SystemComponent") is int sc && sc == 1) continue;
                if (sub.GetValue("ParentKeyName") is not null) continue; // updates
                var name = sub.GetValue("DisplayName") as string;
                var icon = (sub.GetValue("DisplayIcon") as string)?.Split(',')[0].Trim().Trim('"');
                if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(icon) || IsNoise(name)) continue;
                icon = Environment.ExpandEnvironmentVariables(icon);
                if (!icon.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || !File.Exists(icon)) continue;
                var file = Path.GetFileNameWithoutExtension(icon);
                if (file.Contains("unins", StringComparison.OrdinalIgnoreCase) || file.Contains("setup", StringComparison.OrdinalIgnoreCase) || file.Contains("update", StringComparison.OrdinalIgnoreCase)) continue;
                yield return new AppEntry(Id(name), name, icon, ProcessName: file, Source: "registry");
            }
        }
    }
}
