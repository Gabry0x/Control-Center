using PcControlCenter.Core.Circuits;

namespace PcControlCenter.Plugins.Circuits;

/// <summary>"Circuiti": designs a circuit with the model on the PC and opens it in the Velxio simulator.</summary>
public sealed class CircuitsPlugin(CircuitService service, VelxioSimulator velxio, Uploader uploader, IShellOpener shell) : BuiltinPlugin
{
    public const string PluginId = "com.pcc.circuits";

    /// <summary>The saved circuits, for the app.</summary>
    public CircuitLibrary? Library { get; init; }

    /// <summary>Renames a saved circuit, which also becomes the one a following "change it" is about.</summary>
    public string Rename(string id, string newName)
    {
        var to = Library!.Rename(id, newName);
        service.Current = to;
        return to;
    }

    /// <summary>The mounting steps of a saved circuit; null for the ones saved before their design was kept.</summary>
    public IReadOnlyList<CoachStep>? Steps(string id) => service.Project(id) is { } p ? Coach.Steps(p.Design, p.Request) : null;

    private readonly CoachSession _coach = new();

    /// <summary>The saved circuit the user means; the current one (or the newest) without a name.</summary>
    private CircuitEntry Saved(string? name)
    {
        var library = Library ?? throw new InvalidOperationException("La libreria dei circuiti non è disponibile");
        if (string.IsNullOrWhiteSpace(name) && service.Current is { } current && library.List(500).FirstOrDefault(e => e.Id == current) is { } mine) return mine;
        return library.Search(name, 1).FirstOrDefault() ?? throw new InvalidOperationException(string.IsNullOrWhiteSpace(name)
            ? "Non hai ancora circuiti salvati" : $"Non trovo un circuito che parli di «{name}»");
    }

    protected override string Id => PluginId;
    protected override string Name => "Circuiti";
    protected override string Description => "Aurora designs electronic circuits (Arduino, ESP32, passive parts, sensors) with the model on the PC and opens them in the Velxio simulator.";
    protected override string Icon => "memory";
    protected override string[] RequestedPermissions => new[] { P.CircuitsDesign };

