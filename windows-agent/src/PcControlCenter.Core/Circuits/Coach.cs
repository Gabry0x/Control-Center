namespace PcControlCenter.Core.Circuits;

/// <summary>One thing to do (or to know) while mounting a circuit.</summary>
public sealed record CoachStep(string Text, string? Part = null)
{
    /// <summary>For the screen: what the step is about, what to do and, for a part, what it is for.</summary>
    public string Title { get; init; } = "";
    public string Body { get; init; } = Text;
    public string? Why { get; init; }
}

/// <summary>
/// The electronics trainer: the breadboard steps of <see cref="Assembly.Plan"/>, one at a time, each part with what it
/// does in this circuit. Made from the design itself: no model and no tokens.
/// </summary>
public static class Coach
{
    public static IReadOnlyList<CoachStep> Steps(CircuitDesign d, string? request = null)
    {
        var plan = Assembly.Plan(d);
        var parts = d.Parts.Where(p => p.Type != "ground").ToList();
        var intro = $"Montiamo «{d.Name}»" + (string.IsNullOrWhiteSpace(request) ? "." : $": {request.Trim().TrimEnd('.')}.") +
            $" Ci sono {parts.Count} componenti. Stacca l'alimentazione e tieni la breadboard davanti a te.";
        if (plan.NoSteps is not null && plan.Place.Count == 0)
            return new[] { new CoachStep(plan.NoSteps) { Title = "Attenzione" } }
                .Concat(parts.Select(p => new CoachStep($"{p.Id}: {Why(d, p)}", p.Id) { Title = $"{p.Id} · {Assembly.Item(p)}", Body = "", Why = Why(d, p) })).ToList();

        var steps = new List<CoachStep> { new(intro) { Title = "Prima di iniziare" } };
        // Plan writes one line for each part, in the order of the design.
        steps.AddRange(plan.Place.Select((line, i) =>
        {
            var p = parts[i];
            var why = Why(d, p);
            var body = line[$"{p.Id} ({Assembly.Item(p)}): ".Length..];
            return new CoachStep($"{line} A cosa serve: {why}", p.Id) { Title = $"{p.Id} · {Assembly.Item(p)}", Body = char.ToUpperInvariant(body[0]) + body[1..], Why = why };
        }));
        steps.AddRange(plan.Wires.Select(w => new CoachStep($"Ponticello. {w}") { Title = "Ponticello", Body = w }));
        steps.Add(new("Ricontrolla i ponticelli e il verso di LED, diodi e condensatori elettrolitici, poi dai alimentazione. " +
            "Se qualcosa scalda o fa odore, stacca subito." + (plan.NoSteps is null ? "" : " " + plan.NoSteps)) { Title = "Ultimo controllo" });
        return steps;
    }

