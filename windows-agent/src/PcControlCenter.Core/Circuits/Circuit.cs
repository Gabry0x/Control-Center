using System.Text.Json;
using System.Text.Json.Nodes;

namespace PcControlCenter.Core.Circuits;

public sealed record CircuitPart(string Id, string Type, string? Value)
{
    /// <summary>Other settings of the part ("waveform", "amplitude"…), only the ones the simulator knows.</summary>
    public IReadOnlyDictionary<string, string> Props { get; init; } = new Dictionary<string, string>();
}

/// <summary>A wire between two pins, each written "part.pin" ("R1.1", "uno.13").</summary>
public sealed record CircuitWire(string From, string To);

/// <summary>What the model writes: parts, wires and (with a board) the program. Never code that runs on the PC.</summary>
public sealed record CircuitDesign(string Name, string? Board, IReadOnlyList<CircuitPart> Parts, IReadOnlyList<CircuitWire> Wires, string? Sketch)
{
    /// <summary>What the simulation must show for the circuit to do what was asked.</summary>
    public IReadOnlyList<CircuitCheck> Checks { get; init; } = Array.Empty<CircuitCheck>();
}

/// <summary>
/// The parts Aurora can use, the checks on a design and the Velxio project (.vlx) made from it. Type and pin names are
/// the ones of the Velxio simulator.
/// </summary>
public static class Circuit
{
    private sealed record Kind(string[] Pins, string[]? Props = null, string? Value = null);

    private sealed record Board(string Kind, string Fqbn, string[] Pins)
    {
        public string Id { get; init; } = "";
    }

    private sealed record Catalog(Dictionary<string, Board> Boards, Dictionary<string, Kind> Parts);

    private static readonly Catalog All = Load();
    private static readonly Dictionary<string, Kind> Kinds = new(All.Parts, StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, Board> Boards =
        All.Boards.ToDictionary(b => b.Key, b => b.Value with { Id = b.Key }, StringComparer.OrdinalIgnoreCase);

    /// <summary>Names the model is likely to use for a part.</summary>
    private static readonly Dictionary<string, string> Aliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["voltmeter"] = "instr-voltmeter", ["ammeter"] = "instr-ammeter", ["pir"] = "pir-motion-sensor", ["ntc"] = "ntc-temperature-sensor",
        ["photoresistor"] = "photoresistor-sensor", ["oled-i2c"] = "ssd1306-i2c-4pin", ["lcd-i2c"] = "lcd1602-i2c", ["transistor"] = "bjt-2n2222",
        ["mosfet"] = "mosfet-irf540", ["l293d"] = "motor-driver-l293d", ["stepper"] = "stepper-motor",
    };

