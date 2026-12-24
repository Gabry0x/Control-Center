using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using PcControlCenter.Core.Documents;

namespace PcControlCenter.Core.Circuits;

/// <summary>
/// A finished design: the project for Velxio (or the drawing), whether its program was built and what the simulation
/// showed. <c>Assembly</c> is the page with the shopping list and the steps.
/// </summary>
public sealed record CircuitResult(CircuitDesign Design, string File, bool Compiled, IReadOnlyList<CheckOutcome> Outcomes, string? NotChecked = null)
{
    public string Assembly => Path.ChangeExtension(File, null) + " montaggio.html";
}

/// <summary>
/// "Progettami un circuito": the model on the PC writes parts, wires and program (no online tokens), the checks in
/// <see cref="Circuit"/> send mistakes back to it, then the model leaves memory, Velxio builds and runs the program and
/// the results are compared with the ones expected.
/// </summary>
public sealed class CircuitService(ITextModel model, Func<CancellationToken, Task> freeModel, VelxioSimulator velxio, ICircuitProbe probe, ISpiceRunner spice, Func<string> folder, TimeProvider time)
{
    public const int Attempts = 3;
    /// <summary>Frees the models and keeps the heavy work to the simulator alone until disposed.</summary>
    public Func<CancellationToken, Task<IDisposable>>? Hold { get; set; }
    private readonly SemaphoreSlim _one = new(1, 1);
    /// <summary>The files (without extension) written by the request in progress: only the one returned stays.</summary>
    private readonly List<string> _tries = new();

    private static string Instructions =>
        "Sei un progettista di circuiti elettronici. Rispondi solo con un oggetto JSON:\n" +
        "{\"name\":\"...\",\"board\":\"uno|nano|mega|esp32|none\",\"parts\":[{\"id\":\"R1\",\"type\":\"resistor\",\"value\":\"220\"}]," +
        "\"wires\":[[\"uno.13\",\"R1.1\"],[\"R1.2\",\"D1.A\"],[\"D1.C\",\"uno.GND.1\"]],\"sketch\":\"void setup(){}\\nvoid loop(){}\",\"checks\":[{\"type\":\"blink\",\"part\":\"D1\"}]}\n" +
        "checks: i risultati che la simulazione deve dare perché il circuito faccia quello che è stato chiesto (almeno uno, massimo 10), " +
        "ricavati dalla richiesta e non dal tuo progetto. Tipi: {\"type\":\"serial\",\"text\":\"...\"}; blink, on, off con \"part\" (led o buzzer); " +
        "angle con part (servo o stepper-motor), min, max; moves con part (servo o stepper-motor); display con part (lcd) e text; current con part (ammeter in serie), min, max in ampere; voltage con part (un voltmeter collegato dove serve misurare), quantity dc|rms|pp, min, max in volt. " +
        "Con \"press\":\"B1\" il controllo vale tenendo premuto il pulsante B1.\n" +
        "Usa solo questi componenti, con i pin tra parentesi quadre: " + Circuit.PartList + ".\n" +
        "Schede (board) e pin: " + Circuit.BoardList + ".\n" +
        "Per elettronica analogica (amplificatori, filtri, oscillatori, timer 555, transistor, trasformatori, raddrizzatori, alimentatori, regolatori, convertitori DC-DC) senza microcontrollore usa \"board\":\"spice\", senza sketch e solo con questi componenti: " +
        Power.PartList + ". Lì serve un componente ground, i checks sono voltage (su un componente; per trasformatori, ponti e moduli misura l'uscita) " +
        "o current (su una resistenza), con quantity dc|rms|pp e min o max.\n" +
        "Amplificatori: il segnale d'ingresso è un vac (value=volt efficaci, es. \"10m\", props frequency \"1k\"), l'alimentazione un vdc; " +
        "i condensatori di accoppiamento isolano ingresso e uscita. Checks sull'uscita (la resistenza o l'altoparlante di carico): " +
        "gain (volte, min e max), thd (distorsione in %, max), lowcut (max in Hz) e highcut (min in Hz). Un operazionale o un BC547 non pilotano un altoparlante da soli: serve uno stadio finale. " +
        "Filtri: un vac in ingresso e gli stessi checks. Oscillatori e 555: frequency (Hz, min e max) e duty (% del tempo alto) sulla resistenza di uscita.\n" +
        "Ogni LED ha una resistenza in serie. I transistor e i mosfet hanno i pin nell'ordine scritto; ogni bobina o relè pilotato da un transistor ha un diodo in antiparallelo; i motori passo-passo si pilotano con a4988 o motor-driver-l293d. Altre impostazioni vanno in \"props\":{\"waveform\":\"square\"}. Valori come \"220\", \"4.7k\", \"100n\", \"10u\". Per soli circuiti logici senza scheda usa power-supply o " +
        "signal-generator e non scrivere lo sketch. Lo sketch è Arduino C++: usa librerie (Servo, Wire, LiquidCrystal…) solo se servono.";

