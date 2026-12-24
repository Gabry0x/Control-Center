using System.Globalization;
using System.Security;
using System.Text;
using System.Text.RegularExpressions;

namespace PcControlCenter.Core.Circuits;

/// <summary>
/// Two drawings of a circuit. <c>Svg</c> is the electrical schematic (standard symbols, see Classic.cs). <c>Wired</c> is
/// for building it: the board (or the sources) on the left, the parts drawn as they look on the right, and between them
/// one coloured wire for each net. Every pin has its own height and every net its own vertical track, so two wires never
/// lie on each other, whatever the circuit; at each end a label says where the wire goes.
/// </summary>
public static partial class Schematic
{
    private const int Row = 44, Track = 20, Labels = 92, Margin = 20, LeftWidth = 170, RightWidth = 210;

    public static string Svg(CircuitDesign d, IReadOnlyList<CheckOutcome> outcomes) => Electrical(d, outcomes, title: true);

    /// <summary>The electrical schematic without title and outcomes, for a page that writes them itself.</summary>
    public static string Plain(CircuitDesign d) => Electrical(d, Array.Empty<CheckOutcome>(), title: false);

    public static string Wired(CircuitDesign d) => Draw(d, Array.Empty<CheckOutcome>(), title: false);

    private sealed record Pin(string End, string Name, double X, double Y, bool Left);

