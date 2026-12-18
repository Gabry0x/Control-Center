using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace PcControlCenter.Plugins.SmartHome;

/// <summary>
/// Turns the raw values of Smart Life devices into what Aurora can say ("temp_current": 215 → "21,5 °C") and readable
/// values back into commands, using each device's spec (type, unit, scale, range).
/// </summary>
public static class SmartLifeThings
{
    public static readonly string[] AllWords = { "tutto", "tutti", "tutte", "all", "*", "casa", "smart life" };

    public static bool IsThermostat(string category) => category is "wk" or "wkf";

    private static readonly string[] PowerCodes = { "switch_led", "switch_1", "switch", "switch_on", "power", "Power" };

    private static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");

    /// <summary>What a Tuya category is, in Italian (the common ones; the code otherwise).</summary>
    public static string CategoryLabel(string category) => category switch
    {
        "dj" or "dd" or "xdd" or "fwd" or "dc" or "tgq" or "tgkg" => "luce",
        "cz" or "pc" or "kg" => "presa/interruttore",
        "wk" => "termostato",
        "wkf" => "valvola termostatica",
        "wsdcg" => "sensore temperatura/umidità",
        "mcs" => "sensore porta/finestra",
        "pir" => "sensore di movimento",
        "ywbj" => "rilevatore di fumo",
        "rqbj" => "rilevatore di gas",
        "sj" => "sensore allagamento",
        "cl" or "clkg" => "tapparella/tenda",
        "kt" or "ktkzq" => "condizionatore",
        "qn" => "stufa",
        "cs" => "deumidificatore",
        "jsq" => "umidificatore",
        "kj" => "purificatore",
        "fs" => "ventilatore",
        "sd" => "robot aspirapolvere",
        "wnykq" or "infrared_ac" or "qt" => "telecomando IR",
        "sp" => "videocamera",
        "ms" => "serratura",
        "rs" => "scaldabagno",
        _ => category,
    };

    /// <summary>Spec entries by code: functions (settable) and status (reported), with "values" parsed.</summary>
    public static Dictionary<string, (string Type, JsonObject Values, bool Settable)> Entries(JsonObject spec)
    {
        var map = new Dictionary<string, (string, JsonObject, bool)>(StringComparer.Ordinal);
        void Add(JsonNode? list, bool settable)
        {
            foreach (var e in list as JsonArray ?? new JsonArray())
            {
                if (e?["code"]?.ToString() is not { Length: > 0 } code) continue;
                var values = ParseValues(e["values"]) ?? new JsonObject();
                var type = e["type"]?.ToString() ?? "";
                map[code] = map.TryGetValue(code, out var had) ? (had.Item1.Length > 0 ? had.Item1 : type, had.Item2.Count > 0 ? had.Item2 : values, had.Item3 || settable) : (type, values, settable);
            }
        }
        Add(spec["functions"], true);
        Add(spec["status"], false);
        return map;
    }

    public static JsonObject? ParseValues(JsonNode? values)
    {
        if (values is JsonObject o) return o;
        if (values is JsonValue v && v.TryGetValue<string>(out var text) && text.TrimStart().StartsWith('{'))
        {
            try { return JsonNode.Parse(text) as JsonObject; } catch (JsonException) { }
        }
        return null;
    }

    private static int Scale(JsonObject values) => values["scale"] is JsonValue s && s.TryGetValue<int>(out var k) && k is >= 0 and <= 6 ? k : 0;
    private static string Unit(JsonObject values) => values["unit"]?.ToString() is { Length: > 0 } u ? " " + u.Replace("℃", "°C").Replace("℉", "°F") : "";
    private static double? Num(JsonNode? n) => n is JsonValue v && v.GetValueKind() == JsonValueKind.Number ? v.GetValue<double>() : null;
    private static string Fmt(double v) => v.ToString("0.###", It);

    /// <summary>One value as words: "21,5 °C", "acceso", "manual". Null for values too long to be useful (colour blobs).</summary>
    public static string? Readable(string code, JsonNode? value, (string Type, JsonObject Values, bool Settable)? entry)
    {
        if (value is null) return null;
        if (value is JsonValue b && b.TryGetValue<bool>(out var flag))
            return PowerCodes.Contains(code) || code.StartsWith("switch", StringComparison.Ordinal) ? (flag ? "acceso" : "spento") : (flag ? "sì" : "no");
        if (Num(value) is { } n)
        {
            var values = entry?.Values ?? new JsonObject();
            return Fmt(n / Math.Pow(10, Scale(values))) + Unit(values);
        }
        var text = value is JsonValue sv && sv.TryGetValue<string>(out var str) ? str : value.ToJsonString();
        return text.Length > 40 ? null : text;
    }

    /// <summary>A device for Aurora: name, kind, online and readable values; with <paramref name="withControls"/> also what can be set.</summary>
    public static JsonObject Describe(SmartLifeCloud.Thing t, JsonObject spec, bool withControls)
    {
        var entries = Entries(spec);
        var values = new JsonObject();
        foreach (var (code, raw) in t.Status)
            if (Readable(code, raw, entries.TryGetValue(code, out var e) ? e : null) is { } said) values[code] = said;
        var o = new JsonObject { ["name"] = t.Name, ["kind"] = CategoryLabel(t.Category), ["online"] = t.Online, ["values"] = values };
        if (withControls)
        {
            var controls = new JsonArray();
            foreach (var (code, e) in entries.Where(x => x.Value.Settable).OrderBy(x => x.Key, StringComparer.Ordinal))
                controls.Add(code + ": " + RangeText(e.Type, e.Values));
            o["settable"] = controls;
        }
        return o;
    }

