using System.Text.Json;
using System.Text.Json.Nodes;

namespace PcControlCenter.Plugins.SmartHome;

/// <summary>
/// Lights and plugs through the Smart Life account, in the same terms as the LAN drivers: state (on, 1–100
/// brightness, colour, Kelvin) read from the cloud values, and the commands for each control. Standard Tuya codes;
/// ranges from the device's spec when it has one. Same rules as the phone app (core SmartLifeLights).
/// </summary>
public static class SmartLifeLights
{
    private static readonly HashSet<string> LightCategories = new() { "dj", "dd", "xdd", "fwd", "dc", "tgq", "tgkg", "fsd", "gyd", "mbd", "sxd", "tyndj" };
    private static readonly string[] PowerCodes = { "switch_led", "switch_1", "switch", "switch_on", "power" };

    private readonly record struct Range(double Min, double Max);

    private static Dictionary<string, Range?> Ranges(JsonObject spec)
    {
        var map = new Dictionary<string, Range?>(StringComparer.Ordinal);
        foreach (var (code, e) in SmartLifeThings.Entries(spec))
        {
            var min = Num(e.Values["min"]); var max = Num(e.Values["max"]);
            map[code] = min is { } a && max is { } b && b > a ? new Range(a, b) : null;
        }
        return map;
    }

