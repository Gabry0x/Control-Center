using PcControlCenter.Plugins.Media;

namespace PcControlCenter.Agent.Api;

public sealed record SpotifySettingsInput(string? ClientId);

/// <summary>
/// Links the user's Spotify account (Web API, PKCE) for "Aurora, metti …". The Client ID is the user's own app on
/// developer.spotify.com; the login opens in the PC's browser. Tokens never leave the agent.
/// </summary>
public static class SpotifyEndpoints
{
    public static void Map(RouteGroupBuilder secured)
    {
        var g = secured.MapGroup("/spotify");
        g.MapGet("/status", (SpotifyAccount s) => Results.Ok(s.Status()));
        g.MapPut("/settings", (SpotifySettingsInput input, SpotifyAccount s) => Guard(() => { s.SetClientId(input.ClientId); return s.Status(); }));
        g.MapPost("/connect", (SpotifyAccount s) => Guard(() => { s.StartLogin(); return s.Status(); }));
        g.MapPost("/disconnect", (SpotifyAccount s) => { s.Disconnect(); return Results.Ok(s.Status()); });
    }

    private static IResult Guard<T>(Func<T> action)
    {
        try { return Results.Ok(action()); }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException) { return Results.BadRequest(new { error = ex.Message }); }
    }
}