    /// <summary>What a part does here, in words a beginner follows.</summary>
    public static string Why(CircuitDesign d, CircuitPart p)
    {
        var near = Neighbours(d, p);
        var led = near.FirstOrDefault(n => n.Type == "led");
        var t = p.Type.ToLowerInvariant();
        return t switch
        {
            "resistor" when led is not null => $"limita la corrente di {led.Id}: senza, il LED si brucerebbe.",
            "resistor" when near.Any(n => n.Type is "npn" or "pnp" || n.Type.StartsWith("bjt-")) => "regola la corrente verso il transistor.",
            "resistor" => "si oppone alla corrente: ne decide quanta passa e divide la tensione.",
            "led" => "si illumina quando la corrente passa dall'anodo (A) al catodo (C), e solo in quel verso.",
            "capacitor" or "capacitor-electrolytic" => "accumula carica e la restituisce: filtra, smorza gli sbalzi o lascia passare solo il segnale che cambia.",
            "inductor" => "si oppone ai cambi di corrente: serve per filtrare o per accumulare energia.",
            "potentiometer" => "è una resistenza che regoli girando la manopola.",
            _ when t.StartsWith("pushbutton") => "chiude il contatto finché lo tieni premuto.",
            _ when t.Contains("switch") => "apre e chiude il collegamento.",
            _ when t.StartsWith("zener") => "tiene la tensione ferma a un valore fisso.",
            "schottky" => "fa passare la corrente in un solo verso.",
            _ when t.StartsWith("diode") && near.Any(n => n.Type is "relay" or "dcmotor") => "scarica il colpo di tensione quando la bobina si spegne.",
            _ when t.StartsWith("diode") => "fa passare la corrente in un solo verso.",
            "npn" or "pnp" or "nmos" or "pmos" or "njf" => Transistor,
            _ when t.StartsWith("bjt-") || t.StartsWith("mosfet-") => Transistor,
            _ when t.StartsWith("opamp") => "è un amplificatore: ingrandisce la differenza tra i due ingressi.",
            "bridge" => "raddrizza: trasforma la tensione alternata in una che va sempre nello stesso verso.",
            "transformer" => "cambia il livello della tensione alternata e isola i due lati.",
            "regulator" or "regulator-adj" => "dà in uscita una tensione stabile anche se l'ingresso varia.",
            _ when t.StartsWith("reg-") => "dà in uscita una tensione stabile anche se l'ingresso varia.",
            "buck" => "abbassa la tensione continua sprecando poco.",
            "boost" or "buckboost" => "cambia la tensione continua sprecando poco.",
            "vdc" or "power-supply" => "alimenta il circuito.",
            "vac" or "pwm" or "signal-generator" => "genera il segnale in ingresso.",
            "servo" => "gira all'angolo che gli chiede il programma.",
            "stepper-motor" => "gira a piccoli scatti, di un passo alla volta.",
            "dcmotor" => "trasforma la corrente in rotazione.",
            "relay" => "è un interruttore comandato da una piccola corrente, per accendere carichi più grandi.",
            "speaker" => "trasforma il segnale in suono.",
            _ when t.Contains("buzzer") => "fa un suono quando lo si alimenta.",
            _ when t.Contains("lcd") || t.Contains("oled") || t.Contains("display") || t.Contains("segment") => "mostra le informazioni del programma.",
            _ when t.Contains("sensor") || t is "hc-sr04" or "dht22" or "mpu6050" or "bmp280" => "misura qualcosa e lo comunica alla scheda.",
            _ => "è collegato come nello schema.",
        };
    }

    private const string Transistor = "è un interruttore o un amplificatore: un piccolo segnale sul primo terminale ne comanda uno grande.";

    private static IReadOnlyList<CircuitPart> Neighbours(CircuitDesign d, CircuitPart p)
    {
        var ids = Assembly.Nets(d).Where(n => n.Any(x => Of(x, p.Id)) && !n.Any(x => x.Contains(".GND", StringComparison.OrdinalIgnoreCase)))
            .SelectMany(n => n).Select(x => x.Split('.')[0]).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return d.Parts.Where(o => o.Id != p.Id && o.Type != "ground" && ids.Contains(o.Id)).ToList();
    }

    private static bool Of(string end, string id) => end.StartsWith(id + ".", StringComparison.OrdinalIgnoreCase);
}

/// <summary>Where the user is in the steps of one circuit.</summary>
public sealed class CoachSession
{
    private string? _id;
    private int _at;

    /// <summary>op = start, next, previous or repeat. A different circuit starts from the beginning.</summary>
    public string Say(string id, IReadOnlyList<CoachStep> steps, string op)
    {
        if (_id != id || op == "start") (_id, _at) = (id, 0);
        else if (op == "next")
        {
            if (_at == steps.Count - 1) return "Era l'ultimo passo: hai finito. Di' «ricomincia il montaggio» per rifarlo.";
            _at++;
        }
        else if (op == "previous") _at--;
        _at = Math.Clamp(_at, 0, steps.Count - 1);
        return $"Passo {_at + 1} di {steps.Count}. {steps[_at].Text}" + (_at < steps.Count - 1 ? " Quando hai fatto, di' «prossimo passo»." : "");
    }
}
