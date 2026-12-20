using System.Text.Json;
using PcControlCenter.Core.Text;
using PcControlCenter.Core.Workspaces;
using PcControlCenter.Plugins.Applications;

namespace PcControlCenter.Plugins.Workspaces;

/// <summary>
/// "Ambienti" (Smart Workspace Manager): saved sets of apps arranged on the monitors for one activity. Activating one
/// closes the chosen app groups, opens each app (with its folder or file) through <c>application.launch</c>, waits for
/// the windows and puts them on their monitor and spot, then runs the extra actions. Every step goes through the
/// engine (permissions, audit, confirmation). Also lists the monitors and moves one window ("VS Code a sinistra").
/// </summary>
public sealed class WorkspacesPlugin(AmbienteStore store, IDisplayService displays, IWindowService windows, IApplicationService apps) : BuiltinPlugin
{
    public const string PluginId = "com.pcc.workspaces";
    /// <summary>How long activation waits for the windows of the apps it opened.</summary>
    public TimeSpan PlaceTimeout { get; set; } = TimeSpan.FromSeconds(15);
    public TimeSpan PollInterval { get; set; } = TimeSpan.FromMilliseconds(400);
    public AmbienteStore Store => store;
    /// <summary>The Applications module's settings (custom app names), set by the host once modules are loaded.</summary>
    public Func<JsonObject> AppsConfig { get; set; } = () => new JsonObject();
    private readonly AppCatalog _catalog = new(apps);

    protected override string Id => PluginId;
    protected override string Name => "Ambienti";
    protected override string Description => "Work environments: apps, folders and window positions on each monitor, activated with one command.";
    protected override string Icon => "dashboard_customize";
    // Activation opens/closes apps, moves windows and runs the extra actions (volume, lights, macros) on the user's behalf.
    protected override string[] RequestedPermissions => new[]
    {
        P.WorkspaceManage, P.AppLaunch, P.AppClose, P.WindowControl, P.ProcessRead, P.MacroRun, P.AudioControl, P.MediaControl, P.SmartHomeControl,
    };

    public static readonly string[] Positions =
    {
        "sinistra", "destra", "sopra", "sotto", "in alto a sinistra", "in alto a destra", "in basso a sinistra", "in basso a destra", "schermo intero",
    };

    protected override IEnumerable<IActionHandler> Build()
    {
        yield return DelegateActionHandler.Sync(new ActionTypeDescriptor
        {
            Type = "display.monitors", Title = "Monitors", Category = "workspaces", ReadOnly = true,
            Description = "Lists the PC's monitors: number, resolution, scale, which one is primary.",
            RequiredPermissions = new[] { P.WindowControl }, AiToolName = "list_monitors",
        }, _ =>
        {
            if (!displays.IsSupported) return ActionResult.Fail("Monitors can be read only on Windows");
            var list = displays.Monitors();
            return ActionResult.Ok($"{list.Count} monitor", new JsonArray(list.Select((m, i) => (JsonNode)new JsonObject
            {
                ["number"] = i + 1, ["primary"] = m.Primary, ["width"] = m.Bounds.Width, ["height"] = m.Bounds.Height, ["scale"] = m.ScalePercent,
            }).ToArray()));
        });

        yield return DelegateActionHandler.Sync(new ActionTypeDescriptor
        {
            Type = "workspace.list", Title = "Ambienti", Category = "workspaces", ReadOnly = true,
            Description = "Lists the saved work environments (ambienti) with their apps.",
            RequiredPermissions = new[] { P.WorkspaceManage }, AiToolName = "list_workspaces",
        }, _ => ActionResult.Ok($"{store.All.Count} ambienti", new JsonArray(store.All.Select(a => (JsonNode)new JsonObject
        {
            ["id"] = a.Id, ["name"] = a.Name, ["apps"] = new JsonArray(a.Apps.Select(x => (JsonNode)JsonValue.Create(x.Application)!).ToArray()),
            ["closes"] = new JsonArray(a.CloseGroups.Select(g => (JsonNode)JsonValue.Create(g)!).ToArray()), ["actions"] = a.Actions.Count,
        }).ToArray())));

        yield return new ActivateHandler(this);

        yield return new DelegateActionHandler(new ActionTypeDescriptor
        {
            Type = "workspace.capture", Title = "Save the open windows as an ambiente", Category = "workspaces",
            Description = "Saves the apps open now and where their windows are (monitor and position) as an ambiente with the given name, " +
                          "replacing one with the same name. Window titles are not saved.",
            RequiredPermissions = new[] { P.WorkspaceManage, P.ProcessRead }, AiToolName = "save_workspace",
            Parameters = new[] { Builtin.Str("name", "Name of the ambiente, e.g. Lavoro", maxLength: AmbienteStore.MaxNameLength) },
        }, (ctx, _) => Task.FromResult(Capture(ctx.RequireString("name"), AppsConfig())));

        yield return new DeleteHandler(store);

        yield return new DelegateActionHandler(new ActionTypeDescriptor
        {
            Type = "window.place", Title = "Place a window", Category = "workspaces",
            Description = "Moves an open app's window to a half or quarter of a monitor, or full screen (e.g. VS Code on the left of monitor 2).",
            RequiredPermissions = new[] { P.WindowControl }, AiToolName = "place_window",
            Parameters = new[]
            {
                Builtin.Str("application", "App/process name, e.g. code, chrome, discord", maxLength: 120),
                new ParameterSpec { Name = "position", Kind = ParameterKind.Enum, Required = true, EnumValues = Positions },
                new ParameterSpec { Name = "monitor", Kind = ParameterKind.Integer, Min = 1, Max = 8, Description = "Monitor number (1 = primary); default: the one it is on" },
            },
        }, (ctx, _) => Task.FromResult(PlaceOne(ctx.RequireString("application"), ctx.RequireString("position"), ctx.GetInt("monitor"))));
    }

