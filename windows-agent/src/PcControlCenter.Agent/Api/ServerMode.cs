using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http.Features;
using PcControlCenter.Agent.Services;
using PcControlCenter.Core.Actions;

namespace PcControlCenter.Agent.Api;

/// <summary>
/// What the always-on server adds to the agent: the parts of the API that live on the main PC are passed through to it,
/// a way to show the server's browser on the PC, and the local commands behind "docker compose exec".
/// </summary>
public static class ServerMode
{
    /// <summary>API areas whose data and work are on the main PC.</summary>
    private static readonly string[] PcPaths =
    {
        "/api/v1/documents", "/api/v1/files", "/api/v1/circuits", "/api/v1/lessons", "/api/v1/workspaces", "/api/v1/displays", "/api/v1/spotify",
    };

    /// <summary>Module settings: the PC's while it is on (its modules are the ones with settings), else the server's.</summary>
    private static readonly string[] PcWhenOnPaths = { "/api/v1/plugins", "/api/v1/permissions" };

    public const string LocalTokenHeader = "X-Local-Token";

    public static string LocalTokenPath(string dataDirectory) => Path.Combine(dataDirectory, "local.token");

    /// <summary>Forwards to the main PC the requests of paired devices that only the PC can answer.</summary>
    public static void UseMainPc(this WebApplication app, MainPc pc)
    {
        app.Use(async (ctx, next) =>
        {
            var path = ctx.Request.Path;
            var levels = path.Equals("/api/v1/levels");
            var execute = path.Equals("/api/v1/actions/execute") && HttpMethods.IsPost(ctx.Request.Method);
            var mine = levels || execute || Matches(path, PcPaths) || Matches(path, PcWhenOnPaths);
            if (!mine || pc.Settings is null) { await next(); return; }

            // The server's own pairing is checked first: nothing reaches the PC without it.
            var header = ctx.Request.Headers.Authorization.ToString();
            var token = header.StartsWith("Bearer ", StringComparison.Ordinal) ? header[7..] : null;
            if (ctx.RequestServices.GetRequiredService<DeviceRegistry>().Authenticate(token) is null)
            {
                ctx.Response.StatusCode = 401;
                await ctx.Response.WriteAsJsonAsync(new { error = "Not paired or token revoked" });
                return;
            }

            if (execute)
            {
                if (ctx.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit) limit.MaxRequestBodySize = 1024 * 1024;
                ctx.Request.EnableBuffering();
                var type = await ActionTypeAsync(ctx.Request, ctx.RequestAborted);
                ctx.Request.Body.Position = 0;
                // Passed on as it is, so the PC's own confirmation reaches the phone unchanged.
                if (type is null || !pc.Catalog.Any(d => d.Type == type)) { await next(); return; }
                if (!await pc.IsOnlineAsync(ctx.RequestAborted))
                {
                    await ctx.Response.WriteAsJsonAsync(ActionResult.Fail(MainPc.OffMessage), JsonOptions.Default);
                    return;
                }
            }
            else if (!await pc.IsOnlineAsync(ctx.RequestAborted))
            {
                if (Matches(path, PcWhenOnPaths)) { await next(); return; }
                await Unreachable(ctx);
                return;
            }

            if (levels)
            {
                if (ctx.WebSockets.IsWebSocketRequest) await BridgeAsync(ctx, pc);
                else ctx.Response.StatusCode = 400;
                return;
            }
            await ForwardAsync(ctx, pc);
        });
    }

    private static bool Matches(PathString path, string[] areas) => areas.Any(a => path.StartsWithSegments(a));

    private static async Task<string?> ActionTypeAsync(HttpRequest request, CancellationToken ct)
    {
        try
        {
            var body = await JsonNode.ParseAsync(request.Body, cancellationToken: ct);
            return body?["action"]?["type"]?.GetValue<string>();
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException) { return null; }
    }

    private static Task Unreachable(HttpContext ctx)
    {
        ctx.Response.StatusCode = 503;
        return ctx.Response.WriteAsJsonAsync(new { error = MainPc.OffMessage });
    }

