using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using PcControlCenter.Agent.Services;
using PcControlCenter.Core.Actions;
using PcControlCenter.Core.Platform;
using PcControlCenter.Core.Security;
using PcControlCenter.Plugins.Hardware;
using PcControlCenter.Plugins.Media;

namespace PcControlCenter.Agent.Api;

/// <summary>
/// WebSocket /api/v1/events: pushes "hardware" snapshots (interval chosen by the client, 1–60 s, separate
/// slower cadence for system/disks; sampled once for all clients by <see cref="HardwareHub"/>), "media" (Spotify now
/// playing, on change), "jarvis" and "action" events from the audit log.
/// Authenticated like REST.
/// </summary>
public static class EventStream
{
    private static int _connected;
    /// <summary>Phones and tablets with the app open on this PC right now (they see Aurora's questions live, no push needed).</summary>
    public static int Connected => Volatile.Read(ref _connected);

    public static void Map(WebApplication app)
    {
        app.Map("/api/v1/events", async (HttpContext ctx, DeviceRegistry devices, HardwareHub hub, INowPlayingService media, IAudioMixer mixer,
            PcControlCenter.Core.Jarvis.JarvisAssistant jarvis, JarvisConfirmations confirmations,
            ActionEngine engine, IAuditLog audit, ILogger<WebSocketManager> log) =>
        {
            if (!ctx.WebSockets.IsWebSocketRequest) return Results.BadRequest(new { error = "WebSocket expected" });
            var header = ctx.Request.Headers.Authorization.ToString();
            var token = header.StartsWith("Bearer ", StringComparison.Ordinal) ? header[7..] : null;
            if (devices.Authenticate(token) is null) return Results.Json(new { error = "Not paired" }, statusCode: 401);

            var hwInterval = TimeSpan.FromMilliseconds(Math.Clamp(int.TryParse(ctx.Request.Query["hardwareMs"], out var ms) ? ms : 3000, 1000, 60000));
            var sysInterval = TimeSpan.FromMilliseconds(Math.Clamp(int.TryParse(ctx.Request.Query["systemMs"], out var sms) ? sms : 15000, 5000, 300000));
            using var socket = await ctx.WebSockets.AcceptWebSocketAsync();
            var outbox = Channel.CreateBounded<JsonObject>(new BoundedChannelOptions(64) { FullMode = BoundedChannelFullMode.DropOldest });

            void OnAction(AuditEntry e)
            {
                if (e.Depth > 0) return;
                outbox.Writer.TryWrite(new JsonObject
                {
                    ["event"] = "action", ["type"] = e.ActionType, ["name"] = e.ActionName, ["status"] = JsonNamingPolicy.CamelCase.ConvertName(e.Status.ToString()),
                    ["source"] = JsonNamingPolicy.CamelCase.ConvertName(e.Source.ToString()), ["message"] = e.Message, ["timestamp"] = e.Timestamp.ToString("O"),
                });
            }
            audit.Recorded += OnAction;
            // JARVIS: state, conversation lines, actions and confirmations, so the phone can mirror it live.
            void OnJarvis(PcControlCenter.Core.Jarvis.JarvisEvent e) => outbox.Writer.TryWrite(new JsonObject { ["event"] = "jarvis", ["type"] = e.Type, ["data"] = e.Data.DeepClone() });
            void OnConfirm(JsonObject info) => outbox.Writer.TryWrite(new JsonObject { ["event"] = "jarvis", ["type"] = "confirm", ["data"] = info.DeepClone() });
            void OnResolved(string id) => outbox.Writer.TryWrite(new JsonObject { ["event"] = "jarvis", ["type"] = "confirm_resolved", ["data"] = new JsonObject { ["id"] = id } });
            jarvis.Event += OnJarvis;
            confirmations.Requested += OnConfirm;
            void OnProgress(JsonObject d) => outbox.Writer.TryWrite(new JsonObject { ["event"] = "jarvis", ["type"] = "browse", ["data"] = d.DeepClone() });
            confirmations.Progressed += OnProgress;
            confirmations.Resolved += OnResolved;
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted);
            Interlocked.Increment(ref _connected);
            try
            {
                // Shared, failure-tolerant sampler (one for all clients): see HardwareHub.
                // On the server with a main PC linked, sensors and Spotify are the PC's, passed on as they arrive.
                var mainPc = ctx.RequestServices.GetService<MainPc>() is { Settings: not null } linked ? linked : null;
                using var hwSubscription = mainPc is null
                    ? hub.Subscribe(hwInterval, sysInterval, (type, data) => outbox.Writer.TryWrite(new JsonObject { ["event"] = type, ["data"] = data.DeepClone() }))
                    : null;
                var mediaProducer = mainPc is not null
                    ? Task.Run(() => ServerMode.RelayEventsAsync(mainPc, ctx.Request.QueryString.Value ?? "", m => outbox.Writer.TryWrite(m), cts.Token), cts.Token)
                    : media.IsSupported ? Task.Run(() => MediaLoop(media, mixer, engine, outbox.Writer, log, cts.Token), cts.Token) : Task.CompletedTask;
                var receiver = Task.Run(async () =>
                {
                    var buffer = new byte[1024];
                    while (socket.State == WebSocketState.Open)
                    {
                        var r = await socket.ReceiveAsync(buffer, cts.Token);
                        if (r.MessageType == WebSocketMessageType.Close) break;
                    }
                    cts.Cancel();
                }, cts.Token);

                await foreach (var message in outbox.Reader.ReadAllAsync(cts.Token))
                {
                    var bytes = Encoding.UTF8.GetBytes(message.ToJsonString(JsonOptions.Default));
                    await socket.SendAsync(bytes, WebSocketMessageType.Text, true, cts.Token);
                }
            }
            catch (OperationCanceledException) { }
            catch (WebSocketException ex) { log.LogDebug("Event stream closed: {Message}", ex.Message); }
            finally
            {
                Interlocked.Decrement(ref _connected);
                audit.Recorded -= OnAction;
                jarvis.Event -= OnJarvis;
                confirmations.Requested -= OnConfirm;
                confirmations.Resolved -= OnResolved;
                confirmations.Progressed -= OnProgress;
                cts.Cancel();
                if (socket.State == WebSocketState.Open)
                    try { await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "bye", CancellationToken.None); } catch (WebSocketException) { }
            }
            return Results.Empty;
        });
    }

    /// <summary>
    /// "media" events: the Spotify session (title, artist, cover, progress, shuffle, repeat), sampled every second and
    /// sent only when it changes. Read directly from the media service, not through the action engine, so polling does
    /// not fill the audit log — but only while the Spotify module is enabled, like the spotify.now_playing action.
    /// </summary>
    private static async Task MediaLoop(INowPlayingService media, IAudioMixer mixer, ActionEngine engine, ChannelWriter<JsonObject> outbox, ILogger log, CancellationToken ct)
    {
        var tracker = new NowPlayingTracker(TimeSpan.FromSeconds(5));
        while (!ct.IsCancellationRequested)
        {
            try
            {
                if (engine.GetDescriptors().Any(d => d.Type == "spotify.now_playing"))
                {
                    var np = await media.GetAsync("Spotify", ct, includeThumbnail: false);
                    if (np is not null) np = np with { Volume = SpotifyPlugin.SessionVolume(mixer) };
                    if (np is not null && tracker.ShouldReadCover(np)) np = await media.GetAsync("Spotify", ct, includeThumbnail: true) ?? np;
                    var (send, data) = tracker.Update(np, DateTimeOffset.UtcNow);
                    if (send) outbox.TryWrite(new JsonObject { ["event"] = "media", ["data"] = data });
                }
            }
            catch (OperationCanceledException) { return; }
            catch (Exception ex) { log.LogDebug("Media session read failed: {Message}", ex.Message); }
            try { await Task.Delay(1000, ct); } catch (OperationCanceledException) { return; }
        }
    }
}