    private static double? Num(JsonNode? n) => n is JsonValue v && v.GetValueKind() == JsonValueKind.Number ? v.GetValue<double>() : null;
    private static bool? Bool(JsonNode? n) => n is JsonValue v && v.TryGetValue<bool>(out var b) ? b : null;
    private static string? Str(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    private static bool Has(SmartLifeCloud.Thing t, Dictionary<string, Range?> r, string code) => t.Status.ContainsKey(code) || r.ContainsKey(code);
    private static string? Pick(SmartLifeCloud.Thing t, Dictionary<string, Range?> r, params string[] codes) => codes.FirstOrDefault(c => Has(t, r, c));

    public static string? PowerCode(SmartLifeCloud.Thing t, JsonObject spec) =>
        PowerCodes.FirstOrDefault(c => Bool(t.Status[c]) is not null) ?? PowerCodes.FirstOrDefault(c => Ranges(spec).ContainsKey(c));

    private static Range RangeOf(Dictionary<string, Range?> r, string code, Range fallback) => r.GetValueOrDefault(code) ?? fallback;
    private static Range BrightDefault(string code) => code.EndsWith("v2") ? new(10, 1000) : new(25, 255);
    private static Range TempDefault(string code) => code.EndsWith("v2") ? new(0, 1000) : new(0, 255);
    private static double SvMax(string code) => code.EndsWith("v2") ? 1000 : 255;
    private static Range ColourV(string code) => new(code.EndsWith("v2") ? 10 : 25, SvMax(code));

    private static int ToPercent(double v, Range r) => Math.Clamp((int)Math.Round(1 + (v - r.Min) / (r.Max - r.Min) * 99, MidpointRounding.AwayFromZero), 1, 100);
    private static int FromPercent(int p, Range r) => (int)Math.Round(r.Min + (Math.Clamp(p, 1, 100) - 1) / 99.0 * (r.Max - r.Min), MidpointRounding.AwayFromZero);

    private static (double H, double S, double V)? Colour(SmartLifeCloud.Thing t, string? code)
    {
        if (code is null || Str(t.Status[code]) is not { } raw) return null;
        try
        {
            var o = JsonNode.Parse(raw) as JsonObject;
            return Num(o?["h"]) is { } h && Num(o?["s"]) is { } s && Num(o?["v"]) is { } v ? (h, s, v) : null;
        }
        catch (JsonException) { return null; }
    }

    private static bool ColourMode(SmartLifeCloud.Thing t) => Str(t.Status["work_mode"]) == "colour";

    /// <summary>The live state as the cloud last received it; offline when Smart Life sees the device offline.</summary>
    public static DeviceState State(SmartLifeCloud.Thing t, JsonObject spec)
    {
        if (!t.Online) return DeviceState.Offline($"{t.Name} è offline in Smart Life: spento dall'interruttore o senza Wi-Fi");
        var r = Ranges(spec);
        var power = PowerCode(t, spec);
        var light = LightCategories.Contains(t.Category) || power == "switch_led";
        var bright = Pick(t, r, "bright_value_v2", "bright_value");
        var temp = Pick(t, r, "temp_value_v2", "temp_value");
        var col = Pick(t, r, "colour_data_v2", "colour_data");
        var caps = new List<string>();
        if (power is not null) caps.Add(Capabilities.Power);
        if (light && bright is not null) caps.Add(Capabilities.Brightness);
        if (light && col is not null) caps.Add(Capabilities.Color);
        if (light && temp is not null) caps.Add(Capabilities.ColorTemp);
        var hsv = Colour(t, col);
        int? brightness = !light ? null
            : ColourMode(t) && hsv is { } c ? ToPercent(c.V, ColourV(col!))
            : bright is not null && Num(t.Status[bright]) is { } b ? ToPercent(b, RangeOf(r, bright, BrightDefault(bright))) : null;
        int? kelvin = light && temp is not null && Num(t.Status[temp]) is { } k
            ? (int)Math.Round(2700 + (k - RangeOf(r, temp, TempDefault(temp)).Min) / (RangeOf(r, temp, TempDefault(temp)).Max - RangeOf(r, temp, TempDefault(temp)).Min) * 3800)
            : null;
        string? color = null;
        if (hsv is { } x) color = Rgb.FromHsv(x.H, x.S / SvMax(col!), 1).Hex;
        return new DeviceState
        {
            Online = true, On = power is null ? null : Bool(t.Status[power]), Brightness = brightness, ColorTemp = kelvin, Color = color,
            Mode = Str(t.Status["work_mode"]) switch { "colour" => "color", "white" => "white", _ => null },
            Capabilities = caps,
        };
    }

    private static JsonObject Cmd(string code, JsonNode value) => new() { ["code"] = code, ["value"] = value };

    public static JsonArray Power(SmartLifeCloud.Thing t, JsonObject spec, bool on) =>
        new(Cmd(PowerCode(t, spec) ?? throw new SmartHomeException($"{t.Name} non si accende e spegne"), on));

    public static JsonArray Brightness(SmartLifeCloud.Thing t, JsonObject spec, int percent)
    {
        var r = Ranges(spec);
        var list = new JsonArray();
        if (PowerCode(t, spec) is { } p) list.Add(Cmd(p, true));
        var col = Pick(t, r, "colour_data_v2", "colour_data");
        if (ColourMode(t) && Colour(t, col) is { } c)
            list.Add(Cmd(col!, ColourJson(c.H, c.S, FromPercent(percent, ColourV(col!)))));
        else
        {
            var code = Pick(t, r, "bright_value_v2", "bright_value") ?? throw new SmartHomeException($"{t.Name} non regola la luminosità");
            list.Add(Cmd(code, FromPercent(percent, RangeOf(r, code, BrightDefault(code)))));
        }
        return list;
    }

    public static JsonArray Color(SmartLifeCloud.Thing t, JsonObject spec, Rgb rgb)
    {
        var r = Ranges(spec);
        var code = Pick(t, r, "colour_data_v2", "colour_data") ?? throw new SmartHomeException($"{t.Name} non cambia colore");
        var (h, s, _) = rgb.ToHsv();
        var bright = Pick(t, r, "bright_value_v2", "bright_value");
        double v = ColourMode(t) && Colour(t, code) is { } c ? c.V
            : bright is not null && Num(t.Status[bright]) is { } b ? FromPercent(ToPercent(b, RangeOf(r, bright, BrightDefault(bright))), ColourV(code))
            : SvMax(code);
        var list = new JsonArray();
        if (PowerCode(t, spec) is { } p) list.Add(Cmd(p, true));
        if (Has(t, r, "work_mode")) list.Add(Cmd("work_mode", "colour"));
        list.Add(Cmd(code, ColourJson(h, s * SvMax(code), v)));
        return list;
    }

    public static JsonArray ColorTemp(SmartLifeCloud.Thing t, JsonObject spec, int kelvin)
    {
        var r = Ranges(spec);
        var code = Pick(t, r, "temp_value_v2", "temp_value") ?? throw new SmartHomeException($"{t.Name} non regola il bianco");
        var range = RangeOf(r, code, TempDefault(code));
        var list = new JsonArray();
        if (PowerCode(t, spec) is { } p) list.Add(Cmd(p, true));
        if (Has(t, r, "work_mode")) list.Add(Cmd("work_mode", "white"));
        list.Add(Cmd(code, (int)Math.Round(range.Min + (Math.Clamp(kelvin, 2700, 6500) - 2700) / 3800.0 * (range.Max - range.Min))));
        return list;
    }

    private static string ColourJson(double h, double s, double v) =>
        $$"""{"h":{{(int)Math.Round(h)}},"s":{{(int)Math.Round(s)}},"v":{{(int)Math.Round(v)}}}""";
}
