using System.Text.Json.Nodes;
using PcControlCenter.Agent.Services;
using PcControlCenter.Plugins.Notifications;

namespace PcControlCenter.Agent.Api;

/// <param name="ServiceAccount">Content of the service account key (JSON) of the user's Firebase project.</param>
/// <param name="GoogleServices">Content of google-services.json of the Android app com.pcc.app in the same project.</param>
public sealed record FirebaseSetup(string? ServiceAccount, string? GoogleServices);

/// <param name="Token">The phone's Firebase Cloud Messaging token.</param>
/// <param name="Key">32 random bytes (base64) made by the phone: notifications to it are encrypted with this key.</param>
public sealed record PushRegistration(string? Token, string? Key);

/// <summary>
/// Notifications on the phone (Impostazioni → Notifiche): the user's Firebase project, this phone's registration, which
/// notifications to send, a test, and the reminders still to ring.
/// </summary>
public static class PushEndpoints
{
    public static void Map(RouteGroupBuilder secured)
    {
        var g = secured.MapGroup("/push");
        g.MapGet("/status", (HttpContext http, PushService push) => Results.Ok(Status(push, http)));
        g.MapPut("/firebase", (FirebaseSetup setup, HttpContext http, PushService push) => Guard(() =>
        {
            push.SetFirebase(setup.ServiceAccount ?? "", setup.GoogleServices ?? "");
            return Status(push, http);
        }));
        g.MapDelete("/firebase", (HttpContext http, PushService push) => { push.ClearFirebase(); return Results.Ok(Status(push, http)); });
        g.MapPut("/device", (PushRegistration reg, HttpContext http, PushService push) => Guard(() =>
        {
            var device = Device(http);
            push.Register(device.Id, device.Name, reg.Token ?? "", reg.Key ?? "");
            return Status(push, http);
        }));
        g.MapDelete("/device", (HttpContext http, PushService push) => { push.Unregister(Device(http).Id); return Results.Ok(Status(push, http)); });
        g.MapPut("/options", (PushOptions options, HttpContext http, PushService push) => { push.SetOptions(options); return Results.Ok(Status(push, http)); });
        g.MapPost("/test", async (HttpContext http, PushService push, CancellationToken ct) =>
        {
            var sent = await push.NotifyAsync(PushKind.Test, "Prova notifiche", "Funziona! Da qui arriveranno promemoria, briefing, email e appuntamenti.", ct: ct);
            var status = Status(push, http);
            status["sent"] = sent;
            return Results.Ok(status);
        });
        g.MapGet("/reminders", (ReminderStore store) =>
        {
            var now = store.Time.GetLocalNow();
            return Results.Ok(store.All().Select(r => new { r.Id, r.Text, r.Timer, due = r.Due.ToString("O"), when = ReminderStore.When(r.Due.ToOffset(now.Offset), now) }));
        });
        g.MapDelete("/reminders/{id}", (string id, ReminderStore store) => store.Remove(id) ? Results.Ok(new { removed = id }) : Results.NotFound());
    }

    private static PairedDevice Device(HttpContext http) => (PairedDevice)http.Items["device"]!;

    private static JsonObject Status(PushService push, HttpContext http)
    {
        var status = push.Status(Device(http).Id);
        if (push.Client is { } c)
            status["client"] = new JsonObject { ["projectId"] = c.ProjectId, ["appId"] = c.AppId, ["apiKey"] = c.ApiKey, ["senderId"] = c.SenderId };
        return status;
    }

    private static IResult Guard<T>(Func<T> action)
    {
        try { return Results.Ok(action()); }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException) { return Results.BadRequest(new { error = ex.Message }); }
    }
}
