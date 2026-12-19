using PcControlCenter.Core.Platform;
using PcControlCenter.Core.Workspaces;

namespace PcControlCenter.Agent.Api;

/// <summary>
/// Ambienti for the app's editor: list, create/replace, delete, and the monitors to place windows on. Activating one
/// is the action <c>workspace.activate</c> (permissions, confirmation, audit like every action).
/// </summary>
public static class WorkspaceEndpoints
{
    public static void Map(RouteGroupBuilder secured)
    {
        secured.MapGet("/workspaces", (AmbienteStore store) => Results.Ok(store.All));
        secured.MapPut("/workspaces", (Ambiente input, AmbienteStore store) =>
        {
            try { return Results.Ok(store.Save(input)); }
            catch (ArgumentException ex) { return Results.BadRequest(new { error = ex.Message }); }
        });
        secured.MapDelete("/workspaces/{id}", (string id, AmbienteStore store) =>
            store.Delete(id) ? Results.Ok(store.All) : Results.NotFound(new { error = $"No ambiente '{id}'" }));
        secured.MapGet("/displays", (IDisplayService displays) => Results.Ok(displays.Monitors().Select((m, i) => new
        {
            number = i + 1, m.DeviceName, m.Primary, bounds = m.Bounds, workArea = m.WorkArea, scale = m.ScalePercent,
        })));
    }
}
