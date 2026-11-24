namespace PcControlCenter.Plugins.Applications;

/// <summary>Resolves an application alias ("discord", "Steam", "MATLAB R2024a") to a launchable entry.</summary>
public sealed class AppCatalog(IApplicationService apps)
{
    /// <summary>Well-known applications with their standard launch targets. Environment variables are expanded at launch.</summary>
    public static readonly IReadOnlyList<AppEntry> WellKnown = new[]
    {
        new AppEntry("steam", "Steam", "steam://open/main", ProcessName: "steam", Source: "builtin"),
        new AppEntry("discord", "Discord", @"%LOCALAPPDATA%\Discord\Update.exe", "--processStart Discord.exe", "Discord", "builtin"),
        new AppEntry("spotify", "Spotify", "spotify:", ProcessName: "Spotify", Source: "builtin"),
        new AppEntry("valorant", "Valorant", @"C:\Riot Games\Riot Client\RiotClientServices.exe", "--launch-product=valorant --launch-patchline=live", "VALORANT-Win64-Shipping", "builtin"),
        new AppEntry("chrome", "Google Chrome", "chrome.exe", ProcessName: "chrome", Source: "builtin"),
        new AppEntry("edge", "Microsoft Edge", "msedge.exe", ProcessName: "msedge", Source: "builtin"),
        new AppEntry("firefox", "Firefox", "firefox.exe", ProcessName: "firefox", Source: "builtin"),
        new AppEntry("explorer", "File Explorer", "explorer.exe", ProcessName: "explorer", Source: "builtin"),
        new AppEntry("notepad", "Notepad", "notepad.exe", ProcessName: "notepad", Source: "builtin"),
        new AppEntry("calculator", "Calculator", "calc.exe", ProcessName: "CalculatorApp", Source: "builtin"),
        new AppEntry("taskmanager", "Task Manager", "taskmgr.exe", ProcessName: "Taskmgr", Source: "builtin"),
        new AppEntry("vscode", "Visual Studio Code", "code", ProcessName: "Code", Source: "builtin"),
        new AppEntry("obs", "OBS Studio", @"%ProgramFiles%\obs-studio\bin\64bit\obs64.exe", ProcessName: "obs64", Source: "builtin"),
    };

    public IReadOnlyList<AppEntry> All(JsonObject config)
    {
        var custom = new List<AppEntry>();
        if (config["customApps"] is JsonObject map)
            foreach (var (alias, node) in map)
                if (node?.ToString() is { Length: > 0 } target)
                    custom.Add(new AppEntry(Normalize(alias), alias, target, Source: "custom"));
        var seen = new HashSet<string>();
        return custom.Concat(WellKnown).Concat(apps.GetInstalledApplications())
            .Where(a => seen.Add(a.Id)).ToList();
    }

    public AppEntry? Resolve(string query, JsonObject config)
    {
        var all = All(config);
        var key = Normalize(query);
        return all.FirstOrDefault(a => a.Id == key)
            ?? all.FirstOrDefault(a => Normalize(a.Name) == key)
            ?? all.FirstOrDefault(a => Normalize(a.Name).StartsWith(key, StringComparison.Ordinal))
            ?? all.FirstOrDefault(a => key.Length >= 3 && Normalize(a.Name).Contains(key, StringComparison.Ordinal));
    }

    public IReadOnlyList<AppEntry> Search(string? query, JsonObject config, int limit)
    {
        var all = All(config);
        if (string.IsNullOrWhiteSpace(query)) return all.Take(limit).ToList();
        var key = Normalize(query);
        return all.Where(a => a.Id.Contains(key) || Normalize(a.Name).Contains(key)).Take(limit).ToList();
    }

    public static string Normalize(string s) => new(s.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
}

/// <summary>Remembers processes started through the agent so "close everything I opened" is possible.</summary>
public sealed class LaunchTracker
{
    private readonly object _lock = new();
    private readonly List<(string ProcessName, DateTimeOffset At)> _launched = new();

    public void Record(AppEntry app)
    {
        if (app.ProcessName is null) return;
        lock (_lock) _launched.Add((app.ProcessName, DateTimeOffset.UtcNow));
    }

    public IReadOnlyList<string> Launched() { lock (_lock) return _launched.Select(l => l.ProcessName).Distinct().ToList(); }
    public void Clear() { lock (_lock) _launched.Clear(); }
}
