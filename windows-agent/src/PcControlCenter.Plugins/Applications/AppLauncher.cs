using System.ComponentModel;

namespace PcControlCenter.Plugins.Applications;

public enum LaunchState { NotFound, Focused, Launched, Unverified, Failed }

public sealed record LaunchOutcome(LaunchState State, AppEntry? Entry, WindowInfo? Window, string Query, string? Error = null, IReadOnlyList<string>? Checked = null)
{
    public string Name => Entry?.Name ?? Query;

    public ActionResult ToResult()
    {
        var data = new JsonObject
        {
            ["id"] = Entry?.Id, ["name"] = Name, ["source"] = Entry?.Source, ["window"] = Window?.Title, ["process"] = Window?.ProcessName ?? Entry?.ProcessName,
            ["state"] = State switch { LaunchState.Focused => "focused", LaunchState.Launched => "launched", LaunchState.Unverified => "unverified", _ => State.ToString().ToLowerInvariant() },
            ["verified"] = State is LaunchState.Focused or LaunchState.Launched,
        };
        return State switch
        {
            LaunchState.Focused => ActionResult.Ok($"{Name} was already open: brought to the front", data),
            LaunchState.Launched => ActionResult.Ok($"{Name} started (window verified)", data),
            LaunchState.Unverified => ActionResult.Ok($"{Name} started, but its window has not appeared yet", data),
            LaunchState.NotFound => ActionResult.Fail($"Application '{Query}' was not found (checked: {string.Join(", ", Checked ?? Array.Empty<string>())}). Add it as a custom alias in the Applications module settings."),
            _ => ActionResult.Fail($"{Name} could not be started: {Error}"),
        };
    }
}

/// <summary>
/// Opens an application the way a person would: if it is already running its window is brought to the front;
/// otherwise it is resolved (refreshing the installed-apps list once before giving up), started, and the agent waits
/// for its window to appear before reporting success. Never reports "not installed" after a single failed lookup.
/// </summary>
public sealed class AppLauncher(IApplicationService apps, IWindowService windows, AppCatalog catalog, LaunchTracker tracker)
{
    public TimeSpan VerifyTimeout { get; init; } = TimeSpan.FromSeconds(10);
    public TimeSpan PollInterval { get; init; } = TimeSpan.FromMilliseconds(300);

    private static readonly HashSet<string> Browsers = new(StringComparer.OrdinalIgnoreCase) { "chrome", "msedge", "firefox", "opera", "brave", "vivaldi" };

    public async Task<LaunchOutcome> OpenAsync(string query, JsonObject config, CancellationToken ct)
    {
        var entry = catalog.Resolve(query, config) ?? catalog.Resolve(query, config, refresh: true);

        var window = FindWindow(entry, query);
        if (window is not null)
        {
            windows.Apply(window.Handle, window.Minimized ? WindowCommand.Restore : WindowCommand.Focus);
            return new LaunchOutcome(LaunchState.Focused, entry, window, query);
        }
        if (entry is null)
            return new LaunchOutcome(LaunchState.NotFound, null, null, query, Checked: new[] { "open windows", "user aliases", "Start menu", "desktop", "Microsoft Store apps", "App Paths", "installed programs" });

        try { apps.Launch(entry); }
        catch (Exception e) when (e is Win32Exception or FileNotFoundException or InvalidOperationException or PlatformNotSupportedException)
        {
            // The built-in guess failed (e.g. "whatsapp:" without the app): try a real installed entry before giving up.
            var installed = catalog.Resolve(query, config, refresh: true);
            if (installed is not null && installed.Target != entry.Target)
            {
                try { apps.Launch(installed); entry = installed; }
                catch (Exception e2) when (e2 is Win32Exception or FileNotFoundException or InvalidOperationException) { return Fail(e2); }
            }
            else if (e is Win32Exception or FileNotFoundException) return new LaunchOutcome(LaunchState.NotFound, null, null, query, e.Message, new[] { "Start menu", "desktop", "Microsoft Store apps", "App Paths", "installed programs", entry.Target });
            else return Fail(e);
        }
        tracker.Record(entry);
        return await WaitForWindowAsync(entry, query, ct);

        LaunchOutcome Fail(Exception e) => new(LaunchState.Failed, entry, null, query, e.Message);
    }

    /// <summary>
    /// Apps that can open a folder or file given at launch, with the fixed argument template and what they accept.
    /// The path is the only part that comes from the request: it must be absolute, exist, contain no quote, and is
    /// always passed as one quoted argument, so it can never add options or commands.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, (string Template, bool Folders, bool Files)> PathArguments =
        new Dictionary<string, (string, bool, bool)>(StringComparer.Ordinal)
        {
            ["vscode"] = ("\"{0}\"", true, true),
            ["explorer"] = ("\"{0}\"", true, false),
            ["notepad"] = ("\"{0}\"", false, true),
            ["terminal"] = ("-d \"{0}\"", true, false),
        };