    private static string Draw(CircuitDesign d, IReadOnlyList<CheckOutcome> outcomes, bool title)
    {
        var spice = d.Board == Power.Board;
        bool IsGround(CircuitPart p) => p.Type.Equals("ground", StringComparison.OrdinalIgnoreCase);
        var nets = Assembly.Nets(d).Where(n => n.Count > 1).ToList();
        var used = nets.SelectMany(n => n).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var parts = d.Parts.Where(p => !IsGround(p)).ToList();
        var sources = spice ? parts.Where(p => p.Type is "vdc" or "vac" or "pwm").ToList() : new List<CircuitPart>();
        var right = parts.Except(sources).ToList();

        var channel = Labels * 2 + Math.Max(1, nets.Count) * Track;
        double leftEdge = Margin + LeftWidth, rightEdge = leftEdge + channel;
        var top = title ? 56 : 16;
        var width = rightEdge + RightWidth + Margin;

        var body = new StringBuilder();
        var pins = new Dictionary<string, Pin>(StringComparer.OrdinalIgnoreCase);

        // Left: the board with the pins in use, or the sources. Their pins are half a row off the ones on the right.
        double leftY = top;
        if (!spice && d.Board is { } board)
        {
            var mine = Circuit.BoardPins(board).Where(p => used.Contains($"{board}.{p}")).ToList();
            var first = Snap(leftY + 66, Row / 2);
            var height = Math.Max(150, first + Math.Max(0, mine.Count - 1) * Row + 30 - leftY);
            body.Append(BoardShape(board, Margin, leftY, height));
            for (var i = 0; i < mine.Count; i++)
            {
                var y = first + i * Row;
                pins[$"{board}.{mine[i]}"] = new Pin($"{board}.{mine[i]}", mine[i], leftEdge, y, true);
                body.Append($"<rect x=\"{N(leftEdge - 12)}\" y=\"{N(y - 7)}\" width=\"14\" height=\"14\" rx=\"3\" fill=\"#f2c14e\" stroke=\"#7a5b10\"/>\n" +
                            Text(leftEdge - 18, y + 5, mine[i], 14, "#ffffff", "end", bold: true));
            }
            leftY += height + 24;
        }
        foreach (var p in sources)
            leftY = Part(body, pins, p, used, spice, leftEdge, leftY, left: true) + 20;

        double rightY = top;
        foreach (var p in right)
            rightY = Part(body, pins, p, used, spice, rightEdge, rightY, left: false) + 20;

        var wires = new StringBuilder();
        var dots = new StringBuilder();
        var tags = new StringBuilder();
        var bottom = Math.Max(leftY, rightY);
        var floor = bottom;
        var color = 0;
        for (var k = 0; k < nets.Count; k++)
        {
            var net = nets[k];
            var mine = net.Where(pins.ContainsKey).Select(e => pins[e]).OrderBy(p => p.Y).ToList();
            var ground = net.Any(x => x.Contains(".GND", StringComparison.OrdinalIgnoreCase) ||
                                      d.Parts.Any(p => IsGround(p) && x.Equals(p.Id + ".G", StringComparison.OrdinalIgnoreCase)));
            var supply = net.Any(x => x.Split('.', 2) is [_, "5V" or "5V.1" or "5V.2" or "3.3V" or "3V3" or "3V3.1" or "3V3.2" or "VBUS" or "VIN" or "VCC"]);
            var stroke = ground ? "#1f2937" : supply ? "#dc2626" : Palette[color++ % Palette.Length];
            if (mine.Count == 0) continue;
            var x = leftEdge + Labels + k * Track + Track / 2.0;
            var last = mine[^1].Y;
            // The ground symbol of a circuit without a board hangs under its wire.
            var symbol = spice && ground;
            if (symbol) { last = bottom + 6; floor = bottom + 40; }
            var path = new StringBuilder($"M{N(x)} {N(mine[0].Y)}V{N(last)}");
            foreach (var p in mine) path.Append($"M{N(p.X)} {N(p.Y)}H{N(x)}");
            wires.Append($"<path d=\"{path}\" stroke=\"#ffffff\" stroke-width=\"8\" fill=\"none\"/>\n" +
                         $"<path d=\"{path}\" stroke=\"{stroke}\" stroke-width=\"3.2\" stroke-linecap=\"round\" stroke-linejoin=\"round\" fill=\"none\"/>\n");
            if (symbol)
                wires.Append($"<path d=\"M{N(x - 13)} {N(last)}h26M{N(x - 8)} {N(last + 6)}h16M{N(x - 3)} {N(last + 12)}h6\" stroke=\"{stroke}\" stroke-width=\"3\" fill=\"none\"/>\n");
            foreach (var p in mine)
            {
                dots.Append($"<circle cx=\"{N(p.X)}\" cy=\"{N(p.Y)}\" r=\"4\" fill=\"{stroke}\"/>\n");
                if (p.Y > mine[0].Y && (p.Y < last || symbol)) dots.Append($"<circle cx=\"{N(x)}\" cy=\"{N(p.Y)}\" r=\"5\" fill=\"{stroke}\"/>\n");
                var others = mine.Where(o => o != p).Select(o => Short(o, d.Board)).Distinct().ToList();
                var to = ground ? "GND" : others.Count == 0 ? "" : others.Count > 2 ? $"{others[0]}, {others[1]} +{others.Count - 2}" : string.Join(", ", others);
                if (to.Length > 0)
                    tags.Append(Text(p.Left ? p.X + 8 : p.X - 8, p.Y - 7, (p.Left ? "→ " : ground ? "" : "da ") + to, 12, stroke, p.Left ? "start" : "end", bold: true, halo: true));
            }
        }

        var footer = new StringBuilder();
        var line = floor + 14;
        void Note(string text, string fill, bool bold = false)
        {
            footer.Append(Text(Margin, line, text, 13, fill, "start", bold));
            width = Math.Max(width, Margin * 2 + text.Length * 7.4);
            line += 22;
        }
        if (title && Power.Dangerous(d)) Note("TENSIONE PERICOLOSA: solo simulazione. Il circuito vero va fatto controllare da un elettricista.", "#b00020", bold: true);
        foreach (var o in outcomes)
            Note($"{(o.Passed ? "OK" : "NO")}  {o.Description} (simulato: {o.Observed})", o.Passed ? "#0a7d3b" : "#b00020");
        var high = line + 4;

        return $"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{N(width)}\" height=\"{N(high)}\" viewBox=\"0 0 {N(width)} {N(high)}\" font-family=\"sans-serif\">\n" +
               $"<rect width=\"{N(width)}\" height=\"{N(high)}\" fill=\"#ffffff\"/>\n" +
               (title ? Text(Margin, 32, d.Name, 19, "#111827", "start", bold: true) : "") +
               body + wires + dots + tags + footer + "</svg>\n";
    }

    private static readonly string[] Palette = { "#15803d", "#1d4ed8", "#c2410c", "#7e22ce", "#0e7490", "#be185d", "#a16207", "#4d7c0f" };

    private static double Snap(double y, double phase) => Math.Ceiling((y - phase) / Row) * Row + phase;

    private static string Short(Pin p, string? board)
    {
        var dot = p.End.IndexOf('.');
        return board is not null && p.End[..dot].Equals(board, StringComparison.OrdinalIgnoreCase) ? "pin " + p.Name : $"{p.End[..dot]} {PinName(p.Name)}";
    }

