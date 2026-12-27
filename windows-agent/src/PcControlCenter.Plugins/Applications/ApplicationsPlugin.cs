namespace PcControlCenter.Plugins.Applications;

public sealed class ApplicationsPlugin(IApplicationService apps, LaunchTracker tracker, IAppIconService? icons = null, IWindowService? windows = null) : BuiltinPlugin
{
    public const string PluginId = "com.pcc.applications";
    private readonly AppCatalog _catalog = new(apps);
    private AppLauncher Launcher => _launcher ??= new AppLauncher(apps, windows ?? new UnsupportedWindows(), _catalog, tracker);
    private AppLauncher? _launcher;

    protected override string Id => PluginId;
    protected override string Name => "Applications";
    protected override string Description => "Launch and close Windows applications, list installed apps and running processes.";
    protected override string Icon => "apps";
    protected override string[] RequestedPermissions => new[] { P.AppLaunch, P.AppClose, P.ProcessRead };
    protected override ParameterSpec[] Configuration => new[]
    {
        new ParameterSpec { Name = "customApps", Kind = ParameterKind.Object, Default = new JsonObject(), Description = "Alias → executable path or URI, e.g. {\"matlab\": \"C:\\\\Program Files\\\\MATLAB\\\\R2024a\\\\bin\\\\matlab.exe\"}" },
        new ParameterSpec { Name = "appGroups", Kind = ParameterKind.Object, Default = new JsonObject(),
            Description = "Group → apps, e.g. {\"gaming\": [\"steam\", \"discord\"]}. Replaces the built-in group of the same name." },
    };