    /// <summary>What was asked and the model's answer are saved beside each circuit, to change it or explain it later.</summary>
    public const string ProjectSuffix = ".progetto.json";

    /// <summary>The circuit made or opened last (its id in the library): "cambialo", "carica sulla scheda" mean this one.</summary>
    public string? Current { get; set; }

    /// <summary>Request and design of a saved circuit; null for the ones saved before they were kept.</summary>
    public (string Request, CircuitDesign Design, string Answer)? Project(string id)
    {
        try
        {
            var o = JsonNode.Parse(System.IO.File.ReadAllText(Path.Combine(folder(), Path.GetFileName(id) + ProjectSuffix)));
            var (request, answer) = (o?["request"]?.ToString(), o?["answer"]?.ToString());
            return request is null || answer is null ? null : (request, Circuit.Parse(answer), answer);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or FormatException) { return null; }
    }

    /// <param name="of">With change: the id of the saved circuit to change; null = the current one.</param>
    public async Task<CircuitResult> DesignAsync(string request, CancellationToken ct, bool change = false, string? of = null)
    {
        if (!await _one.WaitAsync(0, ct)) throw new InvalidOperationException("Sto già progettando un circuito");
        CircuitResult? best = null, kept = null;
        string? bestAnswer = null;
        var wanted = request;
        string? keepName = null;
        try
        {
            var first = request;
            if (change)
            {
                if ((of ?? Current) is not { } id) throw new InvalidOperationException("Non ho un circuito da cambiare: dimmi il nome di uno salvato, o tutto quello che deve fare");
                if (Project(id) is not { } last) throw new InvalidOperationException("Questo circuito è stato salvato prima che potessi modificarlo: ridimmi tutto quello che deve fare");
                // The changed circuit stays under the same name in the library.
                keepName = CircuitLibrary.Name(id);
                wanted = $"{last.Request}\nPoi ha chiesto di cambiare: {request}";
                first = $"{wanted}\n\nIl circuito attuale:\n{last.Answer}\n\nApplica la modifica e rispondi con il JSON completo aggiornato, con i checks adatti a tutta la richiesta.";
            }
            var ask = first;
            for (var attempt = 1; ; attempt++)
            {
                CircuitDesign? design = null;
                string problem;
                var answer = await model.ChatAsync(Instructions, ask, json: true, ct);
                try
                {
                    design = Circuit.Parse(answer);
                    if (keepName is not null) design = design with { Name = keepName };
                    var errors = Circuit.Check(design).ToList();
                    if (errors.Count == 0 && design.Checks.Count == 0) errors.Add("Mancano i controlli (checks) dei risultati attesi");
                    problem = string.Join("; ", errors);
                }
                catch (FormatException e) { problem = e.Message; }

                if (problem.Length == 0)
                {
                    var (result, wrong) = await TryAsync(design!, ct);
                    if (wrong is null)
                    {
                        Keep(result, wanted, answer);
                        return kept = result;
                    }
                    // Of the tries that fell short, keep the one that got furthest.
                    if (best is null || Score(result) >= Score(best)) (best, bestAnswer) = (result, answer);
                    problem = wrong;
                    // The simulator leaves memory before the model is loaded again.
                    if (attempt < Attempts) await velxio.StopAsync(ct);
                }
                if (attempt >= Attempts)
                {
                    if (best is not null && bestAnswer is not null) Keep(best, wanted, bestAnswer);
                    return best ?? throw new InvalidOperationException("Non sono riuscita a fare un circuito corretto: " + Short(problem));
                }
                ask = $"{first}\n\nIl tuo tentativo precedente:\n{answer}\n\nErrori da correggere: {problem}\nRispondi con il JSON completo corretto. " +
                    "Cambia i checks solo se non corrispondono alla richiesta.";
            }
        }
        finally
        {
            // Also when the request breaks off halfway: the best so far is what stays.
            RemoveOtherTries((kept ?? best)?.File);
            _one.Release();
        }
    }

