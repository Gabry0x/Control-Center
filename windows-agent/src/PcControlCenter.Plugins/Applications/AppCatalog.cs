namespace PcControlCenter.Plugins.Applications;

/// <summary>
/// Resolves an application alias ("discord", "WhatsApp", "blocco note", "MATLAB R2024a") to a launchable entry.
/// Order of preference: user aliases → installed apps found on the PC (exact name) → well-known launch targets →
/// installed apps by prefix / contained name → close spelling (one or two typos, e.g. a misheard name).
/// </summary>
public sealed class AppCatalog(IApplicationService apps)
{
    /// <summary>Well-known applications with their standard launch targets. Environment variables are expanded at launch.</summary>
    public static readonly IReadOnlyList<AppEntry> WellKnown = new[]
    {
        new AppEntry("steam", "Steam", "steam://open/main", ProcessName: "steam", Source: "builtin"),
        new AppEntry("discord", "Discord", @"%LOCALAPPDATA%\Discord\Update.exe", "--processStart Discord.exe", "Discord", "builtin"),
        new AppEntry("spotify", "Spotify", "spotify:", ProcessName: "Spotify", Source: "builtin"),
        new AppEntry("whatsapp", "WhatsApp", "whatsapp:", ProcessName: "WhatsApp", Source: "builtin"),
        new AppEntry("telegram", "Telegram", "tg://", ProcessName: "Telegram", Source: "builtin"),
        new AppEntry("valorant", "Valorant", @"C:\Riot Games\Riot Client\RiotClientServices.exe", "--launch-product=valorant --launch-patchline=live", "VALORANT-Win64-Shipping", "builtin"),
        new AppEntry("chrome", "Google Chrome", "chrome.exe", ProcessName: "chrome", Source: "builtin"),
        new AppEntry("edge", "Microsoft Edge", "msedge.exe", ProcessName: "msedge", Source: "builtin"),
        new AppEntry("firefox", "Firefox", "firefox.exe", ProcessName: "firefox", Source: "builtin"),
        new AppEntry("explorer", "File Explorer", "explorer.exe", ProcessName: "explorer", Source: "builtin"),
        new AppEntry("notepad", "Notepad", "notepad.exe", ProcessName: "notepad", Source: "builtin"),
        new AppEntry("calculator", "Calculator", "calc.exe", ProcessName: "CalculatorApp", Source: "builtin"),
        new AppEntry("taskmanager", "Task Manager", "taskmgr.exe", ProcessName: "Taskmgr", Source: "builtin"),
        new AppEntry("settings", "Impostazioni", "ms-settings:", ProcessName: "SystemSettings", Source: "builtin"),
        new AppEntry("paint", "Paint", "mspaint.exe", ProcessName: "mspaint", Source: "builtin"),
        new AppEntry("vscode", "Visual Studio Code", "code", ProcessName: "Code", Source: "builtin"),
        new AppEntry("obs", "OBS Studio", @"%ProgramFiles%\obs-studio\bin\64bit\obs64.exe", ProcessName: "obs64", Source: "builtin"),
        new AppEntry("word", "Word", "winword.exe", ProcessName: "WINWORD", Source: "builtin"),
        new AppEntry("excel", "Excel", "excel.exe", ProcessName: "EXCEL", Source: "builtin"),
        new AppEntry("powerpoint", "PowerPoint", "powerpnt.exe", ProcessName: "POWERPNT", Source: "builtin"),
        new AppEntry("terminal", "Windows Terminal", "wt.exe", ProcessName: "WindowsTerminal", Source: "builtin"),
    };