    // ---- Activate ----------------------------------------------------------------------------------------------

    private static ActionDefinition Launch(AmbienteApp app) => new()
    {
        Type = "application.launch", Name = app.Application,
        Parameters = app.Path is { Length: > 0 } p ? new JsonObject { ["application"] = app.Application, ["path"] = p } : new JsonObject { ["application"] = app.Application },
    };

    private static ActionDefinition CloseGroup(string g) => new() { Type = "application.close_group", Parameters = new JsonObject { ["group"] = g } };

    private static ActionDefinition Extra(Ambiente a) => new()
    {
        Type = SequenceActionHandler.TypeName, Name = a.Name,
        Parameters = new JsonObject { ["steps"] = JsonSerializer.SerializeToNode(a.Actions, JsonOptions.Default), ["stopOnError"] = false },
    };

    /// <summary>Everything activation will run, as one sequence (for risk and confirmation).</summary>
    private static ActionDefinition AsSequence(Ambiente a) => new()
    {
        Type = SequenceActionHandler.TypeName,
        Parameters = new JsonObject
        {
            ["steps"] = JsonSerializer.SerializeToNode(a.CloseGroups.Select(CloseGroup).Concat(a.Apps.Select(Launch)).Concat(a.Actions).ToList(), JsonOptions.Default),
        },
    };

    private sealed class ActivateHandler(WorkspacesPlugin plugin) : IActionHandler
    {
        public ActionTypeDescriptor Descriptor { get; } = new()
        {
            Type = "workspace.activate", Title = "Activate ambiente", Category = "workspaces",
            Description = "Activates a saved work environment (ambiente): closes its app groups, opens its apps and folders, puts the windows on their " +
                          "monitors and runs its extra actions. Use list_workspaces for the names.",
            RequiredPermissions = new[] { P.WorkspaceManage }, AiToolName = "activate_workspace",
            Parameters = new[] { Builtin.Str("workspace", "Name or id of the ambiente", maxLength: 80) },
        };

        public RiskLevel EvaluateRisk(ActionDefinition action, IActionDispatcher dispatcher) =>
            plugin.Store.Find(action.Parameters["workspace"]?.ToString() ?? "") is { } a ? dispatcher.EvaluateRisk(AsSequence(a)) : RiskLevel.Safe;

        public string? DescribeConfirmation(ActionDefinition action)
        {
            if (plugin.Store.Find(action.Parameters["workspace"]?.ToString() ?? "") is not { } a) return null;
            var parts = new List<string>();
            if (a.CloseGroups.Count > 0) parts.Add("chiude le app di " + string.Join(", ", a.CloseGroups));
            if (a.Apps.Count > 0) parts.Add("apre " + string.Join(", ", a.Apps.Select(x => x.Application)));
            if (a.Actions.Count > 0) parts.Add($"{a.Actions.Count} azioni in più");
            return $"Attivare l'ambiente \"{a.Name}\"? ({string.Join("; ", parts)})";
        }

        public Task<ActionResult> ExecuteAsync(ActionExecutionContext ctx, CancellationToken ct)
        {
            var query = ctx.RequireString("workspace");
            var a = plugin.Store.Find(query);
            if (a is null)
            {
                var names = plugin.Store.All.Select(x => x.Name).ToList();
                return Task.FromResult(ActionResult.Fail(names.Count == 0 ? "No ambienti saved yet" : $"No single ambiente matches '{query}'. Ambienti: {string.Join(", ", names)}"));
            }
            return plugin.ActivateAsync(a, ctx, ct);
        }
    }