    private static async Task ForwardAsync(HttpContext ctx, MainPc pc)
    {
        // Uploads are larger than the server's usual limit; the PC applies its own.
        if (ctx.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit) limit.MaxRequestBodySize = 32 * 1024 * 1024;
        HttpContent? content = null;
        if (ctx.Request.ContentLength > 0 || ctx.Request.Headers.TransferEncoding.Count > 0)
        {
            content = new StreamContent(ctx.Request.Body);
            if (ctx.Request.ContentType is { } type) content.Headers.TryAddWithoutValidation("Content-Type", type);
            if (ctx.Request.ContentLength is { } length) content.Headers.ContentLength = length;
        }
        try
        {
            using var response = await pc.SendAsync(new HttpMethod(ctx.Request.Method), ctx.Request.Path.ToUriComponent() + ctx.Request.QueryString, content,
                ctx.RequestAborted, request =>
                {
                    foreach (var name in new[] { "Accept", "Range" })
                        if (ctx.Request.Headers.TryGetValue(name, out var value)) request.Headers.TryAddWithoutValidation(name, value.ToArray());
                });
            ctx.Response.StatusCode = (int)response.StatusCode;
            foreach (var h in response.Content.Headers)
                if (h.Key is "Content-Type" or "Content-Length" or "Content-Disposition" or "Content-Range")
                    ctx.Response.Headers[h.Key] = h.Value.ToArray();
            if (response.Headers.AcceptRanges.Count > 0) ctx.Response.Headers.AcceptRanges = response.Headers.AcceptRanges.ToArray();
            await response.Content.CopyToAsync(ctx.Response.Body, ctx.RequestAborted);
        }
        catch (Exception e) when (e is HttpRequestException or IOException && !ctx.Response.HasStarted)
        {
            await Unreachable(ctx);
        }
    }

    private static async Task BridgeAsync(HttpContext ctx, MainPc pc)
    {
        WebSocket upstream;
        try { upstream = await pc.ConnectSocketAsync(ctx.Request.Path.ToUriComponent() + ctx.Request.QueryString, ctx.RequestAborted); }
        catch (Exception e) when (e is WebSocketException or HttpRequestException or OperationCanceledException) { await Unreachable(ctx); return; }
        using (upstream)
        using (var client = await ctx.WebSockets.AcceptWebSocketAsync())
        using (var cts = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted))
        {
            var down = PumpAsync(upstream, client, cts.Token);
            var up = PumpAsync(client, upstream, cts.Token);
            await Task.WhenAny(down, up);
            cts.Cancel();
            await Task.WhenAll(down, up);
        }
    }

    private static async Task PumpAsync(WebSocket from, WebSocket to, CancellationToken ct)
    {
        var buffer = new byte[16 * 1024];
        try
        {
            while (from.State == WebSocketState.Open)
            {
                var r = await from.ReceiveAsync(buffer.AsMemory(), ct);
                if (r.MessageType == WebSocketMessageType.Close) break;
                await to.SendAsync(buffer.AsMemory(0, r.Count), r.MessageType, r.EndOfMessage, ct);
            }
        }
        catch (Exception e) when (e is OperationCanceledException or WebSocketException) { }
    }

    /// <summary>
    /// The live events of the PC (sensors, system, Spotify) passed to a phone connected to the server, for as long as it
    /// stays connected: the server's own sensors are not the PC's, so they are never sent.
    /// </summary>
    public static async Task RelayEventsAsync(MainPc pc, string query, Action<JsonObject> publish, CancellationToken ct)
    {
        var buffer = new byte[32 * 1024];
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var socket = await pc.ConnectSocketAsync("/api/v1/events" + query, ct);
                using var message = new MemoryStream();
                while (socket.State == WebSocketState.Open)
                {
                    var r = await socket.ReceiveAsync(buffer.AsMemory(), ct);
                    if (r.MessageType == WebSocketMessageType.Close) break;
                    message.Write(buffer, 0, r.Count);
                    if (message.Length > 4 * 1024 * 1024) break;
                    if (!r.EndOfMessage) continue;
                    if (JsonNode.Parse(message.ToArray()) is JsonObject o && o["event"]?.GetValue<string>() is "hardware" or "system" or "media") publish(o);
                    message.SetLength(0);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (Exception e) when (e is WebSocketException or HttpRequestException or OperationCanceledException or JsonException) { }
            try { await Task.Delay(TimeSpan.FromSeconds(10), ct); } catch (OperationCanceledException) { return; }
        }
    }

    /// <summary>Loopback-only endpoint for the "pair" command, guarded by a token readable only from the data folder.</summary>
    public static void MapLocal(WebApplication app, AgentOptions options, Func<string> pairingUri)
    {
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
        var path = LocalTokenPath(options.DataDirectory);
        File.Delete(path);
        var create = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows()) create.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        using (var stream = new FileStream(path, create)) stream.Write(Encoding.ASCII.GetBytes(token));

        app.MapGet("/local/pairing", (HttpContext ctx) =>
        {
            var remote = ctx.Connection.RemoteIpAddress;
            if (remote is not null && !IPAddress.IsLoopback(remote)) return Results.NotFound();
            if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(ctx.Request.Headers[LocalTokenHeader].ToString()), Encoding.ASCII.GetBytes(token)))
                return Results.NotFound();
            return Results.Ok(new { uri = pairingUri() });
        });
    }
}