    private void Keep(CircuitResult result, string request, string answer)
    {
        var stem = Path.ChangeExtension(result.File, null);
        // The name may have been taken over from the circuit that was changed.
        var saved = JsonNode.Parse(answer)?.AsObject() is { } o ? o : new JsonObject();
        saved["name"] = result.Design.Name;
        System.IO.File.WriteAllText(stem + ProjectSuffix, new JsonObject { ["request"] = request, ["answer"] = saved.ToJsonString() }.ToJsonString());
        Current = Path.GetFileName(stem);
    }

    private void RemoveOtherTries(string? keep)
    {
        var stays = Path.ChangeExtension(keep, null);
        foreach (var name in _tries.Where(n => n != stays))
            foreach (var end in new[] { ".vlx", ".svg", ".cir", ".md", " montaggio.html", ProjectSuffix })
                try { System.IO.File.Delete(name + end); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        _tries.Clear();
    }

    private static int Score(CircuitResult r) => (r.Compiled ? 1000 : 0) + r.Outcomes.Count(o => o.Passed);

    /// <summary>Builds and runs one design. Wrong = what the model has to correct; null when nothing.</summary>
    private async Task<(CircuitResult Result, string? Wrong)> TryAsync(CircuitDesign design, CancellationToken ct)
    {
        if (design.Board == Power.Board) return await SimulatePowerAsync(design, ct);
        // On another PC the simulator takes no memory from the model.
        // Here it takes its turn until the simulation is over, so no lesson or document stops it halfway.
        using var turn = velxio.Remote || Hold is null ? null : await Hold(ct);
        if (!velxio.Remote && Hold is null) await freeModel(ct);
        await velxio.StartAsync(ct);
        var compiled = false;
        if (Circuit.Fqbn(design) is { } fqbn)
        {
            if (await velxio.CompileAsync(design.Sketch!, fqbn, ct) is { } errors)
                return (Save(design, false, Array.Empty<CheckOutcome>(), "il programma non compila"), "Il programma non compila: " + errors);
            compiled = true;
        }
        var file = Write(design);
        try
        {
            var outcomes = Checks.Evaluate(design.Checks, await probe.ObserveAsync(file, design, ct));
            var failed = outcomes.Where(o => !o.Passed).ToList();
            return (Report(design, file, compiled, outcomes, null), failed.Count == 0 ? null
                : "La simulazione non dà i risultati attesi: " + string.Join("; ", failed.Select(o => $"{o.Description} → invece {o.Observed}")));
        }
        catch (CircuitRejectedException e)
        {
            return (Report(design, file, compiled, Array.Empty<CheckOutcome>(), "il simulatore segnala errori nel circuito: " + e.Message),
                "Il controllo elettrico del simulatore rifiuta il circuito: " + e.Message);
        }
        // The browser cannot be driven: the model cannot fix that.
        catch (InvalidOperationException e) { return (Report(design, file, compiled, Array.Empty<CheckOutcome>(), e.Message), null); }
    }

    /// <summary>Transformers and converters: ngspice alone, which is small enough to leave the model loaded.</summary>
    private async Task<(CircuitResult Result, string? Wrong)> SimulatePowerAsync(CircuitDesign design, CancellationToken ct)
    {
        var (netlist, nodes, _) = Power.Netlist(design);
        IReadOnlyList<CheckOutcome> outcomes = Array.Empty<CheckOutcome>();
        string? notChecked = null, wrong = null;
        try
        {
            var rows = await spice.TransientAsync(netlist, Power.Vectors(design, nodes), ct);
            // The frequency response is a second run of the same circuit.
            var sweep = Power.Sweep(design) is { } source
                ? await spice.TransientAsync(Power.Netlist(design, source).Netlist, Power.SweepVectors(nodes), ct) : null;
            outcomes = Power.Evaluate(design, nodes, rows, sweep);
            var failed = outcomes.Where(o => !o.Passed).ToList();
            if (failed.Count > 0) wrong = "La simulazione non dà i risultati attesi: " + string.Join("; ", failed.Select(o => $"{o.Description} → invece {o.Observed}"));
        }
        catch (SimulationFailedException e) { (notChecked, wrong) = (e.Message, e.Message); }
        // ngspice missing: the drawing is still worth having.
        catch (InvalidOperationException e) { notChecked = e.Message; }
        var file = Path.ChangeExtension(NewFile(design), ".svg");
        System.IO.File.WriteAllText(file, Schematic.Svg(design, outcomes));
        System.IO.File.WriteAllText(Path.ChangeExtension(file, ".cir"), netlist + ".end\n");
        return (Report(design, file, false, outcomes, notChecked), wrong);
    }

    private static string Short(string s) => s.Length > 300 ? s[..300] + "…" : s;

    private CircuitResult Save(CircuitDesign d, bool compiled, IReadOnlyList<CheckOutcome> outcomes, string? notChecked) =>
        Report(d, Write(d), compiled, outcomes, notChecked);

    private string NewFile(CircuitDesign d)
    {
        var dir = folder();
        Directory.CreateDirectory(dir);
        var safe = new StringBuilder();
        foreach (var c in d.Name.Take(50)) safe.Append(char.IsLetterOrDigit(c) || c is ' ' or '-' ? c : '-');
        var name = safe.ToString().Trim(' ', '-') is { Length: > 0 } n ? n : "circuito";
        var path = Path.Combine(dir, $"{name} {time.GetLocalNow():yyyy-MM-dd HHmmss-fff}");
        _tries.Add(path);
        return path + ".vlx";
    }

    private string Write(CircuitDesign d)
    {
        var file = NewFile(d);
        System.IO.File.WriteAllText(file, Circuit.ToVlx(d, time.GetUtcNow()).ToJsonString());
        return file;
    }

    private static CircuitResult Report(CircuitDesign d, string file, bool compiled, IReadOnlyList<CheckOutcome> outcomes, string? notChecked)
    {
        System.IO.File.WriteAllText(Path.ChangeExtension(file, ".md"), Circuit.Summary(d) + "\n## Controlli\n" +
            (notChecked is null ? string.Concat(outcomes.Select(o => $"- {(o.Passed ? "OK" : "NO")}: {o.Description} ({o.Observed})\n")) : $"Non fatti: {notChecked}\n"));
        var result = new CircuitResult(d, file, compiled, outcomes, notChecked);
        System.IO.File.WriteAllText(result.Assembly, Circuits.Assembly.Html(d, Circuits.Assembly.Plan(d), outcomes, notChecked));
        return result;
    }
}
