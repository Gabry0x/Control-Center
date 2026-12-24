using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace PcControlCenter.Core.Circuits;

/// <summary>
/// One expected result of the simulation. <see cref="Type"/>: "serial" (Text appears), "blink", "on", "off" (LED or
/// buzzer), "angle" and "moves" (servo, stepper), "voltage" (voltmeter; Quantity dc, rms or pp, in volts), "current"
/// (ammeter, amperes), "display" (Text on an LCD). Press = a button held meanwhile.
/// </summary>
public sealed record CircuitCheck(string Type, string? Part = null, string? Text = null, string? Quantity = null, double? Min = null, double? Max = null, string? Press = null);

public sealed record CheckOutcome(string Description, bool Passed, string Observed);

/// <summary>What the simulator showed while one button was held (or none).</summary>
public sealed record Observation(string? Press, string Serial, IReadOnlyDictionary<string, IReadOnlyList<double>> Parts,
    IReadOnlyDictionary<string, string> Meters)
{
    /// <summary>The characters shown by each LCD.</summary>
    public IReadOnlyDictionary<string, string> Displays { get; init; } = new Dictionary<string, string>();
}

public static class Checks
{
    public static IReadOnlyList<CircuitCheck> Parse(JsonNode? node) =>
        (node as JsonArray ?? new JsonArray()).OfType<JsonObject>().Select(c => new CircuitCheck(
            c["type"]?.ToString().ToLowerInvariant() ?? "", c["part"]?.ToString(), c["text"]?.ToString(),
            c["quantity"]?.ToString().ToLowerInvariant(), Number(c["min"]), Number(c["max"]), c["press"]?.ToString())).ToList();

    private static double? Number(JsonNode? n) =>
        double.TryParse(n?.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : null;

    public static string Describe(CircuitCheck c)
    {
        var what = c.Type switch
        {
            "serial" => $"sul monitor seriale compare «{c.Text}»",
            "blink" => $"{c.Part} lampeggia",
            "on" => $"{c.Part} è acceso",
            "off" => $"{c.Part} è spento",
            "angle" => $"{c.Part} è tra {Value(c.Min)}° e {Value(c.Max)}°",
            "moves" => $"{c.Part} si muove",
            "display" => $"sul display {c.Part} compare «{c.Text}»",
            "gain" => $"{c.Part}: guadagno {Range(c, "volte")}",
            "thd" => $"{c.Part}: distorsione {Range(c, "%")}",
            "lowcut" => $"{c.Part}: la banda parte da (-3 dB) {Range(c, "Hz")}",
            "highcut" => $"{c.Part}: la banda arriva a (-3 dB) {Range(c, "Hz")}",
            "frequency" => $"{c.Part}: oscilla {Range(c, "Hz")}",
            "duty" => $"{c.Part}: alto per {Range(c, "% del periodo")}",
            "current" => $"{c.Part}: corrente tra {Value(c.Min)} e {Value(c.Max)} A",
            _ => $"{c.Part}: tensione {c.Quantity ?? "dc"} tra {Value(c.Min)} e {Value(c.Max)} V",
        };
        return c.Press is null ? what : $"premendo {c.Press}, {what}";
    }

    private static string Range(CircuitCheck c, string unit) => (c.Min, c.Max) switch
    {
        (not null, not null) => $"tra {Value(c.Min)} e {Value(c.Max)} {unit}",
        (not null, null) => $"almeno {Value(c.Min)} {unit}",
        _ => $"al massimo {Value(c.Max)} {unit}",
    };

    private static string Value(double? d) => d?.ToString("0.###", CultureInfo.InvariantCulture) ?? "?";

    public static IReadOnlyList<CheckOutcome> Evaluate(IReadOnlyList<CircuitCheck> checks, IReadOnlyList<Observation> seen) =>
        checks.Select(c =>
        {
            var o = seen.FirstOrDefault(s => string.Equals(s.Press, c.Press, StringComparison.OrdinalIgnoreCase));
            var (passed, observed) = o is null ? (false, "non osservato") : One(c, o);
            return new CheckOutcome(Describe(c), passed, observed);
        }).ToList();

    private static (bool, string) One(CircuitCheck c, Observation o)
    {
        if (c.Type == "serial")
        {
            var tail = o.Serial.ReplaceLineEndings(" ").Trim();
            return (c.Text is { Length: > 0 } t && o.Serial.Contains(t, StringComparison.OrdinalIgnoreCase),
                tail.Length == 0 ? "niente sul monitor seriale" : "seriale: " + (tail.Length > 120 ? "…" + tail[^120..] : tail));
        }
        if (c.Type == "display")
        {
            var shown = o.Displays.GetValueOrDefault(c.Part ?? "") ?? "";
            return (c.Text is { Length: > 0 } want && shown.Contains(want, StringComparison.OrdinalIgnoreCase), $"sul display: «{shown.Trim()}»");
        }
        if (c.Type == "current")
        {
            if (Reading(o.Meters.GetValueOrDefault(c.Part ?? "") ?? "", c.Quantity ?? "dc", 'A') is not { } a) return (false, "l'amperometro non dà una lettura");
            return (a >= (c.Min ?? double.MinValue) && a <= (c.Max ?? double.MaxValue), $"{Value(a)} A");
        }
        if (c.Type == "voltage")
        {
            var text = o.Meters.GetValueOrDefault(c.Part ?? "") ?? "";
            if (Volts(text, c.Quantity ?? "dc") is not { } v) return (false, "il voltmetro non dà una lettura");
            return (v >= (c.Min ?? double.MinValue) && v <= (c.Max ?? double.MaxValue), $"{Value(v)} V");
        }
        if (!o.Parts.TryGetValue(c.Part ?? "", out var samples) || samples.Count == 0) return (false, "componente non osservato");
        var on = samples.Count(x => x != 0);
        return c.Type switch
        {
            // At least two changes: off→on alone is not blinking.
            "blink" => Changes(samples) is var n ? (n >= 2, $"{n} cambi di stato") : default,
            "on" => (on >= samples.Count * 0.9, $"acceso per il {100 * on / samples.Count}% del tempo"),
            "off" => (on <= samples.Count * 0.1, $"acceso per il {100 * on / samples.Count}% del tempo"),
            "moves" => (samples.Distinct().Count() > 1, $"{samples.Distinct().Count()} posizioni viste"),
            "angle" => (samples[^1] >= (c.Min ?? 0) && samples[^1] <= (c.Max ?? 180), $"{Value(samples[^1])}°"),
            _ => (false, "controllo sconosciuto"),
        };
    }

    private static int Changes(IReadOnlyList<double> s) => Enumerable.Range(1, s.Count - 1).Count(i => (s[i] != 0) != (s[i - 1] != 0));

    /// <summary>Reads the voltmeter face: "3.300 V", or with AC "VRMS 496.55 mVpp 1.404 VDC -70.31 µV".</summary>
    public static double? Volts(string face, string quantity) => Reading(face, quantity, 'V');

    private static double? Reading(string face, string quantity, char unit)
    {
        var lead = !face.Contains("RMS", StringComparison.Ordinal) ? (quantity == "dc" ? "" : null)
            : quantity switch { "rms" => "RMS", "pp" => "pp", _ => "DC" };
        if (lead is null) return null;
        var match = Regex.Match(face, lead + @"\s*(-?\d+(?:\.\d+)?)\s*([µμumk]?)" + unit);
        if (!match.Success || !double.TryParse(match.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var v)) return null;
        return v * match.Groups[2].Value switch { "µ" or "μ" or "u" => 1e-6, "m" => 1e-3, "k" => 1e3, _ => 1 };
    }
}