/// <summary>
/// Shows the browser running on the server (noVNC page and a bridge to the local VNC server) to whoever has a link just
/// made by Aurora: a long random key in the address, valid for two hours.
/// </summary>
public sealed class LiveView(string noVncDirectory, int vncPort, TimeProvider? time = null)
{
    private static readonly TimeSpan Life = TimeSpan.FromHours(2);
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly Dictionary<string, DateTimeOffset> _keys = new(StringComparer.Ordinal);

    private int _watching;
    /// <summary>Screens connected right now.</summary>
    public int Watching => Volatile.Read(ref _watching);

    public bool Available => File.Exists(Path.Combine(noVncDirectory, "vnc.html"));

    /// <summary>A new link, as a path on the agent.</summary>
    public string NewLink()
    {
        var key = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
        lock (_keys)
        {
            foreach (var old in _keys.Where(k => k.Value < _time.GetUtcNow()).Select(k => k.Key).ToList()) _keys.Remove(old);
            _keys[key] = _time.GetUtcNow() + Life;
        }
        return $"/view/{key}/vnc.html?autoconnect=1&resize=scale&path=view/{key}/websockify";
    }

    private bool Valid(string key)
    {
        lock (_keys) return _keys.TryGetValue(key, out var until) && until > _time.GetUtcNow();
    }

    /// <summary>The file of the noVNC page at <paramref name="relative"/>, or null (never outside its folder).</summary>
    public string? FileFor(string relative)
    {
        var root = Path.GetFullPath(noVncDirectory) + Path.DirectorySeparatorChar;
        var full = Path.GetFullPath(Path.Combine(root, relative));
        return full.StartsWith(root, StringComparison.Ordinal) && File.Exists(full) ? full : null;
    }

    public void Map(WebApplication app)
    {
        app.Map("/view/{key}/{**path}", async (HttpContext ctx, string key, string? path) =>
        {
            if (!Valid(key)) return Results.NotFound();
            ctx.Response.Headers.CacheControl = "no-store";
            ctx.Response.Headers["Referrer-Policy"] = "no-referrer";
            if (path == "websockify")
            {
                if (!ctx.WebSockets.IsWebSocketRequest) return Results.BadRequest();
                Interlocked.Increment(ref _watching);
                try { await BridgeVncAsync(ctx); }
                finally { Interlocked.Decrement(ref _watching); }
                return Results.Empty;
            }
            var file = FileFor(path ?? "vnc.html");
            if (file is null) return Results.NotFound();
            var type = Path.GetExtension(file) switch
            {
                ".html" => "text/html; charset=utf-8", ".js" => "text/javascript", ".css" => "text/css", ".json" => "application/json",
                ".svg" => "image/svg+xml", ".png" => "image/png", ".ico" => "image/x-icon", ".woff" => "font/woff", ".ttf" => "font/ttf",
                ".oga" => "audio/ogg", ".mp3" => "audio/mpeg", _ => "application/octet-stream",
            };
            return Results.File(file, type);
        });
    }

    private async Task BridgeVncAsync(HttpContext ctx)
    {
        using var tcp = new TcpClient();
        try { await tcp.ConnectAsync(IPAddress.Loopback, vncPort, ctx.RequestAborted); }
        catch (SocketException) { ctx.Response.StatusCode = 503; return; }
        // noVNC asks for the "binary" subprotocol.
        var protocol = ctx.WebSockets.WebSocketRequestedProtocols.Contains("binary") ? "binary" : null;
        using var socket = await ctx.WebSockets.AcceptWebSocketAsync(protocol);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted);
        var stream = tcp.GetStream();
        var down = Task.Run(async () =>
        {
            var buffer = new byte[64 * 1024];
            try
            {
                int n;
                while ((n = await stream.ReadAsync(buffer, cts.Token)) > 0)
                    await socket.SendAsync(buffer.AsMemory(0, n), WebSocketMessageType.Binary, true, cts.Token);
            }
            catch (Exception e) when (e is OperationCanceledException or WebSocketException or IOException) { }
        });
        var up = Task.Run(async () =>
        {
            var buffer = new byte[16 * 1024];
            try
            {
                while (socket.State == WebSocketState.Open)
                {
                    var r = await socket.ReceiveAsync(buffer.AsMemory(), cts.Token);
                    if (r.MessageType == WebSocketMessageType.Close) break;
                    await stream.WriteAsync(buffer.AsMemory(0, r.Count), cts.Token);
                }
            }
            catch (Exception e) when (e is OperationCanceledException or WebSocketException or IOException) { }
        });
        await Task.WhenAny(down, up);
        cts.Cancel();
        await Task.WhenAll(down, up);
    }
}