    private static Catalog Load()
    {
        using var stream = typeof(Circuit).Assembly.GetManifestResourceStream("circuits.json")!;
        return JsonSerializer.Deserialize<Catalog>(stream, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
    }

    /// <summary>The list for the model: "name[pins]{settings}".</summary>
    public static string PartList => string.Join("; ", Kinds.Select(k => $"{k.Key}[{string.Join(' ', k.Value.Pins)}]" +
        (k.Value.Value is { } v ? $" value={v}" : "") + (k.Value.Props is { } p && k.Value.Value is null ? $" props={string.Join(',', p)}" : "")));
    /// <summary>Board pins, ground and supply written once.</summary>
    public static string BoardList => string.Join("; ", Boards.Values.Select(b => $"{b.Id}[{string.Join(' ', b.Pins)}]"));

    /// <summary>The catalog's name for a part type; null when the simulator has no such part.</summary>
    public static string? TypeOf(string type)
    {
        if (Aliases.TryGetValue(type, out var real)) type = real;
        return Kinds.Keys.FirstOrDefault(k => k.Equals(type, StringComparison.OrdinalIgnoreCase));
    }

    public static string? Fqbn(CircuitDesign d) => d.Board is { } b && Boards.TryGetValue(b, out var board) ? board.Fqbn : null;

    /// <summary>Reads the model's answer; throws <see cref="FormatException"/> with words the model can act on.</summary>
    public static CircuitDesign Parse(string answer)
    {
        var from = answer.IndexOf('{');
        var to = answer.LastIndexOf('}');
        JsonObject? o = null;
        if (from >= 0 && to > from)
            try { o = JsonNode.Parse(answer[from..(to + 1)]) as JsonObject; } catch (JsonException) { }
        if (o?["parts"] is not JsonArray parts || o["wires"] is not JsonArray wires)
            throw new FormatException("La risposta non è un oggetto JSON con \"parts\" e \"wires\"");
        var board = Text(o["board"]);
        return new CircuitDesign(
            Text(o["name"]) is { Length: > 0 } n ? n : "Circuito",
            board is null or "" or "none" ? null : board,
            parts.OfType<JsonObject>().Select(p => ReadPart(p, board == Power.Board)).ToList(),
            wires.Select(w => w is JsonArray { Count: 2 } a ? new CircuitWire(Text(a[0]) ?? "", Text(a[1]) ?? "")
                : throw new FormatException("Ogni filo è una coppia [\"parte.pin\",\"parte.pin\"]")).ToList(),
            Text(o["sketch"]) is { Length: > 0 } s && !string.IsNullOrWhiteSpace(s) ? s : null)
        {
            Checks = Circuits.Checks.Parse(o["checks"]),
        };
    }

    private static CircuitPart ReadPart(JsonObject p, bool spice)
    {
        var type = Text(p["type"]) ?? "";
        return new CircuitPart(Text(p["id"]) ?? "", spice ? type.ToLowerInvariant() : TypeOf(type) ?? type, Text(p["value"]))
        {
            Props = (p["props"] as JsonObject ?? new JsonObject()).Where(x => x.Value is JsonValue)
                .ToDictionary(x => x.Key, x => x.Value!.ToString()),
        };
    }

    private static string? Text(JsonNode? n) => n is JsonValue v ? v.ToString() : null;

    /// <summary>Splits "R1.1" or "pushbutton.1.l" at the part name and normalises the pin; null when it does not exist.</summary>
    private static (string Part, string Pin)? End(CircuitDesign d, string end)
    {
        var dot = end.IndexOf('.');
        if (dot <= 0) return null;
        var part = end[..dot];
        var pin = end[(dot + 1)..];
        if (d.Board is { } b && Boards.TryGetValue(b, out var board) && (part.Equals(b, StringComparison.OrdinalIgnoreCase) || part.Equals("board", StringComparison.OrdinalIgnoreCase)))
        {
            var found = BoardPin(board, pin);
            return found is null ? null : (board.Id, found);
        }
        var target = d.Parts.FirstOrDefault(p => p.Id.Equals(part, StringComparison.OrdinalIgnoreCase));
        if (target is null || !Kinds.TryGetValue(target.Type, out var kind)) return null;
        if (pin == "-" && kind.Pins.Contains("−")) pin = "−";
        var known = kind.Pins.FirstOrDefault(p => p.Equals(pin, StringComparison.OrdinalIgnoreCase));
        return known is null ? null : (target.Id, known);
    }

    /// <summary>A board's pins in the order they have on it.</summary>
    public static string[] BoardPins(string board) => Boards.TryGetValue(board, out var b) ? b.Pins : Array.Empty<string>();

    public static string[] PinsOf(string type) => Kinds.TryGetValue(type, out var k) ? k.Pins : Array.Empty<string>();

    /// <summary>A wire end written the one way ("uno.GND.1", "D1.A"); null when the pin does not exist.</summary>
    public static string? EndName(CircuitDesign d, string end) => End(d, end) is { } e ? $"{e.Part}.{e.Pin}" : null;

    public static (string Board, string Fqbn)? BoardOfKind(string? velxioKind) =>
        Boards.Values.FirstOrDefault(b => b.Kind == velxioKind) is { } b ? (b.Id, b.Fqbn) : null;

    /// <summary>A board pin under the names people use: "GND", "3V3", "D13" on ESP32, "15" on a Pico.</summary>
    private static string? BoardPin(Board board, string pin)
    {
        string? Find(string name) => board.Pins.FirstOrDefault(p => p.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (Find(pin) is { } exact) return exact;
        if (pin.Equals("GND", StringComparison.OrdinalIgnoreCase) || pin.Equals("GND.1", StringComparison.OrdinalIgnoreCase))
            return Find("GND") ?? Find("GND.1");
        if (pin.Equals("GND.2", StringComparison.OrdinalIgnoreCase)) return Find("GND2");
        if (pin.Equals("3V3", StringComparison.OrdinalIgnoreCase)) return Find("3.3V") ?? Find("3V3.1");
        if (pin.Equals("3.3V", StringComparison.OrdinalIgnoreCase)) return Find("3V3") ?? Find("3V3.1");
        if (pin.Equals("5V", StringComparison.OrdinalIgnoreCase)) return Find("5V.1") ?? Find("VBUS");
        if (pin.Length > 1 && pin[0] is 'D' or 'd' or 'G' or 'g' && int.TryParse(pin[1..], out var n)) return Find(n.ToString()) ?? Find("GP" + n);
        return int.TryParse(pin, out var gp) ? Find("GP" + gp) : null;
    }

    /// <summary>Mistakes found without simulating: unknown names, loose parts, a short of the supply, LEDs without resistor.</summary>
    public static IReadOnlyList<string> Check(CircuitDesign d)
    {
        if (d.Board == Power.Board) return Power.Check(d);
        var errors = new List<string>();
        if (d.Board is not null && !Boards.ContainsKey(d.Board)) errors.Add($"Scheda sconosciuta: {d.Board}");
        if (d.Board is not null && d.Sketch is null) errors.Add("Manca il programma (sketch) per la scheda");
        if (d.Parts.Count == 0) errors.Add("Nessun componente");
        if (d.Parts.Count > 60) errors.Add("Troppi componenti (massimo 60)");
        foreach (var p in d.Parts.Where(p => !Kinds.ContainsKey(p.Type))) errors.Add($"Tipo di componente sconosciuto: {p.Type} ({p.Id})");
        foreach (var g in d.Parts.GroupBy(p => p.Id, StringComparer.OrdinalIgnoreCase))
            if (g.Count() > 1 || g.Key.Length == 0 || g.Key.Contains('.') || g.Key.Equals("board", StringComparison.OrdinalIgnoreCase) || Boards.ContainsKey(g.Key))
                errors.Add($"Nome di componente non valido o ripetuto: «{g.Key}»");
        if (d.Checks.Count > 10) errors.Add("Troppi controlli (massimo 10)");
        foreach (var c in d.Checks)
        {
            var type = d.Parts.FirstOrDefault(p => p.Id == c.Part)?.Type.ToLowerInvariant();
            var fits = c.Type switch
            {
                "serial" => d.Board is not null && !string.IsNullOrEmpty(c.Text),
                "blink" or "on" or "off" => type is "led" or "buzzer",
                "angle" => type is "servo" or "stepper-motor",
                "moves" => type is "servo" or "stepper-motor",
                "display" => type is not null && type.StartsWith("lcd", StringComparison.Ordinal) && !string.IsNullOrEmpty(c.Text),
                "current" => type is "instr-ammeter" && (c.Min is not null || c.Max is not null),
                "voltage" => type is "instr-voltmeter" && (c.Min is not null || c.Max is not null),
                _ => false,
            };
            if (!fits) errors.Add($"Controllo non valido: {c.Type} su {c.Part ?? "seriale"}");
            if (c.Press is not null && !d.Parts.Any(p => p.Id == c.Press && p.Type.StartsWith("pushbutton", StringComparison.OrdinalIgnoreCase)))
                errors.Add($"Controllo non valido: {c.Press} non è un pulsante");
        }
        if (errors.Count > 0) return errors;

        var parent = new Dictionary<string, string>();
        string Root(string x)
        {
            while (parent.TryGetValue(x, out var up) && up != x) x = up;
            return x;
        }
        void Join(string a, string b)
        {
            parent.TryAdd(a, a);
            parent.TryAdd(b, b);
            parent[Root(a)] = Root(b);
        }
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var w in d.Wires)
        {
            var a = End(d, w.From);
            var b = End(d, w.To);
            if (a is null) errors.Add($"Pin inesistente: {w.From}");
            if (b is null) errors.Add($"Pin inesistente: {w.To}");
            if (a is null || b is null) continue;
            used.Add(a.Value.Part);
            used.Add(b.Value.Part);
            Join($"{a.Value.Part}.{a.Value.Pin}", $"{b.Value.Part}.{b.Value.Pin}");
        }
        if (errors.Count > 0) return errors;
        foreach (var p in d.Parts.Where(p => !used.Contains(p.Id))) errors.Add($"{p.Id} non è collegato");

        // Pins that are one contact inside the part or the board.
        foreach (var p in d.Parts.Where(p => p.Type.StartsWith("pushbutton", StringComparison.OrdinalIgnoreCase)))
        {
            Join($"{p.Id}.1.l", $"{p.Id}.1.r");
            Join($"{p.Id}.2.l", $"{p.Id}.2.r");
        }
        var nets = parent.Keys.GroupBy(Root).Select(g => g.ToList()).ToList();
        if (d.Board is { } name && Boards.TryGetValue(name, out var board))
            foreach (var net in nets)
            {
                var pins = net.Where(x => x.StartsWith(board.Id + ".", StringComparison.Ordinal)).Select(x => x[(board.Id.Length + 1)..]).ToList();
                var five = pins.Any(x => x is "5V" or "5V.1" or "5V.2" or "VBUS");
                var three = pins.Any(x => x is "3.3V" or "3V3" or "3V3.1" or "3V3.2");
                var supply = five || three;
                if (supply && pins.Any(x => x.StartsWith("GND", StringComparison.Ordinal))) errors.Add("Cortocircuito tra alimentazione e GND");
                if (five && three) errors.Add("5 V collegati ai 3,3 V");
            }
        List<string> NetOf(string pin) => nets.FirstOrDefault(n => n.Contains(pin)) ?? new List<string>();
        var resistors = d.Parts.Where(p => p.Type.Equals("resistor", StringComparison.OrdinalIgnoreCase)).Select(p => p.Id + ".").ToList();
        bool HasResistor(string pin) => NetOf(pin).Any(x => resistors.Any(r => x.StartsWith(r, StringComparison.OrdinalIgnoreCase)));
        foreach (var led in d.Parts.Where(p => p.Type.Equals("led", StringComparison.OrdinalIgnoreCase)))
            if (!HasResistor(led.Id + ".A") && !HasResistor(led.Id + ".C"))
                errors.Add($"{led.Id}: LED senza resistenza in serie");
        return errors.Distinct().ToList();
    }

    /// <summary>The Velxio project of a design that passed <see cref="Check"/>: board on the left, parts in a grid beside it.</summary>
    public static JsonObject ToVlx(CircuitDesign d, DateTimeOffset now)
    {
        var board = d.Board is { } b ? Boards[b] : null;
        var left = board is null ? 80 : board.Id == "mega" ? 560 : 420;
        var components = new JsonArray(d.Parts.Select((p, i) =>
        {
            var kind = Kinds[p.Type];
            var props = new JsonObject();
            foreach (var (name, value) in p.Props)
                if (kind.Props?.Contains(name) == true) props[name] = value;
            if (kind.Value is { } key && !string.IsNullOrWhiteSpace(p.Value)) props[key] = p.Value;
            return (JsonNode)new JsonObject
            {
                ["id"] = p.Id, ["metadataId"] = p.Type,
                ["x"] = left + i / 4 * 200, ["y"] = 60 + i % 4 * 150, ["properties"] = props,
            };
        }).ToArray());
        var wires = new JsonArray(d.Wires.Select((w, i) =>
        {
            var (from, to) = (End(d, w.From)!.Value, End(d, w.To)!.Value);
            var pins = new[] { from.Pin, to.Pin };
            var color = pins.Any(x => x.StartsWith("GND", StringComparison.Ordinal) || x == "−") ? "#000000"
                : pins.Any(x => x is "5V" or "3.3V" or "3V3" or "VCC" or "V+") ? "#ff0000" : "#22c55e";
            return (JsonNode)new JsonObject
            {
                ["id"] = $"wire-{i}",
                ["start"] = new JsonObject { ["componentId"] = from.Part, ["pinName"] = from.Pin, ["x"] = 0, ["y"] = 0 },
                ["end"] = new JsonObject { ["componentId"] = to.Part, ["pinName"] = to.Pin, ["x"] = 0, ["y"] = 0 },
                ["waypoints"] = new JsonArray(), ["color"] = color,
            };
        }).ToArray());
        var boards = new JsonArray();
        var files = new JsonObject();
        if (board is not null)
        {
            var group = "group-" + board.Id;
            boards.Add((JsonNode)new JsonObject { ["id"] = board.Id, ["boardKind"] = board.Kind, ["x"] = 50, ["y"] = 50, ["activeFileGroupId"] = group });
            files[group] = new JsonArray(new JsonObject { ["name"] = "sketch.ino", ["content"] = d.Sketch });
        }
        return new JsonObject
        {
            ["format"] = "velxio-project", ["version"] = 1, ["exportedAt"] = now.UtcDateTime.ToString("o"), ["name"] = d.Name,
            ["boards"] = boards, ["activeBoardId"] = board?.Id, ["fileGroups"] = files, ["components"] = components, ["wires"] = wires,
        };
    }

    /// <summary>A readable list of parts and connections, saved beside the project.</summary>
    public static string Summary(CircuitDesign d) =>
        $"# {d.Name}\n\nScheda: {d.Board ?? "nessuna"}\n\n## Componenti\n" +
        string.Concat(d.Parts.Select(p => $"- {p.Id}: {p.Type}{(string.IsNullOrWhiteSpace(p.Value) ? "" : " " + p.Value)}\n")) +
        "\n## Collegamenti\n" + string.Concat(d.Wires.Select(w => $"- {w.From} → {w.To}\n"));
}
