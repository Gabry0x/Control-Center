using System.Text.Json.Nodes;

namespace PcControlCenter.Core.Actions;

public sealed class ActionExecutionContext
{
    public required ActionDefinition Action { get; init; }
    public required ActionSource Source { get; init; }
    public required IActionDispatcher Dispatcher { get; init; }
    public required string CorrelationId { get; init; }
    public int Depth { get; init; }
    /// <summary>True when the user already confirmed this action or the composite action that contains it.</summary>
    public bool Confirmed { get; init; }
    /// <summary>Plugin whose handler is running. Nested actions are executed with this plugin's grants.</summary>
    public string? ActingPluginId { get; init; }
    public JsonObject PluginConfiguration { get; init; } = new();

    public JsonObject Parameters => Action.Parameters;

    public string? GetString(string name) => Parameters[name] is JsonValue v && v.TryGetValue<string>(out var s) ? s : Parameters[name]?.ToString();
    public string RequireString(string name) => GetString(name) is { Length: > 0 } s ? s : throw new ArgumentException($"Missing parameter '{name}'");
    public int? GetInt(string name) => Parameters[name] is JsonValue v && v.GetValueKind() == System.Text.Json.JsonValueKind.Number ? (int)Math.Round(ParameterValidator.ToDouble(v)) : null;
    public bool GetBool(string name, bool fallback = false) => Parameters[name] is JsonValue v && v.TryGetValue<bool>(out var b) ? b : fallback;
    public IReadOnlyList<string> GetStringList(string name) => Parameters[name] is JsonArray a ? a.Select(n => n?.ToString() ?? "").Where(s => s.Length > 0).ToList() : Array.Empty<string>();
}
