using PcControlCenter.Core.Circuits;
using PcControlCenter.Plugins.Circuits;

namespace PcControlCenter.Agent.Api;

/// <summary>The saved circuits: search, drawing with outcome and shopping list, rename, and the mounting steps.</summary>
public static class CircuitEndpoints
{
    public static void Map(RouteGroupBuilder secured)
    {
        secured.MapGet("/circuits", (string? q, CircuitsPlugin plugin) => Run(() => Results.Ok(new { items = plugin.Library?.Search(q) ?? Array.Empty<CircuitEntry>() })));
        secured.MapPost("/circuits/{id}/rename", (string id, CircuitRename body, CircuitsPlugin plugin) => Run(() =>
        {
            if (plugin.Library?.Get(id) is null) return Gone();
            var to = plugin.Rename(id, body.Name ?? "");
            return Results.Ok(new { id = to, name = CircuitLibrary.Name(to) });
        }));
        secured.MapGet("/circuits/{id}/steps", (string id, CircuitsPlugin plugin) => Run(() =>
            plugin.Library?.Get(id) is null ? Gone() : plugin.Steps(id) is { } steps ? Results.Ok(new { steps })
            : Results.NotFound(new { error = "Questo circuito è stato salvato prima dell'allenatore: chiedi ad Aurora di rifarlo" })));
        secured.MapGet("/circuits/{id}", (string id, CircuitsPlugin plugin) =>
            Run(() => plugin.Library?.Get(id) is { } page ? Results.Ok(page) : Gone()));
    }

    public sealed record CircuitRename(string? Name);

    private static IResult Gone() => Results.NotFound(new { error = "Quel circuito non c'è più" });

    private static IResult Run(Func<IResult> work)
    {
        try { return work(); }
        catch (InvalidOperationException e) { return Results.BadRequest(new { error = e.Message }); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Results.Json(new { error = "Non riesco a leggere la cartella dei circuiti" }, statusCode: 503);
        }
    }
}
