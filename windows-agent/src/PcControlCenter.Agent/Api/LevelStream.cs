using System.Net.WebSockets;
using System.Text;
using System.Text.Json.Nodes;
using PcControlCenter.Agent.Services;
using PcControlCenter.Core.Actions;
using PcControlCenter.Core.Platform;
using PcControlCenter.Core.Security;
using PcControlCenter.Plugins.Audio;

namespace PcControlCenter.Agent.Api;

/// <summary>
/// WebSocket /api/v1/levels: live audio level (0–1) of each Sonar channel, about 12 times a second, for the
/// meters of the app's Sonar mixer. Separate from /api/v1/events so it runs only while a mixer is on screen;
/// read from the Windows meters of Sonar's virtual devices (no audio is captured). While everything is silent a
/// frame is sent once a second instead. Authenticated like REST; available only while the Sonar module is enabled.
/// </summary>
public static class LevelStream
{
    private static readonly TimeSpan Frame = TimeSpan.FromMilliseconds(80), Idle = TimeSpan.FromSeconds(1), Rescan = TimeSpan.FromSeconds(5);

    public static void Map(WebApplication app)
    {
        app.Map("/api/v1/levels", async (HttpContext ctx, DeviceRegistry devices, IAudioMixer mixer, ActionEngine engine, ILogger<WebSocketManager> log) =>
        {
            if (!ctx.WebSockets.IsWebSocketRequest) return Results.BadRequest(new { error = "WebSocket expected" });
            var header = ctx.Request.Headers.Authorization.ToString();
            var token = header.StartsWith("Bearer ", StringComparison.Ordinal) ? header[7..] : null;
            if (devices.Authenticate(token) is null) return Results.Json(new { error = "Not paired" }, statusCode: 401);
            if (!mixer.IsSupported || !engine.GetDescriptors().Any(d => d.Type == "sonar.status"))
                return Results.Json(new { error = "Sonar module not available" }, statusCode: 404);

            using var socket = await ctx.WebSockets.AcceptWebSocketAsync();
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted);
            var receiver = Task.Run(async () =>
            {
                var buffer = new byte[256];
                try
                {
                    while (socket.State == WebSocketState.Open)
                        if ((await socket.ReceiveAsync(buffer, cts.Token)).MessageType == WebSocketMessageType.Close) break;
                }
                catch (Exception e) when (e is OperationCanceledException or WebSocketException) { }
                cts.Cancel();
            }, CancellationToken.None);

            try
            {
                IReadOnlyDictionary<string, AudioEndpoint> channels = new Dictionary<string, AudioEndpoint>();
                var nextScan = DateTimeOffset.MinValue;
                var lastSent = DateTimeOffset.MinValue;
                var wasSilent = false;
                while (!cts.IsCancellationRequested && socket.State == WebSocketState.Open)
                {
                    var now = DateTimeOffset.UtcNow;
                    if (now >= nextScan)
                    {
                        try { channels = SonarPlugin.FindChannels(mixer); } catch (Exception e) { log.LogDebug("Sonar devices scan failed: {Message}", e.Message); }
                        nextScan = now + Rescan;
                    }
                    var levels = SonarPlugin.Levels(mixer, channels);
                    var silent = levels.Values.All(v => v < 0.001f);
                    if (!silent || !wasSilent || now - lastSent >= Idle)
                    {
                        var o = new JsonObject();
                        foreach (var (ch, v) in levels) o[ch] = Math.Round(v, 3);
                        var bytes = Encoding.UTF8.GetBytes(new JsonObject { ["levels"] = o }.ToJsonString());
                        await socket.SendAsync(bytes, WebSocketMessageType.Text, true, cts.Token);
                        lastSent = now;
                    }
                    wasSilent = silent;
                    await Task.Delay(Frame, cts.Token);
                }
            }
            catch (OperationCanceledException) { }
            catch (WebSocketException e) { log.LogDebug("Level stream closed: {Message}", e.Message); }
            finally
            {
                cts.Cancel();
                if (socket.State == WebSocketState.Open)
                    try { await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "bye", CancellationToken.None); } catch (WebSocketException) { }
                await receiver;
            }
            return Results.Empty;
        });
    }
}
