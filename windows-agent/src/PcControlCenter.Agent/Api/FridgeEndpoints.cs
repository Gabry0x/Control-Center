using PcControlCenter.Core.Fridge;
using PcControlCenter.Plugins.Fridge;

namespace PcControlCenter.Agent.Api;

/// <summary>
/// Frigo: the expiry dates of the food in the fridge, changed directly by the user from the app (scan, edit, "finito").
/// The date is read on the phone; the PC only looks up the product name by barcode (Open Food Facts) and keeps the list.
/// </summary>
public static class FridgeEndpoints
{
    public sealed record FridgeRequest(string? Name, string? Expires, string? Kind, string? Barcode);

    public static void Map(RouteGroupBuilder secured)
    {
        secured.MapGet("/fridge", (FridgeStore store) => Run(() => Results.Ok(State(store))));

        secured.MapPost("/fridge", (FridgeRequest body, FridgeStore store) => Run(() =>
        {
            store.Add(body.Name ?? "", body.Expires ?? "", body.Kind, body.Barcode);
            return Results.Ok(State(store));
        }));

        secured.MapPut("/fridge/{id}", (string id, FridgeRequest body, FridgeStore store) => Run(() =>
        {
            store.Update(id, body.Name, body.Expires, body.Kind);
            return Results.Ok(State(store));
        }));

        secured.MapDelete("/fridge/{id}", (string id, FridgeStore store) =>
            Run(() => store.Remove(id) ? Results.Ok(State(store)) : Results.NotFound(new { error = "Quel cibo non è più nella lista" })));

        // Name of a scanned product: the last name used for this barcode in the list first (the user may have corrected
        // it), then Open Food Facts. found=false = unknown: the app asks the user to type or say it.
        secured.MapGet("/fridge/product/{barcode}", async (string barcode, FridgeStore store, IProductLookup lookup, CancellationToken ct) =>
        {
            if (!OpenFoodFactsLookup.IsBarcode(barcode)) return Results.BadRequest(new { error = "Codice a barre non valido" });
            if (store.All().Select(e => e.Item).Where(i => i.Barcode == barcode).OrderByDescending(i => i.Added).FirstOrDefault() is { } mine)
                return Results.Ok(new { found = true, barcode, name = mine.Name, source = "lista" });
            var p = await lookup.FindAsync(barcode, ct);
            return Results.Ok(new { found = p?.Display is not null, barcode, name = p?.Display, quantity = p?.Quantity, source = "openfoodfacts" });
        });
    }

    private static IResult Run(Func<IResult> work)
    {
        try { return work(); }
        catch (ArgumentException e) { return Results.BadRequest(new { error = e.Message }); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Results.Json(new { error = "Non riesco a usare la cartella della memoria (è raggiungibile?)" }, statusCode: 503);
        }
    }

    public static object State(FridgeStore store)
    {
        var today = store.Today;
        return new
        {
            items = store.All().Select(e => new
            {
                id = e.Item.Id, name = e.Item.Name, expires = e.Item.Expires, kind = e.Item.Kind, barcode = e.Item.Barcode,
                daysLeft = e.DaysLeft, when = FridgeStore.When(e, today),
            }),
        };
    }
}