    private static string BoardShape(string board, double x, double y, double height)
    {
        var (name, fill) = board.ToLowerInvariant() switch
        {
            "uno" => ("Arduino Uno", "#00878f"), "nano" => ("Arduino Nano", "#00878f"), "mega" => ("Arduino Mega", "#00878f"),
            "pico" => ("Pi Pico", "#166534"), "pico-w" => ("Pi Pico W", "#166534"),
            "esp32" => ("ESP32", "#1f2937"), "esp32-s3" => ("ESP32-S3", "#1f2937"), "esp32-c3" => ("ESP32-C3", "#1f2937"),
            _ => (board, "#1f2937"),
        };
        return $"<rect x=\"{N(x)}\" y=\"{N(y)}\" width=\"{LeftWidth}\" height=\"{N(height)}\" rx=\"12\" fill=\"{fill}\"/>\n" +
               $"<rect x=\"{N(x - 8)}\" y=\"{N(y + 46)}\" width=\"34\" height=\"30\" rx=\"3\" fill=\"#c9ced6\" stroke=\"#6b7280\"/>\n" +
               $"<rect x=\"{N(x + 22)}\" y=\"{N(y + height - 70)}\" width=\"46\" height=\"46\" rx=\"4\" fill=\"#111827\"/>\n" +
               Text(x + 14, y + 28, name, 17, "#ffffff", "start", bold: true);
    }

    /// <summary>One part with its pins towards the channel; returns where it ends.</summary>
    private static double Part(StringBuilder s, Dictionary<string, Pin> pins, CircuitPart p, HashSet<string> used, bool spice,
        double edge, double y, bool left)
    {
        var type = p.Type.ToLowerInvariant();
        var all = spice ? Power.Kinds.TryGetValue(p.Type, out var kind) ? kind.Pins : Array.Empty<string>() : Circuit.PinsOf(p.Type);
        var names = all.Length <= 4 ? all.ToList() : all.Where(n => used.Contains($"{p.Id}.{n}")).ToList();
        if (names.Count == 0) names = all.Take(2).ToList();
        var two = names.Count == 2;
        var step = two ? Row * 2 : Row;
        var width = left ? LeftWidth : RightWidth;
        var x0 = left ? edge - width : edge;
        var label = Label(p);
        s.Append(Text(x0 + (left ? 0 : 26), y + 15, p.Id, 15, "#111827", "start", bold: true));
        if (label.Length > 0) s.Append(Text(x0 + (left ? 0 : 26) + p.Id.Length * 10 + 10, y + 15, label, 14, "#374151", "start"));
        var first = Snap(y + 44, left ? Row / 2 : 0);
        var last = first + Math.Max(0, names.Count - 1) * step;
        var passive = two && type is "resistor" or "capacitor" or "capacitor-electrolytic" or "inductor" or "led" || two && IsDiode(type);
        var source = two && type is "vdc" or "vac" or "pwm";
        // Body centre: passives are drawn between their two legs.
        double cx = left ? edge - 62 : edge + 62, cy = (first + last) / 2;
        for (var i = 0; i < names.Count; i++)
        {
            var py = first + i * step;
            pins[$"{p.Id}.{names[i]}"] = new Pin($"{p.Id}.{names[i]}", names[i], edge, py, left);
            var inner = passive || source ? cx : left ? edge - 34 : edge + 34;
            var leg = passive || source ? $"M{N(edge)} {N(py)}H{N(inner)}V{N(cy + (i == 0 ? -26 : 26))}" : $"M{N(edge)} {N(py)}H{N(inner)}";
            s.Append($"<path d=\"{leg}\" stroke=\"#8b949e\" stroke-width=\"4\" fill=\"none\"/>\n");
            if (passive || source) s.Append(Text(left ? edge - 14 : edge + 14, py - 6, PinName(names[i]), 11, "#6b7280", left ? "end" : "start"));
        }
        if (passive) s.Append(Passive(p, type, cx, cy, names));
        else if (source) s.Append(Source(type, cx, cy));
        else
        {
            var bx = left ? x0 + 10 : edge + 30;
            var bw = width - 40;
            var high = Math.Max(last - first + 36, 64);
            var by = first - 18;
            s.Append(Module(type, bx, by, bw, high));
            for (var i = 0; i < names.Count; i++)
                s.Append(Text(left ? bx + bw - 10 : bx + 10, first + i * step + 5, PinName(names[i]), 13, ModuleInk(type), left ? "end" : "start", bold: true));
            last = by + high;
            return last;
        }
        return last + 26;
    }

