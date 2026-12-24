using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace PcControlCenter.Core.Circuits;

/// <summary>Runs a netlist and returns the samples of the asked vectors (tests: fake).</summary>
public interface ISpiceRunner
{
    /// <summary>Rows of (time, one value per vector).</summary>
    Task<IReadOnlyList<double[]>> TransientAsync(string netlist, IReadOnlyList<string> vectors, CancellationToken ct);
}

/// <summary>ngspice installed on the PC (the console program of the official Windows package, or one in the PATH).</summary>
public sealed class NgSpiceCli(string? program = null) : ISpiceRunner
{
    public static string? Find()
    {
        var names = OperatingSystem.IsWindows() ? new[] { "ngspice_con.exe", "ngspice.exe" } : new[] { "ngspice" };
        var folders = new List<string> { @"C:\Spice64\bin", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Spice64", "bin") };
        folders.AddRange((Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries));
        return folders.SelectMany(f => names.Select(n => Path.Combine(f, n))).FirstOrDefault(File.Exists);
    }

    public async Task<IReadOnlyList<double[]>> TransientAsync(string netlist, IReadOnlyList<string> vectors, CancellationToken ct)
    {
        var exe = program ?? Find() ?? throw new InvalidOperationException("Per trasformatori e convertitori serve ngspice: segui la guida in documentation/CIRCUITI.md");
        var dir = Directory.CreateTempSubdirectory("pcc-spice-").FullName;
        try
        {
            var control = $".control\nrun\nset wr_singlescale\nwrdata out.txt {string.Join(' ', vectors)}\nquit\n.endc\n.end\n";
            await File.WriteAllTextAsync(Path.Combine(dir, "c.cir"), netlist + control, ct);
            var psi = new ProcessStartInfo(exe) { WorkingDirectory = dir, UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            psi.ArgumentList.Add("-b");
            psi.ArgumentList.Add("c.cir");
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(TimeSpan.FromMinutes(3));
            using var p = Process.Start(psi)!;
            try
            {
                var output = p.StandardOutput.ReadToEndAsync(limit.Token);
                var errors = p.StandardError.ReadToEndAsync(limit.Token);
                await p.WaitForExitAsync(limit.Token);
                await Task.WhenAll(output, errors);
            }
            catch (OperationCanceledException)
            {
                p.Kill(true);
                if (ct.IsCancellationRequested) throw;
                throw new InvalidOperationException("La simulazione è troppo lunga");
            }
            var file = Path.Combine(dir, "out.txt");
            if (!File.Exists(file)) throw new SimulationFailedException("ngspice non riesce a risolvere il circuito (controlla massa, sorgenti e valori)");
            return File.ReadLines(file).Select(l => l.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                    .Select(x => double.Parse(x, NumberStyles.Float, CultureInfo.InvariantCulture)).ToArray())
                .Where(r => r.Length == vectors.Count + 1).ToList();
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }
}

public sealed class SimulationFailedException(string message) : Exception(message);

/// <summary>
/// The circuits Velxio cannot do: transformers, rectifiers and DC-DC converters (board "spice"), simulated with ngspice.
/// Every name and number is checked and rewritten here: nothing of the model's text reaches ngspice, which could
/// otherwise run commands.
/// </summary>
public static partial class Power
{
    public const string Board = "spice";

    public sealed record Kind(string[] Pins, string Help);

    public static readonly IReadOnlyDictionary<string, Kind> Kinds = new Dictionary<string, Kind>(StringComparer.OrdinalIgnoreCase)
    {
        ["ground"] = new(new[] { "G" }, "massa"),
        ["vdc"] = new(new[] { "+", "-" }, "sorgente continua, value=volt"),
        ["vac"] = new(new[] { "+", "-" }, "sorgente sinusoidale, value=volt efficaci, props frequency"),
        ["pwm"] = new(new[] { "+", "-" }, "onda quadra per pilotare un mosfet, value=hertz, props duty (0-1) e voltage"),
        ["resistor"] = new(new[] { "1", "2" }, "value=ohm"),
        ["capacitor"] = new(new[] { "1", "2" }, "value=farad"),
        ["inductor"] = new(new[] { "1", "2" }, "value=henry"),
        ["diode"] = new(new[] { "A", "C" }, "raddrizzatore"),
        ["schottky"] = new(new[] { "A", "C" }, "diodo veloce"),
        ["zener"] = new(new[] { "A", "C" }, "value=volt di zener"),
        ["bridge"] = new(new[] { "AC1", "AC2", "+", "-" }, "ponte raddrizzatore"),
        ["nmos"] = new(new[] { "D", "G", "S" }, "mosfet a canale N usato come interruttore"),
        ["npn"] = new(new[] { "C", "B", "E" }, "transistor, value=2N2222|BC547|2N3904|2N3055"),
        ["pnp"] = new(new[] { "C", "B", "E" }, "transistor, value=2N3906|BC557|2N2907"),
        ["opamp"] = new(new[] { "IN+", "IN-", "OUT", "V+", "V-" }, "amplificatore operazionale alimentato su V+ e V-, value=LM358|TL072|LM741"),
        ["speaker"] = new(new[] { "1", "2" }, "altoparlante, value=ohm"),
        ["led"] = new(new[] { "A", "C" }, "value=red|green|yellow|blue|white"),
        ["pmos"] = new(new[] { "D", "G", "S" }, "mosfet a canale P"),
        ["njf"] = new(new[] { "D", "G", "S" }, "jfet a canale N"),
        ["regulator"] = new(new[] { "IN", "GND", "OUT" }, "regolatore lineare, value=7805|7809|7812"),
        ["regulator-adj"] = new(new[] { "IN", "ADJ", "OUT" }, "regolatore regolabile, value=LM317"),
        ["ne555"] = new(new[] { "GND", "TRIG", "OUT", "RESET", "CTRL", "THR", "DIS", "VCC" }, "timer 555"),
        ["potentiometer"] = new(new[] { "1", "W", "2" }, "value=ohm, props position (0-1)"),
        ["idc"] = new(new[] { "+", "-" }, "generatore di corrente, value=ampere"),
        ["dcmotor"] = new(new[] { "1", "2" }, "motore in continua, value=volt nominali, props r (ohm)"),
        ["relay"] = new(new[] { "A", "B", "COM", "NO", "NC" }, "relè, bobina A-B (value=ohm, props voltage nominale) e contatto"),
        ["optocoupler"] = new(new[] { "A", "K", "C", "E" }, "fotoaccoppiatore, props ctr"),
        ["transformer"] = new(new[] { "P1", "P2", "S1", "S2" }, "value=rapporto spire secondario/primario, props lp (henry del primario)"),
        ["buck"] = new(new[] { "IN+", "IN-", "OUT+", "OUT-" }, "modulo DC-DC riduttore, value=volt in uscita, props imax, efficiency"),
        ["boost"] = new(new[] { "IN+", "IN-", "OUT+", "OUT-" }, "modulo DC-DC elevatore, value=volt in uscita, props imax, efficiency"),
        ["buckboost"] = new(new[] { "IN+", "IN-", "OUT+", "OUT-" }, "modulo DC-DC riduttore-elevatore, value=volt in uscita"),
    };

    public static string PartList => string.Join("; ", Kinds.Select(k => $"{k.Key}[{string.Join(' ', k.Value.Pins)}] {k.Value.Help}"));

    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9_]{0,15}$")]
    private static partial Regex Name();

    [GeneratedRegex(@"^\s*(\d+(?:[.,]\d+)?)\s*(meg|M|k|K|m|u|µ|n|p)?\s*(?:V|A|Hz|H|F|Ω|ohm)?\s*$")]
    private static partial Regex Quantity();

    /// <summary>"4.7k", "100n", "50Hz"; null when it is not a number.</summary>
    public static double? Number(string? text)
    {
        if (text is null || Quantity().Match(text) is not { Success: true } m) return null;
        var v = double.Parse(m.Groups[1].Value.Replace(',', '.'), CultureInfo.InvariantCulture);
        return v * m.Groups[2].Value switch { "meg" or "M" => 1e6, "k" or "K" => 1e3, "m" => 1e-3, "u" or "µ" => 1e-6, "n" => 1e-9, "p" => 1e-12, _ => 1 };
    }

    private static double Setting(CircuitPart p, string name, double otherwise) =>
        p.Props.TryGetValue(name, out var s) && Number(s) is { } v ? v : otherwise;

    /// <summary>The pins joined by wires, as sets of "part.pin"; null entries are reported as errors.</summary>
    public static (IReadOnlyList<IReadOnlyList<string>> Nets, List<string> Errors) Nets(CircuitDesign d)
    {
        var errors = new List<string>();
        var parent = new Dictionary<string, string>();
        foreach (var p in d.Parts)
            if (Kinds.TryGetValue(p.Type, out var k))
                foreach (var pin in k.Pins) parent[$"{p.Id}.{pin}"] = $"{p.Id}.{pin}";
        string Root(string x)
        {
            while (parent[x] != x) x = parent[x];
            return x;
        }
        foreach (var w in d.Wires)
        {
            var (a, b) = (w.From.Replace('−', '-'), w.To.Replace('−', '-'));
            if (!parent.ContainsKey(a)) errors.Add($"Pin inesistente: {w.From}");
            if (!parent.ContainsKey(b)) errors.Add($"Pin inesistente: {w.To}");
            if (parent.ContainsKey(a) && parent.ContainsKey(b)) parent[Root(a)] = Root(b);
        }
        return (parent.Keys.GroupBy(Root).Select(g => (IReadOnlyList<string>)g.ToList()).ToList(), errors);
    }

    public static IReadOnlyList<string> Check(CircuitDesign d)
    {
        var errors = new List<string>();
        if (d.Parts.Count is 0 or > 40) errors.Add("Servono da 1 a 40 componenti");
        foreach (var p in d.Parts)
        {
            if (!Name().IsMatch(p.Id)) errors.Add($"Nome di componente non valido: «{p.Id}» (solo lettere e numeri)");
            if (!Kinds.ContainsKey(p.Type)) errors.Add($"Tipo di componente sconosciuto: {p.Type} ({p.Id})");
            var needsValue = p.Type.ToLowerInvariant() is "vdc" or "vac" or "pwm" or "resistor" or "speaker" or "potentiometer" or "idc" or "dcmotor" or "relay" or "capacitor" or "inductor" or "zener" or "transformer" or "buck" or "boost" or "buckboost";
            if (needsValue && Number(p.Value) is not > 0) errors.Add($"{p.Id}: manca un value numerico maggiore di zero");
            if (p.Type.ToLowerInvariant() is "npn" or "pnp" or "opamp" && Amplifiers.Model(p.Type, p.Value) is null)
                errors.Add($"{p.Id}: modello non disponibile, usa uno di quelli in elenco");
            if (p.Type.ToLowerInvariant() is "regulator" or "regulator-adj" &&
                (SpiceParts.Regulator(p.Value) is not { } r || (r == "LM317") != (p.Type.ToLowerInvariant() == "regulator-adj")))
                errors.Add($"{p.Id}: regulator vuole 7805, 7809 o 7812; regulator-adj vuole LM317");
        }
        if (d.Parts.GroupBy(p => p.Id, StringComparer.OrdinalIgnoreCase).Any(g => g.Count() > 1)) errors.Add("Nomi di componenti ripetuti");
        if (!d.Parts.Any(p => p.Type.ToLowerInvariant() is "vdc" or "vac")) errors.Add("Manca la sorgente di alimentazione (vdc o vac)");
        if (!d.Parts.Any(p => p.Type.Equals("ground", StringComparison.OrdinalIgnoreCase))) errors.Add("Manca la massa (ground)");
        if (errors.Count > 0) return errors;

        var (nets, wrong) = Nets(d);
        errors.AddRange(wrong);
        if (errors.Count > 0) return errors;
        foreach (var p in d.Parts)
            foreach (var pin in Kinds[p.Type].Pins)
                if (!SpiceParts.MayFloat(p.Type, pin) && nets.First(n => n.Contains($"{p.Id}.{pin}")).Count == 1) errors.Add($"{p.Id}.{pin} non è collegato");
        foreach (var c in d.Checks)
        {
            var part = d.Parts.FirstOrDefault(p => p.Id == c.Part);
            var fits = part is not null && (c.Min is not null || c.Max is not null) && c.Press is null && c.Type switch
            {
                "voltage" => Kinds[part.Type].Pins.Length is 2 or 4,
                "current" => part.Type.ToLowerInvariant() is "resistor" or "speaker",
                "frequency" or "duty" => Kinds[part.Type].Pins.Length is 2 or 4,
                _ when Amplifiers.IsMeasure(c.Type) => Kinds[part.Type].Pins.Length is 2 or 4 && Amplifiers.Input(d, c) is not null,
                _ => false,
            };
            if (!fits) errors.Add($"Controllo non valido: {c.Type} su {c.Part} (voltage su un componente, current su una resistenza, gain, thd, lowcut e highcut sull'uscita con una sorgente vac, frequency e duty sull'uscita di un oscillatore; con min o max)");
        }
        return errors;
    }

    /// <summary>Netlist of a design that passed <see cref="Check"/>, and the node of every pin ("0" = ground).</summary>
    /// <param name="sweep">The signal source to sweep in frequency, instead of running in time.</param>
    public static (string Netlist, IReadOnlyDictionary<string, string> Nodes, double From) Netlist(CircuitDesign d, string? sweep = null)
    {
        var nodes = new Dictionary<string, string>();
        var n = 0;
        foreach (var net in Nets(d).Nets)
        {
            var ground = net.Any(x => d.Parts.Any(p => p.Type.Equals("ground", StringComparison.OrdinalIgnoreCase) && x == p.Id + ".G"));
            var name = ground ? "0" : "n" + ++n;
            foreach (var pin in net) nodes[pin] = name;
        }
        var s = new StringBuilder("circuito di Aurora\n");
        string F(double v) => v.ToString("G6", CultureInfo.InvariantCulture);
        double slowest = double.MaxValue, fastest = 0;
        // Without a signal of its own an oscillator starts only if the supply is switched on.
        var oscillation = d.Checks.FirstOrDefault(c => c.Type == "frequency") ?? d.Checks.FirstOrDefault(c => c.Type == "duty");
        var switchOn = oscillation is not null && !d.Parts.Any(p => p.Type.ToLowerInvariant() is "vac" or "pwm");
        foreach (var p in d.Parts)
        {
            string N(string pin) => nodes[$"{p.Id}.{pin}"];
            var (id, v) = (p.Id, Number(p.Value) ?? 0);
            switch (p.Type.ToLowerInvariant())
            {
                case "vdc": s.AppendLine($"V{id} {N("+")} {N("-")} " + (switchOn ? $"PULSE(0 {F(v)} 0 10u 10u 1e9 2e9)" : $"DC {F(v)}")); break;
                case "vac":
                    var f = Math.Clamp(Setting(p, "frequency", 50), 1, 1e6);
                    (slowest, fastest) = (Math.Min(slowest, f), Math.Max(fastest, f));
                    s.AppendLine($"V{id} {N("+")} {N("-")} SIN(0 {F(v * Math.Sqrt(2))} {F(f)}) AC {(id == sweep ? 1 : 0)}"); break;
                case "pwm":
                    var hz = Math.Clamp(v, 1, 2e6);
                    fastest = Math.Max(fastest, hz);
                    var on = Math.Clamp(Setting(p, "duty", 0.5), 0.01, 0.99) / hz;
                    s.AppendLine($"V{id} {N("+")} {N("-")} PULSE(0 {F(Setting(p, "voltage", 10))} 0 {F(0.005 / hz)} {F(0.005 / hz)} {F(on)} {F(1 / hz)})"); break;
                case "resistor" or "speaker": s.AppendLine($"R{id} {N("1")} {N("2")} {F(v)}"); break;
                case "capacitor": s.AppendLine($"C{id} {N("1")} {N("2")} {F(v)}"); break;
                case "inductor": s.AppendLine($"L{id} {N("1")} {N("2")} {F(v)}"); break;
                case "diode": s.AppendLine($"D{id} {N("A")} {N("C")} DRECT"); break;
                case "schottky": s.AppendLine($"D{id} {N("A")} {N("C")} DSCH"); break;
                case "zener": s.AppendLine($"D{id} {N("A")} {N("C")} DZ{id}\n.model DZ{id} D(BV={F(v)} IBV=5m RS=5)"); break;
                case "bridge":
                    s.AppendLine($"D{id}a {N("AC1")} {N("+")} DRECT\nD{id}b {N("AC2")} {N("+")} DRECT\nD{id}c {N("-")} {N("AC1")} DRECT\nD{id}d {N("-")} {N("AC2")} DRECT"); break;
                case "nmos": s.AppendLine($"M{id} {N("D")} {N("G")} {N("S")} {N("S")} MSW"); break;
                case "npn" or "pnp" or "opamp":
                    s.AppendLine(Amplifiers.Spice(p, N));
                    // A tiny kick to one side, or a symmetrical oscillator would stay balanced for ever.
                    if (switchOn && p == d.Parts.First(x => x.Type.ToLowerInvariant() is "npn" or "pnp" or "opamp"))
                        s.AppendLine($"I{id}kick 0 {N(p.Type == "opamp" ? "IN+" : "B")} PULSE(0 10u 20u 1u 1u 200u 1e9)");
                    break;
                case "transformer":
                    var lp = Math.Clamp(Setting(p, "lp", 2), 1e-7, 100);
                    // A little winding resistance; two coupled inductors with inductance in the square of the turns.
                    s.AppendLine($"R{id}p {N("P1")} {id}a 0.5\nL{id}p {id}a {N("P2")} {F(lp)}\nL{id}s {N("S1")} {id}b {F(lp * v * v)}\nR{id}s {id}b {N("S2")} {F(Math.Max(0.01, 0.5 * v * v))}\nK{id} L{id}p L{id}s 0.999"); break;
                case "led" or "pmos" or "njf" or "idc" or "potentiometer" or "relay" or "optocoupler" or "dcmotor" or "ne555" or "regulator" or "regulator-adj":
                    s.AppendLine(SpiceParts.Spice(p, N, v, (name, otherwise) => Setting(p, name, otherwise))); break;
                case "buck" or "boost" or "buckboost":
                    var eff = Math.Clamp(Setting(p, "efficiency", 0.88), 0.3, 1);
                    var max = Math.Clamp(Setting(p, "imax", 3), 0.01, 100);
                    var vin = $"V({N("IN+")},{N("IN-")})";
                    var target = p.Type.ToLowerInvariant() switch
                    {
                        "buck" => $"min({F(v)}, max({vin}-1, 0))",
                        "boost" => $"({vin} > 2 ? max({F(v)}, {vin}-0.5) : max({vin}-0.5, 0))",
                        _ => $"({vin} > 2 ? {F(v)} : 0)",
                    };
                    // Averaged model: the output follows its setting up to imax; the input draws the same power plus losses.
                    s.AppendLine($"B{id}o {id}i {N("OUT-")} V = {target}\nV{id}s {id}i {id}o DC 0\nR{id}o {id}o {N("OUT+")} 0.05");
                    s.AppendLine($"B{id}in {N("IN+")} {N("IN-")} I = min(max(I(V{id}s),0), {F(max)}) * V({id}i,{N("OUT-")}) / ({F(eff)} * max({vin}, 1))");
                    break;
            }
        }
        s.AppendLine(".model DRECT D(IS=1n RS=0.04 N=1.7 BV=1000 CJO=20p)\n.model DSCH D(IS=1u RS=0.03 N=1.05 BV=100 CJO=100p)\n.model MSW NMOS(LEVEL=1 VTO=2.5 KP=20 RD=0.02)");
        // Start-up first, then ten periods of the slowest signal are measured.
        var period = slowest < double.MaxValue ? 1 / slowest : 0.002;
        var from = slowest < double.MaxValue ? 20 * period : 0.02;
        var end = from + (slowest < double.MaxValue ? 10 * period : 0.01);
        var step = Math.Max(end / 1e6, fastest > 0 ? 1 / (fastest * 100) : end / 5000);
        if (switchOn)
        {
            var low = oscillation!.Type == "frequency" ? Math.Clamp(oscillation.Min ?? (oscillation.Max ?? 10) / 10, 0.2, 1e6) : 1;
            var high = oscillation.Type == "frequency" ? Math.Clamp(oscillation.Max ?? low * 10, low, 1e6) : 1000;
            from = Math.Max(5 / low, 0.005);
            end = from + 10 / low;
            step = Math.Max(end / 1e6, 1 / (high * 100));
        }
        // rshunt gives every isolated winding a path to ground.
        // Gear damps what it cannot follow, which hides distortion: an amplifier is run with the trapezoidal method.
        var method = d.Checks.Any(c => Amplifiers.IsMeasure(c.Type)) ? "trap" : "gear";
        s.AppendLine($".options rshunt=1e9 method={method}\n" + (sweep is null ? $".tran {F(step)} {F(end)} {F(from)} {F(step)}" : ".ac dec 20 1 10meg"));
        return (s.ToString(), nodes, from);
    }

    /// <summary>Which node voltages the checks need.</summary>
    public static IReadOnlyList<string> Vectors(CircuitDesign d, IReadOnlyDictionary<string, string> nodes) =>
        nodes.Values.Distinct().Where(x => x != "0").OrderBy(x => x, StringComparer.Ordinal).Select(x => $"v({x})").ToList();

    /// <summary>Real and imaginary part of every node, for the frequency sweep.</summary>
    public static IReadOnlyList<string> SweepVectors(IReadOnlyDictionary<string, string> nodes) =>
        nodes.Values.Distinct().Where(x => x != "0").OrderBy(x => x, StringComparer.Ordinal).SelectMany(x => new[] { $"vr({x})", $"vi({x})" }).ToList();

    /// <summary>The source swept for the lowcut and highcut checks; null when there are none.</summary>
    public static string? Sweep(CircuitDesign d) =>
        d.Checks.FirstOrDefault(c => c.Type is "lowcut" or "highcut") is { } c ? Amplifiers.Input(d, c)?.Id : null;

    public static IReadOnlyList<CheckOutcome> Evaluate(CircuitDesign d, IReadOnlyDictionary<string, string> nodes, IReadOnlyList<double[]> rows,
        IReadOnlyList<double[]>? sweep = null)
    {
        var vectors = Vectors(d, nodes).ToList();
        double At(double[] row, string node) => node == "0" ? 0 : row[1 + vectors.IndexOf($"v({node})")];
        return d.Checks.Select(c =>
        {
            var p = d.Parts.First(x => x.Id == c.Part);
            var pins = Kinds[p.Type].Pins;
            // Two pins: across the part. Four: at its output (secondary, DC side).
            var (a, b) = pins.Length == 4 ? (pins[2], pins[3]) : (pins[0], pins[1]);
            var values = rows.Select(r => At(r, nodes[$"{p.Id}.{a}"]) - At(r, nodes[$"{p.Id}.{b}"])).ToList();
            if (c.Type is "frequency" or "duty")
            {
                if (SpiceParts.Oscillation(rows.Select(r => r[0]).ToList(), values) is not { } wave)
                    return new CheckOutcome(Checks.Describe(c), false, "non oscilla");
                var seen = c.Type == "frequency" ? wave.Frequency : wave.Duty;
                return new CheckOutcome(Checks.Describe(c), seen >= (c.Min ?? double.MinValue) && seen <= (c.Max ?? double.MaxValue),
                    seen.ToString(seen < 10 ? "0.##" : "0.#", CultureInfo.InvariantCulture) + (c.Type == "frequency" ? " Hz" : " %"));
            }
            if (Amplifiers.IsMeasure(c.Type)) return Measure(d, nodes, c, a, b, values, rows, sweep);
            var divide = c.Type == "current" ? Number(p.Value)!.Value : 1;
            // Time steps are not equal: each sample counts for the time it lasts.
            var weights = rows.Select((r, i) => i + 1 < rows.Count ? rows[i + 1][0] - r[0] : 0).ToList();
            var total = weights.Sum();
            if (total <= 0) return new CheckOutcome(Checks.Describe(c), false, "nessun dato dalla simulazione");
            var v = (c.Quantity ?? "dc") switch
            {
                "rms" => Math.Sqrt(values.Select((x, i) => x * x * weights[i]).Sum() / total),
                "pp" => values.Max() - values.Min(),
                _ => values.Select((x, i) => x * weights[i]).Sum() / total,
            } / divide;
            return new CheckOutcome(Checks.Describe(c), v >= (c.Min ?? double.MinValue) && v <= (c.Max ?? double.MaxValue),
                v.ToString("0.###", CultureInfo.InvariantCulture) + (c.Type == "current" ? " A" : " V"));
        }).ToList();
    }

    private static CheckOutcome Measure(CircuitDesign d, IReadOnlyDictionary<string, string> nodes, CircuitCheck c, string a, string b,
        IReadOnlyList<double> output, IReadOnlyList<double[]> rows, IReadOnlyList<double[]>? sweep)
    {
        var source = Amplifiers.Input(d, c)!;
        double value;
        string observed;
        if (c.Type is "lowcut" or "highcut")
        {
            if (sweep is null || sweep.Count < 2) return new CheckOutcome(Checks.Describe(c), false, "nessun dato dalla simulazione");
            var vectors = SweepVectors(nodes).ToList();
            System.Numerics.Complex At(double[] row, string pin)
            {
                var node = nodes[pin];
                return node == "0" ? System.Numerics.Complex.Zero : new System.Numerics.Complex(row[1 + vectors.IndexOf($"vr({node})")], row[1 + vectors.IndexOf($"vi({node})")]);
            }
            var gain = sweep.Select(r => (At(r, $"{c.Part}.{a}") - At(r, $"{c.Part}.{b}")).Magnitude).ToList();
            var (low, high) = Amplifiers.Band(sweep.Select(r => r[0]).ToList(), gain);
            value = c.Type == "lowcut" ? low : high;
            // At an end of the sweep the gain never fell.
            observed = value <= sweep[0][0] ? "sotto 1 Hz" : value >= sweep[^1][0] ? "oltre 10 MHz"
                : value.ToString(value < 10 ? "0.##" : "0", CultureInfo.InvariantCulture) + " Hz";
        }
        else
        {
            var frequency = Math.Clamp(Setting(source, "frequency", 50), 1, 1e6);
            var time = rows.Select(r => r[0]).ToList();
            var harmonics = Amplifiers.Harmonics(time, output, frequency);
            if (harmonics[0] < 1e-9) return new CheckOutcome(Checks.Describe(c), false, "in uscita non c'è segnale");
            if (c.Type == "thd")
            {
                value = 100 * Math.Sqrt(harmonics.Skip(1).Sum(h => h * h)) / harmonics[0];
                observed = value.ToString("0.##", CultureInfo.InvariantCulture) + " %";
            }
            else
            {
                var input = Number(source.Value)!.Value * Math.Sqrt(2);
                value = harmonics[0] / input;
                observed = value.ToString("0.##", CultureInfo.InvariantCulture) + " volte (" +
                    (20 * Math.Log10(value)).ToString("0.#", CultureInfo.InvariantCulture) + " dB)";
            }
        }
        return new CheckOutcome(Checks.Describe(c), value >= (c.Min ?? double.MinValue) && value <= (c.Max ?? double.MaxValue), observed);
    }

    /// <summary>True when a source is high enough to hurt.</summary>
    public static bool Dangerous(CircuitDesign d) => d.Parts.Any(p =>
        p.Type.Equals("vac", StringComparison.OrdinalIgnoreCase) && Number(p.Value) > 25 ||
        p.Type.Equals("vdc", StringComparison.OrdinalIgnoreCase) && Number(p.Value) > 60);
}
