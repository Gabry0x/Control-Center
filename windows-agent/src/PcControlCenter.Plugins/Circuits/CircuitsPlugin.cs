using PcControlCenter.Core.Circuits;

namespace PcControlCenter.Plugins.Circuits;

/// <summary>"Circuiti": designs a circuit with the model on the PC and opens it in the Velxio simulator.</summary>
public sealed class CircuitsPlugin(CircuitService service, VelxioSimulator velxio, Uploader uploader, IShellOpener shell) : BuiltinPlugin
{
    public const string PluginId = "com.pcc.circuits";

    /// <summary>The saved circuits, for the app.</summary>
    public CircuitLibrary? Library { get; init; }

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
            Description = "Designs an electronic circuit (schematic, wiring, Arduino/ESP32 program) and opens the simulator. Pass the user's request with every detail; do not design it yourself. To modify the circuit just designed, pass only the change asked and change=true.",
            RequiredPermissions = new[] { P.CircuitsDesign }, AiToolName = "design_circuit",
            Parameters = new[]
            {
                Builtin.Str("request", "What the circuit must do, or what to change, in the user's words", maxLength: 2000) with { Private = true },
                new ParameterSpec { Name = "change", Kind = ParameterKind.Boolean, Required = false, Description = "true to modify the circuit just designed" },
            },
        }, async (ctx, ct) =>
        {
            try
            {
                var r = await service.DesignAsync(ctx.RequireString("request"), ct, ctx.GetBool("change"));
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
            Description = "Uploads the program of the last designed circuit to the real board on the USB port (the user is asked first; the board's current program is replaced).",
            RequiredPermissions = new[] { P.CircuitsDesign }, AiToolName = "upload_circuit_to_board",
            Parameters = new[] { Builtin.Str("port", "Serial port such as COM3, only if the user names it", required: false, maxLength: 40) },
        }, async (ctx, ct) =>
        {
            try
            {
                if (uploader.Latest() is not { } s) return ActionResult.Fail("Non c'è ancora un circuito con un programma: prima fammene progettare uno");
                var port = await uploader.UploadAsync(s, ctx.GetString("port"), ct);
                return ActionResult.Ok($"Programma di «{s.Name}» caricato sulla scheda ({port}). Controlla i collegamenti prima di usarla.");
            }
            catch (InvalidOperationException e) { return ActionResult.Fail(e.Message); }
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