    private static bool IsDiode(string type) => type is "diode" or "schottky" or "zener" || type.StartsWith("diode-", StringComparison.Ordinal) || type.StartsWith("zener-", StringComparison.Ordinal);

    private static string PinName(string n) => n == "-" ? "−" : n;

    private static string Passive(CircuitPart p, string type, double cx, double cy, IReadOnlyList<string> names)
    {
        var s = new StringBuilder();
        string Box(double w, double h, double r, string fill, string line) =>
            $"<rect x=\"{N(cx - w / 2)}\" y=\"{N(cy - h / 2)}\" width=\"{N(w)}\" height=\"{N(h)}\" rx=\"{N(r)}\" fill=\"{fill}\" stroke=\"{line}\" stroke-width=\"1.5\"/>\n";
        string Stripe(double at, string fill, double h = 5, double w = 26) =>
            $"<rect x=\"{N(cx - w / 2)}\" y=\"{N(cy + at)}\" width=\"{N(w)}\" height=\"{N(h)}\" fill=\"{fill}\"/>\n";
        var big = "";
        switch (type)
        {
            case "resistor":
                s.Append(Box(26, 56, 10, "#e8d3a6", "#8a6d3b"));
                if (Power.Number(p.Value) is { } ohm && Assembly.ColorCode(ohm) is { } code)
                {
                    var bands = code.Split(' ');
                    for (var i = 0; i < bands.Length; i++) s.Append(Stripe(i == 3 ? 15 : -20 + i * 9, BandColors.GetValueOrDefault(bands[i], "#8a6d3b")));
                }
                big = Quantity(p.Value, "Ω");
                break;
            case "capacitor":
                s.Append($"<ellipse cx=\"{N(cx)}\" cy=\"{N(cy)}\" rx=\"20\" ry=\"28\" fill=\"#f59e0b\" stroke=\"#92400e\" stroke-width=\"1.5\"/>\n");
                big = Quantity(p.Value, "F");
                break;
            case "capacitor-electrolytic":
                s.Append(Box(34, 56, 6, "#1e3a8a", "#0f172a"));
                s.Append($"<rect x=\"{N(cx - 17)}\" y=\"{N(cy + 12)}\" width=\"34\" height=\"14\" fill=\"#cbd5e1\"/>\n" + Text(cx, cy + 23, "−", 14, "#0f172a", "middle", bold: true) +
                         Text(cx, cy - 12, "+", 14, "#ffffff", "middle", bold: true));
                big = Quantity(p.Value, "F");
                break;
            case "inductor":
                s.Append(Box(28, 56, 12, "#3f6212", "#1a2e05"));
                for (var i = -18; i <= 18; i += 9) s.Append($"<path d=\"M{N(cx - 14)} {N(cy + i + 3)}l28 -6\" stroke=\"#f59e0b\" stroke-width=\"3\" fill=\"none\"/>\n");
                big = Quantity(p.Value, "H");
                break;
            case "led":
                var color = (p.Value ?? "").ToLowerInvariant() switch
                {
                    "green" => "#22c55e", "blue" => "#3b82f6", "yellow" => "#facc15", "white" => "#f3f4f6", "orange" => "#fb923c", _ => "#ef4444",
                };
                s.Append($"<circle cx=\"{N(cx)}\" cy=\"{N(cy)}\" r=\"27\" fill=\"{color}\" stroke=\"#374151\" stroke-width=\"2\"/>\n" +
                         $"<circle cx=\"{N(cx - 9)}\" cy=\"{N(cy - 9)}\" r=\"7\" fill=\"#ffffff\" opacity=\"0.6\"/>\n");
                break;
            default:
                // Diodes: the band marks the cathode, on the side of that pin.
                var down = names[0].Equals("A", StringComparison.OrdinalIgnoreCase);
                s.Append(Box(24, 54, 6, "#1f2937", "#030712") + Stripe(down ? 14 : -21, "#d1d5db", 7, 24));
                big = p.Type.Contains('-') ? p.Type[(p.Type.IndexOf('-') + 1)..].ToUpperInvariant() : type == "zener" ? Quantity(p.Value, "V") : "";
                break;
        }
        if (big.Length > 0) s.Append(Text(cx + 34, cy + 6, big, 17, "#111827", "start", bold: true, halo: true));
        return s.ToString();
    }