    private sealed record Step(string Title, bool Ok, string Message);

    private async Task<ActionResult> ActivateAsync(Ambiente a, ActionExecutionContext ctx, CancellationToken ct)
    {
        var steps = new List<Step>();
        foreach (var g in a.CloseGroups)
        {
            var r = await ctx.Dispatcher.DispatchNestedAsync(CloseGroup(g), ctx, ct).ConfigureAwait(false);
            steps.Add(new Step($"Chiudi {g}", r.IsSuccess, r.Message));
        }
        var opened = new List<(AmbienteApp App, string? Process)>();
        foreach (var app in a.Apps)
        {
            var r = await ctx.Dispatcher.DispatchNestedAsync(Launch(app), ctx, ct).ConfigureAwait(false);
            steps.Add(new Step($"Apri {app.Application}", r.IsSuccess, r.Message));
            if (r.IsSuccess) opened.Add((app, r.Data?["process"]?.ToString()));
        }
        var toPlace = opened.Where(o => o.App.Window is not null).ToList();
        if (toPlace.Count > 0)
        {
            if (!displays.IsSupported || !windows.IsSupported) steps.Add(new Step("Finestre", false, "Positions can be applied only on Windows"));
            else steps.AddRange(await PlaceAllAsync(toPlace, ct).ConfigureAwait(false));
        }
        if (a.Actions.Count > 0)
        {
            var r = await ctx.Dispatcher.DispatchNestedAsync(Extra(a), ctx, ct).ConfigureAwait(false);
            steps.Add(new Step("Azioni", r.IsSuccess, r.Message));
        }

        var ok = steps.Count(s => s.Ok);
        var data = new JsonObject
        {
            ["ambiente"] = a.Name,
            ["steps"] = new JsonArray(steps.Select(s => (JsonNode)new JsonObject { ["title"] = s.Title, ["ok"] = s.Ok, ["message"] = s.Message }).ToArray()),
        };
        var problems = steps.Where(s => !s.Ok).Select(s => $"{s.Title}: {s.Message}").ToList();
        if (ok == 0 && steps.Count > 0) return new ActionResult { Status = ActionStatus.Failed, Message = $"Ambiente {a.Name}: nothing worked ({string.Join("; ", problems)})", Data = data };
        return ActionResult.Ok(problems.Count == 0 ? $"Ambiente {a.Name} ready ({ok} steps)" : $"Ambiente {a.Name}: {ok} of {steps.Count} steps done ({string.Join("; ", problems)})", data);
    }

    /// <summary>Waits for each opened app's window and moves it. Windows of the same app are used once each, newest first.</summary>
    private async Task<List<Step>> PlaceAllAsync(List<(AmbienteApp App, string? Process)> items, CancellationToken ct)
    {
        var pending = items.ToList();
        var result = new List<Step>();
        var used = new HashSet<long>();
        var deadline = DateTimeOffset.UtcNow + PlaceTimeout;
        var monitors = displays.Monitors();
        while (true)
        {
            var open = windows.List();
            foreach (var item in pending.ToList())
            {
                var w = open.FirstOrDefault(x => !used.Contains(x.Handle) && Matches(x, item.App.Application, item.Process));
                if (w is null) continue;
                used.Add(w.Handle);
                pending.Remove(item);
                var spot = item.App.Window!;
                var monitor = WindowLayout.Resolve(spot.Monitor, monitors);
                var placed = monitor is not null && displays.Place(w.Handle, WindowLayout.ToFrame(spot, monitor), spot.State);
                result.Add(new Step($"Posiziona {item.App.Application}", placed, placed ? "placed" : "Windows did not let the window move (is it running as administrator?)"));
            }
            if (pending.Count == 0 || DateTimeOffset.UtcNow >= deadline) break;
            await Task.Delay(PollInterval, ct).ConfigureAwait(false);
        }
        result.AddRange(pending.Select(p => new Step($"Posiziona {p.App.Application}", false, "its window did not appear in time")));
        return result;
    }

    private static bool Matches(WindowInfo w, string application, string? process)
    {
        var name = AppCatalog.Normalize(w.ProcessName);
        if (process is { Length: > 0 } && name == AppCatalog.Normalize(process)) return true;
        var app = AppCatalog.Normalize(application);
        return app.Length >= 3 && (name == app || name.Contains(app, StringComparison.Ordinal));
    }

    // ---- Capture -----------------------------------------------------------------------------------------------

