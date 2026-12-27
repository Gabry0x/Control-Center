using System.Text.Json.Nodes;
using PcControlCenter.Agent.Services;
using PcControlCenter.Core.Actions;
using PcControlCenter.Core.Ai;
using PcControlCenter.Core.Plugins;
using PcControlCenter.Core.Security;

namespace PcControlCenter.Agent.Api;

public sealed record PairRequest(string Code, string DeviceName);
public sealed record ExecuteRequest(ActionDefinition Action, ActionSource Source = ActionSource.User, string? ConfirmationToken = null);
public sealed record RemoteAccessChange(bool Enabled);
public sealed record TransferRequest(string? Code);
public sealed record PermissionChange(List<string>? Grant, List<string>? Revoke);

public static class Endpoints
{
    public static void Map(WebApplication app)
    {
        var api = app.MapGroup("/api/v1");

        api.MapGet("/info", (AgentRuntime rt) => Results.Ok(rt.Info()));

        api.MapPost("/pair", (PairRequest req, DeviceRegistry devices, AgentRuntime rt) =>
        {
            var result = devices.Pair(req.Code ?? "", req.DeviceName ?? "Android");
            return result is { } r
                ? Results.Ok(new { token = r.Token, deviceId = r.Device.Id, agent = rt.Info() })
                : Results.Json(new { error = "Invalid or expired pairing code" }, statusCode: 401);
        });

        var secured = api.MapGroup("").AddEndpointFilter(async (ctx, next) =>
        {
            var header = ctx.HttpContext.Request.Headers.Authorization.ToString();
            var token = header.StartsWith("Bearer ", StringComparison.Ordinal) ? header[7..] : null;
            var device = ctx.HttpContext.RequestServices.GetRequiredService<DeviceRegistry>().Authenticate(token);
            if (device is null) return Results.Json(new { error = "Not paired or token revoked" }, statusCode: 401);
            ctx.HttpContext.Items["device"] = device;
            return await next(ctx);
        });

        // ---- Action Engine -----------------------------------------------------------------
        secured.MapGet("/actions/types", (ActionEngine engine) => Results.Ok(engine.GetDescriptors()));

        secured.MapPost("/actions/execute", async (ExecuteRequest req, ActionEngine engine, CancellationToken ct) =>
        {
            if (req.Action is null || string.IsNullOrWhiteSpace(req.Action.Type)) return Results.BadRequest(new { error = "action.type is required" });
            // Clients may report User or Ai; Plugin/Macro sources are internal to the engine.
            var source = req.Source is ActionSource.Ai or ActionSource.Automation ? req.Source : ActionSource.User;
            var result = await engine.ExecuteAsync(new ActionRequest { Action = req.Action, Source = source, ConfirmationToken = req.ConfirmationToken }, ct);
            return Results.Ok(result);
        });

        secured.MapGet("/ai/tools", (ActionEngine engine, ISourcePolicy policy) =>
            Results.Ok(ToolCatalog.Build(engine.GetDescriptors().Where(d => policy.Check(d, ActionSource.Ai) is null))));

        // ---- Plugins -----------------------------------------------------------------------
        secured.MapGet("/plugins", (PluginManager pm) => Results.Ok(pm.List()));
        secured.MapGet("/plugins/{id}", (string id, PluginManager pm) => Guard(() => pm.Get(id)));
        secured.MapPost("/plugins/{id}/enable", (string id, PluginManager pm) => Guard(() => pm.SetEnabled(id, true)));
        secured.MapPost("/plugins/{id}/disable", (string id, PluginManager pm) => Guard(() => pm.SetEnabled(id, false)));
        secured.MapPost("/plugins/{id}/permissions", (string id, PermissionChange change, PluginManager pm) => Guard(() =>
        {
            if (change.Revoke is { Count: > 0 }) pm.RevokePermissions(id, change.Revoke);
            return change.Grant is { Count: > 0 } ? pm.GrantPermissions(id, change.Grant) : pm.Get(id);
        }));
        secured.MapPut("/plugins/{id}/config", (string id, JsonObject config, PluginManager pm) => Guard(() => pm.Configure(id, config)));
        secured.MapPost("/plugins/import", async (HttpRequest request, PluginManager pm) =>
        {
            using var reader = new StreamReader(request.Body);
            var body = await reader.ReadToEndAsync();
            if (body.Length > 512 * 1024) return Results.BadRequest(new { error = "Package too large" });
            return Guard(() => pm.Import(body));
        });
        secured.MapDelete("/plugins/{id}", (string id, PluginManager pm) => Guard(() => { pm.Remove(id); return new { removed = id }; }));
        secured.MapGet("/permissions", () => Results.Ok(Permissions.Descriptions));

        // ---- Security, audit, devices ------------------------------------------------------
        secured.MapGet("/security", (SecurityOptions o) => Results.Ok(o));
        secured.MapPut("/security", ([Microsoft.AspNetCore.Mvc.FromBody] SecurityOptions update, SecurityOptions current, SecuritySettingsStore store) =>
        {
            current.AiEnabled = update.AiEnabled;
            current.AiReadOnly = update.AiReadOnly;
            current.AiAllowedCategories = update.AiAllowedCategories ?? new();
            current.AiBlockedActionTypes = update.AiBlockedActionTypes ?? new();
            current.ConfirmSensitiveUserActions = update.ConfirmSensitiveUserActions;
            store.Save(current);
            return Results.Ok(current);
        });
        secured.MapGet("/audit", (IAuditLog audit, int? limit, ActionSource? source) => Results.Ok(audit.Recent(Math.Clamp(limit ?? 100, 1, 1000), source)));
        // ---- Access from outside home (Tailscale) ---------------------------------------------
        secured.MapGet("/remote-access", (RemoteAccess remote) => Results.Ok(remote.Status()));
        secured.MapPut("/remote-access", (RemoteAccessChange change, RemoteAccess remote) =>
        {
            remote.SetEnabled(change.Enabled);
            return Results.Ok(remote.Status());
        });

        // For the server that wakes this PC (Wake-on-LAN): paired devices only, never in /info.
        secured.MapGet("/network/wake", () => Results.Ok(new { macs = NetworkCards.WakeAddresses(NetworkCards.OfThisPc()) }));

        // Settings and accesses for the server (see TransferCodes): a paired device AND the code shown by the PC's tray.
        secured.MapPost("/transfer", (TransferRequest req, HttpContext http, TransferCodes codes, AgentOptions o, ILogger<TransferCodes> log) =>
        {
            var device = (PairedDevice)http.Items["device"]!;
            if (!codes.Take(req.Code ?? "", device.Id))
                return Results.Json(new { error = "Codice di copia sbagliato o scaduto" }, statusCode: 403);
            log.LogWarning("Settings and accesses copied to {Device}", device.Name);
            http.Response.Headers.CacheControl = "no-store";
            return Results.Ok(TransferData.Read(o.DataDirectory));
        });
        secured.MapPost("/transfer/complete", (HttpContext http, TransferCodes codes, PcControlCenter.Plugins.ChatGpt.ChatGptAccount chatGpt) =>
        {
            if (!codes.Complete(((PairedDevice)http.Items["device"]!).Id)) return Results.BadRequest(new { error = "Nessuna copia in corso" });
            // ChatGPT renews its sign-in at each use: two machines on the same one would log each other out.
            chatGpt.SignOut();
            return Results.Ok(new { chatGptSignedOut = true });
        });

        // Only the server has a main PC: phones grey out its controls while it is off.
        secured.MapGet("/main-pc", async (HttpContext ctx) => ctx.RequestServices.GetService<MainPc>() is { Settings: not null } pc
            ? Results.Ok(new { online = await pc.IsOnlineAsync(ctx.RequestAborted), actions = pc.Catalog.Select(d => d.Type).Append("macro.run") })
            : Results.NotFound());

        secured.MapGet("/devices", (DeviceRegistry d) => Results.Ok(d.List().Select(x => new { x.Id, x.Name, x.PairedAt, x.LastSeen })));
        secured.MapDelete("/devices/{id}", (string id, DeviceRegistry d, DeviceProfileStore profiles, PcControlCenter.Plugins.Notifications.PushService push) =>
        {
            if (!d.Revoke(id)) return Results.NotFound();
            profiles.Remove(id);
            push.Unregister(id); // a revoked phone gets no more notifications
            return Results.Ok(new { revoked = id });
        });

        // ---- New phone or tablet: pairing QR shown by a device already paired, settings copied from it ----------
        // Any paired device already controls this PC, so it may invite another one; the code stays single use, 10 min.
        secured.MapPost("/pair/invite", (DeviceRegistry d, AgentOptions o, AgentRuntime rt, RemoteAccess remote) =>
        {
            var code = d.CurrentPairingCode();
            var away = remote.Enabled ? remote.TailscaleAddress() : null;
            var uri = PairingUri.Build(string.IsNullOrWhiteSpace(o.PublicHost) ? PairingUri.LocalAddress() : o.PublicHost.Trim(), o.Port, code, rt.CertificateFingerprint, away);
            using var qr = new QRCoder.QRCodeGenerator().CreateQrCode(uri, QRCoder.QRCodeGenerator.ECCLevel.M);
            return Results.Ok(new { uri, code, expiresInMinutes = 10, png = Convert.ToBase64String(new QRCoder.PngByteQRCode(qr).GetGraphic(8)) });
        });
        secured.MapPut("/profile", (JsonObject profile, HttpContext http, DeviceProfileStore profiles) =>
        {
            var device = (PairedDevice)http.Items["device"]!;
            try { return Results.Ok(profiles.Save(device, profile)); }
            catch (ArgumentException ex) { return Results.BadRequest(new { error = ex.Message }); }
        });
        secured.MapGet("/profile/latest", (HttpContext http, DeviceProfileStore profiles, DeviceRegistry d) =>
        {
            var device = (PairedDevice)http.Items["device"]!;
            var paired = d.List().Select(x => x.Id).ToHashSet();
            return profiles.Latest(device.Id, paired.Contains) is { } p
                ? Results.Ok(new { deviceName = p.Info.DeviceName, updatedAt = p.Info.UpdatedAt, profile = p.Profile })
                : Results.NotFound(new { error = "No other device has left its settings yet" });
        });

        // ---- JARVIS (text assistant; the AI runs on Gemini or another remote endpoint) ---------
        JarvisEndpoints.Map(secured);

        // ---- Diagnostics: measured RAM/CPU of the agent (and of duplicate instances) ----------
        secured.MapGet("/diagnostics", (ProcessMetrics metrics, HardwareHub hub) => Results.Ok(new JsonObject
        {
            ["process"] = metrics.Snapshot(),
            ["connection"] = new JsonObject { ["dashboards"] = hub.Subscribers, ["lastHardwareSample"] = hub.LastSampleAt?.ToString("O"), ["hardwareError"] = hub.LastError },
        }));

        // ---- Updates: the agent downloads the GitHub release, the app gets its APK from here ----
        secured.MapGet("/update", (UpdateService updates) => Results.Ok(updates.Status));
        secured.MapPost("/update/check", async (UpdateService updates, IHostApplicationLifetime lifetime) =>
            Results.Ok(await updates.CheckWithinAsync(TimeSpan.FromSeconds(10), lifetime.ApplicationStopping)));
        secured.MapGet("/update/apk", (UpdateService updates) =>
            updates.ApkPath is { } apk && File.Exists(apk)
                ? Results.File(apk, "application/vnd.android.package-archive", Path.GetFileName(apk), enableRangeProcessing: true)
                : Results.NotFound(new { error = "No APK downloaded yet" }));
        SmartHomeEndpoints.Map(secured);
        SpotifyEndpoints.Map(secured);
        GoogleEndpoints.Map(secured);
        PushEndpoints.Map(secured);
        FridgeEndpoints.Map(secured);
        LocalDataEndpoints.Map(secured);
        CommandEndpoints.Map(secured);
        WorkspaceEndpoints.Map(secured);
        FileSearchEndpoints.Map(secured);
        DocumentEndpoints.Map(secured);
        MemoryEndpoints.Map(secured);
        ProjectEndpoints.Map(secured);
        PlanEndpoints.Map(secured);
        CircuitEndpoints.Map(secured);
        LessonEndpoints.Map(secured);
        secured.MapPost("/update/agent/install", (UpdateService updates) => Guard(() => new { installing = updates.InstallAgentUpdate() }));
    }

    private static IResult Guard<T>(Func<T> action)
    {
        try { return Results.Ok(action()); }
        catch (KeyNotFoundException ex) { return Results.NotFound(new { error = ex.Message }); }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or FormatException) { return Results.BadRequest(new { error = ex.Message }); }
    }
}
