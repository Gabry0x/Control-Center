using PcControlCenter.Core.Circuits;
using PcControlCenter.Plugins.Circuits;

namespace PcControlCenter.Agent.Api;

/// <summary>The saved circuits, read only: drawing, outcome of the simulation, shopping list and steps.</summary>
public static class CircuitEndpoints
{
    public static void Map(RouteGroupBuilder secured)
    {
        secured.MapGet("/circuits", (CircuitsPlugin plugin) => Run(() => Results.Ok(new { items = plugin.Library?.List() ?? Array.Empty<CircuitEntry>() })));
        secured.MapGet("/circuits/{id}", (string id, CircuitsPlugin plugin) =>
            Run(() => plugin.Library?.Get(id) is { } page ? Results.Ok(page) : Results.NotFound(new { error = "Quel circuito non c'è più" })));
    }

    private static IResult Run(Func<IResult> work)
    {
        try { return work(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Results.Json(new { error = "Non riesco a leggere la cartella dei circuiti" }, statusCode: 503);
        }
    }
}
