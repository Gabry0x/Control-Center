namespace PcControlCenter.Plugins.WindowManagement;

/// <summary>Application windows: list them, bring one to the front, minimize, maximize, restore or close it.</summary>
public sealed class WindowsPlugin(IWindowService windows) : BuiltinPlugin
{
    protected override string Id => "com.pcc.windows";
    protected override string Name => "Windows";
    protected override string Description => "List and manage application windows (focus, minimize, maximize, restore, close).";
    protected override string Icon => "web_asset";
    protected override string[] RequestedPermissions => new[] { P.WindowControl, P.ProcessRead };

    public static readonly string[] Commands = { "focus", "minimize", "maximize", "restore", "close" };

    /// <summary>
    /// Window that best matches <paramref name="target"/>: exact process name, then process name prefix, then title
    /// substring. Windows are front-most first, so the most recently used one wins.
    /// </summary>
    public static WindowInfo? Find(IReadOnlyList<WindowInfo> list, string target)
    {
        var t = target.Trim();
        var exe = t.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? t[..^4] : t;
        return list.FirstOrDefault(w => w.ProcessName.Equals(exe, StringComparison.OrdinalIgnoreCase))
            ?? list.FirstOrDefault(w => w.ProcessName.StartsWith(exe, StringComparison.OrdinalIgnoreCase) && exe.Length >= 3)
            ?? list.FirstOrDefault(w => w.Title.Contains(t, StringComparison.OrdinalIgnoreCase) && t.Length >= 3);
    }

    protected override IEnumerable<IActionHandler> Build()
    {
        yield return DelegateActionHandler.Sync(new ActionTypeDescriptor
        {
            Type = "window.list", Title = "Open windows", Category = "windows", ReadOnly = true,
            Description = "Lists the open application windows (process name and title), front-most first.",
            RequiredPermissions = new[] { P.ProcessRead }, AiToolName = "list_windows",
        }, _ =>
        {
            if (!windows.IsSupported) return ActionResult.Fail("Window management requires Windows");
            var list = windows.List();
            return ActionResult.Ok($"{list.Count} window(s)", new JsonArray(list.Take(40).Select(w => (JsonNode)new JsonObject
            {
                ["app"] = w.ProcessName, ["title"] = w.Title, ["minimized"] = w.Minimized, ["maximized"] = w.Maximized,
            }).ToArray()));
        });

        yield return new WindowCommandHandler(windows);
    }

    /// <summary>"close" is Sensitive (unsaved work may be lost); the other commands are Safe.</summary>
    private sealed class WindowCommandHandler(IWindowService windows) : IActionHandler
    {
        public ActionTypeDescriptor Descriptor { get; } = new()
        {
            Type = "window.manage", Title = "Manage window", Category = "windows",
            Description = "Brings an application window to the front, minimizes, maximizes, restores or closes it. " +
                          "'application' is the app/process name (e.g. chrome, discord, spotify) or part of the window title.",
            RequiredPermissions = new[] { P.WindowControl }, AiToolName = "manage_window",
            Parameters = new[]
            {
                Builtin.Str("application", "App/process name or part of the window title", maxLength: 120),
                new ParameterSpec { Name = "command", Kind = ParameterKind.Enum, Required = true, EnumValues = Commands },
            },
        };

        public RiskLevel EvaluateRisk(ActionDefinition action, IActionDispatcher dispatcher) =>
            action.Parameters["command"]?.ToString() == "close" ? RiskLevel.Sensitive : RiskLevel.Safe;

        public Task<ActionResult> ExecuteAsync(ActionExecutionContext ctx, CancellationToken ct)
        {
            if (!windows.IsSupported) return Task.FromResult(ActionResult.Fail("Window management requires Windows"));
            var target = ctx.RequireString("application");
            var command = Enum.Parse<WindowCommand>(ctx.RequireString("command"), ignoreCase: true);
            var w = Find(windows.List(), target);
            if (w is null) return Task.FromResult(ActionResult.Fail($"No open window matches '{target}'"));
            var ok = windows.Apply(w.Handle, command);
            var label = string.IsNullOrWhiteSpace(w.Title) ? w.ProcessName : w.Title;
            if (!ok) return Task.FromResult(ActionResult.Fail($"Windows refused to {command.ToString().ToLowerInvariant()} '{label}'"));
            var done = ActionResult.Ok($"{command}: {label}");
            // Back to how it was: minimized, maximized or normal. A closed window cannot come back.
            WindowCommand? back = command == WindowCommand.Close ? null
                : w.Minimized ? (command == WindowCommand.Minimize ? null : WindowCommand.Minimize)
                : command == WindowCommand.Minimize ? (w.Maximized ? WindowCommand.Maximize : WindowCommand.Restore)
                : w.Maximized == (command == WindowCommand.Maximize) || command == WindowCommand.Focus ? null
                : w.Maximized ? WindowCommand.Maximize : WindowCommand.Restore;
            if (back is { } previous) done = done.WithUndo(() => windows.Apply(w.Handle, previous)
                ? ActionResult.Ok($"{w.ProcessName}: finestra com'era") : ActionResult.Fail($"La finestra di {w.ProcessName} non c'è più"));
            return Task.FromResult(done);
        }
    }
}
