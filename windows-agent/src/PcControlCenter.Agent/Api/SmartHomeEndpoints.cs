using PcControlCenter.Plugins.SmartHome;

namespace PcControlCenter.Agent.Api;

/// <summary>
/// Device and account management for the smart-home module. Kept out of the Action Engine on purpose: requests may
/// carry passwords and local keys, and actions are written to the audit log with their parameters.
/// Secrets are write-only: responses never contain them.
/// </summary>
public static class SmartHomeEndpoints
{
    public static void Map(RouteGroupBuilder secured)
    {
        var g = secured.MapGroup("/smarthome");
        g.MapGet("/devices", async (SmartHomeService s, bool? state, CancellationToken ct) => Results.Ok(await s.ListAsync(state ?? false, ct)));
        g.MapPut("/devices", (SmartDeviceInput input, SmartHomeService s) => Guard(() => s.ToJson(s.Save(input), null)));
        g.MapDelete("/devices/{id}", (string id, SmartHomeService s) => s.Remove(id) ? Results.Ok(new { removed = id }) : Results.NotFound(new { error = "Dispositivo non trovato" }));
        g.MapPost("/discover", async (SmartHomeService s, CancellationToken ct) => Results.Ok(await s.DiscoverAsync(ct)));
        g.MapGet("/accounts", (SmartHomeService s) => Results.Ok(s.Accounts()));
        g.MapPut("/accounts/tapo", (TapoAccountInput input, SmartHomeService s) => Guard(() => { s.SetTapoAccount(input); return s.Accounts(); }));
        g.MapPut("/accounts/tuya", (TuyaCloudInput input, SmartHomeService s) => Guard(() => { s.SetTuyaCloud(input); return s.Accounts(); }));
        g.MapDelete("/accounts/{provider}", (string provider, SmartHomeService s) => Guard(() => { s.ClearAccount(provider); return s.Accounts(); }));
        g.MapPost("/tuya/import", async (SmartHomeService s, CancellationToken ct) =>
        {
            try { return Results.Ok(await s.ImportTuyaAsync(ct)); }
            catch (Exception ex) when (ex is SmartHomeException or HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
            { return Results.BadRequest(new { error = ex is TaskCanceledException ? "Il cloud Tuya non risponde" : ex.Message }); }
        });
    }

    private static IResult Guard<T>(Func<T> action)
    {
        try { return Results.Ok(action()); }
        catch (KeyNotFoundException ex) { return Results.NotFound(new { error = ex.Message }); }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or FormatException) { return Results.BadRequest(new { error = ex.Message }); }
    }
}
