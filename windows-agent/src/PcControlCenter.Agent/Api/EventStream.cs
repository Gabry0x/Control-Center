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

namespace PcControlCenter.Agent.Api;

/// <summary>
/// WebSocket /api/v1/events: pushes "hardware" snapshots (interval chosen by the client, 1–60 s, separate
/// slower cadence for system/disks) and "action" events from the audit log. Authenticated like REST.
/// </summary>
public static class EventStream
{
    public static void Map(WebApplication app)
    {
        app.Map("/api/v1/events", async (HttpContext ctx, DeviceRegistry devices, IHardwareMonitor hardware, ISystemInfoProvider system, IAuditLog audit, ILogger<WebSocketManager> log) =>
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
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted);
            try
            {
                var producer = Task.Run(async () =>
                {
                    var nextSystem = DateTimeOffset.MinValue;
                    while (!cts.IsCancellationRequested)
                    {
                        var snap = await hardware.GetSnapshotAsync(cts.Token);
                        outbox.Writer.TryWrite(new JsonObject { ["event"] = "hardware", ["data"] = HardwarePlugin.ToJson(snap) });
                        if (DateTimeOffset.UtcNow >= nextSystem)
                        {
                            outbox.Writer.TryWrite(new JsonObject { ["event"] = "system", ["data"] = HardwarePlugin.ToJson(system.GetInfo()) });
                            nextSystem = DateTimeOffset.UtcNow + sysInterval;
                        }
                        await Task.Delay(hwInterval, cts.Token);
                    }
                }, cts.Token);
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
                audit.Recorded -= OnAction;
                cts.Cancel();
                if (socket.State == WebSocketState.Open)
                    try { await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "bye", CancellationToken.None); } catch (WebSocketException) { }
            }
            return Results.Empty;
        });
    }
}