    /// <summary>Italian and spoken names → catalog ids.</summary>
    public static readonly IReadOnlyDictionary<string, string> Aliases = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["blocconote"] = "notepad", ["blocconotes"] = "notepad", ["calcolatrice"] = "calculator", ["esplorafile"] = "explorer",
        ["esplorarisorse"] = "explorer", ["gestionerisorse"] = "explorer", ["gestionefile"] = "explorer", ["cartelle"] = "explorer",
        ["gestioneattivita"] = "taskmanager", ["taskmanager"] = "taskmanager", ["impostazioni"] = "settings", ["impostazionidiwindows"] = "settings",
        ["visualstudiocode"] = "vscode", ["vscode"] = "vscode", ["code"] = "vscode", ["googlechrome"] = "chrome", ["ilbrowser"] = "chrome",
        ["microsoftedge"] = "edge", ["mozillafirefox"] = "firefox", ["whatsappdesktop"] = "whatsapp", ["whatsup"] = "whatsapp", ["watsapp"] = "whatsapp",
        ["uotsap"] = "whatsapp", ["wazzap"] = "whatsapp", ["microsoftword"] = "word", ["microsoftexcel"] = "excel", ["obsstudio"] = "obs",
        ["discordapp"] = "discord", ["spotifymusic"] = "spotify", ["telegramdesktop"] = "telegram",
        ["terminale"] = "terminal", ["windowsterminal"] = "terminal", ["prompt"] = "terminal", ["ilterminale"] = "terminal",
    };

    public IReadOnlyList<AppEntry> All(JsonObject config, bool refresh = false)
    {
        var seen = new HashSet<string>();
        return Custom(config).Concat(WellKnown).Concat(apps.GetInstalledApplications(refresh)).Where(a => seen.Add(a.Id + "|" + a.Source)).ToList();
    }

    private static IEnumerable<AppEntry> Custom(JsonObject config)
    {
        if (config["customApps"] is not JsonObject map) yield break;
        foreach (var (alias, node) in map)
            if (node?.ToString() is { Length: > 0 } target)
                yield return new AppEntry(Normalize(alias), alias, target, Source: "custom");
    }

    public AppEntry? Resolve(string query, JsonObject config, bool refresh = false)
    {
        var key = Normalize(StripArticles(query));
        if (key.Length == 0) return null;
        if (Aliases.TryGetValue(key, out var alias)) key = alias;
        var custom = Custom(config).ToList();
        var installed = apps.GetInstalledApplications(refresh);

        bool Exact(AppEntry a) => a.Id == key || Normalize(a.Name) == key;
        var hit = custom.FirstOrDefault(Exact);
        if (hit is not null) return hit;

        // Installed entries beat the built-in guesses (a real shortcut or Store app is known to exist), except when the
        // built-in has a dedicated launcher (Discord's Update.exe) and its target exists.
        var installedExact = installed.FirstOrDefault(Exact);
        var builtin = WellKnown.FirstOrDefault(Exact);
        if (installedExact is not null && (builtin is null || !IsDedicatedLauncher(builtin))) return installedExact with { ProcessName = installedExact.ProcessName ?? builtin?.ProcessName };
        if (builtin is not null) return builtin;

        // "whatsapp" also matches "WhatsApp Beta"/"WhatsApp Desktop"; "matlab" matches "MATLAB R2024a".
        var prefix = installed.Where(a => Normalize(a.Name).StartsWith(key, StringComparison.Ordinal)).OrderBy(a => a.Name.Length).FirstOrDefault();
        if (prefix is not null) return prefix;
        if (key.Length >= 3)
        {
            var contains = installed.Where(a => Normalize(a.Name).Contains(key, StringComparison.Ordinal)).OrderBy(a => a.Name.Length).FirstOrDefault();
            if (contains is not null) return contains;
        }
        // Spelling: a misheard or misspelled name ("discorde", "spotifi").
        if (key.Length >= 4)
        {
            var max = key.Length >= 8 ? 2 : 1;
            var close = custom.Concat(WellKnown).Concat(installed)
                .Select(a => (a, d: Math.Min(PcControlCenter.Core.Text.TextMatch.Distance(key, a.Id), PcControlCenter.Core.Text.TextMatch.Distance(key, Normalize(a.Name)))))
                .Where(x => x.d <= max).OrderBy(x => x.d).ThenBy(x => x.a.Name.Length).Select(x => x.a).FirstOrDefault();
            if (close is not null) return close;
        }
        return null;
    }

    /// <summary>A built-in entry pointing to an existing executable with special arguments (Discord's Update.exe).</summary>
    private static bool IsDedicatedLauncher(AppEntry a)
    {
        var t = Environment.ExpandEnvironmentVariables(a.Target);
        return Path.IsPathFullyQualified(t) && File.Exists(t) && !string.IsNullOrEmpty(a.Arguments);
    }

    /// <summary>
    /// The name to open a running process again ("Code" → "vscode", "chrome" → "chrome"): a built-in app with that
    /// process, an installed app whose program has that name, else the process name itself.
    /// </summary>
    public string NameForProcess(string processName, JsonObject config)
    {
        var key = Normalize(processName);
        var builtin = WellKnown.FirstOrDefault(a => a.ProcessName is { } p && Normalize(p) == key);
        if (builtin is not null) return builtin.Id;
        var custom = Custom(config).FirstOrDefault(a => Normalize(Path.GetFileNameWithoutExtension(Environment.ExpandEnvironmentVariables(a.Target))) == key);
        if (custom is not null) return custom.Name;
        var installed = apps.GetInstalledApplications().FirstOrDefault(a => (a.ProcessName is { } p && Normalize(p) == key)
            || Normalize(Path.GetFileNameWithoutExtension(a.Target)) == key);
        return installed?.Name ?? processName;
    }

    public IReadOnlyList<AppEntry> Search(string? query, JsonObject config, int limit)
    {
        var all = All(config);
        if (string.IsNullOrWhiteSpace(query)) return all.Take(limit).ToList();
        var key = Normalize(StripArticles(query));
        return all.Where(a => a.Id.Contains(key) || Normalize(a.Name).Contains(key)).Take(limit).ToList();
    }

    private static string StripArticles(string s) =>
        System.Text.RegularExpressions.Regex.Replace(s.Trim(), @"^(?:l'|la |il |lo |le |i |gli |l'app |l'applicazione |il programma |app )", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    public static string Normalize(string s)
    {
        var d = s.ToLowerInvariant().Normalize(System.Text.NormalizationForm.FormD);
        return new string(d.Where(char.IsLetterOrDigit).ToArray());
    }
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