    /// <summary>"Apri VS Code nella cartella X": starts the app on a folder or file (a new window, even if the app is open).</summary>
    public async Task<LaunchOutcome> OpenWithPathAsync(string query, string path, JsonObject config, CancellationToken ct)
    {
        var entry = catalog.Resolve(query, config) ?? catalog.Resolve(query, config, refresh: true);
        if (entry is null) return new LaunchOutcome(LaunchState.NotFound, null, null, query, Checked: new[] { "user aliases", "Start menu", "installed programs" });
        if (!PathArguments.TryGetValue(entry.Id, out var spec))
            return new LaunchOutcome(LaunchState.Failed, entry, null, query, "it cannot be opened on a specific folder or file (supported: Visual Studio Code, File Explorer, Notepad, Windows Terminal)");
        if (path.Contains('"')) return new LaunchOutcome(LaunchState.Failed, entry, null, query, "the path contains a quote");
        var isFolder = Directory.Exists(path);
        if (!isFolder && !File.Exists(path)) return new LaunchOutcome(LaunchState.Failed, entry, null, query, "the folder or file does not exist");
        if (isFolder && !spec.Folders) return new LaunchOutcome(LaunchState.Failed, entry, null, query, "it opens files, not folders");
        if (!isFolder && !spec.Files) return new LaunchOutcome(LaunchState.Failed, entry, null, query, "it opens folders, not files");
        if (!isFolder && Files.FilesPlugin.BlockedExtensions.Contains(Path.GetExtension(path)))
            return new LaunchOutcome(LaunchState.Failed, entry, null, query, "executable files cannot be opened this way");

        var withPath = entry with { Arguments = string.Join(" ", new[] { entry.Arguments, string.Format(System.Globalization.CultureInfo.InvariantCulture, spec.Template, path) }.Where(a => !string.IsNullOrWhiteSpace(a))) };
        try { apps.Launch(withPath); }
        catch (Exception e) when (e is Win32Exception or FileNotFoundException or InvalidOperationException or PlatformNotSupportedException)
        {
            return new LaunchOutcome(LaunchState.Failed, entry, null, query, e.Message);
        }
        tracker.Record(entry);
        return await WaitForWindowAsync(entry, query, ct);
    }

    private async Task<LaunchOutcome> WaitForWindowAsync(AppEntry entry, string query, CancellationToken ct)
    {
        if (!windows.IsSupported) return new LaunchOutcome(LaunchState.Launched, entry, null, query);
        var deadline = DateTimeOffset.UtcNow + VerifyTimeout;
        while (DateTimeOffset.UtcNow < deadline)
        {
            await Task.Delay(PollInterval, ct);
            var w = FindWindow(entry, query);
            if (w is null) continue;
            windows.Apply(w.Handle, WindowCommand.Focus);
            return new LaunchOutcome(LaunchState.Launched, entry, w, query);
        }
        return new LaunchOutcome(LaunchState.Unverified, entry, null, query);
    }

    /// <summary>
    /// The open window of the app: by process name first, then by window title. A browser tab titled "WhatsApp Web"
    /// does not count as the WhatsApp app unless a browser was asked for.
    /// </summary>
    public WindowInfo? FindWindow(AppEntry? entry, string query)
    {
        if (!windows.IsSupported) return null;
        IReadOnlyList<WindowInfo> list;
        try { list = windows.List(); } catch (Exception) { return null; }
        var key = AppCatalog.Normalize(query);
        var names = new[] { entry?.ProcessName, entry?.Name, query }.Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => AppCatalog.Normalize(n!)).Where(n => n.Length >= 3).Distinct().ToList();
        if (names.Count == 0) return null;
        var askedBrowser = Browsers.Contains(key) || key is "googlechrome" or "edge" or "microsoftedge";

        return list.FirstOrDefault(w => names.Contains(AppCatalog.Normalize(w.ProcessName)))
            ?? list.FirstOrDefault(w => names.Any(n => AppCatalog.Normalize(w.ProcessName).StartsWith(n, StringComparison.Ordinal) && n.Length >= 4))
            ?? list.FirstOrDefault(w => (askedBrowser || !Browsers.Contains(w.ProcessName))
                                        && names.Any(n => n.Length >= 4 && AppCatalog.Normalize(w.Title).Contains(n, StringComparison.Ordinal)));
    }
}
