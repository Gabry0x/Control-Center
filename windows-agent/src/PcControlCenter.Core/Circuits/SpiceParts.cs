using System.Globalization;

namespace PcControlCenter.Core.Circuits;

/// <summary>The other parts of board "spice": regulators, the 555, LEDs, field-effect transistors, motors and coils.</summary>
public static class SpiceParts
{
    private static readonly Dictionary<string, double> Regulators = new(StringComparer.OrdinalIgnoreCase)
    {
        ["7805"] = 5, ["7809"] = 9, ["7812"] = 12, ["LM317"] = 1.25,
    };

    /// <summary>"7805", "LM317"…; null when it is not one of those.</summary>
    public static string? Regulator(string? value) =>
        Regulators.Keys.FirstOrDefault(k => k.Equals(value?.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>Pins that may be left free: the model gives them what the chip has inside.</summary>
    public static bool MayFloat(string type, string pin) => type.ToLowerInvariant() switch
    {
        "ne555" => pin is "CTRL" or "RESET",
        "relay" => pin is "NO" or "NC",
        _ => false,
    };

    /// <summary>The netlist lines of one of these parts; null when it is not one.</summary>
    public static string? Spice(CircuitPart p, Func<string, string> node, double value, Func<string, double, double> setting)
    {
        var id = p.Id;
        string F(double v) => v.ToString("G6", CultureInfo.InvariantCulture);
        switch (p.Type.ToLowerInvariant())
        {
            case "led":
                // About 2 V at 10 mA for red, 3 V for blue and white.
                var saturation = (p.Value ?? "").Trim().ToLowerInvariant() switch
                {
                    "green" => 5.6e-12, "yellow" or "orange" => 1.5e-11, "blue" or "white" => 2.5e-15, _ => 4e-11,
                };
                return $"D{id} {node("A")} {node("C")} LED{id}\n.model LED{id} D(IS={F(saturation)} N=4 RS=2)";
            case "pmos":
                return $"M{id} {node("D")} {node("G")} {node("S")} {node("S")} PSW\n.model PSW PMOS(LEVEL=1 VTO=-2.5 KP=10 RD=0.03)";
            case "njf":
                return $"J{id} {node("D")} {node("G")} {node("S")} J{id}m\n.model J{id}m NJF(VTO=-2 BETA=1.3m LAMBDA=0.01)";
            case "idc":
                return $"I{id} {node("-")} {node("+")} DC {F(value)}";
            case "potentiometer":
                var at = Math.Clamp(setting("position", 0.5), 0, 1);
                return $"R{id}a {node("1")} {node("W")} {F(Math.Max(0.1, value * at))}\nR{id}b {node("W")} {node("2")} {F(Math.Max(0.1, value * (1 - at)))}";
            case "relay":
                // The coil pulls the contact over when its current passes two thirds of the rated one.
                return $"R{id} {node("A")} {id}a {F(value)}\nV{id}s {id}a {id}b DC 0\nL{id} {id}b {node("B")} {F(Math.Clamp(setting("l", 0.1), 1e-4, 10))}\n" +
                       $"B{id}c {id}c 0 V = abs(I(V{id}s)) * {F(value / Math.Clamp(setting("voltage", 5), 1, 48))}\n" +
                       $"S{id}o {node("COM")} {node("NO")} {id}c 0 RELAY OFF\nB{id}n {id}n 0 V = 1 - V({id}c)\nS{id}n {node("COM")} {node("NC")} {id}n 0 RELAY ON\n" +
                       ".model RELAY SW(VT=0.55 VH=0.12 RON=0.05 ROFF=1e8)";
            case "optocoupler":
                // The light of the diode is the current through it; the transistor passes that much times the transfer ratio.
                return $"D{id} {node("A")} {id}k OPTO\nV{id}s {id}k {node("K")} DC 0\n.model OPTO D(IS=1e-12 N=1.8 RS=4)\n" +
                       $"B{id}c {node("C")} {node("E")} I = {F(Math.Clamp(setting("ctr", 1), 0.1, 6))} * max(I(V{id}s), 0) * tanh(V({node("C")},{node("E")}) / 0.2)";
            case "dcmotor":
                // The electrical twin of a small motor: winding, then the speed (a voltage) on its inertia and friction.
                return $"R{id} {node("1")} {id}a {F(Math.Clamp(setting("r", 5), 0.1, 1000))}\nL{id} {id}a {id}b 2m\n" +
                       $"C{id} {id}b {node("2")} 500u\nR{id}m {id}b {node("2")} {F(value / 0.1)}";
            case "regulator" or "regulator-adj":
                var model = Regulator(p.Value)!;
                var reference = model == "LM317" ? node("ADJ") : node("GND");
                var (i, o) = (node("IN"), node("OUT"));
                // Passes current from input to output until the output is where it should be; needs 1.5 V to spare.
                return $"B{id} {i} {o} I = min(max(100 * ({F(Regulators[model])} - V({o},{reference})), 0), 1.5) * 0.5 * (1 + tanh(5 * (V({i},{o}) - 1.5)))";
            case "ne555":
                var (gnd, trig, output, reset, ctrl, thr, dis, vcc) =
                    (node("GND"), node("TRIG"), node("OUT"), node("RESET"), node("CTRL"), node("THR"), node("DIS"), node("VCC"));
                var off = $"0.5 * (1 + tanh(200 * (0.7 - V({reset},{gnd}))))";
                var set = $"0.5 * (1 + tanh(200 * (V({ctrl},{gnd}) / 2 - V({trig},{gnd})))) * (1 - {off})";
                var clear = $"max(0.5 * (1 + tanh(200 * (V({thr},{ctrl})))) * (1 - {set}), {off})";
                // The three 5 k resistors, the flip-flop (a capacitor that stays at 0 or 1), the output and the discharge.
                return $"R{id}1 {vcc} {ctrl} 5k\nR{id}2 {ctrl} {id}low 5k\nR{id}3 {id}low {gnd} 5k\nR{id}4 {vcc} {reset} 100k\n" +
                       $"C{id}q {id}q 0 1n\nB{id}q 0 {id}q I = 0.01 * (({set}) * (1 - V({id}q)) - ({clear}) * V({id}q)) + 0.002 * (V({id}q) - 0.5) * V({id}q) * (1 - V({id}q))\n" +
                       $"B{id}o {id}o {gnd} V = 0.1 + min(max(V({id}q), 0), 1) * max(V({vcc},{gnd}) - 1.4, 0)\nR{id}o {id}o {output} 10\n" +
                       $"B{id}d {dis} {gnd} I = V({dis},{gnd}) / 10 * 0.5 * (1 - tanh(50 * (V({id}q) - 0.5)))";
            default:
                return null;
        }
    }

    // ---- oscillators

    /// <summary>Frequency (Hz) and duty (%) of a signal that goes up and down; null when it does not.</summary>
    public static (double Frequency, double Duty)? Oscillation(IReadOnlyList<double> time, IReadOnlyList<double> values)
    {
        double min = values.Min(), max = values.Max(), middle = (min + max) / 2, margin = (max - min) * 0.1;
        if (max - min < 0.05) return null;
        var rises = new List<int>();
        var below = false;
        for (var i = 0; i < values.Count; i++)
        {
            if (values[i] < middle - margin) below = true;
            else if (below && values[i] > middle + margin) { rises.Add(i); below = false; }
        }
        if (rises.Count < 3) return null;
        // From the first whole period to the last.
        double span = time[rises[^1]] - time[rises[0]], high = 0;
        for (var i = rises[0]; i < rises[^1]; i++) if (values[i] > middle) high += time[i + 1] - time[i];
        return ((rises.Count - 1) / span, 100 * high / span);
    }
}
