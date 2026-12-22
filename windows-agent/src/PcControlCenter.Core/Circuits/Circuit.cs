using System.Text.Json;
using System.Text.Json.Nodes;

namespace PcControlCenter.Core.Circuits;

public sealed record CircuitPart(string Id, string Type, string? Value);

/// <summary>A wire between two pins, each written "part.pin" ("R1.1", "uno.13").</summary>
public sealed record CircuitWire(string From, string To);

/// <summary>What the model writes: parts, wires and (with a board) the program. Never code that runs on the PC.</summary>
public sealed record CircuitDesign(string Name, string? Board, IReadOnlyList<CircuitPart> Parts, IReadOnlyList<CircuitWire> Wires, string? Sketch);

/// <summary>
/// The parts Aurora can use, the checks on a design and the Velxio project (.vlx) made from it. Type and pin names are
/// the ones of the Velxio simulator.
/// </summary>
public static class Circuit
{
    private sealed record Kind(string MetadataId, string[] Pins, string? Property = null);

    private sealed record Board(string Id, string VelxioKind, string Fqbn, string[] Pins);

    private static readonly Dictionary<string, Kind> Kinds = new(StringComparer.OrdinalIgnoreCase)
    {
        ["led"] = new("led", new[] { "A", "C" }, "color"),
        ["rgb-led"] = new("rgb-led", new[] { "R", "COM", "G", "B" }),
        ["resistor"] = new("resistor", new[] { "1", "2" }, "value"),
        ["capacitor"] = new("capacitor", new[] { "1", "2" }, "value"),
        ["capacitor-electrolytic"] = new("capacitor-electrolytic", new[] { "+", "−" }, "value"),
        ["inductor"] = new("inductor", new[] { "1", "2" }, "value"),
        ["diode"] = new("diode", new[] { "A", "C" }),
        ["pushbutton"] = new("pushbutton", new[] { "1.l", "2.l", "1.r", "2.r" }),
        ["potentiometer"] = new("potentiometer", new[] { "GND", "SIG", "VCC" }),
        ["buzzer"] = new("buzzer", new[] { "1", "2" }),
        ["servo"] = new("servo", new[] { "GND", "V+", "PWM" }),
        ["dht22"] = new("dht22", new[] { "VCC", "SDA", "NC", "GND" }),
        ["hc-sr04"] = new("hc-sr04", new[] { "VCC", "TRIG", "ECHO", "GND" }),
        ["pir"] = new("pir-motion-sensor", new[] { "VCC", "OUT", "GND" }),
        ["ntc"] = new("ntc-temperature-sensor", new[] { "GND", "VCC", "OUT" }),
        ["photoresistor"] = new("photoresistor-sensor", new[] { "VCC", "GND", "DO", "AO" }),
        ["oled-i2c"] = new("ssd1306-i2c-4pin", new[] { "GND", "VCC", "SCL", "SDA" }),
        ["lcd-i2c"] = new("lcd1602-i2c", new[] { "GND", "VCC", "SDA", "SCL" }),
        ["power-supply"] = new("power-supply", new[] { "SIG", "GND" }, "voltage"),
        ["signal-generator"] = new("signal-generator", new[] { "SIG", "GND" }, "frequency"),
    };

    private static readonly string[] Digital = Enumerable.Range(0, 14).Select(i => i.ToString()).ToArray();
    private static readonly string[] Analog = Enumerable.Range(0, 6).Select(i => "A" + i).ToArray();

    private static readonly Dictionary<string, Board> Boards = new(StringComparer.OrdinalIgnoreCase)
    {
        ["uno"] = new("uno", "arduino-uno", "arduino:avr:uno",
            Digital.Concat(Analog).Concat(new[] { "5V", "3.3V", "VIN", "GND.1", "GND.2", "GND.3", "AREF", "RESET" }).ToArray()),
        ["nano"] = new("nano", "arduino-nano", "arduino:avr:nano",
            Digital.Concat(Analog).Concat(new[] { "A6", "A7", "5V", "3.3V", "VIN", "GND.1", "GND.2", "AREF", "RESET" }).ToArray()),
        ["mega"] = new("mega", "arduino-mega", "arduino:avr:mega",
            Enumerable.Range(0, 54).Select(i => i.ToString()).Concat(Enumerable.Range(0, 16).Select(i => "A" + i))
                .Concat(new[] { "SDA", "SCL", "5V", "3.3V", "VIN", "GND.1", "GND.2", "GND.3", "AREF", "RESET" }).ToArray()),
        ["esp32"] = new("esp32", "esp32", "esp32:esp32:esp32",
            new[] { "EN", "VP", "VN", "34", "35", "32", "33", "25", "26", "27", "14", "12", "13", "GND", "VIN",
                "3V3", "GND2", "15", "2", "4", "16", "17", "5", "18", "19", "21", "RX0", "TX0", "22", "23" }),
    };

