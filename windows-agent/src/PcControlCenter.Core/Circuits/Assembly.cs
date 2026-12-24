using System.Globalization;
using System.Net;
using System.Text;

namespace PcControlCenter.Core.Circuits;

public sealed record ShoppingItem(int Count, string Name);

public sealed record AssemblyPlan(IReadOnlyList<ShoppingItem> Shopping, IReadOnlyList<string> Place, IReadOnlyList<string> Wires, string? NoSteps);

/// <summary>
/// The shopping list and the steps on a breadboard, worked out from the design itself (no model): every leg gets its
/// own row and jumpers join the rows of the same net, which is always right whatever the circuit.
/// </summary>
public static class Assembly
{
    private static readonly Dictionary<string, string> Names = new(StringComparer.OrdinalIgnoreCase)
    {
        ["resistor"] = "Resistenza", ["capacitor"] = "Condensatore", ["capacitor-electrolytic"] = "Condensatore elettrolitico",
        ["inductor"] = "Induttanza", ["led"] = "LED", ["rgb-led"] = "LED RGB", ["diode"] = "Diodo", ["schottky"] = "Diodo Schottky",
        ["zener"] = "Diodo zener", ["pushbutton"] = "Pulsante", ["pushbutton-6mm"] = "Pulsante 6 mm", ["potentiometer"] = "Potenziometro",
        ["buzzer"] = "Buzzer", ["servo"] = "Servomotore", ["stepper-motor"] = "Motore passo-passo", ["slide-switch"] = "Interruttore a slitta",
        ["nmos"] = "MOSFET a canale N", ["npn"] = "Transistor NPN", ["pnp"] = "Transistor PNP", ["opamp"] = "Operazionale", ["speaker"] = "Altoparlante",
        ["pmos"] = "MOSFET a canale P", ["njf"] = "JFET a canale N", ["regulator"] = "Regolatore", ["regulator-adj"] = "Regolatore regolabile",
        ["ne555"] = "Integrato NE555", ["idc"] = "Generatore di corrente", ["dcmotor"] = "Motore DC", ["optocoupler"] = "Fotoaccoppiatore", ["bridge"] = "Ponte raddrizzatore", ["transformer"] = "Trasformatore", ["buck"] = "Modulo DC-DC riduttore (buck)",
        ["boost"] = "Modulo DC-DC elevatore (boost)", ["buckboost"] = "Modulo DC-DC buck-boost", ["vdc"] = "Alimentatore o batteria",
        ["vac"] = "Sorgente alternata", ["pwm"] = "Generatore di onda quadra", ["power-supply"] = "Alimentatore da banco",
        ["signal-generator"] = "Generatore di segnali", ["instr-voltmeter"] = "Voltmetro (o multimetro)", ["instr-ammeter"] = "Amperometro (o multimetro)",
        ["relay"] = "Relè", ["lcd1602-i2c"] = "Display LCD 16x2 I2C", ["lcd2004-i2c"] = "Display LCD 20x4 I2C", ["ssd1306-i2c-4pin"] = "Display OLED I2C",
        ["dht22"] = "Sensore DHT22", ["hc-sr04"] = "Sensore di distanza HC-SR04", ["pir-motion-sensor"] = "Sensore di movimento PIR",
        ["motor-driver-l293d"] = "Integrato L293D", ["a4988"] = "Driver A4988", ["74hc595"] = "Integrato 74HC595",
    };

    private static readonly Dictionary<string, string> Boards = new(StringComparer.OrdinalIgnoreCase)
    {
        ["uno"] = "Arduino Uno", ["nano"] = "Arduino Nano", ["mega"] = "Arduino Mega", ["esp32"] = "ESP32 DevKit",
        ["esp32-s3"] = "ESP32-S3", ["esp32-c3"] = "ESP32-C3", ["pico"] = "Raspberry Pi Pico", ["pico-w"] = "Raspberry Pi Pico W",
    };

