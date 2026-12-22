using System.Globalization;
using System.Security;
using System.Text;

namespace PcControlCenter.Core.Circuits;

/// <summary>
/// The drawing of a circuit (<c>Svg</c> for a <see cref="Power"/> one, <c>Wired</c> for one with a board): parts in a row, one horizontal line for each net below them and the
/// pins going down to it (a dot where they join). Always correct, whatever the circuit.
/// </summary>
public static class Schematic
{
    private const int Slot = 170, Top = 130, FirstNet = 250, NetGap = 34;

    public static string Svg(CircuitDesign d, IReadOnlyList<CheckOutcome> outcomes)
    {
        var parts = d.Parts.Where(p => !p.Type.Equals("ground", StringComparison.OrdinalIgnoreCase)).ToList();
        var nets = Power.Nets(d).Nets.Where(n => n.Count > 1).ToList();
        bool Grounded(IReadOnlyList<string> net) => net.Any(x => d.Parts.Any(p => p.Type.Equals("ground", StringComparison.OrdinalIgnoreCase) && x == p.Id + ".G"));
        nets = nets.OrderBy(n => Grounded(n) ? 1 : 0).ToList();
        var width = Math.Max(640, parts.Count * Slot + 80);
        var bottom = FirstNet + nets.Count * NetGap + 30;
        var height = bottom + 30 + outcomes.Count * 22 + (Power.Dangerous(d) ? 30 : 0);
        var s = new StringBuilder($"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{width}\" height=\"{height}\" viewBox=\"0 0 {width} {height}\" font-family=\"sans-serif\" font-size=\"13\">\n" +
            $"<rect width=\"{width}\" height=\"{height}\" fill=\"#fff\"/>\n<text x=\"20\" y=\"30\" font-size=\"19\" font-weight=\"bold\">{E(d.Name)}</text>\n");
        var pins = new Dictionary<string, double>();
        for (var i = 0; i < parts.Count; i++)
        {
            var p = parts[i];
            var names = Power.Kinds[p.Type].Pins;
            double cx = 40 + i * Slot + Slot / 2.0;
            var spread = names.Length == 2 ? 80 : 120;
            for (var j = 0; j < names.Length; j++)
            {
                var x = cx - spread / 2.0 + spread * j / (names.Length - 1.0);
                pins[$"{p.Id}.{names[j]}"] = x;
                s.Append($"<path d=\"M{N(x)} {Top}V{Top + 45}\" stroke=\"#222\" fill=\"none\"/>\n<text x=\"{N(x + 3)}\" y=\"{Top + 42}\" font-size=\"10\" fill=\"#666\">{E(names[j])}</text>\n");
            }
            s.Append(Symbol(p, cx, spread));
            s.Append($"<text x=\"{N(cx)}\" y=\"62\" text-anchor=\"middle\" font-weight=\"bold\">{E(p.Id)}</text>\n" +
                     $"<text x=\"{N(cx)}\" y=\"79\" text-anchor=\"middle\" fill=\"#555\">{E(Label(p))}</text>\n");
        }
        for (var k = 0; k < nets.Count; k++)
        {
            var y = FirstNet + k * NetGap;
            var xs = nets[k].Where(pins.ContainsKey).Select(n => pins[n]).OrderBy(x => x).ToList();
            if (xs.Count == 0) continue;
            var color = Grounded(nets[k]) ? "#111" : "#0a7d3b";
            foreach (var x in xs) s.Append($"<path d=\"M{N(x)} {Top + 45}V{y}\" stroke=\"{color}\" fill=\"none\"/>\n<circle cx=\"{N(x)}\" cy=\"{y}\" r=\"3.5\" fill=\"{color}\"/>\n");
            if (xs.Count > 1) s.Append($"<path d=\"M{N(xs[0])} {y}H{N(xs[^1])}\" stroke=\"{color}\" stroke-width=\"1.6\" fill=\"none\"/>\n");
            if (Grounded(nets[k]))
                s.Append($"<path d=\"M{N(xs[0])} {y}v12m-12 0h24m-19 5h14m-9 5h4\" stroke=\"#111\" fill=\"none\"/>\n");
        }
        var line = bottom + 20;
        if (Power.Dangerous(d))
        {
            s.Append($"<text x=\"20\" y=\"{line}\" fill=\"#b00020\" font-weight=\"bold\">TENSIONE PERICOLOSA: solo simulazione. Il circuito vero va fatto controllare da un elettricista.</text>\n");
            line += 30;
        }
        foreach (var o in outcomes)
        {
            s.Append($"<text x=\"20\" y=\"{line}\" fill=\"{(o.Passed ? "#0a7d3b" : "#b00020")}\">{(o.Passed ? "OK" : "NO")}  {E(o.Description)} (simulato: {E(o.Observed)})</text>\n");
            line += 22;
        }
        return s.Append("</svg>\n").ToString();
    }

    /// <summary>A circuit with a board: a box for the board and each part, only the pins that are wired.</summary>
    public static string Wired(CircuitDesign d)
    {
        var nets = Assembly.Nets(d).Where(n => n.Count > 1).ToList();
        var used = nets.SelectMany(n => n).ToList();
        var boxes = new List<(string Id, string Label)>();
        if (d.Board is { } board) boxes.Add((board, "scheda"));
        boxes.AddRange(d.Parts.Select(p => (p.Id, $"{p.Type} {p.Value}".Trim())));
        var body = new StringBuilder();
        var pins = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        var left = 20.0;
        foreach (var (id, label) in boxes)
        {
            var mine = used.Where(e => e.StartsWith(id + ".", StringComparison.OrdinalIgnoreCase)).ToList();
            var w = Math.Max(Math.Max(90, mine.Count * 46), Math.Min(label.Length, 28) * 7.5 + 20);
            body.Append($"<rect x=\"{N(left)}\" y=\"50\" width=\"{N(w)}\" height=\"80\" rx=\"4\" fill=\"#f4f4f4\" stroke=\"#222\"/>\n" +
                        $"<text x=\"{N(left + w / 2)}\" y=\"76\" text-anchor=\"middle\" font-weight=\"bold\">{E(id)}</text>\n" +
                        $"<text x=\"{N(left + w / 2)}\" y=\"94\" text-anchor=\"middle\" fill=\"#555\">{E(label)}</text>\n");
            for (var j = 0; j < mine.Count; j++)
            {
                var x = left + w * (j + 0.5) / mine.Count;
                pins[mine[j]] = x;
                body.Append($"<text x=\"{N(x)}\" y=\"124\" text-anchor=\"middle\" font-size=\"10\" fill=\"#666\">{E(mine[j][(id.Length + 1)..])}</text>\n");
            }
            left += w + 30;
        }
        for (var k = 0; k < nets.Count; k++)
        {
            var y = 165 + k * NetGap;
            var xs = nets[k].Where(pins.ContainsKey).Select(n => pins[n]).OrderBy(x => x).ToList();
            var color = nets[k].Any(x => x.Contains(".GND", StringComparison.OrdinalIgnoreCase)) ? "#111" : Colors[k % Colors.Length];
            foreach (var x in xs) body.Append($"<path d=\"M{N(x)} 130V{y}\" stroke=\"{color}\" fill=\"none\"/>\n<circle cx=\"{N(x)}\" cy=\"{y}\" r=\"3.5\" fill=\"{color}\"/>\n");
            if (xs.Count > 1) body.Append($"<path d=\"M{N(xs[0])} {y}H{N(xs[^1])}\" stroke=\"{color}\" stroke-width=\"1.6\" fill=\"none\"/>\n");
        }
        var (width, height) = (N(left - 10), 165 + nets.Count * NetGap);
        return $"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{width}\" height=\"{height}\" viewBox=\"0 0 {width} {height}\" font-family=\"sans-serif\" font-size=\"13\">\n{body}</svg>\n";
    }

    private static readonly string[] Colors = { "#0a7d3b", "#1565c0", "#b26a00", "#7b1fa2", "#c2185b", "#00798a" };

    private static string Label(CircuitPart p)
    {
        var v = p.Value ?? "";
        return p.Type.ToLowerInvariant() switch
        {
            "vdc" => v + " V",
            "vac" => $"{v} V~ {(p.Props.TryGetValue("frequency", out var f) ? f : "50")} Hz",
            "pwm" => $"PWM {v} Hz",
            "resistor" => v + " Ω",
            "capacitor" => v + "F",
            "inductor" => v + "H",
            "transformer" => "1 : " + v,
            "buck" or "boost" or "buckboost" => $"{p.Type} → {v} V",
            "zener" => $"zener {v} V",
            _ => p.Type,
        };
    }

    private static string Symbol(CircuitPart p, double cx, double spread)
    {
        const int y = Top;
        double l = cx - spread / 2, r = cx + spread / 2;
        string Path(string d) => $"<path d=\"{d}\" stroke=\"#222\" stroke-width=\"1.6\" fill=\"none\"/>\n";
        // Four turns; the bumps face the iron core.
        string Coil(double from, double x, int side) => Path($"M{N(x)} {N(from)}" + string.Concat(Enumerable.Repeat($"a7 7 0 0 {side} 0 14", 4)));
        switch (p.Type.ToLowerInvariant())
        {
            case "resistor":
                return Path($"M{N(l)} {y}H{N(cx - 24)}l4 -9l8 18l8 -18l8 18l8 -18l8 18l4 -9H{N(r)}");
            case "capacitor":
                return Path($"M{N(l)} {y}H{N(cx - 5)}M{N(cx - 5)} {y - 15}v30M{N(cx + 5)} {y - 15}v30M{N(cx + 5)} {y}H{N(r)}");
            case "inductor":
                return Path($"M{N(l)} {y}H{N(cx - 28)}" + string.Concat(Enumerable.Repeat("a7 7 0 0 1 14 0", 4)) + $"H{N(r)}");
            case "diode" or "schottky" or "zener":
                return Path($"M{N(l)} {y}H{N(cx - 10)}l0 -11l18 11l-18 11v-11M{N(cx + 8)} {y - 11}v22M{N(cx + 8)} {y}H{N(r)}");
            case "vdc" or "vac" or "pwm":
                var mark = p.Type.ToLowerInvariant() switch
                {
                    "vac" => Path($"M{N(cx - 11)} {y}q5.5 -14 11 0t11 0"),
                    "pwm" => Path($"M{N(cx - 11)} {y + 6}v-12h11v12h11v-12"),
                    _ => Path($"M{N(cx - 14)} {y}h10m-5 -5v10M{N(cx + 4)} {y}h10"),
                };
                return $"<circle cx=\"{N(cx)}\" cy=\"{y}\" r=\"20\" fill=\"none\" stroke=\"#222\" stroke-width=\"1.6\"/>\n" +
                       Path($"M{N(l)} {y}H{N(cx - 20)}M{N(cx + 20)} {y}H{N(r)}") + mark;
            case "transformer":
                return Coil(y - 28, cx - 12, 1) + Coil(y - 28, cx + 12, 0) + Path($"M{N(cx - 2)} {y - 30}v60M{N(cx + 2)} {y - 30}v60" +
                    $"M{N(l)} {y}V{y - 28}H{N(cx - 12)}M{N(l + spread / 3)} {y}V{y + 28}H{N(cx - 12)}" +
                    $"M{N(r - spread / 3)} {y}V{y - 28}H{N(cx + 12)}M{N(r)} {y}V{y + 28}H{N(cx + 12)}");
            default:
                // Modules, bridge and mosfet: a box with its name, the pins written under it.
                return $"<rect x=\"{N(l - 10)}\" y=\"{y - 28}\" width=\"{N(spread + 20)}\" height=\"56\" rx=\"4\" fill=\"#f4f4f4\" stroke=\"#222\"/>\n" +
                       $"<text x=\"{N(cx)}\" y=\"{y + 5}\" text-anchor=\"middle\">{E(p.Type)}</text>\n";
        }
    }

    private static string N(double v) => v.ToString("0.#", CultureInfo.InvariantCulture);
    private static string E(string s) => SecurityElement.Escape(new string(s.Where(c => !char.IsControl(c)).Take(160).ToArray()))!;
}
