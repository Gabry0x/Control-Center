using PcControlCenter.Plugins.Google;

namespace PcControlCenter.Agent.Api;

/// <param name="Access">"read" (only read) or "full" (also write and send, with confirmation); applies at the next login.</param>
public sealed record GoogleSettingsInput(string? ClientId, string? ClientSecret, string? Access = null);

/// <summary>
/// Links the user's Google account (Gmail, Calendar) for Aurora: the only Google screen is this connection in the app's
/// settings. Client ID and secret come from the user's own OAuth client ("Desktop app") in the Google Cloud Console; the
/// consent page opens in the PC's browser. Tokens and the secret never leave the agent (the status only says whether a
/// secret is saved).
/// </summary>
public static class GoogleEndpoints
{
    public static void Map(RouteGroupBuilder secured)
    {
        var g = secured.MapGroup("/google");
        g.MapGet("/status", (GoogleAccount a) => Results.Ok(a.Status()));
        // The Posta and Calendario widgets of the Home: read-only, never logged.
        g.MapGet("/overview", async (GoogleOverview overview, CancellationToken ct) => Results.Ok(await overview.ReadAsync(ct)));
        // One email opened from the Posta widget: read-only, never logged, not shown to Aurora's model.
        g.MapGet("/mail/{id}", async (string id, GoogleOverview overview, CancellationToken ct) => Results.Ok(await overview.MailAsync(id, ct)));
        g.MapPut("/settings", (GoogleSettingsInput input, GoogleAccount a) => Guard(() => { a.SetClient(input.ClientId, input.ClientSecret, input.Access); return a.Status(); }));
        g.MapPost("/connect", (GoogleAccount a) => Guard(() => { a.StartLogin(); return a.Status(); }));
        g.MapPost("/disconnect", (GoogleAccount a, GoogleContext c) => { a.Disconnect(); c.Clear(); return Results.Ok(a.Status()); });
    }

    private static IResult Guard<T>(Func<T> action)
    {
        try { return Results.Ok(action()); }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException) { return Results.BadRequest(new { error = ex.Message }); }
    }
}
