using PcControlCenter.Agent.Services;
using PcControlCenter.Core.Macros;
using PcControlCenter.Core.Storage;

namespace PcControlCenter.Agent.Api;

public sealed record MacrosInput(List<PcMacro>? Macros);

/// <summary>
/// The app's macros copied to the PC (<c>/macros</c>) and the list of data the modules keep on this PC, each deletable
/// (<c>/storage</c>). Macro steps are not written to the diagnostics or audit logs here.
/// </summary>
public static class LocalDataEndpoints
{
    public static void Map(RouteGroupBuilder secured)
    {
        secured.MapGet("/macros", (PcMacroStore store) => Results.Ok(Summary(store.Current)));
        secured.MapPut("/macros", (MacrosInput input, HttpContext http, PcMacroStore store) =>
        {
            var device = (PairedDevice)http.Items["device"]!;
            try { return Results.Ok(Summary(store.Replace(input.Macros ?? new List<PcMacro>(), device.Name))); }
            catch (ArgumentException ex) { return Results.BadRequest(new { error = ex.Message }); }
        });

        secured.MapGet("/storage", (LocalDataRegistry registry) => Results.Ok(registry.List()));
        secured.MapDelete("/storage/{id}", (string id, LocalDataRegistry registry) =>
            registry.Clear(id) ? Results.Ok(registry.List()) : Results.NotFound(new { error = $"No local data '{id}'" }));
    }

    private static object Summary(PcMacroDocument doc) => new
    {
        updatedAt = doc.UpdatedAt == default ? (DateTimeOffset?)null : doc.UpdatedAt,
        fromDevice = doc.FromDevice,
        macros = doc.Macros.Select(m => new { m.Id, m.Name, m.Icon, steps = m.Steps.Count }),
    };
}
