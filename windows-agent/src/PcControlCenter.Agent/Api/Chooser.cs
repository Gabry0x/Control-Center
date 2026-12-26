using System.Net;
using PcControlCenter.Agent.Services;

namespace PcControlCenter.Agent.Api;

/// <summary>
/// The server's web page: after the password, Aurora's browser (with its sign-ins) or Velxio. Reached from the home
/// network or Tailscale only, like the rest of the agent; never to be published on the Internet.
/// </summary>
public static class Chooser
{
    private const string Cookie = "aurora_door";

    public static void Map(WebApplication app, WebDoor door, LiveView view, string? velxioUrl, Func<CancellationToken, Task> openBrowser)
    {
        var page = app.MapGroup("").AddEndpointFilter(async (ctx, next) =>
        {
            // "tailscale funnel" would publish the page to the whole Internet: refused.
            if (ctx.HttpContext.Request.Headers.ContainsKey("Tailscale-Funnel-Request")) return Results.NotFound();
            ctx.HttpContext.Response.Headers.CacheControl = "no-store";
            ctx.HttpContext.Response.Headers["X-Frame-Options"] = "DENY";
            ctx.HttpContext.Response.Headers["Referrer-Policy"] = "same-origin";
            return await next(ctx);
        });

        page.MapGet("/", (HttpContext ctx) => !door.HasPassword
            ? Html("<p>Prima scegli una password, sul server:</p><code>sudo docker compose exec agent aurora password</code>")
            : door.SignedIn(ctx.Request.Cookies[Cookie]) ? Rooms(velxioUrl) : Login(null));

        page.MapPost("/entra", async (HttpContext ctx) =>
        {
            if (!ctx.Request.HasFormContentType) return Results.BadRequest();
            var form = await ctx.Request.ReadFormAsync();
            var key = door.SignIn(form["password"].ToString());
            if (key is null) return Login("Password sbagliata (dopo cinque errori aspetta un minuto).");
            ctx.Response.Cookies.Append(Cookie, key, new CookieOptions
            {
                HttpOnly = true, SameSite = SameSiteMode.Strict, Path = "/", MaxAge = TimeSpan.FromHours(12),
                Secure = ctx.Request.IsHttps || ctx.Request.Headers["X-Forwarded-Proto"] == "https",
            });
            return Results.Redirect("/");
        });

        page.MapPost("/browser", async (HttpContext ctx) =>
        {
            if (!door.SignedIn(ctx.Request.Cookies[Cookie])) return Results.Redirect("/");
            if (!view.Available) return Html("<p>La vista dal vivo non è installata su questo server.</p>");
            try { await openBrowser(ctx.RequestAborted); }
            catch (InvalidOperationException e) { return Html($"<p>{WebUtility.HtmlEncode(e.Message)}</p>"); }
            return Results.Redirect(view.NewLink());
        });
    }

    private static IResult Login(string? error) => Html(
        (error is null ? "" : $"<p class=e>{error}</p>") +
        "<form method=post action=/entra><input type=password name=password placeholder=Password autofocus autocomplete=current-password><button>Entra</button></form>");

    private static IResult Rooms(string? velxioUrl) => Html(
        "<form method=post action=/browser><button>Browser di Aurora</button></form>" +
        (Uri.TryCreate(velxioUrl, UriKind.Absolute, out var u) && u.Scheme is "http" or "https"
            ? $"<a href=\"{WebUtility.HtmlEncode(u.AbsoluteUri)}\">Velxio</a>"
            : "<p>Per Velxio scrivi il suo indirizzo in <code>server/.env</code> come <code>VELXIO_URL=…</code></p>"));

    private static IResult Html(string body) => Results.Content(
        "<!doctype html><html lang=it><meta charset=utf-8><meta name=viewport content=\"width=device-width,initial-scale=1\"><title>Aurora</title><style>" +
        "body{background:#05060a;color:#e8e6ff;font:18px system-ui,sans-serif;display:grid;place-content:center;min-height:100vh;margin:0;gap:16px;text-align:center;padding:16px}" +
        "form{display:grid;gap:12px;margin:0}button,a,input{font:inherit;width:min(320px,80vw);box-sizing:border-box;padding:16px;border-radius:14px;border:1px solid #6d5dfc;background:#14122a;color:inherit;text-decoration:none;justify-self:center}" +
        "button,a{cursor:pointer}.e{color:#ff9a9a}</style><h1>Aurora</h1>" + body, "text/html; charset=utf-8");
}
