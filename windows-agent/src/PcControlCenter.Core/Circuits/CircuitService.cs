using System.Text;
using PcControlCenter.Core.Documents;

namespace PcControlCenter.Core.Circuits;

/// <summary>A finished design: the project to import in Velxio and whether its program was built.</summary>
public sealed record CircuitResult(CircuitDesign Design, string File, bool Compiled);

/// <summary>
/// "Progettami un circuito": the model on the PC writes parts, wires and program (no online tokens), the checks in
/// <see cref="Circuit"/> send mistakes back to it, then the model leaves memory and Velxio builds the program.
/// </summary>
public sealed class CircuitService(ITextModel model, Func<CancellationToken, Task> freeModel, VelxioSimulator velxio, Func<string> folder, TimeProvider time)
{
    public const int Attempts = 3;
    private readonly SemaphoreSlim _one = new(1, 1);

    private static string Instructions =>
        "Sei un progettista di circuiti elettronici a bassa tensione (mai tensione di rete). Rispondi solo con un oggetto JSON:\n" +
        "{\"name\":\"...\",\"board\":\"uno|nano|mega|esp32|none\",\"parts\":[{\"id\":\"R1\",\"type\":\"resistor\",\"value\":\"220\"}]," +
        "\"wires\":[[\"uno.13\",\"R1.1\"],[\"R1.2\",\"D1.A\"],[\"D1.C\",\"uno.GND.1\"]],\"sketch\":\"void setup(){}\\nvoid loop(){}\"}\n" +
        "Usa solo questi componenti, con i pin tra parentesi quadre: " + Circuit.PartList + ".\n" +
        "Schede e pin: " + Circuit.BoardList + ".\n" +
        "Ogni LED ha una resistenza in serie. Valori come \"220\", \"4.7k\", \"100n\", \"10u\". Senza scheda usa power-supply o " +
        "signal-generator e non scrivere lo sketch. Lo sketch è Arduino C++ senza librerie esterne.";

    public async Task<CircuitResult> DesignAsync(string request, CancellationToken ct)
    {
        if (!await _one.WaitAsync(0, ct)) throw new InvalidOperationException("Sto già progettando un circuito");
        try
        {
            var ask = request;
            var builds = 0;
            for (var attempt = 1; ; attempt++)
            {
                CircuitDesign? design = null;
                string problem;
                var answer = await model.ChatAsync(Instructions, ask, json: true, ct);
                try
                {
                    design = Circuit.Parse(answer);
                    problem = string.Join("; ", Circuit.Check(design));
                }
                catch (FormatException e) { problem = e.Message; }

                if (problem.Length == 0)
                {
                    var compiled = false;
                    if (Circuit.Fqbn(design!) is { } fqbn)
                    {
                        await freeModel(ct);
                        await velxio.StartAsync(ct);
                        builds++;
                        problem = await velxio.CompileAsync(design!.Sketch!, fqbn, ct) ?? "";
                        compiled = problem.Length == 0;
                        if (!compiled) problem = "Il programma non compila: " + problem;
                    }
                    else
                    {
                        await freeModel(ct);
                        await velxio.StartAsync(ct);
                    }
                    if (problem.Length == 0) return new CircuitResult(design!, Save(design!), compiled);
                    // One correction of the program: each one means stopping Velxio and loading the model again.
                    if (builds > 1 || attempt >= Attempts) return new CircuitResult(design!, Save(design!), false);
                    await velxio.StopAsync(ct);
                }
                else if (attempt >= Attempts)
                    throw new InvalidOperationException("Non sono riuscita a fare un circuito corretto: " + Short(problem));
                ask = $"{request}\n\nIl tuo tentativo precedente:\n{answer}\n\nErrori da correggere: {problem}\nRispondi con il JSON completo corretto.";
            }
        }
        finally { _one.Release(); }
    }

    private static string Short(string s) => s.Length > 300 ? s[..300] + "…" : s;

    private string Save(CircuitDesign d)
    {
        var dir = folder();
        Directory.CreateDirectory(dir);
        var safe = new StringBuilder();
        foreach (var c in d.Name.Take(50)) safe.Append(char.IsLetterOrDigit(c) || c is ' ' or '-' ? c : '-');
        var name = safe.ToString().Trim(' ', '-') is { Length: > 0 } n ? n : "circuito";
        var file = Path.Combine(dir, $"{name} {time.GetLocalNow():yyyy-MM-dd HHmmss}.vlx");
        System.IO.File.WriteAllText(file, Circuit.ToVlx(d, time.GetUtcNow()).ToJsonString());
        System.IO.File.WriteAllText(Path.ChangeExtension(file, ".md"), Circuit.Summary(d));
        return file;
    }
}