    protected override IEnumerable<IActionHandler> Build()
    {
        yield return new DelegateActionHandler(new ActionTypeDescriptor
        {
            Type = "application.launch", Title = "Launch application", Category = "applications",
            Description = "Opens an application by name (e.g. WhatsApp, Discord, Chrome, Spotify, Steam, KiCad, blocco note). If it is already open " +
                          "its window is brought to the front instead. Finds Start-menu, desktop, Microsoft Store and registry apps, and checks that the window appeared.",
            RequiredPermissions = new[] { P.AppLaunch }, AiToolName = "launch_application",
            Parameters = new[]
            {
                Builtin.Str("application", "Application name or alias", maxLength: 120),
                new ParameterSpec { Name = "path", Kind = ParameterKind.Path, MaxLength = 400,
                    Description = "Optional folder or file to open in the app (only VS Code, File Explorer, Notepad, Windows Terminal)" },
            },
        }, async (ctx, ct) =>
        {
            var app = ctx.RequireString("application");
            if (ctx.GetString("path") is not { Length: > 0 } path)
            {
                var outcome = await Launcher.OpenAsync(app, ctx.PluginConfiguration, ct);
                // Only an app this request started is closed again, never one that was already open.
                var process = outcome.Window?.ProcessName ?? outcome.Entry?.ProcessName;
                if (outcome.State is not (LaunchState.Launched or LaunchState.Unverified) || process is null || IsProtected(process)) return outcome.ToResult();
                return outcome.ToResult().WithUndo(() => apps.Close(process, force: false) > 0
                    ? ActionResult.Ok($"Chiuso {outcome.Name}") : ActionResult.Fail($"{outcome.Name} non risulta aperto"));
            }
            return (await Launcher.OpenWithPathAsync(app, Files.FilesPlugin.Resolve(path), ctx.PluginConfiguration, ct)).ToResult();
        });

        yield return DelegateActionHandler.Sync(new ActionTypeDescriptor
        {
            Type = "application.groups", Title = "Application groups", Category = "applications", ReadOnly = true,
            Description = "Lists the application groups (e.g. gaming) and which of their apps are running now.",
            RequiredPermissions = new[] { P.ProcessRead }, AiToolName = "list_application_groups",
        }, ctx =>
        {
            var running = RunningNames();
            var groups = Groups(ctx.PluginConfiguration);
            return ActionResult.Ok($"{groups.Count} group(s)", new JsonArray(groups.Select(g => (JsonNode)new JsonObject
            {
                ["group"] = g.Key,
                ["apps"] = new JsonArray(g.Value.Select(a => (JsonNode)a).ToArray()),
                ["running"] = new JsonArray(RunningMembers(g.Value, ctx.PluginConfiguration, running).Select(a => (JsonNode)a).ToArray()),
            }).ToArray()));
        });

        yield return new CloseGroupHandler(this);

        yield return DelegateActionHandler.Sync(new ActionTypeDescriptor
        {
            Type = "application.status", Title = "Is the application open", Category = "applications", ReadOnly = true,
            Description = "Tells whether an application is open (has a window) and whether it is installed.",
            RequiredPermissions = new[] { P.ProcessRead }, AiToolName = "get_application_status",
            Parameters = new[] { Builtin.Str("application", "Application name", maxLength: 120) },
        }, ctx =>
        {
            var query = ctx.RequireString("application");
            var entry = _catalog.Resolve(query, ctx.PluginConfiguration);
            var window = Launcher.FindWindow(entry, query);
            return ActionResult.Ok(window is not null ? $"{entry?.Name ?? query} is open" : entry is not null ? $"{entry.Name} is installed but not open" : $"'{query}' is not open and was not found among installed apps",
                new JsonObject { ["open"] = window is not null, ["installed"] = entry is not null, ["name"] = entry?.Name ?? query, ["window"] = window?.Title });
        });

        yield return DelegateActionHandler.Sync(new ActionTypeDescriptor
        {
            Type = "application.close", Title = "Close application", Category = "applications", Risk = RiskLevel.Sensitive,
            Description = "Closes all windows/processes of an application. Unsaved work may be lost.",
            RequiredPermissions = new[] { P.AppClose }, AiToolName = "close_application",
            Parameters = new[]
            {
                Builtin.Str("application", "Application name, alias or process name", maxLength: 120),
                new ParameterSpec { Name = "force", Kind = ParameterKind.Boolean, Default = false, Description = "Kill instead of asking the app to close" },
            },
        }, ctx =>
        {
            var query = ctx.RequireString("application");
            var processName = _catalog.Resolve(query, ctx.PluginConfiguration)?.ProcessName ?? query;
            if (IsProtected(processName)) return ActionResult.Denied($"'{processName}' is a protected system process");
            var closed = apps.Close(processName, ctx.GetBool("force"));
            if (closed < 0) return ActionResult.Fail($"{processName} è ancora aperto, forse chiede di salvare: non lo forzo");
            var done = ActionResult.Ok($"Closed {closed} process(es) of {processName}");
            if (_catalog.Resolve(query, ctx.PluginConfiguration) is { } entry) done = done.WithUndo(() => Reopen(entry));
            return closed > 0 ? done : ActionResult.Fail($"No running process named '{processName}'");
        });

        yield return DelegateActionHandler.Sync(new ActionTypeDescriptor
        {
            Type = "application.restart", Title = "Restart application", Category = "applications", Risk = RiskLevel.Sensitive,
            Description = "Closes an application and starts it again.",
            RequiredPermissions = new[] { P.AppClose, P.AppLaunch }, AiToolName = "restart_application",
            Parameters = new[] { Builtin.Str("application", "Application name or alias", maxLength: 120) },
        }, ctx =>
        {
            var query = ctx.RequireString("application");
            var app = _catalog.Resolve(query, ctx.PluginConfiguration);
            if (app is null) return ActionResult.Fail($"Application '{query}' was not found");
            var processName = app.ProcessName ?? query;
            if (IsProtected(processName)) return ActionResult.Denied($"'{processName}' is a protected system process");
            if (apps.Close(processName, force: false) < 0) return ActionResult.Fail($"{app.Name} è ancora aperto, forse chiede di salvare: non lo riavvio");
            apps.Launch(app);
            tracker.Record(app);
            return ActionResult.Ok($"{app.Name} restarted");
        });

        yield return DelegateActionHandler.Sync(new ActionTypeDescriptor
        {
            Type = "application.close_launched", Title = "Close apps opened from the app", Category = "applications", Risk = RiskLevel.Sensitive,
            Description = "Closes every application that was started through PC Control Center during this agent session.",
            RequiredPermissions = new[] { P.AppClose }, AiToolName = "close_launched_applications",
        }, ctx =>
        {
            var names = tracker.Launched();
            var total = names.Where(n => !IsProtected(n)).Sum(n => Math.Max(0, apps.Close(n, force: false)));
            tracker.Clear();
            return ActionResult.Ok($"Closed {total} process(es)", new JsonArray(names.Select(n => (JsonNode)n!).ToArray()));
        });

        yield return DelegateActionHandler.Sync(new ActionTypeDescriptor
        {
            Type = "application.list", Title = "List installed applications", Category = "applications", ReadOnly = true,
            Description = "Lists launchable applications (built-in catalog, custom aliases and Start-menu apps), optionally filtered by name. Use it to check if an app such as MATLAB or KiCad is installed.",
            RequiredPermissions = new[] { P.ProcessRead }, AiToolName = "list_applications",
            Parameters = new[]
            {
                Builtin.Str("query", "Optional name filter", required: false, maxLength: 80),
                new ParameterSpec { Name = "limit", Kind = ParameterKind.Integer, Min = 1, Max = 500, Default = 50 },
            },
        }, ctx =>
        {
            var list = _catalog.Search(ctx.GetString("query"), ctx.PluginConfiguration, ctx.GetInt("limit") ?? 50);
            var arr = new JsonArray(list.Select(a => (JsonNode)new JsonObject { ["id"] = a.Id, ["name"] = a.Name, ["source"] = a.Source }).ToArray());
            return ActionResult.Ok($"{list.Count} application(s)", arr);
        });

        yield return DelegateActionHandler.Sync(new ActionTypeDescriptor
        {
            Type = "process.list", Title = "Running processes", Category = "applications", ReadOnly = true,
            Description = "Lists running processes sorted by memory or CPU usage.",
            RequiredPermissions = new[] { P.ProcessRead }, AiToolName = "get_running_processes",
            Parameters = new[]
            {
                new ParameterSpec { Name = "sortBy", Kind = ParameterKind.Enum, EnumValues = new[] { "memory", "cpu" }, Default = "memory" },
                new ParameterSpec { Name = "limit", Kind = ParameterKind.Integer, Min = 1, Max = 100, Default = 10 },
            },
        }, ctx =>
        {
            var procs = apps.GetProcesses();
            var sorted = ctx.GetString("sortBy") == "cpu" ? procs.OrderByDescending(p => p.CpuPercent) : procs.OrderByDescending(p => p.WorkingSetBytes);
            var top = sorted.Take(ctx.GetInt("limit") ?? 10).Select(p => (JsonNode)new JsonObject
            {
                ["pid"] = p.Pid, ["name"] = p.Name, ["memoryMB"] = Math.Round(p.WorkingSetBytes / 1048576.0, 1),
                ["cpuPercent"] = Math.Round(p.CpuPercent, 1), ["window"] = p.WindowTitle,
            }).ToArray();
            return ActionResult.Ok($"{procs.Count} processes running", new JsonArray(top));
        });

        yield return DelegateActionHandler.Sync(new ActionTypeDescriptor
        {
            Type = "application.icon", Title = "Application icon", Category = "applications", ReadOnly = true,
            Description = "PNG icon of an application (a running process or an installed app), to show it in the phone app.",
            RequiredPermissions = new[] { P.ProcessRead },
            Parameters = new[]
            {
                Builtin.Str("application", "Application or process name", maxLength: 120),
                new ParameterSpec { Name = "size", Kind = ParameterKind.Integer, Min = 16, Max = 256, Default = 96 },
            },
        }, ctx =>
        {
            if (icons is not { IsSupported: true }) return ActionResult.Fail("Application icons need the Windows desktop agent");
            var name = ctx.RequireString("application");
            var png = IconCandidates(name, ctx.PluginConfiguration).Select(p => icons.GetPng(p, ctx.GetInt("size") ?? 96)).FirstOrDefault(b => b is not null);
            // Only the image is returned, never the file path.
            return png is null ? ActionResult.Fail($"No icon found for '{name}'") : ActionResult.Ok(name, new JsonObject { ["png"] = Convert.ToBase64String(png) });
        });
    }