    /// <summary>Parts whose legs go straight into the breadboard.</summary>
    private static bool Plugs(string type) => type is "resistor" or "capacitor" or "capacitor-electrolytic" or "inductor" or "led" or "rgb-led"
        or "schottky" or "zener" or "potentiometer" or "buzzer" or "slide-switch" or "nmos" || type.StartsWith("diode") || type.StartsWith("zener-")
        || type.StartsWith("bjt-") || type.StartsWith("mosfet-") || type.StartsWith("reg-") || type.StartsWith("pushbutton") || type is "npn" or "pnp" or "pmos" or "njf" or "regulator" or "regulator-adj";

    /// <summary>Chips that straddle the middle gap; their pins are listed in the order they have on the chip.</summary>
    private static bool Chip(string type) => type.StartsWith("ic-74") || type is "74hc595" or "motor-driver-l293d" or "opamp" or "ne555";

    internal static string Kind(CircuitPart p)
    {
        if (Names.TryGetValue(p.Type, out var n)) return n;
        var model = p.Type[(p.Type.IndexOf('-') + 1)..].ToUpperInvariant();
        return p.Type switch
        {
            _ when p.Type.StartsWith("bjt-") => "Transistor " + model,
            _ when p.Type.StartsWith("mosfet-") => "MOSFET " + model,
            _ when p.Type.StartsWith("diode-") || p.Type.StartsWith("zener-") => "Diodo " + model,
            _ when p.Type.StartsWith("reg-") => "Regolatore " + model,
            _ when p.Type.StartsWith("opamp-") => "Operazionale " + model,
            _ when p.Type.StartsWith("ic-") => "Integrato " + model,
            _ => p.Type,
        };
    }

    internal static string Item(CircuitPart p)
    {
        var v = p.Value?.Trim() ?? "";
        var unit = p.Type switch
        {
            "resistor" or "speaker" or "potentiometer" or "relay" => "Ω", "idc" => " A", "capacitor" or "capacitor-electrolytic" => "F", "inductor" => "H", "vdc" or "zener" => " V",
            "vac" => " V", "pwm" => " Hz", "buck" or "boost" or "buckboost" => " V in uscita", _ => "",
        };
        if (p.Type is "regulator" or "regulator-adj") return $"{Kind(p)} {SpiceParts.Regulator(p.Value)}";
        if (p.Type == "dcmotor") return $"{Kind(p)} {Schematic.Quantity(v, "V")}";
        if (p.Type is "npn" or "pnp" or "opamp") return $"{Kind(p)} {Amplifiers.Model(p.Type, p.Value)}";
        // A small alternating source is the signal to amplify, not something to buy as a supply.
        if (p.Type == "vac" && Power.Number(v) is <= 2) return $"Segnale d'ingresso {Schematic.Quantity(v, "V")} (telefono, microfono o generatore)";
        if (p.Type == "led") return $"{Kind(p)} {Color(v)}".TrimEnd();
        if (p.Type == "transformer") return $"{Kind(p)} (rapporto 1 : {v})";
        return v.Length == 0 || unit.Length == 0 ? Kind(p) : $"{Kind(p)} {v.TrimEnd('V', 'F', 'H', 'Ω')}{unit}";
    }

    private static string Color(string c) => c.ToLowerInvariant() switch
    {
        "red" or "" => "rosso", "green" => "verde", "blue" => "blu", "yellow" => "giallo", "white" => "bianco", "orange" => "arancione", _ => c,
    };

    private static readonly string[] Bands = { "nero", "marrone", "rosso", "arancione", "giallo", "verde", "blu", "viola", "grigio", "bianco" };

    /// <summary>The colours of a 4-band resistor ("rosso rosso marrone oro" for 220 Ω); null when it has no such code.</summary>
    public static string? ColorCode(double ohm)
    {
        if (ohm < 10 || ohm >= 1e10) return null;
        var power = (int)Math.Floor(Math.Log10(ohm)) - 1;
        var digits = (int)Math.Round(ohm / Math.Pow(10, power));
        if (digits == 100) (digits, power) = (10, power + 1);
        if (Math.Abs(digits * Math.Pow(10, power) - ohm) > ohm * 1e-6) return null;
        return $"{Bands[digits / 10]} {Bands[digits % 10]} {Bands[power]} oro";
    }

