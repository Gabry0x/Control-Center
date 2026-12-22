using PcControlCenter.Core.Circuits;

namespace PcControlCenter.Plugins.Circuits;

/// <summary>"Circuiti": designs a circuit with the model on the PC and opens it in the Velxio simulator.</summary>
public sealed class CircuitsPlugin(CircuitService service, VelxioSimulator velxio, IShellOpener shell) : BuiltinPlugin
{
    public const string PluginId = "com.pcc.circuits";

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
            Description = "Designs an electronic circuit (schematic, wiring, Arduino/ESP32 program) and opens the simulator. Pass the user's request with every detail; do not design it yourself.",
            RequiredPermissions = new[] { P.CircuitsDesign }, AiToolName = "design_circuit",
            Parameters = new[] { Builtin.Str("request", "What the circuit must do, in the user's words", maxLength: 2000) with { Private = true } },
        }, async (ctx, ct) =>
        {
            try
            {
                var r = await service.DesignAsync(ctx.RequireString("request"), ct);
                shell.Open(VelxioSimulator.Url + "/editor");
                var state = r.Design.Board is null ? "Collegamenti controllati" : r.Compiled ? "Collegamenti controllati e programma compilato" : "Attenzione: il programma non compila ancora";
                return ActionResult.Ok($"{state}. In Velxio scegli Importa e apri «{Path.GetFileName(r.File)}» dalla cartella Circuiti, poi premi Avvia: " +
                    "non ho ancora verificato da sola che faccia quello che chiedi.",
                    new JsonObject { ["parts"] = r.Design.Parts.Count, ["compiled"] = r.Compiled });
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
                return ActionResult.Ok("Simulatore chiuso");
            }
            catch (InvalidOperationException e) { return ActionResult.Fail(e.Message); }
        });
    }
}