    protected override IEnumerable<IActionHandler> Build()
    {
        yield return new DelegateActionHandler(new ActionTypeDescriptor
        {
            Type = "circuits.design", Timeout = TimeSpan.FromMinutes(15), Title = "Design circuit", Category = "circuits",
            Description = "Designs an electronic circuit (schematic, wiring, Arduino/ESP32 program) and opens the simulator. Pass the user's request with every detail; do not design it yourself. To modify a circuit (the one just made or opened, or a saved one named in circuit), pass only the change asked and change=true.",
            RequiredPermissions = new[] { P.CircuitsDesign }, AiToolName = "design_circuit",
            Parameters = new[]
            {
                Builtin.Str("request", "What the circuit must do, or what to change, in the user's words", maxLength: 2000) with { Private = true },
                new ParameterSpec { Name = "change", Kind = ParameterKind.Boolean, Required = false, Description = "true to modify an existing circuit" },
                Builtin.Str("circuit", "With change: the name of the saved circuit, only if the user names one", required: false, maxLength: 80),
            },
        }, async (ctx, ct) =>
        {
            try
            {
                var change = ctx.GetBool("change");
                var of = change && ctx.GetString("circuit") is { Length: > 0 } named ? Saved(named).Id : null;
                var r = await service.DesignAsync(ctx.RequireString("request"), ct, change, of);
                var drawn = r.Design.Board == PcControlCenter.Core.Circuits.Power.Board;
                shell.Open(r.Assembly);
                shell.Open(drawn ? r.File : velxio.Address + "/editor");
                var failed = r.Outcomes.Where(o => !o.Passed).ToList();
                var state = r.NotChecked is { } why ? $"Ho fatto il circuito, ma non ho controllato i risultati: {why}"
                    : failed.Count > 0 ? $"Attenzione: {failed.Count} risultati su {r.Outcomes.Count} non sono quelli attesi: " +
                        string.Join("; ", failed.Select(o => $"{o.Description} → {o.Observed}"))
                    : "La simulazione dà i risultati attesi: " + string.Join("; ", r.Outcomes.Select(o => o.Description));
                var where = drawn ? $"Ho aperto lo schema «{Path.GetFileName(r.File)}» (cartella Circuiti)." +
                        (PcControlCenter.Core.Circuits.Power.Dangerous(r.Design) ? " Attenzione, tensione pericolosa: prima di costruirlo fallo controllare da un elettricista." : "")
                    : $"In Velxio scegli Importa e apri «{Path.GetFileName(r.File)}» dalla cartella Circuiti.";
                return ActionResult.Ok($"{state}. {where} Ho aperto anche la lista della spesa con il montaggio passo passo. Va bene così o vuoi cambiare qualcosa?",
                    new JsonObject { ["id"] = Path.GetFileNameWithoutExtension(r.File), ["parts"] = r.Design.Parts.Count, ["compiled"] = r.Compiled, ["checksPassed"] = r.Outcomes.Count - failed.Count, ["checks"] = r.Outcomes.Count });
            }
            catch (InvalidOperationException e) { return ActionResult.Fail(e.Message); }
        });

        // Writing on the board replaces the program it has: asked first.
        yield return new DelegateActionHandler(new ActionTypeDescriptor
        {
            Type = "circuits.upload", Timeout = TimeSpan.FromMinutes(15), Title = "Upload to the board", Category = "circuits", Risk = RiskLevel.Sensitive,
            Description = "Uploads the program of the circuit last made or opened to the real board on the USB port (the user is asked first; the board's current program is replaced).",
            RequiredPermissions = new[] { P.CircuitsDesign }, AiToolName = "upload_circuit_to_board",
            Parameters = new[] { Builtin.Str("port", "Serial port such as COM3, only if the user names it", required: false, maxLength: 40) },
        }, async (ctx, ct) =>
        {
            try
            {
                if (uploader.Latest(service.Current) is not { } s) return ActionResult.Fail("Non c'è ancora un circuito con un programma: prima fammene progettare uno");
                var port = await uploader.UploadAsync(s, ctx.GetString("port"), ct);
                return ActionResult.Ok($"Programma di «{s.Name}» caricato sulla scheda ({port}). Controlla i collegamenti prima di usarla.");
            }
            catch (InvalidOperationException e) { return ActionResult.Fail(e.Message); }
        });

        yield return new DelegateActionHandler(new ActionTypeDescriptor
        {
            Type = "circuits.library", Title = "Saved circuits", Category = "circuits",
            Description = "The user's saved circuits: op=list (optionally searching with name), op=open (opens one), op=rename (name, new_name).",
            RequiredPermissions = new[] { P.CircuitsDesign }, AiToolName = "circuit_library",
            Parameters = new[]
            {
                Builtin.Str("op", "list, open or rename", maxLength: 10),
                Builtin.Str("name", "Words of the circuit's name or purpose, in the user's words", required: false, maxLength: 80),
                Builtin.Str("new_name", "With rename: the new name", required: false, maxLength: 80),
            },
        }, (ctx, _) =>
        {
            try
            {
                var name = ctx.GetString("name");
                switch (ctx.RequireString("op"))
                {
                    case "list":
                        var found = Library?.Search(name, 10) ?? Array.Empty<CircuitEntry>();
                        return Task.FromResult(ActionResult.Ok(found.Count == 0 ? "Non trovo circuiti salvati" + (string.IsNullOrWhiteSpace(name) ? "" : $" che parlino di «{name}»")
                            : "Circuiti salvati, dal più recente: " + string.Join("; ", found.Select(e => $"«{e.Name}» ({e.Created.ToLocalTime():dd/MM})"))));
                    case "open":
                        var e = Saved(name);
                        service.Current = e.Id;
                        shell.Open(Path.Combine(Library!.Folder, e.Id + " montaggio.html"));
                        return Task.FromResult(ActionResult.Ok($"Ho aperto «{e.Name}». Puoi dirmi cosa cambiare, oppure «montiamolo» e ti guido passo passo.",
                            new JsonObject { ["id"] = e.Id }));
                    case "rename":
                        var old = Saved(name);
                        var id = Rename(old.Id, ctx.GetString("new_name") ?? "");
                        return Task.FromResult(ActionResult.Ok($"«{old.Name}» ora si chiama «{CircuitLibrary.Name(id)}»"));
                    default:
                        return Task.FromResult(ActionResult.Fail("Operazione sconosciuta: list, open o rename"));
                }
            }
            catch (Exception e) when (e is InvalidOperationException or IOException or UnauthorizedAccessException) { return Task.FromResult(ActionResult.Fail(e.Message)); }
        });

        yield return new DelegateActionHandler(new ActionTypeDescriptor
        {
            Type = "circuits.coach", Title = "Electronics trainer", Category = "circuits",
            Description = "Guides the user while mounting a circuit, one step at a time. op=start, next, previous, repeat, or part (what a component does). Read the answer to the user as it is.",
            RequiredPermissions = new[] { P.CircuitsDesign }, AiToolName = "circuit_coach",
            Parameters = new[]
            {
                Builtin.Str("op", "start, next, previous, repeat or part", maxLength: 10),
                Builtin.Str("circuit", "The name of a saved circuit, only if the user names one", required: false, maxLength: 80),
                Builtin.Str("part", "With part: the component, such as R1", required: false, maxLength: 20),
            },
        }, (ctx, _) =>
        {
            try
            {
                var e = Saved(ctx.GetString("circuit"));
                service.Current = e.Id;
                if (service.Project(e.Id) is not { } p)
                    return Task.FromResult(ActionResult.Fail($"«{e.Name}» è stato salvato con una versione precedente: posso guidarti sui circuiti nuovi. I passi sono nella sua pagina di montaggio."));
                var op = ctx.RequireString("op");
                if (op != "part") return Task.FromResult(ActionResult.Ok(_coach.Say(e.Id, Coach.Steps(p.Design, p.Request), op)));
                var wanted = ctx.GetString("part") ?? "";
                return Task.FromResult(p.Design.Parts.FirstOrDefault(x => x.Id.Equals(wanted.Replace(" ", ""), StringComparison.OrdinalIgnoreCase)) is { } part
                    ? ActionResult.Ok($"{part.Id} {Coach.Why(p.Design, part)}")
                    : ActionResult.Fail($"In «{e.Name}» non c'è «{wanted}»: i componenti sono {string.Join(", ", p.Design.Parts.Select(x => x.Id))}"));
            }
            catch (InvalidOperationException ex) { return Task.FromResult(ActionResult.Fail(ex.Message)); }
        });

        yield return new DelegateActionHandler(new ActionTypeDescriptor
        {
            Type = "circuits.close", Title = "Close circuit simulator", Category = "circuits",
            Description = "Stops the circuit simulator and frees its memory.",
            RequiredPermissions = new[] { P.CircuitsDesign }, AiToolName = "close_circuit_simulator",
        }, async (_, ct) =>
        {
            try
            {
                await velxio.StopAsync(ct);
                return ActionResult.Ok(velxio.Remote ? "Il simulatore è sull'altro PC e resta acceso: qui non occupa memoria" : "Simulatore chiuso");
            }
            catch (InvalidOperationException e) { return ActionResult.Fail(e.Message); }
        });
    }
}