    private static string Note(CircuitPart p) => p.Type switch
    {
        "led" => " La gamba lunga è l'anodo (A).",
        "capacitor-electrolytic" => " La striscia sul corpo segna il «−».",
        "resistor" when Power.Number(p.Value) is { } ohm && ColorCode(ohm) is { } bands => $" Fasce: {bands}.",
        _ when p.Type is "schottky" or "zener" || p.Type.StartsWith("diode") || p.Type.StartsWith("zener-") => " La fascia sul corpo è il catodo (C).",
        _ when p.Type.StartsWith("bjt-") || p.Type.StartsWith("mosfet-") || p.Type is "npn" or "pnp" or "nmos" or "pmos" or "njf" or "regulator" or "regulator-adj" || p.Type.StartsWith("reg-") =>
            " L'ordine delle gambe cambia da un modello all'altro: controlla il datasheet prima di infilarlo.",
        _ => "",
    };

    public static AssemblyPlan Plan(CircuitDesign d)
    {
        var spice = d.Board == Power.Board;
        var board = spice ? null : d.Board;
        var real = d.Parts.Where(p => p.Type is not "ground").ToList();
        var shopping = real.GroupBy(Item).Select(g => new ShoppingItem(g.Count(), g.Key)).ToList();
        if (board is not null)
        {
            shopping.Insert(0, new ShoppingItem(1, Boards.GetValueOrDefault(board, board)));
            shopping.Add(new ShoppingItem(1, "Cavo USB per la scheda"));
        }
        // Mains and other dangerous voltages are never built on a breadboard.
        if (Power.Dangerous(d))
            return new AssemblyPlan(shopping, Array.Empty<string>(), Array.Empty<string>(),
                "Questo circuito ha tensioni pericolose: non va montato su breadboard. Fallo progettare in sicurezza (fusibile, isolamento, contenitore) e montare da un elettricista.");

        var place = new List<string>();
        var at = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var row = 1;
        foreach (var p in real)
        {
            var pins = Pins(d, p);
            if (Chip(p.Type))
            {
                var half = pins.Length / 2;
                for (var i = 0; i < half; i++) at[$"{p.Id}.{pins[i]}"] = $"{row + i}d";
                for (var i = half; i < pins.Length; i++) at[$"{p.Id}.{pins[i]}"] = $"{row + pins.Length - 1 - i}g";
                place.Add($"{p.Id} ({Item(p)}): a cavallo del solco centrale, righe {row}–{row + half - 1}, piedino 1 in {row}e (la tacca verso la riga {row}).");
                row += half + 1;
            }
            else if (p.Type.StartsWith("pushbutton"))
            {
                (at[$"{p.Id}.1.l"], at[$"{p.Id}.2.l"]) = ($"{row}c", $"{row + 2}c");
                (at[$"{p.Id}.1.r"], at[$"{p.Id}.2.r"]) = ($"{row}h", $"{row + 2}h");
                place.Add($"{p.Id} ({Item(p)}): a cavallo del solco centrale, sulle righe {row} (contatto 1) e {row + 2} (contatto 2).");
                row += 4;
            }
            else if (Plugs(p.Type))
            {
                var holes = pins.Select((pin, i) => (pin, hole: $"{row + i * (pins.Length == 2 ? 3 : 1)}c")).ToList();
                foreach (var (pin, hole) in holes) at[$"{p.Id}.{pin}"] = hole;
                place.Add($"{p.Id} ({Item(p)}): " + string.Join(", ", holes.Select(h => pins.Length == 2 && h.pin is "1" or "2" ? $"una gamba in {h.hole}" : $"{h.pin} in {h.hole}")) + "." + Note(p));
                row = int.Parse(holes[^1].hole[..^1], CultureInfo.InvariantCulture) + 2;
            }
            else place.Add($"{p.Id} ({Item(p)}): resta fuori dalla breadboard, si collega con i ponticelli.");
        }

        var wires = new List<string>();
        foreach (var net in Nets(d))
        {
            var ground = net.Any(x => IsBoardPin(x, board, "GND") || x.Split('.') is [var id, "G"] && d.Parts.Any(p => p.Id == id && p.Type == "ground"));
            var ends = net.Where(x => !(d.Parts.FirstOrDefault(p => x.StartsWith(p.Id + ".", StringComparison.OrdinalIgnoreCase))?.Type == "ground"))
                .Select(x => Where(x, board, at)).Distinct().ToList();
            if (ground) wires.AddRange(ends.Select(e => $"Massa: {From(e)} alla striscia «−»."));
            else for (var i = 1; i < ends.Count; i++) wires.Add($"{char.ToUpperInvariant(From(ends[i - 1])[0])}{From(ends[i - 1])[1..]} {To(ends[i])}.");
        }
        shopping.Add(new ShoppingItem(1, row > 30 ? "Breadboard da 830 fori" : "Breadboard da 400 fori (o più grande)"));
        shopping.Add(new ShoppingItem(1, "Ponticelli maschio-maschio e maschio-femmina"));
        return new AssemblyPlan(shopping, place, wires, row > 63 ? "Il circuito non sta in una sola breadboard: continua le righe su una seconda." : null);
    }