    private static readonly HashSet<string> NotApps = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer", "ApplicationFrameHost", "SystemSettings", "TextInputHost", "ShellExperienceHost", "SearchHost", "StartMenuExperienceHost",
        "LockApp", "PcControlCenter.Agent", "PcControlCenter",
    };

    private ActionResult Capture(string name, JsonObject appsConfig)
    {
        if (!windows.IsSupported || !displays.IsSupported) return ActionResult.Fail("Windows can be saved only on Windows");
        var monitors = displays.Monitors();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var list = new List<AmbienteApp>();
        // Back to front: the window on top is opened last, so it ends on top again.
        foreach (var w in windows.List().Reverse())
        {
            if (NotApps.Contains(w.ProcessName) || ApplicationsPlugin.IsProtected(w.ProcessName) || !seen.Add(w.ProcessName)) continue;
            var frame = displays.WindowBounds(w.Handle);
            var monitor = frame is null ? null : WindowLayout.MonitorOf(frame, monitors);
            var state = w.Minimized ? WindowShowState.Minimized : w.Maximized ? WindowShowState.Maximized : WindowShowState.Normal;
            list.Add(new AmbienteApp
            {
                Application = _catalog.NameForProcess(w.ProcessName, appsConfig),
                Window = frame is null || monitor is null ? null : WindowLayout.ToSpot(frame, monitor, state),
            });
            if (list.Count >= AmbienteStore.MaxApps) break;
        }
        if (list.Count == 0) return ActionResult.Fail("No app windows are open to save");
        var existing = store.Find(name) is { } e && TextMatch.Norm(e.Name) == TextMatch.Norm(name) ? e : null;
        try
        {
            var saved = store.Save((existing ?? new Ambiente { Name = name }) with { Apps = list });
            return ActionResult.Ok($"Ambiente {saved.Name} saved with {list.Count} apps ({string.Join(", ", list.Select(x => x.Application))})",
                new JsonObject { ["id"] = saved.Id, ["name"] = saved.Name, ["apps"] = list.Count });
        }
        catch (ArgumentException ex) { return ActionResult.Fail(ex.Message); }
    }

    // ---- Delete ------------------------------------------------------------------------------------------------

    private sealed class DeleteHandler(AmbienteStore store) : IActionHandler
    {
        public ActionTypeDescriptor Descriptor { get; } = new()
        {
            Type = "workspace.delete", Title = "Delete ambiente", Category = "workspaces", Risk = RiskLevel.Sensitive,
            Description = "Deletes a saved ambiente (the apps are not touched).",
            RequiredPermissions = new[] { P.WorkspaceManage }, AiToolName = "delete_workspace",
            Parameters = new[] { Builtin.Str("workspace", "Name or id of the ambiente", maxLength: 80) },
        };

        public string? DescribeConfirmation(ActionDefinition action) =>
            store.Find(action.Parameters["workspace"]?.ToString() ?? "") is { } a ? $"Eliminare l'ambiente \"{a.Name}\"?" : null;

        public Task<ActionResult> ExecuteAsync(ActionExecutionContext ctx, CancellationToken ct)
        {
            var a = store.Find(ctx.RequireString("workspace"));
            if (a is null) return Task.FromResult(ActionResult.Fail("No single ambiente matches that name"));
            store.Delete(a.Id);
            return Task.FromResult(ActionResult.Ok($"Ambiente {a.Name} deleted"));
        }
    }

    // ---- One window ----------------------------------------------------------------------------------------------

    private ActionResult PlaceOne(string application, string position, int? monitorNumber)
    {
        if (!displays.IsSupported || !windows.IsSupported) return ActionResult.Fail("Windows can be moved only on Windows");
        var w = windows.List().FirstOrDefault(x => Matches(x, application, null))
            ?? windows.List().FirstOrDefault(x => x.Title.Contains(application, StringComparison.OrdinalIgnoreCase));
        if (w is null) return ActionResult.Fail($"No open window of '{application}'");
        var monitors = displays.Monitors();
        MonitorInfo? monitor;
        if (monitorNumber is { } n)
        {
            if (n > monitors.Count) return ActionResult.Fail($"This PC has {monitors.Count} monitor(s)");
            monitor = monitors[n - 1];
        }
        else monitor = displays.WindowBounds(w.Handle) is { } f ? WindowLayout.MonitorOf(f, monitors) : monitors.FirstOrDefault();
        if (monitor is null) return ActionResult.Fail("No monitor found");
        var spot = WindowLayout.Named(position, monitor);
        if (spot is null) return ActionResult.Fail($"Unknown position '{position}'");
        return displays.Place(w.Handle, WindowLayout.ToFrame(spot, monitor), spot.State)
            ? ActionResult.Ok($"{w.ProcessName}: {position}" + (monitors.Count > 1 ? $" on monitor {monitors.ToList().IndexOf(monitor) + 1}" : ""))
            : ActionResult.Fail("Windows did not let the window move (is it running as administrator?)");
    }
}