    public static string PartList => string.Join("; ", Kinds.Select(k => $"{k.Key} [{string.Join(' ', k.Value.Pins)}]{(k.Value.Property is { } p ? " value=" + p : "")}"));
    public static string BoardList => string.Join("; ", Boards.Select(b => $"{b.Key} [{string.Join(' ', b.Value.Pins)}]"));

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
            parts.OfType<JsonObject>().Select(p => new CircuitPart(Text(p["id"]) ?? "", Text(p["type"]) ?? "", Text(p["value"]))).ToList(),
            wires.Select(w => w is JsonArray { Count: 2 } a ? new CircuitWire(Text(a[0]) ?? "", Text(a[1]) ?? "")
                : throw new FormatException("Ogni filo è una coppia [\"parte.pin\",\"parte.pin\"]")).ToList(),
            Text(o["sketch"]) is { Length: > 0 } s && !string.IsNullOrWhiteSpace(s) ? s : null);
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
            if (board.Id == "esp32")
            {
                if (pin.Length > 1 && pin[0] is 'D' or 'd' && char.IsDigit(pin[1])) pin = pin[1..];
                if (pin.Equals("GND.1", StringComparison.OrdinalIgnoreCase)) pin = "GND";
                if (pin.Equals("GND.2", StringComparison.OrdinalIgnoreCase)) pin = "GND2";
            }
            else
            {
                if (pin.Equals("GND", StringComparison.OrdinalIgnoreCase)) pin = "GND.1";
                if (pin.Equals("3V3", StringComparison.OrdinalIgnoreCase)) pin = "3.3V";
            }
            var found = board.Pins.FirstOrDefault(p => p.Equals(pin, StringComparison.OrdinalIgnoreCase));
            return found is null ? null : (board.Id, found);
        }
        var target = d.Parts.FirstOrDefault(p => p.Id.Equals(part, StringComparison.OrdinalIgnoreCase));
        if (target is null || !Kinds.TryGetValue(target.Type, out var kind)) return null;
        if (pin == "-") pin = "−";
        var known = kind.Pins.FirstOrDefault(p => p.Equals(pin, StringComparison.OrdinalIgnoreCase));
        return known is null ? null : (target.Id, known);
    }

    /// <summary>Mistakes found without simulating: unknown names, loose parts, a short of the supply, LEDs without resistor.</summary>
    public static IReadOnlyList<string> Check(CircuitDesign d)
    {
        var errors = new List<string>();
        if (d.Board is not null && !Boards.ContainsKey(d.Board)) errors.Add($"Scheda sconosciuta: {d.Board}");
        if (d.Board is not null && d.Sketch is null) errors.Add("Manca il programma (sketch) per la scheda");
        if (d.Parts.Count == 0) errors.Add("Nessun componente");
        if (d.Parts.Count > 60) errors.Add("Troppi componenti (massimo 60)");
        foreach (var p in d.Parts.Where(p => !Kinds.ContainsKey(p.Type))) errors.Add($"Tipo di componente sconosciuto: {p.Type} ({p.Id})");
        foreach (var g in d.Parts.GroupBy(p => p.Id, StringComparer.OrdinalIgnoreCase))
            if (g.Count() > 1 || g.Key.Length == 0 || g.Key.Contains('.') || g.Key.Equals("board", StringComparison.OrdinalIgnoreCase) || Boards.ContainsKey(g.Key))
                errors.Add($"Nome di componente non valido o ripetuto: «{g.Key}»");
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
        foreach (var p in d.Parts.Where(p => p.Type.Equals("pushbutton", StringComparison.OrdinalIgnoreCase)))
        {
            Join($"{p.Id}.1.l", $"{p.Id}.1.r");
            Join($"{p.Id}.2.l", $"{p.Id}.2.r");
        }
        var nets = parent.Keys.GroupBy(Root).Select(g => g.ToList()).ToList();
        if (d.Board is { } name && Boards.TryGetValue(name, out var board))
            foreach (var net in nets)
            {
                var pins = net.Where(x => x.StartsWith(board.Id + ".", StringComparison.Ordinal)).Select(x => x[(board.Id.Length + 1)..]).ToList();
                var supply = pins.Any(x => x is "5V" or "3.3V" or "3V3");
                if (supply && pins.Any(x => x.StartsWith("GND", StringComparison.Ordinal))) errors.Add("Cortocircuito tra alimentazione e GND");
                if (pins.Contains("5V") && pins.Any(x => x is "3.3V" or "3V3")) errors.Add("5 V collegati ai 3,3 V");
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
            if (kind.Property is { } key && !string.IsNullOrWhiteSpace(p.Value)) props[key] = p.Value;
            return (JsonNode)new JsonObject
            {
                ["id"] = p.Id, ["metadataId"] = kind.MetadataId,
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
            boards.Add((JsonNode)new JsonObject { ["id"] = board.Id, ["boardKind"] = board.VelxioKind, ["x"] = 50, ["y"] = 50, ["activeFileGroupId"] = group });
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
