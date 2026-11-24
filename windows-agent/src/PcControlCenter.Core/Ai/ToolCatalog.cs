using System.Text.Json.Nodes;
using PcControlCenter.Core.Actions;

namespace PcControlCenter.Core.Ai;

public sealed record AiToolDefinition(string Name, string Description, string ActionType, bool ReadOnly, RiskLevel Risk, string Category, JsonObject InputSchema);

/// <summary>Derives AI tool definitions (JSON Schema) from the registered action descriptors.</summary>
public static class ToolCatalog
{
    public static IReadOnlyList<AiToolDefinition> Build(IEnumerable<ActionTypeDescriptor> descriptors) =>
        descriptors.Where(d => d.AiToolName is not null)
            .Select(d => new AiToolDefinition(d.AiToolName!, Describe(d), d.Type, d.ReadOnly, d.Risk, d.Category, Schema(d)))
            .GroupBy(t => t.Name).Select(g => g.First())
            .OrderBy(t => t.Name).ToList();

    private static string Describe(ActionTypeDescriptor d)
    {
        var text = string.IsNullOrWhiteSpace(d.Description) ? d.Title : d.Description;
        return d.Risk == RiskLevel.Safe ? text : $"{text} (requires user confirmation)";
    }

    public static JsonObject Schema(ActionTypeDescriptor d)
    {
        var props = new JsonObject();
        var required = new JsonArray();
        foreach (var p in d.Parameters)
        {
            props[p.Name] = PropertySchema(p);
            if (p.Required) required.Add(p.Name);
        }
        return new JsonObject { ["type"] = "object", ["properties"] = props, ["required"] = required, ["additionalProperties"] = false };
    }

    private static JsonObject PropertySchema(ParameterSpec p)
    {
        var s = p.Kind switch
        {
            ParameterKind.Integer => new JsonObject { ["type"] = "integer" },
            ParameterKind.Number => new JsonObject { ["type"] = "number" },
            ParameterKind.Boolean => new JsonObject { ["type"] = "boolean" },
            ParameterKind.Enum => new JsonObject { ["type"] = "string", ["enum"] = new JsonArray((p.EnumValues ?? Array.Empty<string>()).Select(v => (JsonNode)v!).ToArray()) },
            ParameterKind.Url => new JsonObject { ["type"] = "string", ["format"] = "uri" },
            ParameterKind.StringList => new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "string" } },
            ParameterKind.ActionList => new JsonObject
            {
                ["type"] = "array",
                ["items"] = new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = new JsonObject { ["type"] = new JsonObject { ["type"] = "string" }, ["parameters"] = new JsonObject { ["type"] = "object" } },
                    ["required"] = new JsonArray("type"),
                },
            },
            ParameterKind.Object => new JsonObject { ["type"] = "object" },
            _ => new JsonObject { ["type"] = "string" },
        };
        if (p.Description is not null) s["description"] = p.Description;
        if (p.Min is double min) s["minimum"] = min;
        if (p.Max is double max) s["maximum"] = max;
        return s;
    }
}