    // "il pin 13" → "dal pin 13", "al pin 13".
    private static string From(string e) => e.StartsWith("il ", StringComparison.Ordinal) ? "dal " + e[3..] : "da " + e;
    private static string To(string e) => e.StartsWith("il ", StringComparison.Ordinal) ? "al " + e[3..] : "a " + e;

    private static string[] Pins(CircuitDesign d, CircuitPart p) =>
        d.Board != Power.Board ? Circuit.PinsOf(p.Type)
        // An op-amp is an 8-pin chip: the pins in the order of the datasheet (the dual ones use their first half).
        : p.Type.Equals("opamp", StringComparison.OrdinalIgnoreCase)
            ? Amplifiers.Model(p.Type, p.Value) == "LM741"
                ? new[] { "n.c.1", "IN-", "IN+", "V-", "n.c.5", "OUT", "V+", "n.c.8" }
                : new[] { "OUT", "IN-", "IN+", "V-", "n.c.5", "n.c.6", "n.c.7", "V+" }
        : Power.Kinds[p.Type].Pins;

    private static bool IsBoardPin(string end, string? board, string prefix) =>
        board is not null && end.StartsWith(board + ".", StringComparison.OrdinalIgnoreCase) && end[(board.Length + 1)..].StartsWith(prefix, StringComparison.OrdinalIgnoreCase);

    private static string Where(string end, string? board, IReadOnlyDictionary<string, string> at)
    {
        if (board is not null && end.StartsWith(board + ".", StringComparison.OrdinalIgnoreCase))
        {
            var pin = end[(board.Length + 1)..];
            var dot = pin.IndexOf('.');
            return $"il pin {(dot > 0 && pin.StartsWith("GND") ? "GND" : pin)} della scheda";
        }
        if (at.TryGetValue(end, out var hole))
            return $"un foro libero della riga {hole[..^1]}, lato {(hole[^1] <= 'e' ? "a–e" : "f–j")} ({end})";
        var cut = end.IndexOf('.');
        return $"il filo «{end[(cut + 1)..]}» di {end[..cut]}";
    }

    /// <summary>The pins joined together, board pins written "uno.13".</summary>
    internal static IEnumerable<IReadOnlyList<string>> Nets(CircuitDesign d)
    {
        if (d.Board == Power.Board)
        {
            // Every ground symbol is the same point.
            var nets = Power.Nets(d).Nets.Where(n => n.Count > 1).ToList();
            var grounded = nets.Where(n => n.Any(x => d.Parts.Any(p => p.Type == "ground" && x == p.Id + ".G"))).ToList();
            return nets.Except(grounded).Append(grounded.SelectMany(n => n).ToList()).Where(n => n.Count > 0);
        }
        var parent = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string Root(string x)
        {
            while (!parent[x].Equals(x, StringComparison.OrdinalIgnoreCase)) x = parent[x];
            return x;
        }
        foreach (var w in d.Wires)
        {
            if (Circuit.EndName(d, w.From) is not { } a || Circuit.EndName(d, w.To) is not { } b) continue;
            parent.TryAdd(a, a);
            parent.TryAdd(b, b);
            parent[Root(a)] = Root(b);
        }
        var found = parent.Keys.GroupBy(Root, StringComparer.OrdinalIgnoreCase).Select(g => g.ToList()).ToList();
        // All the ground pins of the board are one point.
        var masses = found.Where(n => n.Any(x => IsBoardPin(x, d.Board, "GND"))).ToList();
        if (masses.Count > 1) found = found.Except(masses).Append(masses.SelectMany(n => n).ToList()).ToList();
        return found;
    }

