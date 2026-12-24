using System.Text;

namespace PcControlCenter.Core.Circuits;

/// <summary>
/// The electrical schematic as in a textbook: standard symbols, black wires at right angles, a dot where they join,
/// letters on the nodes. Each net is a horizontal line (supply at the top, ground at the bottom, the others by the
/// voltage they would be at); the parts stand between the lines, parts in series one under the other.
/// </summary>
public static partial class Schematic
{
    private const string Ink = "#3b4449";

    private enum At { Top, Bottom, Left, Right }

    private sealed class Terminal
    {
        public required string Pin { get; init; }
        public required int Net { get; init; }
        public At At { get; set; }
        /// <summary>Where the symbol ends, from the centre of its column and of its body.</summary>
        public double Dx, Dy;
        /// <summary>The vertical track of a side pin.</summary>
        public double Track;
    }

    /// <summary>One symbol, or several two-pin parts in series between two nets.</summary>
    private sealed class Element
    {
        public required List<CircuitPart> Parts { get; init; }
        public string Shape = "";
        public readonly List<Terminal> Pins = new();
        /// <summary>For parts in series: the pin of each one that is towards the top.</summary>
        public List<string> Upper = new();
        public double Height, Half;
        public int First, Last, Gap;
        public double X, Y;
        /// <summary>The height of each part in series.</summary>
        public double[] Centres = Array.Empty<double>();
        /// <summary>Gaps each part in series has to itself; 0 when they stand together.</summary>
        public int Spread;
    }

    private static string Electrical(CircuitDesign d, IReadOnlyList<CheckOutcome> outcomes, bool title)
    {
        var board = d.Board is { } b && b != Power.Board ? b : null;
        bool IsGround(CircuitPart p) => p.Type.Equals("ground", StringComparison.OrdinalIgnoreCase);
        var nets = Assembly.Nets(d).Where(n => n.Count > 1).ToList();
        var netOf = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var k = 0; k < nets.Count; k++)
            foreach (var end in nets[k]) netOf[end] = k;
        var parts = d.Parts.Where(p => !IsGround(p)).ToList();

        var grounds = Enumerable.Range(0, nets.Count).Where(k => nets[k].Any(x => x.Contains(".GND", StringComparison.OrdinalIgnoreCase) ||
            d.Parts.Any(p => IsGround(p) && x.Equals(p.Id + ".G", StringComparison.OrdinalIgnoreCase)))).ToHashSet();

        // ---- the elements
        var elements = new List<Element>();
        foreach (var p in parts)
        {
            var mine = netOf.Where(x => x.Key.StartsWith(p.Id + ".", StringComparison.OrdinalIgnoreCase))
                .Select(x => (Pin: x.Key[(p.Id.Length + 1)..], Net: x.Value)).ToList();
            // A push button's legs on the right are the same as the ones on the left.
            if (p.Type.StartsWith("pushbutton", StringComparison.OrdinalIgnoreCase))
                mine = mine.GroupBy(x => x.Pin.Split('.')[0]).Select(g => g.First()).ToList();
            if (mine.Count == 0) continue;
            var e = new Element { Parts = new() { p }, Shape = ShapeOf(p.Type, mine.Count) };
            foreach (var (pin, net) in mine) e.Pins.Add(new Terminal { Pin = pin, Net = net });
            elements.Add(e);
        }
        if (board is not null)
        {
            var e = new Element { Parts = new() { new CircuitPart(board, board, null) }, Shape = "board" };
            foreach (var (end, net) in netOf)
                if (end.StartsWith(board + ".", StringComparison.OrdinalIgnoreCase)) e.Pins.Add(new Terminal { Pin = end[(board.Length + 1)..], Net = net });
            if (e.Pins.Count > 0) elements.Insert(0, e);
        }

        // ---- the order of the nets, top to bottom: as the voltages would be
        var fixedAt = new Dictionary<int, double>();
        foreach (var k in grounds) fixedAt[k] = 0;
        foreach (var e in elements)
        {
            if (e.Shape == "board")
                foreach (var t in e.Pins.Where(t => t.Pin is "5V" or "3V3" or "3.3V" or "VIN" or "VBUS" || t.Pin.StartsWith("5V.", StringComparison.Ordinal) || t.Pin.StartsWith("3V3.", StringComparison.Ordinal)))
                    fixedAt.TryAdd(t.Net, 1);
            if (e.Parts[0].Type == "vdc" && e.Pins.Count == 2)
            {
                var plus = e.Pins.FirstOrDefault(t => t.Pin == "+");
                var minus = e.Pins.FirstOrDefault(t => t.Pin != "+");
                if (plus is null || minus is null) continue;
                if (grounds.Contains(minus.Net)) fixedAt.TryAdd(plus.Net, 1);
                else if (grounds.Contains(plus.Net)) fixedAt.TryAdd(minus.Net, -1);
            }
        }
        var level = Enumerable.Range(0, nets.Count).Select(k => fixedAt.GetValueOrDefault(k, 0.5)).ToArray();
        for (var round = 0; round < 200; round++)
            for (var k = 0; k < nets.Count; k++)
            {
                if (fixedAt.ContainsKey(k)) continue;
                var near = new List<double>();
                foreach (var e in elements.Where(e => e.Shape != "board" && e.Pins.Any(t => t.Net == k)))
                    foreach (var other in e.Pins.Where(t => t.Net != k))
                    {
                        var mine = e.Pins.First(t => t.Net == k);
                        near.Add(level[other.Net] + Nudge(e, mine.Pin, other.Pin));
                    }
                if (near.Count > 0) level[k] = near.Average();
            }

        // Without a negative supply nothing sits under the ground line.
        if (!fixedAt.Values.Any(v => v < 0))
            for (var n = 0; n < level.Length; n++)
                if (!grounds.Contains(n)) level[n] = Math.Max(level[n], 0.05);

