using System.Text.Json;
using System.Text.Json.Nodes;

namespace PcControlCenter.Core.Actions;

public static class ParameterValidator
{
    /// <summary>Validates parameters against the descriptor and fills defaults. Unknown parameters are rejected.</summary>
    public static (JsonObject Normalized, List<string> Errors) Validate(ActionTypeDescriptor descriptor, JsonObject parameters)
    {
        var errors = new List<string>();
        var normalized = (JsonObject)parameters.DeepClone();
        var known = descriptor.Parameters.ToDictionary(p => p.Name, StringComparer.Ordinal);

        foreach (var key in normalized.Select(kv => kv.Key).ToList())
            if (!known.ContainsKey(key)) errors.Add($"Unknown parameter '{key}'");

        foreach (var spec in descriptor.Parameters)
        {
            var node = normalized[spec.Name];
            if (node is null)
            {
                if (spec.Default is not null) normalized[spec.Name] = spec.Default.DeepClone();
                else if (spec.Required) errors.Add($"Missing required parameter '{spec.Name}'");
                continue;
            }
            var error = CheckValue(spec, node);
            if (error is not null) errors.Add(error);
        }
        return (normalized, errors);
    }

    private static string? CheckValue(ParameterSpec spec, JsonNode node)
    {
        string n = spec.Name;
        switch (spec.Kind)
        {
            case ParameterKind.String:
            case ParameterKind.Path:
                if (!IsString(node, out var s)) return $"'{n}' must be a string";
                if (spec.Required && string.IsNullOrWhiteSpace(s)) return $"'{n}' must not be empty";
                if (spec.MaxLength is int max && s.Length > max) return $"'{n}' exceeds {max} characters";
                if (s.Contains('\0')) return $"'{n}' contains invalid characters";
                return null;
            case ParameterKind.Url:
                if (!IsString(node, out var u)) return $"'{n}' must be a string";
                if (!Uri.TryCreate(u, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
                    return $"'{n}' must be an absolute http(s) URL";
                return null;
            case ParameterKind.Enum:
                if (!IsString(node, out var e)) return $"'{n}' must be a string";
                if (spec.EnumValues is { } values && !values.Contains(e)) return $"'{n}' must be one of: {string.Join(", ", values)}";
                return null;
            case ParameterKind.Boolean:
                return node is JsonValue bv && bv.GetValueKind() is JsonValueKind.True or JsonValueKind.False ? null : $"'{n}' must be a boolean";
            case ParameterKind.Integer:
            case ParameterKind.Number:
                if (node is not JsonValue nv || nv.GetValueKind() != JsonValueKind.Number) return $"'{n}' must be a number";
                var d = ToDouble(nv);
                if (spec.Kind == ParameterKind.Integer && Math.Abs(d % 1) > double.Epsilon) return $"'{n}' must be an integer";
                if (spec.Min is double min && d < min) return $"'{n}' must be >= {min}";
                if (spec.Max is double mx && d > mx) return $"'{n}' must be <= {mx}";
                return null;
            case ParameterKind.ActionList:
                if (node is not JsonArray arr) return $"'{n}' must be a list of actions";
                if (spec.Required && arr.Count == 0) return $"'{n}' must contain at least one action";
                return arr.All(x => x is JsonObject o && o["type"] is JsonValue) ? null : $"'{n}' items must be action definitions";
            case ParameterKind.StringList:
                return node is JsonArray sl && sl.All(x => x is JsonValue v && v.GetValueKind() == JsonValueKind.String) ? null : $"'{n}' must be a list of strings";
            case ParameterKind.Object:
                return node is JsonObject ? null : $"'{n}' must be an object";
            default:
                return null;
        }
    }

    public static double ToDouble(JsonValue v)
    {
        if (v.TryGetValue<double>(out var d)) return d;
        if (v.TryGetValue<int>(out var i)) return i;
        if (v.TryGetValue<long>(out var l)) return l;
        if (v.TryGetValue<decimal>(out var m)) return (double)m;
        if (v.TryGetValue<float>(out var f)) return f;
        return double.NaN;
    }

    private static bool IsString(JsonNode node, out string value)
    {
        value = "";
        if (node is JsonValue v && v.GetValueKind() == JsonValueKind.String) { value = v.GetValue<string>(); return true; }
        return false;
    }
}