    private static readonly Dictionary<string, string> BandColors = new()
    {
        ["nero"] = "#111111", ["marrone"] = "#7c4a1e", ["rosso"] = "#dc2626", ["arancione"] = "#f97316", ["giallo"] = "#facc15",
        ["verde"] = "#16a34a", ["blu"] = "#2563eb", ["viola"] = "#7c3aed", ["grigio"] = "#9ca3af", ["bianco"] = "#f9fafb", ["oro"] = "#b8860b",
    };

    private static string Source(string type, double cx, double cy)
    {
        var mark = type switch
        {
            "vac" => $"<path d=\"M{N(cx - 15)} {N(cy)}q7.5 -18 15 0t15 0\"",
            "pwm" => $"<path d=\"M{N(cx - 15)} {N(cy + 8)}v-16h15v16h15v-16\"",
            _ => $"<path d=\"M{N(cx - 7)} {N(cy - 9)}h14m-7 -7v14M{N(cx - 7)} {N(cy + 11)}h14\"",
        };
        return $"<circle cx=\"{N(cx)}\" cy=\"{N(cy)}\" r=\"28\" fill=\"#fef3c7\" stroke=\"#92400e\" stroke-width=\"2\"/>\n" +
               mark + " stroke=\"#111827\" stroke-width=\"2.4\" fill=\"none\"/>\n";
    }

    private static string ModuleInk(string type) => type.StartsWith("pushbutton", StringComparison.Ordinal) || type is "transformer" or "slide-switch" ? "#111827" : "#ffffff";

    /// <summary>A part with several pins: a card in its own colour, with a picture of what it is on the far side.</summary>
    private static string Module(string type, double x, double y, double w, double h)
    {
        var fill = type switch
        {
            _ when type.StartsWith("lcd", StringComparison.Ordinal) => "#166534",
            _ when type.StartsWith("pushbutton", StringComparison.Ordinal) || type is "slide-switch" => "#d1d5db",
            "transformer" => "#e5e7eb",
            "servo" => "#1d4ed8",
            "hc-sr04" or "potentiometer" => "#1e3a8a",
            "dht22" => "#475569",
            _ => "#1f2937",
        };
        var s = new StringBuilder($"<rect x=\"{N(x)}\" y=\"{N(y)}\" width=\"{N(w)}\" height=\"{N(h)}\" rx=\"9\" fill=\"{fill}\" stroke=\"#111827\"/>\n");
        double cx = x + w - 45, cy = y + h / 2;
        void Circle(double px, double py, double r, string color, string line = "#111827") =>
            s.Append($"<circle cx=\"{N(px)}\" cy=\"{N(py)}\" r=\"{N(r)}\" fill=\"{color}\" stroke=\"{line}\" stroke-width=\"2\"/>\n");
        if (type.StartsWith("pushbutton", StringComparison.Ordinal)) { Circle(cx, cy, 22, "#9ca3af"); Circle(cx, cy, 14, "#dc2626"); }
        else if (type == "potentiometer") { Circle(cx, cy, 24, "#e5e7eb"); s.Append($"<path d=\"M{N(cx)} {N(cy)}l13 -16\" stroke=\"#111827\" stroke-width=\"4\"/>\n"); }
        else if (type == "buzzer") { Circle(cx, cy, 27, "#030712", "#9ca3af"); Circle(cx, cy, 6, "#4b5563"); }
        else if (type == "servo") { Circle(cx + 6, cy, 15, "#e5e7eb"); s.Append($"<rect x=\"{N(cx - 36)}\" y=\"{N(cy - 5)}\" width=\"44\" height=\"10\" rx=\"5\" fill=\"#f9fafb\" stroke=\"#111827\"/>\n"); }
        else if (type == "hc-sr04") { Circle(cx - 18, cy, 17, "#9ca3af"); Circle(cx + 20, cy, 17, "#9ca3af"); }
        else if (type.StartsWith("lcd", StringComparison.Ordinal) || type.StartsWith("ssd", StringComparison.Ordinal) || type.StartsWith("epaper", StringComparison.Ordinal) || type == "ili9341")
            s.Append($"<rect x=\"{N(x + 52)}\" y=\"{N(y + 8)}\" width=\"{N(w - 60)}\" height=\"{N(h - 16)}\" rx=\"4\" fill=\"#a3e635\" stroke=\"#14532d\"/>\n");
        else if (type == "opamp")
            s.Append($"<path d=\"M{N(cx - 22)} {N(cy - 26)}L{N(cx + 26)} {N(cy)}L{N(cx - 22)} {N(cy + 26)}Z\" fill=\"#f9fafb\" stroke=\"#9ca3af\" stroke-width=\"2\"/>\n");
        else if (type is "npn" or "pnp")
            s.Append($"<path d=\"M{N(cx - 18)} {N(cy + 6)}a18 20 0 0 1 36 0v8h-36z\" fill=\"#030712\" stroke=\"#9ca3af\" stroke-width=\"2\"/>\n" +
                     $"<path d=\"M{N(cx - 10)} {N(cy + 14)}v14M{N(cx)} {N(cy + 14)}v14M{N(cx + 10)} {N(cy + 14)}v14\" stroke=\"#9ca3af\" stroke-width=\"3\"/>\n");
        else if (type == "dcmotor") { Circle(cx, cy, 26, "#e5e7eb"); s.Append(Text(cx, cy + 7, "M", 20, "#111827", "middle", bold: true)); }
        else if (type == "speaker") { Circle(cx, cy, 26, "#e5e7eb"); Circle(cx, cy, 10, "#374151"); }
        else if (type == "transformer")
            for (var i = -18; i <= 18; i += 12) { Circle(cx - 14, cy + i, 7, "none", "#b45309"); Circle(cx + 14, cy + i, 7, "none", "#b45309"); }
        return s.ToString();
    }

