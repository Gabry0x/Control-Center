using System.Text.Json;
using System.Text.Json.Nodes;
using PcControlCenter.Core.Actions;
using PcControlCenter.Core.Security;
using PcControlCenter.Core.Text;

namespace PcControlCenter.Core.Macros;

/// <summary>
/// <c>macro.run</c> on the PC: runs one of the macros copied from the app (<see cref="PcMacroStore"/>) as an
/// <c>action.sequence</c> through the engine, so every step is validated, permission-checked and audited, and the
/// macro needs confirmation when one of its steps does. The app keeps its own <c>macro.run</c> (it wins there); this
/// one serves Aurora, the command center and workspaces on the PC.
/// </summary>
public sealed class MacroRunHandler(PcMacroStore store) : IActionHandler
{
    public const string TypeName = "macro.run";

    /// <summary>Why macros cannot run now, or null. The server uses it: macros are for the main PC, so only while it is on.</summary>
    public Func<CancellationToken, Task<string?>>? Unavailable { get; init; }

    public ActionTypeDescriptor Descriptor { get; } = new()
    {
        Type = TypeName,
        Title = "Run macro",
        Description = "Runs one of the user's saved macros by name (e.g. 'Gaming Setup'). Use list_macros to see them.",
        Category = "macro",
        PluginId = CorePlugin.Id,
        RequiredPermissions = new[] { Permissions.MacroRun },
        AiToolName = "run_macro",
        Parameters = new[] { new ParameterSpec { Name = "macro", Kind = ParameterKind.String, Required = true, MaxLength = 80, Description = "Macro name or id" } },
    };

    private static ActionDefinition Sequence(PcMacro m) => new()
    {
        Type = SequenceActionHandler.TypeName,
        Name = m.Name,
        Parameters = new JsonObject { ["steps"] = JsonSerializer.SerializeToNode(m.Steps, JsonOptions.Default) },
    };

    public RiskLevel EvaluateRisk(ActionDefinition action, IActionDispatcher dispatcher) =>
        store.Find(action.Parameters["macro"]?.ToString() ?? "") is { } m ? dispatcher.EvaluateRisk(Sequence(m)) : RiskLevel.Safe;

    public string? DescribeConfirmation(ActionDefinition action) =>
        store.Find(action.Parameters["macro"]?.ToString() ?? "") is { } m ? $"Eseguire la macro \"{m.Name}\" ({m.Steps.Count} passi)?" : null;

    public async Task<ActionResult> ExecuteAsync(ActionExecutionContext ctx, CancellationToken ct)
    {
        if (Unavailable is not null && await Unavailable(ct) is { } why) return ActionResult.Fail(why);
        var query = ctx.RequireString("macro");
        var macro = store.Find(query);
        if (macro is null)
        {
            var names = store.All.Select(m => m.Name).ToList();
            return ActionResult.Fail(names.Count == 0
                ? "No macros on this PC yet: open the app once so it can send them"
                : $"No single macro matches '{query}'. Macros: {string.Join(", ", names.Take(20))}");
        }
        // Steps that only the app can run (dashboard editing, AI prompts) cannot run here: say so before starting.
        var appOnly = macro.Steps.Select(s => s.Type).Where(t => ctx.Dispatcher.FindDescriptor(t) is null).Distinct().ToList();
        if (appOnly.Count > 0)
            return ActionResult.Fail($"Macro '{macro.Name}' uses steps that only the app can run ({string.Join(", ", appOnly)}): start it from the app");
        return await RunAsync(ctx, macro, ct);
    }

    private static async Task<ActionResult> RunAsync(ActionExecutionContext ctx, PcMacro macro, CancellationToken ct)
    {
        var r = await ctx.Dispatcher.DispatchNestedAsync(Sequence(macro), ctx, ct).ConfigureAwait(false);
        return r with { Message = $"{macro.Name}: {r.Message}" };
    }
}

/// <summary><c>macro.list</c>: names and step counts of the macros on the PC (read-only, for the AI and the command center).</summary>
public sealed class MacroListHandler(PcMacroStore store) : IActionHandler
{
    public ActionTypeDescriptor Descriptor { get; } = new()
    {
        Type = "macro.list",
        Title = "List macros",
        Description = "Lists the user's saved macros (name and number of steps).",
        Category = "macro",
        PluginId = CorePlugin.Id,
        ReadOnly = true,
        RequiredPermissions = new[] { Permissions.MacroRun },
        AiToolName = "list_macros",
    };

    public Task<ActionResult> ExecuteAsync(ActionExecutionContext ctx, CancellationToken ct)
    {
        var list = store.All;
        return Task.FromResult(ActionResult.Ok($"{list.Count} macro(s)", new JsonArray(list.Select(m => (JsonNode)new JsonObject
        {
            ["id"] = m.Id, ["name"] = m.Name, ["steps"] = m.Steps.Count,
        }).ToArray())));
    }
}
