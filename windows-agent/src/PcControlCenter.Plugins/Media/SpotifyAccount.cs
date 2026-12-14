using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using PcControlCenter.Plugins.SmartHome;

namespace PcControlCenter.Plugins.Media;

/// <summary>
/// The user's own Spotify account through the official Web API (needed to start a chosen song, album, artist or
/// playlist; since February 2026 Spotify gives development apps to Premium accounts only).
/// The user registers a free app on developer.spotify.com and enters its Client ID: the login is OAuth with PKCE, so
/// there is no client secret anywhere. The refresh token is kept in the protected vault. The login page opens in the
/// PC's browser and Spotify sends the browser back to a one-shot listener on <see cref="RedirectUri"/> (loopback only).
/// </summary>
public sealed class SpotifyAccount(ISecretVault vault, IShellOpener shell, HttpMessageHandler? handler = null)
{
    public const int CallbackPort = 43821;
    /// <summary>Must be added, exactly like this, to the app's Redirect URIs on developer.spotify.com.</summary>
    public const string RedirectUri = "http://127.0.0.1:43821/callback";
    public const string Scopes = "user-read-playback-state user-modify-playback-state";
    private const string ClientIdKey = "spotify.client_id";
    private const string RefreshKey = "spotify.refresh_token";

    private readonly HttpClient _http = new(handler ?? new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) }) { Timeout = TimeSpan.FromSeconds(15) };
    private readonly SemaphoreSlim _tokenLock = new(1, 1);
    private readonly object _lock = new();
    private string? _accessToken;
    private DateTimeOffset _expires;
    private CancellationTokenSource? _login;

    /// <summary>Base address of the Web API (tests point it elsewhere).</summary>
    public string ApiBase { get; init; } = "https://api.spotify.com/v1";
    public string AccountsBase { get; init; } = "https://accounts.spotify.com";

    public string? ClientId => vault.Get(ClientIdKey);
    public bool IsConnected => !string.IsNullOrEmpty(vault.Get(RefreshKey)) && !string.IsNullOrEmpty(ClientId);
    /// <summary>idle, waiting (login page open), connected, or error.</summary>
    public string LoginState { get; private set; } = "idle";
    public string? LoginError { get; private set; }

    public void SetClientId(string? clientId)
    {
        var id = clientId?.Trim();
        if (!string.IsNullOrEmpty(id) && !System.Text.RegularExpressions.Regex.IsMatch(id, "^[A-Za-z0-9]{16,64}$"))
            throw new ArgumentException("Il Client ID di Spotify è fatto di lettere e numeri (32 caratteri): copialo dalla pagina dell'app su developer.spotify.com.");
        if (id != ClientId) Disconnect();
        vault.Set(ClientIdKey, string.IsNullOrEmpty(id) ? null : id);
    }

    public void Disconnect()
    {
        vault.Set(RefreshKey, null);
        lock (_lock) { _accessToken = null; _login?.Cancel(); _login = null; }
        LoginState = "idle"; LoginError = null;
    }

    public object Status() => new { clientId = ClientId, connected = IsConnected, login = LoginState, error = LoginError, redirectUri = RedirectUri };

    // ------------------------------------------------------------------ login (authorization code + PKCE)

    /// <summary>Opens the Spotify login in the PC's browser and waits (in the background, up to 5 minutes) for the redirect.</summary>
    public string StartLogin()
    {
        var clientId = ClientId ?? throw new InvalidOperationException("Inserisci prima il Client ID della tua app Spotify.");
        var verifier = Base64Url(RandomNumberGenerator.GetBytes(48));
        var challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        var state = Base64Url(RandomNumberGenerator.GetBytes(16));
        var url = $"{AccountsBase}/authorize?response_type=code&client_id={Uri.EscapeDataString(clientId)}&scope={Uri.EscapeDataString(Scopes)}" +
                  $"&redirect_uri={Uri.EscapeDataString(RedirectUri)}&state={state}&code_challenge_method=S256&code_challenge={challenge}";

        var listener = new TcpListener(IPAddress.Loopback, CallbackPort);
        try { listener.Start(); }
        catch (SocketException e) { throw new InvalidOperationException($"La porta {CallbackPort} del PC è occupata: chiudi il programma che la usa e riprova ({e.Message})."); }
        CancellationTokenSource cts;
        lock (_lock) { _login?.Cancel(); _login = cts = new CancellationTokenSource(TimeSpan.FromMinutes(5)); }
        LoginState = "waiting"; LoginError = null;
        _ = Task.Run(() => WaitForRedirectAsync(listener, clientId, verifier, state, cts.Token));
        shell.Open(url);
        return url;
    }

    private async Task WaitForRedirectAsync(TcpListener listener, string clientId, string verifier, string state, CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                using var client = await listener.AcceptTcpClientAsync(ct);
                await using var stream = client.GetStream();
                var line = await ReadRequestLineAsync(stream, ct);
                var target = line?.Split(' ') is { Length: >= 2 } parts ? parts[1] : "";
                if (!target.StartsWith("/callback", StringComparison.Ordinal)) { await RespondAsync(stream, 404, "Not found", ct); continue; }
                var query = System.Web.HttpUtility.ParseQueryString(new Uri("http://127.0.0.1" + target).Query);
                if (query["state"] != state) { await RespondAsync(stream, 400, Page("Richiesta non valida. Riprova dall'app."), ct); continue; }
                if (query["error"] is { } error)
                {
                    Fail(error == "access_denied" ? "accesso negato su Spotify" : error);
                    await RespondAsync(stream, 200, Page("Collegamento annullato. Puoi chiudere questa pagina."), ct);
                    return;
                }
                try
                {
                    await TokenAsync(new Dictionary<string, string>
                    {
                        ["grant_type"] = "authorization_code", ["code"] = query["code"] ?? "", ["redirect_uri"] = RedirectUri,
                        ["client_id"] = clientId, ["code_verifier"] = verifier,
                    }, ct);
                    LoginState = "connected";
                    await RespondAsync(stream, 200, Page("Spotify è collegato ad Aurora. Puoi chiudere questa pagina."), ct);
                }
                catch (Exception e) when (e is HttpRequestException or InvalidOperationException)
                {
                    Fail(e.Message);
                    await RespondAsync(stream, 200, Page("Collegamento non riuscito: " + WebUtility.HtmlEncode(e.Message)), ct);
                }
                return;
            }
        }
        catch (OperationCanceledException) { if (LoginState == "waiting") Fail("tempo scaduto, riprova"); }
        catch (Exception e) { Fail(e.Message); }
        finally { listener.Stop(); }
    }

    private void Fail(string message) { LoginState = "error"; LoginError = message; }

    private static async Task<string?> ReadRequestLineAsync(Stream stream, CancellationToken ct)
    {
        var buffer = new byte[8192];
        var total = 0;
        while (total < buffer.Length)
        {
            var n = await stream.ReadAsync(buffer.AsMemory(total), ct);
            if (n == 0) break;
            total += n;
            var text = Encoding.ASCII.GetString(buffer, 0, total);
            var end = text.IndexOf("\r\n", StringComparison.Ordinal);
            if (end >= 0) return text[..end];
        }
        return null;
    }

    private static async Task RespondAsync(Stream stream, int code, string body, CancellationToken ct)
    {
        var bytes = Encoding.UTF8.GetBytes(body);
        var head = $"HTTP/1.1 {code} {(code == 200 ? "OK" : "Error")}\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {bytes.Length}\r\nConnection: close\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(head), ct);
        await stream.WriteAsync(bytes, ct);
    }

    private static string Page(string message) =>
        $"<!doctype html><html lang=\"it\"><meta charset=\"utf-8\"><title>Aurora · Spotify</title><body style=\"background:#05060a;color:#e8e6ff;font-family:sans-serif;display:grid;place-items:center;height:100vh;margin:0\"><p style=\"font-size:20px\">{message}</p></body></html>";

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    // ------------------------------------------------------------------ tokens

    private async Task<string> TokenAsync(Dictionary<string, string> form, CancellationToken ct)
    {
        using var res = await _http.PostAsync(AccountsBase + "/api/token", new FormUrlEncodedContent(form), ct);
        var text = await res.Content.ReadAsStringAsync(ct);
        var json = System.Text.Json.Nodes.JsonNode.Parse(text.Length > 0 ? text : "{}") as System.Text.Json.Nodes.JsonObject ?? new();
        if (!res.IsSuccessStatusCode)
        {
            var error = json["error"]?.ToString();
            if (error == "invalid_grant") vault.Set(RefreshKey, null); // revoked or expired: a new login is needed
            throw new InvalidOperationException("Spotify ha rifiutato l'accesso: " + (json["error_description"]?.ToString() ?? error ?? res.StatusCode.ToString()));
        }
        var access = json["access_token"]?.ToString() ?? throw new InvalidOperationException("Spotify non ha restituito un token");
        var seconds = json["expires_in"] is { } e && int.TryParse(e.ToString(), out var s) ? s : 3600;
        if (json["refresh_token"]?.ToString() is { Length: > 0 } refresh) vault.Set(RefreshKey, refresh);
        lock (_lock) { _accessToken = access; _expires = DateTimeOffset.UtcNow.AddSeconds(seconds - 60); }
        return access;
    }

    private async Task<string> AccessTokenAsync(bool force, CancellationToken ct)
    {
        lock (_lock) if (!force && _accessToken is not null && DateTimeOffset.UtcNow < _expires) return _accessToken;
        await _tokenLock.WaitAsync(ct);
        try
        {
            lock (_lock) if (!force && _accessToken is not null && DateTimeOffset.UtcNow < _expires) return _accessToken;
            var refresh = vault.Get(RefreshKey);
            var clientId = ClientId;
            if (string.IsNullOrEmpty(refresh) || string.IsNullOrEmpty(clientId)) throw new SpotifyNotConnectedException();
            return await TokenAsync(new Dictionary<string, string> { ["grant_type"] = "refresh_token", ["refresh_token"] = refresh, ["client_id"] = clientId }, ct);
        }
        finally { _tokenLock.Release(); }
    }

    /// <summary>Calls the Web API with the user's token (refreshed once on 401). The caller disposes the response.</summary>
    public async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, string? jsonBody, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            var token = await AccessTokenAsync(force: attempt > 0, ct);
            var req = new HttpRequestMessage(method, ApiBase + path);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            if (jsonBody is not null) req.Content = new StringContent(jsonBody, Encoding.UTF8, "application/json");
            var res = await _http.SendAsync(req, ct);
            if (res.StatusCode == HttpStatusCode.Unauthorized && attempt == 0) { res.Dispose(); continue; }
            return res;
        }
    }
}

public sealed class SpotifyNotConnectedException() : InvalidOperationException("Spotify is not connected to Aurora");
