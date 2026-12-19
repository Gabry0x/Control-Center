using PcControlCenter.Plugins.SmartHome;

namespace PcControlCenter.Agent.Api;

/// <summary>
/// Device and account management for the smart-home module. Kept out of the Action Engine on purpose: requests may
/// carry passwords and local keys, and actions are written to the audit log with their parameters.
/// Secrets are write-only: responses never contain them.
/// </summary>
public sealed record SmartLifeQrInput(string? UserCode, bool? ShowOnPc);
public sealed record PhoneQrInput(string? Qr);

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
        g.MapPost("/accounts/smartlife/qr", async (SmartLifeQrInput input, SmartHomeService s, PcControlCenter.Agent.Services.DesktopPrompts desktop, CancellationToken ct) =>
            await Cloud(async () =>
            {
                var qr = await s.StartSmartLifeLoginAsync(input.UserCode, ct);
                var shown = input.ShowOnPc != false && desktop.ShowQr(qr, "Collega Smart Life",
                    "Apri l'app Smart Life → icona di scansione in alto a destra e inquadra questo codice, poi conferma l'accesso.\n\nIl codice scade dopo qualche minuto.");
                using var data = new QRCoder.QRCodeGenerator().CreateQrCode(qr, QRCoder.QRCodeGenerator.ECCLevel.M);
                return new { qr, png = Convert.ToBase64String(new QRCoder.PngByteQRCode(data).GetGraphic(8)), shownOnPc = shown };
            }));
        g.MapPost("/accounts/smartlife/poll", async (SmartHomeService s, PcControlCenter.Agent.Services.DesktopPrompts desktop, CancellationToken ct) =>
            await Cloud(async () =>
            {
                var done = await s.PollSmartLifeLoginAsync(ct);
                if (done) desktop.DismissQr();
                return new { done, accounts = s.Accounts() };
            }));
        // The phone links Smart Life by itself (works with the PC off): the PC only shows the phone's QR on screen,
        // so the Smart Life app on that same phone can scan it. Only Smart Life login QR texts are accepted.
        g.MapPost("/accounts/smartlife/show-phone-qr", (PhoneQrInput input, PcControlCenter.Agent.Services.DesktopPrompts desktop) =>
        {
            var qr = input.Qr?.Trim() ?? "";
            if (!System.Text.RegularExpressions.Regex.IsMatch(qr, "^tuyaSmart--qrLogin\\?token=[A-Za-z0-9_-]{1,128}$"))
                return Results.BadRequest(new { error = "QR Smart Life non valido" });
            var shown = desktop.ShowQr(qr, "Collega Smart Life al telefono",
                "Apri l'app Smart Life → icona di scansione in alto a destra e inquadra questo codice, poi conferma l'accesso.\n\nCosì il telefono comanda le luci anche con il PC spento.");
            using var data = new QRCoder.QRCodeGenerator().CreateQrCode(qr, QRCoder.QRCodeGenerator.ECCLevel.M);
            return Results.Ok(new { qr, png = Convert.ToBase64String(new QRCoder.PngByteQRCode(data).GetGraphic(8)), shownOnPc = shown });
        });
        g.MapPost("/accounts/smartlife/hide-phone-qr", (PcControlCenter.Agent.Services.DesktopPrompts desktop) => { desktop.DismissQr(); return Results.Ok(new { hidden = true }); });
        // Accounts + LAN search → devices. "/tuya/import" is the 2.7.0 name, kept for older apps.
        g.MapPost("/sync", async (SmartHomeService s, CancellationToken ct) => await Cloud(() => s.SyncAsync(ct)));
        g.MapPost("/tuya/import", async (SmartHomeService s, CancellationToken ct) => await Cloud(() => s.SyncAsync(ct)));
    }

    private static async Task<IResult> Cloud<T>(Func<Task<T>> action)
    {
        try { return Results.Ok(await action()); }
        catch (Exception ex) when (ex is SmartHomeException or HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or ArgumentException or InvalidOperationException)
        { return Results.BadRequest(new { error = ex is TaskCanceledException ? "Il cloud non risponde" : ex.Message }); }
    }

    private static IResult Guard<T>(Func<T> action)
    {
        try { return Results.Ok(action()); }
        catch (KeyNotFoundException ex) { return Results.NotFound(new { error = ex.Message }); }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or FormatException) { return Results.BadRequest(new { error = ex.Message }); }
    }
}
