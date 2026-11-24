using System.Text.Json.Nodes;

namespace PcControlCenter.Core.Actions;

/// <summary>Generic "send a command to an installed module": resolves module + command to one of its action types.</summary>
public sealed class ModuleCommandHandler : IActionHandler
{
    public const string TypeName = "module.command";

    public ActionTypeDescriptor Descriptor { get; } = new()
    {
        Type = TypeName,
        Title = "Send command to module",
        Description = "Invokes a command exposed by an installed module, e.g. module='com.pcc.spotify', command='next'.",
        Category = "plugin",
        PluginId = CorePlugin.Id,
        AiToolName = "send_module_command",
        Parameters = new[]
        {
            new ParameterSpec { Name = "module", Kind = ParameterKind.String, Required = true, Description = "Plugin id" },
            new ParameterSpec { Name = "command", Kind = ParameterKind.String, Required = true, Description = "Action type or its last segment" },
            new ParameterSpec { Name = "arguments", Kind = ParameterKind.Object, Default = new JsonObject() },
        },
    };

    private static ActionDefinition? Resolve(ActionDefinition action, IActionDispatcher dispatcher)
    {
        var module = action.Parameters["module"]?.ToString() ?? "";
        var command = action.Parameters["command"]?.ToString() ?? "";
        var args = action.Parameters["arguments"] as JsonObject ?? new JsonObject();
        foreach (var candidate in new[] { command, module.Split('.').Last() + "." + command })
        {
            var d = dispatcher.FindDescriptor(candidate);
            if (d is not null && d.PluginId == module && d.Type != TypeName)
                return new ActionDefinition { Type = d.Type, Name = action.Name, Parameters = (JsonObject)args.DeepClone() };
        }
        return null;
    }

    public RiskLevel EvaluateRisk(ActionDefinition action, IActionDispatcher dispatcher) =>
        Resolve(action, dispatcher) is { } target ? dispatcher.EvaluateRisk(target) : RiskLevel.Safe;

    public async Task<ActionResult> ExecuteAsync(ActionExecutionContext ctx, CancellationToken ct)
    {
        var target = Resolve(ctx.Action, ctx.Dispatcher);
        if (target is null) return ActionResult.Invalid(new[] { $"Module '{ctx.GetString("module")}' has no command '{ctx.GetString("command")}'" });
        return await ctx.Dispatcher.DispatchNestedAsync(target, ctx, ct);
    }
}