    public static string Html(CircuitDesign d, AssemblyPlan plan, IReadOnlyList<CheckOutcome> outcomes, string? notChecked)
    {
        static string E(string s) => WebUtility.HtmlEncode(s);
        var s = new StringBuilder("<!doctype html><html lang=\"it\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">" +
            $"<meta name=\"aurora-esito\" content=\"{(notChecked is null ? outcomes.Count(o => o.Passed) : 0)}/{(notChecked is null ? outcomes.Count : 0)}\">" +
            $"<title>{E(d.Name)}: montaggio</title><style>body{{font:17px/1.5 system-ui,sans-serif;max-width:720px;margin:24px auto;padding:0 16px}}" +
            "li{margin:6px 0}label{cursor:pointer}input:checked+span{opacity:.4;text-decoration:line-through}.warn{color:#b00020;font-weight:bold}.schema{border:1px solid #ddd;border-radius:8px;background:#fff}.schema svg{display:block;max-width:100%;height:auto}</style></head><body>\n");
        s.Append($"<h1>{E(d.Name)}</h1>\n");
        if (notChecked is not null) s.Append($"<p class=\"warn\">Attenzione: la simulazione non è stata controllata ({E(notChecked)}).</p>\n");
        else if (outcomes.Any(o => !o.Passed)) s.Append("<p class=\"warn\">Attenzione: la simulazione NON dà tutti i risultati attesi. Non comprare e non montare prima di averlo corretto.</p>\n");
        string List(IEnumerable<string> items) => "<ol>\n" + string.Concat(items.Select(i => $"<li><label><input type=\"checkbox\"> <span>{E(i)}</span></label></li>\n")) + "</ol>\n";
        if (notChecked is null && outcomes.Count > 0)
            s.Append("<h2>Risultato della simulazione</h2>\n<ul>\n").Append(string.Concat(outcomes.Select(o =>
                $"<li{(o.Passed ? "" : " class=\"warn\"")}>{(o.Passed ? "OK" : "NO")}: {E(o.Description)} ({E(o.Observed)})</li>\n"))).Append("</ul>\n");
        // The drawing fits the page (the app shows it alone, to zoom and drag); the outcomes are already written above.
        // The app shows this drawing alone, in a view where a height tied to the screen comes out as zero: keep the
        // drawing's own proportions whatever the page around it says.
        s.Append("<h2>Schema</h2>\n<div class=\"schema\">\n").Append(Schematic.Plain(d).Replace("<svg ", "<svg style=\"height:auto !important\" ")).Append("</div>\n");
        s.Append("<h2>Come si collegano i pezzi</h2>\n<div class=\"schema\">\n").Append(Schematic.Wired(d)).Append("</div>\n");
        s.Append("<h2>Lista della spesa</h2>\n").Append(List(plan.Shopping.Select(i => $"{i.Count} × {i.Name}")));
        if (plan.NoSteps is not null) s.Append($"<p class=\"warn\">{E(plan.NoSteps)}</p>\n");
        if (plan.Place.Count > 0)
        {
            s.Append("<h2>Montaggio</h2>\n<p>Monta con l'alimentazione staccata. Le righe della breadboard sono numerate; in ogni riga i fori a–e sono uniti tra loro, e così i fori f–j.</p>\n" +
                     "<h3>1. Infila i componenti</h3>\n").Append(List(plan.Place));
            s.Append("<h3>2. Collega i ponticelli</h3>\n").Append(List(plan.Wires));
            s.Append("<h3>3. Controlla e accendi</h3>\n").Append(List(new[]
            {
                "Ricontrolla ogni ponticello e il verso di LED, diodi e condensatori elettrolitici.",
                d.Board is null or Power.Board ? "Collega l'alimentazione per ultima." : "Collega il cavo USB e di' ad Aurora «carica il programma sulla scheda».",
            }));
        }
        return s.Append("</body></html>\n").ToString();
    }
}
