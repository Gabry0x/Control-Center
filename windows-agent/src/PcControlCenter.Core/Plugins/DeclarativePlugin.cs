using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PcControlCenter.Core.Actions;

namespace PcControlCenter.Core.Plugins;

public sealed record DeclarativeActionSpec
{
    public required string Type { get; init; }
    public required string Title { get; init; }
    public string Description { get; init; } = "";
    public RiskLevel Risk { get; init; } = RiskLevel.Safe;
    public string? AiToolName { get; init; }
    public IReadOnlyList<ParameterSpec> Parameters { get; init; } = Array.Empty<ParameterSpec>();
    public IReadOnlyList<ActionDefinition> Steps { get; init; } = Array.Empty<ActionDefinition>();
}

public sealed record DeclarativePluginPackage
{
    public const string FormatId = "pcc-plugin/1";
    public string Format { get; init; } = FormatId;
    public required PluginManifest Manifest { get; init; }
    public IReadOnlyList<DeclarativeActionSpec> Actions { get; init; } = Array.Empty<DeclarativeActionSpec>();

    public static DeclarativePluginPackage Parse(string json)
    {
        DeclarativePluginPackage? pkg;
        try { pkg = JsonSerializer.Deserialize<DeclarativePluginPackage>(json, JsonOptions.Default); }
        catch (JsonException ex) { throw new FormatException("Invalid plugin package: " + ex.Message, ex); }
        if (pkg is null) throw new FormatException("Empty plugin package");
        var errors = pkg.Validate().ToList();
        if (errors.Count > 0) throw new FormatException(string.Join("; ", errors));
        return pkg;
    }

    public IEnumerable<string> Validate()
    {
        if (Format != FormatId) yield return $"Unsupported package format '{Format}'";
        foreach (var e in Manifest.Validate()) yield return e;
        var prefix = Manifest.Id.Split('.').Last().Replace('-', '_') + ".";
        foreach (var a in Actions)
        {
            if (!a.Type.StartsWith(prefix, StringComparison.Ordinal)) yield return $"Action type '{a.Type}' must start with '{prefix}'";
            if (!Manifest.Capabilities.Contains(a.Type)) yield return $"Action type '{a.Type}' is not declared in capabilities";
            if (a.Steps.Count == 0) yield return $"Action '{a.Type}' has no steps";
            if (a.Steps.Count > SequenceActionHandler.MaxSteps) yield return $"Action '{a.Type}' has too many steps";
        }
    }
}

/// <summary>Plugin made only of templates over existing action types — no code is loaded.</summary>
public sealed class DeclarativePlugin(DeclarativePluginPackage package) : IPlugin
{
    public PluginManifest Manifest => package.Manifest;
    public bool IsBuiltIn => false;
    public DeclarativePluginPackage Package => package;

    public IEnumerable<IActionHandler> CreateHandlers() => package.Actions.Select(a => new DeclarativeActionHandler(Manifest, a));
}

public sealed partial class DeclarativeActionHandler : IActionHandler
{
    private readonly DeclarativeActionSpec _spec;

    public DeclarativeActionHandler(PluginManifest manifest, DeclarativeActionSpec spec)
    {
        _spec = spec;
        Descriptor = new ActionTypeDescriptor
        {
            Type = spec.Type,
            Title = spec.Title,
            Description = spec.Description,
            Category = "plugin",
            PluginId = manifest.Id,
            Risk = spec.Risk,
            AiToolName = spec.AiToolName,
            Parameters = spec.Parameters,
            RequiredPermissions = new[] { Security.Permissions.PluginInvoke },
        };
    }

    public ActionTypeDescriptor Descriptor { get; }

    public RiskLevel EvaluateRisk(ActionDefinition action, IActionDispatcher dispatcher)
    {
        var max = _spec.Risk;
        foreach (var step in Expand(action.Parameters))
        {
            var r = dispatcher.EvaluateRisk(step);
            if (r > max) max = r;
        }
        return max;
    }

    public async Task<ActionResult> ExecuteAsync(ActionExecutionContext ctx, CancellationToken ct)
    {
        var results = new List<ActionResult>();
        foreach (var step in Expand(ctx.Parameters))
        {
            var r = await ctx.Dispatcher.DispatchNestedAsync(step, ctx, ct);
            results.Add(r);
            if (!r.IsSuccess) return new ActionResult { Status = r.Status, Message = $"Step '{step.Type}' failed: {r.Message}", Steps = results };
        }
        return new ActionResult { Status = ActionStatus.Succeeded, Message = $"{_spec.Title} completed", Steps = results };
    }

    [GeneratedRegex(@"\{\{\s*([A-Za-z0-9_]+)\s*\}\}")]
    private static partial Regex Placeholder();

    internal IEnumerable<ActionDefinition> Expand(JsonObject parameters) =>
        _spec.Steps.Select(s => s with { Parameters = (JsonObject)Substitute(s.Parameters, parameters)! });

    private static JsonNode? Substitute(JsonNode? node, JsonObject values) => node switch
    {
        JsonObject o => new JsonObject(o.Select(kv => KeyValuePair.Create(kv.Key, Substitute(kv.Value, values)))),
        JsonArray a => new JsonArray(a.Select(x => Substitute(x, values)).ToArray()),
        JsonValue v when v.GetValueKind() == JsonValueKind.String => SubstituteString(v.GetValue<string>(), values),
        _ => node?.DeepClone(),
    };

    private static JsonNode? SubstituteString(string s, JsonObject values)
    {
        var whole = Placeholder().Match(s);
        if (whole.Success && whole.Length == s.Length) return values[whole.Groups[1].Value]?.DeepClone(); // keep type (numbers, bools)
        return JsonValue.Create(Placeholder().Replace(s, m => values[m.Groups[1].Value]?.ToString() ?? ""));
    }
}
