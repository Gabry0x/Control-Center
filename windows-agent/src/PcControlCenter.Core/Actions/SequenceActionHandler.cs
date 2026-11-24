using System.Text.Json;
using System.Text.Json.Nodes;
using PcControlCenter.Core.Security;

namespace PcControlCenter.Core.Actions;

/// <summary>Core composite action: runs a list of actions in order (or in parallel) through the engine.</summary>
public sealed class SequenceActionHandler : IActionHandler
{
    public const string TypeName = "action.sequence";
    public const int MaxSteps = 50;

    public ActionTypeDescriptor Descriptor { get; } = new()
    {
        Type = TypeName,
        Title = "Sequence of actions",
        Description = "Runs several actions one after another, e.g. 'Gaming Setup' = launch Discord, Steam and Spotify.",
        Category = "macro",
        PluginId = CorePlugin.Id,
        RequiredPermissions = new[] { Permissions.MacroRun },
        AiToolName = "execute_macro",
        Parameters = new[]
        {
            new ParameterSpec { Name = "steps", Kind = ParameterKind.ActionList, Required = true, Description = "Actions to run" },
            new ParameterSpec { Name = "delayMs", Kind = ParameterKind.Integer, Min = 0, Max = 30000, Default = 0, Description = "Pause between steps" },
            new ParameterSpec { Name = "stopOnError", Kind = ParameterKind.Boolean, Default = true },
            new ParameterSpec { Name = "parallel", Kind = ParameterKind.Boolean, Default = false, Description = "Run all steps at the same time" },
        },
    };

    public static IReadOnlyList<ActionDefinition> ReadSteps(ActionDefinition action) =>
        action.Parameters["steps"] is JsonArray arr
            ? arr.OfType<JsonObject>().Select(o => o.Deserialize<ActionDefinition>(JsonOptions.Default)!).ToList()
            : Array.Empty<ActionDefinition>();

    public IEnumerable<string> Validate(ActionDefinition action)
    {
        var steps = ReadSteps(action);
        if (steps.Count > MaxSteps) yield return $"A sequence may contain at most {MaxSteps} steps";
        foreach (var s in steps.Where(s => string.IsNullOrWhiteSpace(s.Type))) yield return "Every step needs a type";
    }

    public RiskLevel EvaluateRisk(ActionDefinition action, IActionDispatcher dispatcher)
    {
        var max = Descriptor.Risk;
        foreach (var step in ReadSteps(action))
        {
            var r = dispatcher.EvaluateRisk(step);
            if (r > max) max = r;
        }
        return max;
    }

    public async Task<ActionResult> ExecuteAsync(ActionExecutionContext ctx, CancellationToken ct)
    {
        var steps = ReadSteps(ctx.Action);
        var delay = ctx.GetInt("delayMs") ?? 0;
        var stopOnError = ctx.GetBool("stopOnError", true);
        var results = new List<ActionResult>();

        if (ctx.GetBool("parallel"))
        {
            results.AddRange(await Task.WhenAll(steps.Select(s => ctx.Dispatcher.DispatchNestedAsync(s, ctx, ct))));
        }
        else
        {
            for (var i = 0; i < steps.Count; i++)
            {
                if (i > 0 && delay > 0) await Task.Delay(delay, ct);
                var r = await ctx.Dispatcher.DispatchNestedAsync(steps[i], ctx, ct);
                results.Add(r);
                if (!r.IsSuccess && stopOnError) break;
            }
        }

        var ok = results.Count(r => r.IsSuccess);
        var allOk = ok == steps.Count;
        return new ActionResult
        {
            Status = allOk ? ActionStatus.Succeeded : ActionStatus.Failed,
            Message = allOk ? $"{ok} step(s) completed" : $"{ok}/{steps.Count} step(s) completed",
            Steps = results,
        };
    }
}

public static class CorePlugin
{
    public const string Id = "com.pcc.core";
}

public static class JsonOptions
{
    public static readonly JsonSerializerOptions Default = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = false,
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };
    public static readonly JsonSerializerOptions Indented = new(Default) { WriteIndented = true };
}