        // ---- parts in series become one element: a net that joins just two two-pin parts needs no line of its own
        for (var k = 0; k < nets.Count; k++)
        {
            if (fixedAt.ContainsKey(k)) continue;
            var on = elements.Where(e => e.Pins.Any(t => t.Net == k)).ToList();
            if (on.Count != 2 || on.Any(e => e.Shape != "two" || e.Pins.Count != 2) || on.Sum(e => e.Pins.Count(t => t.Net == k)) != 2) continue;
            var (a, c) = (on[0], on[1]);
            var endA = a.Pins.First(t => t.Net != k);
            var endC = c.Pins.First(t => t.Net != k);
            if (endA.Net == endC.Net) continue;
            // The one towards the higher net goes first.
            if (level[endC.Net] > level[endA.Net]) (a, c, endA, endC) = (c, a, endC, endA);
            var order = Chain(a, k, towardsEnd: true).Concat(Chain(c, k, towardsEnd: false)).ToList();
            var joined = new Element { Parts = order.Select(x => x.Part).ToList(), Shape = "two", Upper = order.Select(x => x.Upper).ToList() };
            joined.Pins.Add(new Terminal { Pin = order[0].Upper, Net = endA.Net });
            joined.Pins.Add(new Terminal { Pin = "", Net = endC.Net });
            var at = Math.Min(elements.IndexOf(a), elements.IndexOf(c));
            elements.Remove(a);
            elements.Remove(c);
            elements.Insert(at, joined);
        }

        var rows = elements.SelectMany(e => e.Pins.Select(t => t.Net)).Distinct()
            .OrderByDescending(k => Math.Round(level[k], 6)).ThenBy(k => grounds.Contains(k) ? 1 : 0).ThenBy(k => k).ToList();
        var row = new Dictionary<int, int>();
        for (var i = 0; i < rows.Count; i++) row[rows[i]] = i;

        // ---- shape of every element and where its pins are
        foreach (var e in elements) Arrange(e, row);

        // Signal sources and supplies on the left, then the rest as the design lists it.
        elements = elements.OrderBy(e => e.Shape == "board" ? 0 : e.Parts.Count == 1 && e.Parts[0].Type is "vac" or "pwm" ? 1
            : e.Parts.Count == 1 && e.Parts[0].Type == "vdc" ? 2 : 3).ToList();

        // A big circuit with a board would be a forest of long wires: every connection is named where it is instead.
        if (elements.FirstOrDefault(e => e.Shape == "board") is { Pins.Count: > 8 } hub)
            return Tagged(d, elements, hub, grounds.ToHashSet(), outcomes, title);

        var gaps = Math.Max(1, rows.Count - 1);
        foreach (var e in elements)
        {
            var used = e.Pins.Select(t => row[t.Net]).ToList();
            var vertical = e.Pins.Where(t => t.At is At.Top or At.Bottom).Select(t => row[t.Net]).ToList();
            (e.First, e.Last) = (used.Min(), used.Max());
            var (from, to) = vertical.Count == 2 ? (vertical.Min(), vertical.Max()) : (e.First, e.Last);
            // A part with one vertical lead stands next to its line.
            e.Gap = vertical.Count == 1 ? (e.Pins.First(t => t.At is At.Top or At.Bottom).At == At.Top ? vertical[0] : vertical[0] - 1)
                : (from + Math.Max(from, to - 1)) / 2;
            e.Gap = Math.Clamp(e.Gap, 0, gaps - 1);
            // Parts in series across several lines take one stretch each.
            if (e.Parts.Count > 1 && vertical.Count == 2 && to - from >= e.Parts.Count) e.Spread = (to - from) / e.Parts.Count;
        }

        // ---- columns: parts that follow each other from line to line share one
        var columns = new List<List<Element>>();
        foreach (var e in elements)
        {
            var simple = e.Pins.All(t => t.At is At.Top or At.Bottom);
            var last = columns.LastOrDefault();
            if (simple && last is not null && last.All(o => o.Pins.All(t => t.At is At.Top or At.Bottom) && (o.Last <= e.First || e.Last <= o.First)) &&
                last[^1].Pins.Any(t => e.Pins.Any(u => u.Net == t.Net)))
                last.Add(e);
            else columns.Add(new() { e });
        }

        // ---- positions
        var top = title ? 100.0 : 50;
        double Needs(Element e, int g) => e.Spread > 0
            ? Enumerable.Range(0, e.Parts.Count).Any(i => e.First + i * e.Spread == g) ? 144 : 0
            : e.Gap == g ? e.Height + 60 : 0;
        var heights = Enumerable.Range(0, gaps).Select(g => Math.Max(80, elements.Max(e => Needs(e, g)))).ToList();
        var y = new double[rows.Count];
        y[0] = top;
        for (var i = 1; i < rows.Count; i++) y[i] = y[i - 1] + heights[i - 1];