    /// <summary>"4.7k" → "4,7 kΩ"; what is not a number stays as written.</summary>
    public static string Quantity(string? value, string unit)
    {
        var v = value?.Trim() ?? "";
        if (Amount().Match(v) is not { Success: true } m) return v;
        var prefix = m.Groups[2].Value switch { "u" => "µ", "meg" => "M", "K" => "k", var other => other };
        return $"{m.Groups[1].Value.Replace('.', ',')} {prefix}{unit}";
    }

    [GeneratedRegex(@"^(\d+(?:[.,]\d+)?)\s*(meg|M|k|K|m|u|µ|n|p)?\s*(?:V|F|H|Ω|ohm)?$")]
    private static partial Regex Amount();

    /// <summary>What it is, in words; resistors and the like have their value written beside the drawing too.</summary>
    private static string Label(CircuitPart p)
    {
        var v = p.Value?.Trim() ?? "";
        var kind = Assembly.Kind(p);
        return p.Type.ToLowerInvariant() switch
        {
            "resistor" or "speaker" => $"{kind} {Quantity(v, "Ω")}",
            "npn" or "pnp" or "opamp" => $"{kind} {Amplifiers.Model(p.Type, p.Value)}",
            "regulator" or "regulator-adj" => SpiceParts.Regulator(p.Value) ?? v,
            "relay" => $"{kind}, bobina {Quantity(v, "Ω")}",
            "dcmotor" => $"{kind} {Quantity(v, "V")}",
            "idc" => Quantity(v, "A"),
            "capacitor" => $"{kind} {Quantity(v, "F")}",
            "capacitor-electrolytic" => $"Elettrolitico {Quantity(v, "F")}",
            "inductor" => $"{kind} {Quantity(v, "H")}",
            "potentiometer" => $"{kind} {Quantity(v, "Ω")}",
            "vdc" => v + " V",
            "vac" => $"{Quantity(v, "V")}~ {Quantity(p.Props.TryGetValue("frequency", out var f) ? f : "50", "Hz")}",
            "pwm" => $"PWM {v} Hz",
            "transformer" => $"{kind} 1 : {v}",
            "buck" or "boost" or "buckboost" => $"{p.Type} → {v} V",
            "zener" => $"Zener {v} V",
            "bridge" => "Ponte raddrizzatore",
            _ => kind,
        };
    }

    private static string Text(double x, double y, string text, int size, string fill, string anchor, bool bold = false, bool halo = false) =>
        $"<text x=\"{N(x)}\" y=\"{N(y)}\" font-size=\"{size}\" fill=\"{fill}\" text-anchor=\"{anchor}\"" + (bold ? " font-weight=\"bold\"" : "") +
        (halo ? " stroke=\"#ffffff\" stroke-width=\"4\" paint-order=\"stroke\"" : "") + $">{E(text)}</text>\n";

    private static string N(double v) => v.ToString("0.#", CultureInfo.InvariantCulture);
    private static string E(string s) => SecurityElement.Escape(new string(s.Where(c => !char.IsControl(c)).Take(160).ToArray()))!;
}