    /// <summary>
    /// Files whose icon represents <paramref name="name"/>, best first: the executable of a running process with that
    /// name, then the catalog/alias target, then matching Start-menu shortcuts.
    /// </summary>
    internal IEnumerable<string> IconCandidates(string name, JsonObject config)
    {
        var processName = Path.GetFileNameWithoutExtension(name.Trim());
        var entry = _catalog.Resolve(name, config);
        foreach (var p in new[] { processName, entry?.ProcessName }.Where(n => !string.IsNullOrEmpty(n)).Distinct(StringComparer.OrdinalIgnoreCase))
            if (RunningExecutable(p!) is { } exe) yield return exe;
        foreach (var e in new[] { entry }.Concat(_catalog.Search(name, config, 5)))
        {
            if (e is null) continue;
            var target = Environment.ExpandEnvironmentVariables(e.Target);
            if (Path.IsPathRooted(target) && File.Exists(target)) yield return target;
            // Store apps: the icon service asks the shell for the Start-menu icon of the AppsFolder entry.
            else if (target.StartsWith(@"shell:AppsFolder\", StringComparison.OrdinalIgnoreCase)) yield return target;
        }
    }

    private static string? RunningExecutable(string processName)
    {
        System.Diagnostics.Process[] procs;
        try { procs = System.Diagnostics.Process.GetProcessesByName(processName); } catch (InvalidOperationException) { return null; }
        try
        {
            foreach (var p in procs)
            {
                try { if (p.MainModule?.FileName is { Length: > 0 } f) return f; }
                catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or NotSupportedException) { } // elevated or exited
            }
            return null;
        }
        finally { foreach (var p in procs) p.Dispose(); }
    }

    /// <summary>Built-in groups; the user's "appGroups" setting replaces a group of the same name or adds new ones.</summary>
    public static readonly IReadOnlyDictionary<string, string[]> DefaultGroups = new Dictionary<string, string[]>(StringComparer.Ordinal)
    {
        ["gaming"] = new[] { "steam", "EpicGamesLauncher", "RiotClientServices", "valorant", "Battle.net", "EADesktop", "upc", "GalaxyClient", "XboxPcApp" },
        ["browser"] = new[] { "chrome", "edge", "firefox", "opera", "brave" },
        ["chat"] = new[] { "discord", "whatsapp", "telegram" },
        ["office"] = new[] { "word", "excel", "powerpoint" },
    };

    public static IReadOnlyDictionary<string, IReadOnlyList<string>> Groups(JsonObject config)
    {
        var result = DefaultGroups.ToDictionary(kv => kv.Key, kv => (IReadOnlyList<string>)kv.Value, StringComparer.Ordinal);
        if (config["appGroups"] is JsonObject custom)
            foreach (var (name, node) in custom)
                if (node is JsonArray arr)
                    result[AppCatalog.Normalize(name)] = arr.Select(n => n?.ToString() ?? "").Where(a => a.Length > 0).ToList();
        return result;
    }

    /// <summary>The group the user means: exact name, or the only group whose name the words contain ("giochi" → gaming).</summary>
    public static string? FindGroup(string query, JsonObject config)
    {
        var q = AppCatalog.Normalize(query);
        var groups = Groups(config);
        if (groups.ContainsKey(q)) return q;
        if (GroupSynonyms.TryGetValue(q, out var syn) && groups.ContainsKey(syn)) return syn;
        var partial = groups.Keys.Where(k => q.Contains(k, StringComparison.Ordinal)).ToList();
        return partial.Count == 1 ? partial[0] : null;
    }

    private static readonly Dictionary<string, string> GroupSynonyms = new(StringComparer.Ordinal)
    {
        ["giochi"] = "gaming", ["gioco"] = "gaming", ["videogiochi"] = "gaming", ["game"] = "gaming", ["games"] = "gaming", ["launcher"] = "gaming",
        ["browsers"] = "browser", ["navigazione"] = "browser", ["messaggi"] = "chat", ["messaggistica"] = "chat", ["ufficio"] = "office",
    };

    private static HashSet<string> RunningNames(IApplicationService apps) =>
        apps.GetProcesses().Select(p => AppCatalog.Normalize(p.Name)).ToHashSet(StringComparer.Ordinal);

    private HashSet<string> RunningNames() => RunningNames(apps);
    private int CloseProcess(string processName) => apps.Close(processName, force: false);

    /// <summary>Process names of the group's apps that are running now (protected processes never included).</summary>
    private List<string> RunningMembers(IEnumerable<string> members, JsonObject config, HashSet<string> running) =>
        members.Select(m => _catalog.Resolve(m, config)?.ProcessName ?? m)
            .Where(p => !IsProtected(p) && running.Contains(AppCatalog.Normalize(p)))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>"Chiudi tutto quello che riguarda il gaming": closes the running apps of a group, after confirmation listing them.</summary>
    private sealed class CloseGroupHandler(ApplicationsPlugin plugin) : IActionHandler
    {
        public ActionTypeDescriptor Descriptor { get; } = new()
        {
            Type = "application.close_group", Title = "Close a group of applications", Category = "applications", Risk = RiskLevel.Sensitive,
            Description = "Closes every running app of a group (gaming, browser, chat, office or one the user defined). Unsaved work may be lost.",
            RequiredPermissions = new[] { P.AppClose, P.ProcessRead }, AiToolName = "close_application_group",
            Parameters = new[] { Builtin.Str("group", "Group name, e.g. gaming", maxLength: 60) },
        };

        public string? DescribeConfirmation(ActionDefinition action)
        {
            var group = action.Parameters["group"]?.ToString() ?? "";
            return $"Chiudere le app del gruppo \"{group}\" aperte ora? Il lavoro non salvato può andare perso.";
        }

        public Task<ActionResult> ExecuteAsync(ActionExecutionContext ctx, CancellationToken ct)
        {
            var query = ctx.RequireString("group");
            var name = FindGroup(query, ctx.PluginConfiguration);
            var groups = Groups(ctx.PluginConfiguration);
            if (name is null) return Task.FromResult(ActionResult.Fail($"No application group named '{query}'. Groups: {string.Join(", ", groups.Keys)}"));
            var running = plugin.RunningMembers(groups[name], ctx.PluginConfiguration, plugin.RunningNames());
            if (running.Count == 0) return Task.FromResult(ActionResult.Ok($"No app of the '{name}' group is open", new JsonArray()));
            var closed = new JsonArray();
            foreach (var p in running)
                if (plugin.CloseProcess(p) > 0) closed.Add(p);
            return Task.FromResult(ActionResult.Ok($"Closed {closed.Count} app(s) of the '{name}' group: {string.Join(", ", closed.Select(c => c!.ToString()))}", closed));
        }
    }

    private ActionResult Reopen(AppEntry app)
    {
        apps.Launch(app);
        tracker.Record(app);
        return ActionResult.Ok($"Riaperto {app.Name} (il lavoro non salvato non torna)");
    }

    private static readonly HashSet<string> Protected = new(StringComparer.OrdinalIgnoreCase)
    {
        "csrss", "wininit", "winlogon", "lsass", "services", "smss", "svchost", "system", "idle", "dwm", "fontdrvhost", "registry", "PcControlCenter.Agent",
    };

    public static bool IsProtected(string processName) => Protected.Contains(Path.GetFileNameWithoutExtension(processName));
}