        var x = 24.0;
        foreach (var column in columns)
        {
            var left = column.SelectMany(e => e.Pins.Where(t => t.At == At.Left)).Count();
            var right = column.SelectMany(e => e.Pins.Where(t => t.At == At.Right)).Count();
            var half = column.Max(e => e.Half);
            var text = column.Max(e => e.Parts.Max(p => Math.Max(p.Id.Length, Value(d, p).Length))) * 11 + 8;
            var centre = x + left * 16 + half;
            foreach (var e in column)
            {
                e.X = centre;
                e.Y = rows.Count > 1 ? (y[e.Gap] + y[e.Gap + 1]) / 2 : top + e.Height / 2 + 30;
                if (e.Shape == "two")
                {
                    e.Centres = Enumerable.Range(0, e.Parts.Count).Select(i => e.Spread > 0
                        ? (y[e.First + i * e.Spread] + y[e.First + i * e.Spread + 1]) / 2 : e.Y - e.Height / 2 + 42 + i * 84).ToArray();
                    if (e.Spread > 0)
                        foreach (var t in e.Pins) t.Dy = t.At == At.Top ? e.Centres[0] - 42 - e.Y : e.Centres[^1] + 42 - e.Y;
                }
                int l = 0, r = 0;
                // The pin whose line is nearest takes the track nearest to the symbol.
                foreach (var t in e.Pins.Where(t => t.At == At.Left).OrderBy(t => t.Dy)) t.Track = centre - e.Half - 14 - 16 * (y[row[t.Net]] < e.Y ? l++ : left - 1 - l++);
                foreach (var t in e.Pins.Where(t => t.At == At.Right).OrderBy(t => t.Dy)) t.Track = centre + e.Half + 14 + 16 * r++;
            }
            x = centre + half + right * 16 + (column.All(e => e.Shape is "board" or "box") ? 20 : text) + 18;
        }

        // ---- wires
        // With a board there are many wires: each gets its own colour and says which pin it comes from.
        var coloured = elements.Any(e => e.Shape == "board");
        var pinOf = new string?[rows.Count];
        var colours = new string[rows.Count];
        var next = 0;
        for (var i = 0; i < rows.Count; i++)
        {
            pinOf[i] = elements.Where(e => e.Shape == "board").SelectMany(e => e.Pins).FirstOrDefault(t => t.Net == rows[i])?.Pin;
            var supply = pinOf[i] is "5V" or "5V.1" or "5V.2" or "3.3V" or "3V3" or "3V3.1" or "3V3.2" or "VBUS" or "VIN" or "VCC";
            colours[i] = !coloured || grounds.Contains(rows[i]) ? Ink : supply ? "#dc2626" : Palette[next++ % Palette.Length];
        }
        var paths = rows.Select(_ => new StringBuilder()).ToArray();
        var symbols = new StringBuilder();
        var attach = rows.Select(_ => new List<double>()).ToList();
        foreach (var e in elements)
        {
            foreach (var t in e.Pins)
            {
                var (px, py, line) = (e.X + t.Dx, e.Y + t.Dy, y[row[t.Net]]);
                var at = t.At is At.Top or At.Bottom ? e.X : t.Track;
                paths[row[t.Net]].Append(t.At is At.Top or At.Bottom ? $"M{N(px)} {N(py)}V{N(line)}" : $"M{N(px)} {N(py)}H{N(at)}V{N(line)}");
                attach[row[t.Net]].Add(at);
            }
            symbols.Append(Symbol(d, e));
        }

        var dots = new StringBuilder();
        var marks = new StringBuilder();
        var letter = 0;
        var width = x;
        for (var i = 0; i < rows.Count; i++)
        {
            var ends = attach[i].OrderBy(v => v).ToList();
            if (ends.Count == 0) continue;
            var (from, to) = (ends[0], ends[^1]);
            var ground = grounds.Contains(rows[i]);
            if (ground)
            {
                var gx = from - 26;
                paths[i].Append($"M{N(gx)} {N(y[i])}H{N(from)}M{N(gx)} {N(y[i])}v14m-13 0h26m-21 6h16m-11 6h6");
                from = gx;
            }
            if (to > from) paths[i].Append($"M{N(from)} {N(y[i])}H{N(to)}");
            if (!ground && pinOf[i] is { } pin && to - from > 80)
                marks.Append(Text(to - 8, y[i] - 8, pin.Any(char.IsLetter) && !pin.StartsWith('A') ? $"da {PinName(pin)}" : $"da pin {PinName(pin)}", 17, colours[i], "end", bold: true, halo: true));
            // A dot where three or more wires meet.
            var joints = ends.GroupBy(v => Math.Round(v)).Where(g =>
                (g.Key > Math.Round(from) ? 1 : 0) + (g.Key < Math.Round(to) ? 1 : 0) + g.Count() >= 3).Select(g => g.First()).ToList();
            foreach (var j in joints) dots.Append($"<circle cx=\"{N(j)}\" cy=\"{N(y[i])}\" r=\"5\" fill=\"{colours[i]}\"/>\n");
            if (!ground && !coloured && joints.Count > 0 && letter < 26)
            {
                var (cx, cy) = (joints[0], y[i]);
                marks.Append($"<path d=\"M{N(cx)} {N(cy)}l14 -16h12z\" fill=\"{Ink}\"/>\n" +
                             $"<rect x=\"{N(cx + 8)}\" y=\"{N(cy - 42)}\" width=\"30\" height=\"28\" rx=\"6\" fill=\"#ffffff\" stroke=\"{Ink}\" stroke-width=\"2.4\"/>\n" +
                             Text(cx + 23, cy - 22, ((char)('A' + letter++)).ToString(), 17, Ink, "middle", bold: true));
            }
        }

        // A white edge under each wire: where two cross without touching, one is seen to pass over.
        var wires = new StringBuilder();
        for (var i = 0; i < rows.Count; i++)
            if (paths[i].Length > 0)
                wires.Append($"<path d=\"{paths[i]}\" stroke=\"#ffffff\" stroke-width=\"9\" fill=\"none\"/>\n" +
                             $"<path d=\"{paths[i]}\" stroke=\"{colours[i]}\" stroke-width=\"{(coloured ? "3.2" : "2.6")}\" stroke-linecap=\"round\" stroke-linejoin=\"round\" fill=\"none\"/>\n");