    private static string RangeText(string type, JsonObject v) => type.ToLowerInvariant() switch
    {
        "boolean" or "bool" => "true/false",
        "enum" => string.Join("|", (v["range"] as JsonArray ?? new JsonArray()).Select(r => r?.ToString())),
        "integer" or "value" => Num(v["min"]) is { } min && Num(v["max"]) is { } max
            ? $"{Fmt(min / Math.Pow(10, Scale(v)))}–{Fmt(max / Math.Pow(10, Scale(v)))}{Unit(v)}" : "numero",
        _ => type.ToLowerInvariant(),
    };

    /// <summary>The on/off code: a settable boolean among the usual ones.</summary>
    public static string? PowerCode(SmartLifeCloud.Thing t, JsonObject spec)
    {
        var entries = Entries(spec);
        if (entries.Count == 0) return PowerCodes.FirstOrDefault(c => t.Status[c] is JsonValue v && v.TryGetValue<bool>(out _));
        var usable = PowerCodes.Where(c => entries.TryGetValue(c, out var e) && e.Settable && e.Type.Equals("Boolean", StringComparison.OrdinalIgnoreCase)).ToList();
        // Prefer the switch the device actually reports (a spec can list a code the device never uses).
        return usable.FirstOrDefault(c => t.Status.ContainsKey(c)) ?? usable.FirstOrDefault();
    }

    private static readonly string[] OnWords = { "true", "on", "acceso", "accendi", "si", "sì", "1", "attivo" };
    private static readonly string[] OffWords = { "false", "off", "spento", "spegni", "no", "0", "disattivo" };

    /// <summary>
    /// Readable value → command: checks the code is settable, converts units (21.5 °C → 215 with scale 1), checks
    /// ranges and enum values. Returns the code as the device spells it, the raw value and what to say.
    /// </summary>
    public static (string Code, JsonNode Value, string Said) Command(SmartLifeCloud.Thing t, JsonObject spec, string code, JsonNode? value)
    {
        var entries = Entries(spec);
        var settable = entries.Where(e => e.Value.Settable).ToList();
        if (settable.Count == 0) throw new SmartHomeException($"{t.Name}: Smart Life non dice cosa si può impostare su questo dispositivo");
        var match = settable.FirstOrDefault(e => e.Key.Equals(code.Trim(), StringComparison.OrdinalIgnoreCase));
        if (match.Key is null) throw new SmartHomeException($"{t.Name}: '{code}' non si imposta. Impostabili: {string.Join(", ", settable.Select(e => e.Key))}");
        var (type, values, _) = match.Value;
        var text = value is JsonValue sv && sv.TryGetValue<string>(out var s) ? s.Trim() : value?.ToJsonString().Trim('"') ?? "";
        switch (type.ToLowerInvariant())
        {
            case "boolean" or "bool":
            {
                bool on;
                if (value is JsonValue bv && bv.TryGetValue<bool>(out var b)) on = b;
                else if (OnWords.Contains(text.ToLowerInvariant())) on = true;
                else if (OffWords.Contains(text.ToLowerInvariant())) on = false;
                else throw new SmartHomeException($"{match.Key} vuole true o false");
                return (match.Key, JsonValue.Create(on), $"{match.Key} {Readable(match.Key, JsonValue.Create(on), match.Value)}");
            }
            case "integer" or "value":
            {
                double readable;
                if (Num(value) is { } n) readable = n;
                else if (!double.TryParse(text.Replace(',', '.').Replace("°C", "").Replace("°", "").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out readable))
                    throw new SmartHomeException($"{match.Key} vuole un numero ({RangeText(type, values)})");
                var scale = Scale(values);
                var raw = Math.Round(readable * Math.Pow(10, scale), MidpointRounding.AwayFromZero);
                if (Num(values["step"]) is { } step and > 1) raw = Math.Round(raw / step, MidpointRounding.AwayFromZero) * step;
                if (Num(values["min"]) is { } min && raw < min || Num(values["max"]) is { } max && raw > max)
                    throw new SmartHomeException($"{match.Key}: {Fmt(readable)} fuori scala ({RangeText(type, values)})");
                return (match.Key, JsonValue.Create((long)raw), $"{match.Key} a {Fmt(raw / Math.Pow(10, scale))}{Unit(values)}");
            }
            case "enum":
            {
                var range = (values["range"] as JsonArray ?? new JsonArray()).Select(r => r?.ToString() ?? "").Where(r => r.Length > 0).ToList();
                var pick = range.FirstOrDefault(r => r.Equals(text, StringComparison.OrdinalIgnoreCase));
                if (pick is null) throw new SmartHomeException($"{match.Key}: '{text}' non valido. Valori: {string.Join(", ", range)}");
                return (match.Key, JsonValue.Create(pick), $"{match.Key} {pick}");
            }
            default:
                if (value is null) throw new SmartHomeException($"{match.Key}: manca il valore");
                return (match.Key, value.DeepClone(), $"{match.Key} aggiornato");
        }
    }
}