        var floor = y[^1] + 40;
        if (rows.Count == 1) floor += elements.Max(e => e.Height) + 40;
        return Page(d, outcomes, title, width, floor, wires.ToString() + symbols + dots + marks);
    }

    /// <summary>The title, the drawing on its grid, then what the simulation showed.</summary>
    private static string Page(CircuitDesign d, IReadOnlyList<CheckOutcome> outcomes, bool title, double width, double floor, string drawing)
    {
        var footer = new StringBuilder();
        var foot = floor + 20;
        void Note(string note, string fill, bool bold = false)
        {
            footer.Append(Text(Margin, foot, note, 13, fill, "start", bold));
            width = Math.Max(width, Margin * 2 + note.Length * 7.4);
            foot += 22;
        }
        if (title && Power.Dangerous(d)) Note("TENSIONE PERICOLOSA: solo simulazione. Il circuito vero va fatto controllare da un elettricista.", "#b00020", bold: true);
        foreach (var o in outcomes)
            Note($"{(o.Passed ? "OK" : "NO")}  {o.Description} (simulato: {o.Observed})", o.Passed ? "#0a7d3b" : "#b00020");
        width = Math.Max(width, title ? Margin * 2 + d.Name.Length * 11 : 320);
        var high = foot + 4;

        return $"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{N(width)}\" height=\"{N(high)}\" viewBox=\"0 0 {N(width)} {N(high)}\" font-family=\"sans-serif\">\n" +
               "<defs><pattern id=\"grid\" width=\"24\" height=\"24\" patternUnits=\"userSpaceOnUse\"><path d=\"M24 0H0V24\" fill=\"none\" stroke=\"#e5e7eb\"/></pattern></defs>\n" +
               $"<rect width=\"{N(width)}\" height=\"{N(high)}\" fill=\"#ffffff\"/>\n<rect width=\"{N(width)}\" height=\"{N(high)}\" fill=\"url(#grid)\"/>\n" +
               (title ? Text(Margin, 32, d.Name, 19, "#111827", "start", bold: true) : "") +
               drawing + footer + "</svg>\n";
    }

    /// <summary>
    /// The same symbols on a grid, without wires between them: each end carries the name of the pin it goes to (or a
    /// letter shared by the ends that are joined, or the ground symbol).
    /// </summary>
    private static string Tagged(CircuitDesign d, List<Element> elements, Element hub, HashSet<int> grounds,
        IReadOnlyList<CheckOutcome> outcomes, bool title)
    {
        var tags = new Dictionary<int, (string Text, string Colour)>();
        var (next, letter) = (0, 0);
        foreach (var t in hub.Pins.Concat(elements.Where(e => e != hub).SelectMany(e => e.Pins)))
        {
            if (grounds.Contains(t.Net) || tags.ContainsKey(t.Net)) continue;
            if (hub.Pins.FirstOrDefault(p => p.Net == t.Net)?.Pin is not { } pin)
                tags[t.Net] = (((char)('A' + letter++ % 26)).ToString(), Ink);
            else if (pin is "5V" or "5V.1" or "5V.2" or "3.3V" or "3V3" or "3V3.1" or "3V3.2" or "VBUS" or "VIN" or "VCC")
                tags[t.Net] = (PinName(pin), "#dc2626");
            else tags[t.Net] = (pin.All(char.IsDigit) || pin.StartsWith('A') ? $"pin {pin}" : PinName(pin), Palette[next++ % Palette.Length]);
        }

        const double Lead = 14, Tag = 22;
        var parts = elements.Where(e => e != hub).ToList();
        double Before(Element e) => e.Shape == "two" ? 48 : e.Half + 84;
        double After(Element e) => e.Shape == "two" ? 36 + e.Parts.Max(p => Math.Max(p.Id.Length, Value(d, p).Length)) * 11 + 8 : e.Half + 84;
        double Tall(Element e) => e.Height + 2 * (Lead + Tag) + 16;
        var cell = parts.Count == 0 ? 0 : parts.Max(e => Before(e) + After(e)) + 12;
        var top = title ? 60.0 : 20;
        var left = 24 + hub.Half * 2 + 100;
        // About as wide as it is tall, so that it fits a phone held upright without becoming a strip.
        var across = parts.Count == 0 ? 1 : Math.Clamp((int)Math.Ceiling(Math.Sqrt(parts.Count * parts.Average(Tall) / cell)), 2, 8);
        (hub.X, hub.Y) = (24 + hub.Half, top + hub.Height / 2);
        var y = top;
        foreach (var line in parts.Chunk(across))
        {
            var high = line.Max(Tall);
            for (var i = 0; i < line.Length; i++)
            {
                var e = line[i];
                (e.X, e.Y) = (left + i * cell + Before(e), y + high / 2);
                if (e.Shape == "two")
                    e.Centres = Enumerable.Range(0, e.Parts.Count).Select(k => e.Y - e.Height / 2 + 42 + k * 84).ToArray();
            }
            y += high;
        }

        var drawing = new StringBuilder();
        foreach (var e in elements)
        {
            drawing.Append(Symbol(d, e));
            foreach (var t in e.Pins)
            {
                var (px, py) = (e.X + t.Dx, e.Y + t.Dy);
                var (dx, dy) = t.At switch { At.Top => (0, -1), At.Bottom => (0, 1), At.Left => (-1, 0), _ => (1, 0) };
                var (qx, qy) = (px + dx * Lead, py + dy * Lead);
                if (grounds.Contains(t.Net))
                {
                    // A ground symbol always hangs downwards.
                    var down = dy == 1 ? "" : "v12";
                    drawing.Append($"<path d=\"M{N(px)} {N(py)}L{N(qx)} {N(qy)}{down}m-10 0h20m-16 5h12m-8 5h4\" stroke=\"{Ink}\" stroke-width=\"2.6\" fill=\"none\"/>\n");
                    continue;
                }
                var (text, colour) = tags[t.Net];
                var wide = text.Length * 9.5 + 14;
                var (bx, by) = (qx + dx * wide / 2 - wide / 2, qy + dy * Tag / 2 - Tag / 2);
                drawing.Append($"<path d=\"M{N(px)} {N(py)}L{N(qx)} {N(qy)}\" stroke=\"{colour}\" stroke-width=\"3.2\"/>\n" +
                               $"<rect x=\"{N(bx)}\" y=\"{N(by)}\" width=\"{N(wide)}\" height=\"{N(Tag)}\" rx=\"6\" fill=\"#ffffff\" stroke=\"{colour}\" stroke-width=\"2.2\"/>\n" +
                               Text(bx + wide / 2, by + 17, text, 16, colour, "middle", bold: true));
            }
        }
        var width = parts.Count == 0 ? left : left + Math.Min(across, parts.Count) * cell + 12;
        return Page(d, outcomes, title, width, Math.Max(y, top + hub.Height) + 10, drawing.ToString());
    }

    /// <summary>The parts of one side of a chain, from top to bottom, each with its upper pin.</summary>
    private static IEnumerable<(CircuitPart Part, string Upper)> Chain(Element e, int joint, bool towardsEnd)
    {
        if (e.Parts.Count == 1)
        {
            var upper = e.Pins.First(t => towardsEnd ? t.Net != joint : t.Net == joint).Pin;
            return new[] { (e.Parts[0], upper) };
        }
        var list = e.Parts.Zip(e.Upper, (p, u) => (p, u)).ToList();
        // The joint has to be at the bottom of the upper half and at the top of the lower one.
        var atTop = e.Pins[0].Net == joint;
        if (atTop == towardsEnd)
        {
            list.Reverse();
            list = list.Select(x => (x.p, OtherPin(x.p, x.u))).ToList();
        }
        return list;
    }

    private static string OtherPin(CircuitPart p, string pin) => pin switch
    {
        "1" => "2", "2" => "1", "A" => "C", "C" => "A", "+" => p.Type == "capacitor-electrolytic" ? "−" : "-", "-" or "−" => "+",
        "A+" => "A-", "A-" => "A+", "V+" => "V-", "V-" => "V+", "1.l" => "2.l", "2.l" => "1.l", _ => pin,
    };

    private static string ShapeOf(string type, int pins)
    {
        var t = type.ToLowerInvariant();
        if (t is "npn" or "pnp" || t.StartsWith("bjt-", StringComparison.Ordinal)) return "bjt";
        if (t is "nmos" or "pmos" or "njf" || t.StartsWith("mosfet-", StringComparison.Ordinal)) return "fet";
        if (t == "opamp" || t.StartsWith("opamp-", StringComparison.Ordinal)) return "opamp";
        if (t == "potentiometer" && pins == 3) return "pot";
        if (t is "transformer" or "bridge") return t;
        return pins <= 2 ? "two" : "box";
    }

    private static bool Pnp(string type) => type is "pnp" or "bjt-2n3906" or "bjt-bc557" or "pmos" or "mosfet-irf9540" or "mosfet-fqp27p06";

    /// <summary>How much higher pin <paramref name="mine"/> tends to be than <paramref name="other"/>.</summary>
    private static double Nudge(Element e, string mine, string other)
    {
        if (e.Shape is not ("bjt" or "fet")) return 0;
        var down = Pnp(e.Parts[0].Type) ? -1 : 1;
        int Rank(string pin) => pin is "C" or "D" ? down : pin is "E" or "S" ? -down : 0;
        return 0.04 * (Rank(mine) - Rank(other));
    }

    private static void Arrange(Element e, IReadOnlyDictionary<int, int> row)
    {
        var p = e.Parts[0];
        void Put(Terminal t, At at, double dx, double dy) => (t.At, t.Dx, t.Dy) = (at, dx, dy);
        Terminal? Pin(params string[] names) => e.Pins.FirstOrDefault(t => names.Contains(t.Pin, StringComparer.OrdinalIgnoreCase));
        switch (e.Shape)
        {
            case "two":
            {
                e.Height = e.Parts.Count * 84;
                e.Half = e.Parts.Any(x => x.Type is "vdc" or "vac" or "pwm" or "idc") ? 36 : 22;
                if (e.Pins.Count == 1) { Put(e.Pins[0], At.Top, 0, -e.Height / 2); break; }
                var (a, b) = (e.Pins[0], e.Pins[1]);
                if (e.Parts.Count == 1 && row[a.Net] > row[b.Net]) (a, b) = (b, a);
                Put(a, At.Top, 0, -e.Height / 2);
                // Both ends on one line: the second lead comes out on the side.
                if (row[a.Net] == row[b.Net]) Put(b, At.Left, 0, e.Height / 2);
                else Put(b, At.Bottom, 0, e.Height / 2);
                if (e.Parts.Count == 1) e.Upper = new() { a.Pin };
                break;
            }
            case "bjt" or "fet":
            {
                (e.Height, e.Half) = (84, 34);
                var upper = Pnp(p.Type) ? Pin("E", "S") : Pin("C", "D");
                var lower = Pnp(p.Type) ? Pin("C", "D") : Pin("E", "S");
                var control = Pin("B", "G");
                if (upper is not null) Put(upper, At.Top, 0, -42);
                if (lower is not null) Put(lower, At.Bottom, 0, 42);
                if (control is not null) Put(control, At.Left, -34, 0);
                break;
            }
            case "opamp":
            {
                (e.Height, e.Half) = (110, 46);
                if (Pin("IN-") is { } minus) Put(minus, At.Left, -46, -20);
                if (Pin("IN+") is { } plus) Put(plus, At.Left, -46, 20);
                if (Pin("OUT") is { } output) Put(output, At.Right, 46, 0);
                if (Pin("V+") is { } vp) Put(vp, At.Top, 0, -55);
                if (Pin("V-") is { } vn) Put(vn, At.Bottom, 0, 55);
                break;
            }
            case "pot":
            {
                (e.Height, e.Half) = (84, 34);
                var ends = e.Pins.Where(t => t.Pin is not ("W" or "SIG")).OrderBy(t => row[t.Net]).ToList();
                if (ends.Count > 0) Put(ends[0], At.Top, 0, -42);
                if (ends.Count > 1) Put(ends[1], At.Bottom, 0, 42);
                if (Pin("W", "SIG") is { } wiper) Put(wiper, At.Left, -34, 0);
                break;
            }
            case "transformer":
            {
                (e.Height, e.Half) = (100, 34);
                if (Pin("P1") is { } p1) Put(p1, At.Left, -34, -32);
                if (Pin("P2") is { } p2) Put(p2, At.Left, -34, 32);
                if (Pin("S1") is { } s1) Put(s1, At.Right, 34, -32);
                if (Pin("S2") is { } s2) Put(s2, At.Right, 34, 32);
                break;
            }
            case "bridge":
            {
                (e.Height, e.Half) = (100, 46);
                if (Pin("+") is { } positive) Put(positive, At.Top, 0, -50);
                if (Pin("-") is { } negative) Put(negative, At.Bottom, 0, 50);
                if (Pin("AC1") is { } ac1) Put(ac1, At.Left, -46, 0);
                if (Pin("AC2") is { } ac2) Put(ac2, At.Right, 46, 0);
                break;
            }
            default:
            {
                var sorted = e.Pins.OrderBy(t => row[t.Net]).ThenBy(t => t.Pin, StringComparer.Ordinal).ToList();
                e.Height = sorted.Count * 24 + 40;
                e.Half = Math.Max(e.Shape == "board" ? 68 : 48, Math.Max(p.Id.Length, p.Type.Length) * 5 + sorted.Max(t => t.Pin.Length) * 5 + 8);
                // Outputs leave on the right, like the pins of a board.
                for (var i = 0; i < sorted.Count; i++)
                {
                    var right = e.Shape == "board" || sorted[i].Pin.StartsWith("OUT", StringComparison.Ordinal) || sorted[i].Pin is "COM" or "NO" or "NC";
                    Put(sorted[i], right ? At.Right : At.Left, right ? e.Half : -e.Half, -e.Height / 2 + 46 + i * 24);
                }
                e.Pins.Clear();
                e.Pins.AddRange(sorted);
                break;
            }
        }
    }

    private static string Value(CircuitDesign d, CircuitPart p)
    {
        var v = p.Value?.Trim() ?? "";
        return p.Type.ToLowerInvariant() switch
        {
            "resistor" or "speaker" or "potentiometer" or "relay" => Quantity(v, "Ω"),
            "capacitor" or "capacitor-electrolytic" => Quantity(v, "F"),
            "inductor" => Quantity(v, "H"),
            "vdc" or "zener" or "dcmotor" or "buck" or "boost" or "buckboost" => Quantity(v, "V"),
            "vac" => $"{Quantity(v, "V")}~ {Quantity(p.Props.TryGetValue("frequency", out var f) ? f : "50", "Hz")}",
            "pwm" => Quantity(v, "Hz"),
            "idc" => Quantity(v, "A"),
            "led" => v.ToLowerInvariant() switch { "green" => "LED verde", "yellow" => "LED giallo", "blue" => "LED blu", "white" => "LED bianco", _ => "LED rosso" },
            "pushbutton" or "pushbutton-6mm" => "pulsante",
            "transformer" => "1 : " + v,
            "npn" or "pnp" or "opamp" => d.Board == Power.Board ? Amplifiers.Model(p.Type, p.Value) ?? "" : v,
            "regulator" or "regulator-adj" => SpiceParts.Regulator(p.Value) ?? v,
            var t when t.StartsWith("bjt-", StringComparison.Ordinal) || t.StartsWith("mosfet-", StringComparison.Ordinal) || t.StartsWith("opamp-", StringComparison.Ordinal)
                || t.StartsWith("diode-", StringComparison.Ordinal) || t.StartsWith("zener-", StringComparison.Ordinal) => t[(t.IndexOf('-') + 1)..].ToUpperInvariant(),
            _ => "",
        };
    }

    private static string Symbol(CircuitDesign d, Element e)
    {
        var s = new StringBuilder();
        var (cx, cy) = (e.X, e.Y);
        void Line(string path, string fill = "none") => s.Append($"<path d=\"{path}\" stroke=\"{Ink}\" stroke-width=\"2.6\" stroke-linejoin=\"round\" fill=\"{fill}\"/>\n");
        void Circle(double x, double y, double r) => s.Append($"<circle cx=\"{N(x)}\" cy=\"{N(y)}\" r=\"{N(r)}\" fill=\"#ffffff\" stroke=\"{Ink}\" stroke-width=\"2.6\"/>\n");
        void Name(double x, double y, CircuitPart p, string anchor = "start")
        {
            var value = Value(d, p);
            s.Append(Text(x, value.Length > 0 ? y - 4 : y + 6, p.Id, 21, Ink, anchor, bold: true, halo: true));
            if (value.Length > 0) s.Append(Text(x, y + 22, value, 21, Ink, anchor, bold: true, halo: true));
        }
        var type = e.Parts[0].Type.ToLowerInvariant();
        switch (e.Shape)
        {
            case "two":
                for (var i = 0; i < e.Parts.Count; i++)
                {
                    var p = e.Parts[i];
                    var y = e.Centres[i];
                    if (i > 0 && y - 42 > e.Centres[i - 1] + 42) Line($"M{N(cx)} {N(e.Centres[i - 1] + 42)}V{N(y - 42)}");
                    var upper = i < e.Upper.Count ? e.Upper[i] : "";
                    Two(p, y, upper);
                    Name(cx + (p.Type is "vdc" or "vac" or "pwm" or "idc" ? 44 : 27), y, p);
                }
                break;
            case "bjt":
            {
                var pnp = Pnp(type);
                Circle(cx - 8, cy, 27);
                // The collector is on top for NPN, the emitter for PNP; the arrow is on the emitter.
                Line($"M{N(cx - 34)} {N(cy)}H{N(cx - 17)}M{N(cx - 17)} {N(cy - 17)}V{N(cy + 17)}M{N(cx - 17)} {N(cy - 8)}L{N(cx)} {N(cy - 22)}V{N(cy - 42)}M{N(cx - 17)} {N(cy + 8)}L{N(cx)} {N(cy + 22)}V{N(cy + 42)}");
                // NPN: out of the base, on the lower leg. PNP: into the base, on the upper leg.
                Line(pnp ? $"M{N(cx - 14)} {N(cy - 10)}l11 -2l-5 -8z" : $"M{N(cx)} {N(cy + 22)}l-11 -2l6 -8z", Ink);
                Name(cx + 26, cy, e.Parts[0]);
                break;
            }
            case "fet":
            {
                var p = Pnp(type);
                Circle(cx - 8, cy, 27);
                Line($"M{N(cx - 34)} {N(cy)}H{N(cx - 21)}M{N(cx - 21)} {N(cy - 15)}V{N(cy + 15)}M{N(cx - 13)} {N(cy - 18)}V{N(cy + 18)}M{N(cx - 13)} {N(cy - 12)}H{N(cx)}V{N(cy - 42)}M{N(cx - 13)} {N(cy + 12)}H{N(cx)}V{N(cy + 42)}");
                Line(p ? $"M{N(cx - 2)} {N(cy + (type == "pmos" ? -12 : 0))}l-8 -5v10z" : $"M{N(cx - 13)} {N(cy + 12)}l8 -5v10z", Ink);
                Name(cx + 26, cy, e.Parts[0]);
                break;
            }
            case "opamp":
            {
                Line($"M{N(cx - 34)} {N(cy - 40)}L{N(cx + 34)} {N(cy)}L{N(cx - 34)} {N(cy + 40)}Z", "#ffffff");
                Line($"M{N(cx - 46)} {N(cy - 20)}H{N(cx - 34)}M{N(cx - 46)} {N(cy + 20)}H{N(cx - 34)}M{N(cx + 34)} {N(cy)}H{N(cx + 46)}");
                if (e.Pins.Any(t => t.Pin == "V+")) Line($"M{N(cx)} {N(cy - 55)}V{N(cy - 20)}");
                if (e.Pins.Any(t => t.Pin == "V-")) Line($"M{N(cx)} {N(cy + 55)}V{N(cy + 20)}");
                Line($"M{N(cx - 28)} {N(cy - 20)}h10M{N(cx - 28)} {N(cy + 20)}h10m-5 -5v10");
                Name(cx + 16, cy - 44, e.Parts[0]);
                break;
            }
            case "transformer":
                foreach (var side in new[] { -1, 1 })
                {
                    Line($"M{N(cx + side * 34)} {N(cy - 32)}H{N(cx + side * 14)}" + string.Concat(Enumerable.Repeat($"a8 8 0 0 {(side < 0 ? 1 : 0)} 0 16", 4)) + $"H{N(cx + side * 34)}");
                    Line($"M{N(cx + side * 3)} {N(cy - 34)}v68");
                }
                Name(cx, cy - 58, e.Parts[0], "middle");
                break;
            case "bridge":
                Line($"M{N(cx)} {N(cy - 50)}v10l40 40l-40 40l-40 -40l40 -40M{N(cx)} {N(cy + 40)}v10M{N(cx - 46)} {N(cy)}h6M{N(cx + 40)} {N(cy)}h6", "none");
                s.Append(Text(cx, cy - 16, "+", 18, Ink, "middle", bold: true) + Text(cx, cy + 30, "−", 18, Ink, "middle", bold: true) +
                         Text(cx - 24, cy + 6, "~", 18, Ink, "middle", bold: true) + Text(cx + 24, cy + 6, "~", 18, Ink, "middle", bold: true));
                Name(cx + 34, cy - 42, e.Parts[0]);
                break;
            case "pot":
                Line($"M{N(cx)} {N(cy - 42)}V{N(cy - 27)}l12 4.5l-24 9l24 9l-24 9l24 9l-24 9l12 4.5V{N(cy + 42)}M{N(cx - 34)} {N(cy)}H{N(cx - 14)}");
                Line($"M{N(cx - 14)} {N(cy)}l-10 -5v10z", Ink);
                Name(cx + 27, cy, e.Parts[0]);
                break;
            default:
            {
                var p = e.Parts[0];
                var top = cy - e.Height / 2;
                s.Append($"<rect x=\"{N(cx - e.Half + 8)}\" y=\"{N(top)}\" width=\"{N(e.Half * 2 - 16)}\" height=\"{N(e.Height)}\" rx=\"6\" fill=\"#ffffff\" stroke=\"{Ink}\" stroke-width=\"2.6\"/>\n");
                var label = e.Shape != "board" ? p.Id : p.Id.ToLowerInvariant() switch
                {
                    "uno" => "Arduino Uno", "nano" => "Arduino Nano", "mega" => "Arduino Mega", "pico" => "Pi Pico", "pico-w" => "Pi Pico W",
                    _ => p.Id.ToUpperInvariant(),
                };
                s.Append(Text(cx, top + 20, label, 17, Ink, "middle", bold: true));
                if (e.Shape != "board") s.Append(Text(cx, top + e.Height + 18, p.Type, 16, Ink, "middle", halo: true));
                foreach (var t in e.Pins)
                {
                    var right = t.At == At.Right;
                    var edge = right ? cx + e.Half - 8 : cx - e.Half + 8;
                    Line($"M{N(edge)} {N(cy + t.Dy)}H{N(cx + t.Dx)}");
                    s.Append(Text(right ? edge - 6 : edge + 6, cy + t.Dy + 5, e.Shape == "board" && t.Pin.StartsWith("GND", StringComparison.Ordinal) ? "GND" : PinName(t.Pin), 16, Ink, right ? "end" : "start"));
                }
                break;
            }
        }
        return s.ToString();

        // A two-pin part centred at y, 84 high, with pin `upper` towards the top.
        void Two(CircuitPart p, double y, string upper)
        {
            var t = p.Type.ToLowerInvariant();
            var (a, b) = (N(y - 42), N(y + 42));
            void Leads(double half) => Line($"M{N(cx)} {a}V{N(y - half)}M{N(cx)} {N(y + half)}V{b}");
            if (t is "resistor" or "photoresistor-sensor" or "ntc-temperature-sensor")
                Line($"M{N(cx)} {a}V{N(y - 27)}l14 4.5l-28 9l28 9l-28 9l28 9l-28 9l14 4.5V{b}");
            else if (t is "capacitor" or "capacitor-electrolytic")
            {
                Leads(6);
                if (t == "capacitor") Line($"M{N(cx - 20)} {N(y - 6)}h40M{N(cx - 20)} {N(y + 6)}h40");
                else
                {
                    var plus = upper is "+" or "" ? -1 : 1;
                    Line($"M{N(cx - 20)} {N(y + 6 * plus)}h40M{N(cx - 20)} {N(y - 6 * plus - 4 * plus)}q20 {N(8 * plus)} 40 0");
                    Line($"M{N(cx - 24)} {N(y + 20 * plus)}h10m-5 -5v10");
                }
            }
            else if (t is "inductor" or "relay")
            {
                Leads(32);
                Line($"M{N(cx)} {N(y - 32)}" + string.Concat(Enumerable.Repeat("a8 8 0 0 1 0 16", 4)));
            }
            else if (t == "led" || IsDiode(t))
            {
                // Pointing from anode to cathode.
                var dir = upper == "C" ? -1 : 1;
                Leads(13);
                Line($"M{N(cx - 14)} {N(y - 13 * dir)}H{N(cx + 14)}L{N(cx)} {N(y + 11 * dir)}Z", "#ffffff");
                var bar = N(y + 13 * dir);
                Line(t.StartsWith("zener", StringComparison.Ordinal) ? $"M{N(cx - 18)} {N(y + 7 * dir)}L{N(cx - 14)} {bar}H{N(cx + 14)}L{N(cx + 18)} {N(y + 19 * dir)}" : $"M{N(cx - 14)} {bar}H{N(cx + 14)}");
                if (t == "led") Line($"M{N(cx - 19)} {N(y - 6)}l-10 -8m0 6v-6h6M{N(cx - 19)} {N(y + 8)}l-10 -8m0 6v-6h6");
            }
            else if (t is "vdc" or "vac" or "pwm" or "idc" or "dcmotor" or "instr-voltmeter" or "instr-ammeter" or "power-supply" or "signal-generator")
            {
                Leads(t is "dcmotor" or "instr-voltmeter" or "instr-ammeter" ? 24 : 34);
                Circle(cx, y, t is "dcmotor" or "instr-voltmeter" or "instr-ammeter" ? 24 : 34);
                if (t == "vdc")
                {
                    var (plus, minus) = upper is "-" or "−" ? (y + 13, y - 13) : (y - 13, y + 13);
                    Line($"M{N(cx - 11)} {N(plus)}h22m-11 -11v22M{N(cx - 11)} {N(minus)}h22");
                }
                else if (t == "vac") Line($"M{N(cx - 18)} {N(y)}q9 -20 18 0t18 0");
                else if (t == "pwm") Line($"M{N(cx - 18)} {N(y + 9)}v-18h18v18h18v-18");
                else if (t == "idc")
                {
                    var dir = upper == "-" ? 1 : -1;
                    Line($"M{N(cx)} {N(y - 18 * dir)}V{N(y + 18 * dir)}m-7 {N(-9 * dir)}l7 {N(9 * dir)}l7 {N(-9 * dir)}");
                }
                else s.Append(Text(cx, y + 7, t == "dcmotor" ? "M" : t == "instr-voltmeter" ? "V" : t == "instr-ammeter" ? "A" : "~", 20, Ink, "middle", bold: true));
            }
            else if (t.StartsWith("pushbutton", StringComparison.Ordinal) || t == "slide-switch")
            {
                Leads(16);
                Line($"M{N(cx)} {N(y + 16)}L{N(cx - 17)} {N(y - 14)}");
                Circle(cx, y - 16, 4);
                Circle(cx, y + 16, 4);
            }
            else if (t == "speaker")
            {
                Leads(16);
                Line($"M{N(cx - 7)} {N(y - 16)}h12v32h-12zM{N(cx - 7)} {N(y - 16)}l-14 -10v52l14 -10", "#ffffff");
            }
            else
            {
                Leads(24);
                s.Append($"<rect x=\"{N(cx - 20)}\" y=\"{N(y - 24)}\" width=\"40\" height=\"48\" rx=\"5\" fill=\"#ffffff\" stroke=\"{Ink}\" stroke-width=\"2.6\"/>\n");
                s.Append(Text(cx, y + 5, t.Length > 4 ? t[..4] : t, 12, Ink, "middle"));
            }
        }
    }
}
