using System.Net;
using System.Net.Sockets;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PcControlCenter.Plugins.SmartHome;

namespace PcControlCenter.Plugins.Google;

/// <summary>
/// Google Authentication: the user's Google account (Gmail and Calendar) through OAuth 2.0 for installed apps.
/// The user creates an OAuth client of type "Desktop app" in their own Google Cloud project and enters its Client ID
/// and secret in the app's settings (for a desktop client the secret is not confidential, but Google requires it at the
/// token exchange). The login is the authorization-code flow with PKCE: it opens in the PC's browser and Google sends
/// the browser back to a one-shot listener on <see cref="RedirectUri"/> (loopback only).
/// The refresh token, the secret and the access token live only in the agent (refresh token and secret in the protected
/// vault, access token in memory): the AI model never sees them, it only calls tools.
/// </summary>
public sealed class GoogleAccount(ISecretVault vault, IShellOpener shell, HttpMessageHandler? handler = null)
{
    public const int CallbackPort = 43822;
    /// <summary>Loopback redirect for "Desktop app" clients: nothing has to be registered in the Cloud Console.</summary>
    public const string RedirectUri = "http://127.0.0.1:43822/";

    public const string GmailRead = "https://www.googleapis.com/auth/gmail.readonly";
    public const string CalendarRead = "https://www.googleapis.com/auth/calendar.events.readonly";
    /// <summary>Read, label, archive, trash, drafts and send (not permanent deletion).</summary>
    public const string GmailModify = "https://www.googleapis.com/auth/gmail.modify";
    /// <summary>Create, change and delete events (not calendars or sharing).</summary>
    public const string CalendarWrite = "https://www.googleapis.com/auth/calendar.events";

    public const string ReadAccess = "read";
    public const string FullAccess = "full";

    /// <summary>Scopes asked for each access level chosen in the settings: the minimum for what Aurora may do.</summary>
    public static string[] ScopesFor(string access) => access == ReadAccess ? new[] { GmailRead, CalendarRead } : new[] { GmailModify, CalendarWrite };

    /// <summary>Scopes of the default (full) access.</summary>
    public static readonly string[] Scopes = ScopesFor(FullAccess);

    private const string ClientIdKey = "google.client_id";
    private const string SecretKey = "google.client_secret";
    private const string RefreshKey = "google.refresh_token";
    private const string ScopesKey = "google.scopes";
    private const string EmailKey = "google.email";
    private const string AccessKey = "google.access";

    /// <summary>What the user lets Aurora do: "read" (only read) or "full" (also write and send, with confirmation). Used at the next login.</summary>
    public string Access => vault.Get(AccessKey) == ReadAccess ? ReadAccess : FullAccess;

    private readonly HttpClient _http = new(handler ?? new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) }) { Timeout = TimeSpan.FromSeconds(20) };
    private readonly SemaphoreSlim _tokenLock = new(1, 1);
    private readonly object _lock = new();
    private string? _accessToken;
    private DateTimeOffset _expires;
    private CancellationTokenSource? _login;

    public string AuthBase { get; init; } = "https://accounts.google.com/o/oauth2/v2/auth";
    public string TokenUrl { get; init; } = "https://oauth2.googleapis.com/token";
    public string RevokeUrl { get; init; } = "https://oauth2.googleapis.com/revoke";
    /// <summary>Base of the Google APIs (tests point it elsewhere).</summary>
    public string ApiBase { get; init; } = "https://www.googleapis.com";
    /// <summary>Gmail's own host (gmail.googleapis.com serves the same API).</summary>
    public string GmailBase { get; init; } = "https://gmail.googleapis.com";

    internal HttpClient Http => _http;

    public string? ClientId => vault.Get(ClientIdKey);
    public bool HasSecret => !string.IsNullOrEmpty(vault.Get(SecretKey));
    public bool IsConnected => !string.IsNullOrEmpty(vault.Get(RefreshKey)) && !string.IsNullOrEmpty(ClientId);
    public string? Email => vault.Get(EmailKey);
    /// <summary>Scopes Google actually granted (the user can untick some on the consent screen).</summary>
    public IReadOnlyList<string> GrantedScopes => (vault.Get(ScopesKey) ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
    /// <summary>idle, waiting (login page open), connected, or error.</summary>
    public string LoginState { get; private set; } = "idle";
    public string? LoginError { get; private set; }

    /// <summary>Small non-secret state of the integration (e.g. Gmail's last history id), kept with the account.</summary>
    public string? GetState(string name) => vault.Get("google.state." + name);
    public void SetState(string name, string? value) => vault.Set("google.state." + name, value);

    /// <summary>True when the scope (or a broader one that includes it) was granted.</summary>
    public bool Has(string scope) => GrantedScopes.Any(s => s == scope || Includes(s, scope));

    private static bool Includes(string granted, string wanted) => (granted, wanted) switch
    {
        ("https://mail.google.com/", _) when wanted.Contains("/gmail.") => true,
        ("https://www.googleapis.com/auth/gmail.modify", GmailRead) => true,
        ("https://www.googleapis.com/auth/calendar", _) when wanted.Contains("/calendar") => true,
        ("https://www.googleapis.com/auth/calendar.events", CalendarRead) => true,
        ("https://www.googleapis.com/auth/calendar.readonly", CalendarRead) => true,
        _ => false,
    };

    public void SetClient(string? clientId, string? clientSecret, string? access = null)
    {
        if (access is ReadAccess or FullAccess) vault.Set(AccessKey, access);
        var id = clientId?.Trim();
        if (!string.IsNullOrEmpty(id) && !Regex.IsMatch(id, @"^[0-9]+-[A-Za-z0-9_]+\.apps\.googleusercontent\.com$"))
            throw new ArgumentException("Il Client ID di Google finisce con .apps.googleusercontent.com: copialo dalla pagina \"Client\" della Google Cloud Console.");
        var secret = clientSecret?.Trim();
        if (!string.IsNullOrEmpty(secret) && !Regex.IsMatch(secret, @"^[A-Za-z0-9_\-]{10,100}$"))
            throw new ArgumentException("Il client secret di Google non sembra valido (di solito inizia con GOCSPX-).");
        if (id != ClientId) Disconnect(revoke: false);
        vault.Set(ClientIdKey, string.IsNullOrEmpty(id) ? null : id);
        if (string.IsNullOrEmpty(id)) vault.Set(SecretKey, null);
        else if (!string.IsNullOrEmpty(secret)) vault.Set(SecretKey, secret);
    }

    /// <summary>Forgets the account. With <paramref name="revoke"/> the refresh token is also revoked at Google (best effort).</summary>
    public void Disconnect(bool revoke = true)
    {
        var refresh = vault.Get(RefreshKey);
        vault.Set(RefreshKey, null);
        vault.Set(ScopesKey, null);
        vault.Set(EmailKey, null);
        vault.Set("google.state.history_id", null);
        lock (_lock) { _accessToken = null; _login?.Cancel(); _login = null; }
        LoginState = "idle"; LoginError = null;
        if (revoke && !string.IsNullOrEmpty(refresh))
            _ = Task.Run(async () =>
            {
                try { using var _ = await _http.PostAsync(RevokeUrl, new FormUrlEncodedContent(new Dictionary<string, string> { ["token"] = refresh })); }
                catch (Exception) { /* offline: the token stays valid at Google until the user removes access from their account */ }
            });
    }

    public JsonObject Status() => new()
    {
        ["clientId"] = ClientId, ["hasSecret"] = HasSecret, ["connected"] = IsConnected, ["email"] = Email,
        ["login"] = LoginState, ["error"] = LoginError, ["redirectUri"] = RedirectUri,
        ["access"] = Access,
        ["gmail"] = Has(GmailModify) ? "write" : Has(GmailRead) ? "read" : "none",
        ["calendar"] = Has(CalendarWrite) ? "write" : Has(CalendarRead) ? "read" : "none",
        ["scopes"] = new JsonArray(GrantedScopes.Select(s => (JsonNode)s).ToArray()),
    };

    // ------------------------------------------------------------------ login (authorization code + PKCE, loopback)

    /// <summary>Opens Google's consent page in the PC's browser and waits (in the background, up to 5 minutes) for the redirect.</summary>
    public string StartLogin()
    {
        var clientId = ClientId ?? throw new InvalidOperationException("Inserisci prima il Client ID del tuo client OAuth di Google.");
        if (!HasSecret) throw new InvalidOperationException("Inserisci anche il client secret del client OAuth (tipo \"App desktop\").");
        var (verifier, challenge) = OAuthLoopback.Pkce();
        var state = OAuthLoopback.State();
        var url = $"{AuthBase}?response_type=code&client_id={Uri.EscapeDataString(clientId)}&redirect_uri={Uri.EscapeDataString(RedirectUri)}" +
                  $"&scope={Uri.EscapeDataString(string.Join(' ', ScopesFor(Access)))}&state={state}&code_challenge_method=S256&code_challenge={challenge}" +
                  "&access_type=offline&prompt=consent";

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
                var line = await OAuthLoopback.ReadRequestLineAsync(stream, ct);
                var target = line?.Split(' ') is { Length: >= 2 } parts ? parts[1] : "";
                if (!target.StartsWith("/?", StringComparison.Ordinal)) { await OAuthLoopback.RespondAsync(stream, 404, "Not found", ct); continue; }
                var query = System.Web.HttpUtility.ParseQueryString(new Uri("http://127.0.0.1" + target).Query);
                if (query["state"] != state) { await OAuthLoopback.RespondAsync(stream, 400, Page("Richiesta non valida. Riprova dall'app."), ct); continue; }
                if (query["error"] is { } error)
                {
                    Fail(error == "access_denied" ? "accesso negato su Google" : error);
                    await OAuthLoopback.RespondAsync(stream, 200, Page("Collegamento annullato. Puoi chiudere questa pagina."), ct);
                    return;
                }
                try
                {
                    await TokenAsync(new Dictionary<string, string>
                    {
                        ["grant_type"] = "authorization_code", ["code"] = query["code"] ?? "", ["redirect_uri"] = RedirectUri,
                        ["client_id"] = clientId, ["client_secret"] = vault.Get(SecretKey) ?? "", ["code_verifier"] = verifier,
                    }, ct);
                    await LoadEmailAsync(ct);
                    LoginState = "connected";
                    await OAuthLoopback.RespondAsync(stream, 200, Page("Google è collegato ad Aurora. Puoi chiudere questa pagina."), ct);
                }
                catch (Exception e) when (e is HttpRequestException or InvalidOperationException or GoogleApiException)
                {
                    Fail(e.Message);
                    await OAuthLoopback.RespondAsync(stream, 200, Page("Collegamento non riuscito: " + WebUtility.HtmlEncode(e.Message)), ct);
                }
                return;
            }
        }
        catch (OperationCanceledException) { if (LoginState == "waiting") Fail("tempo scaduto, riprova"); }
        catch (Exception e) { Fail(e.Message); }
        finally { listener.Stop(); }
    }

    /// <summary>The address of the account, shown in the settings (from Gmail's profile: no extra scope needed).</summary>
    private async Task LoadEmailAsync(CancellationToken ct)
    {
        if (!Has(GmailRead)) return;
        try
        {
            using var res = await SendAsync(HttpMethod.Get, GmailBase + "/gmail/v1/users/me/profile", null, ct);
            if (!res.IsSuccessStatusCode) return;
            var json = JsonNode.Parse(await res.Content.ReadAsStringAsync(ct));
            if (json?["emailAddress"]?.ToString() is { Length: > 0 } email) vault.Set(EmailKey, email);
        }
        catch (Exception e) when (e is HttpRequestException or System.Text.Json.JsonException or TaskCanceledException) { }
    }

    private void Fail(string message) { LoginState = "error"; LoginError = message; }

    private static string Page(string message) => OAuthLoopback.Page("Google", message);

    // ------------------------------------------------------------------ tokens

    private async Task<string> TokenAsync(Dictionary<string, string> form, CancellationToken ct)
    {
        using var res = await _http.PostAsync(TokenUrl, new FormUrlEncodedContent(form), ct);
        var text = await res.Content.ReadAsStringAsync(ct);
        JsonObject json;
        try { json = JsonNode.Parse(text.Length > 0 ? text : "{}") as JsonObject ?? new(); }
        catch (System.Text.Json.JsonException) { json = new(); }
        if (!res.IsSuccessStatusCode)
        {
            var error = json["error"]?.ToString();
            if (error == "invalid_grant" && form["grant_type"] == "refresh_token")
            {
                // Revoked, expired (7 days while the Cloud app is in "Testing"), or password changed: a new login is needed.
                vault.Set(RefreshKey, null);
                throw new GoogleNotConnectedException("Il collegamento con Google è scaduto o è stato revocato: ricollega l'account nelle Impostazioni dell'app.");
            }
            if (error == "invalid_client") throw new InvalidOperationException("Google non riconosce il client OAuth: controlla Client ID e client secret nelle Impostazioni.");
            throw new InvalidOperationException("Google ha rifiutato l'accesso: " + (json["error_description"]?.ToString() ?? error ?? res.StatusCode.ToString()));
        }
        var access = json["access_token"]?.ToString() ?? throw new InvalidOperationException("Google non ha restituito un token");
        var seconds = json["expires_in"] is { } e && int.TryParse(e.ToString(), out var s) ? s : 3600;
        if (json["refresh_token"]?.ToString() is { Length: > 0 } refresh) vault.Set(RefreshKey, refresh);
        if (json["scope"]?.ToString() is { Length: > 0 } scope) vault.Set(ScopesKey, scope);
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
            if (string.IsNullOrEmpty(refresh) || string.IsNullOrEmpty(clientId)) throw new GoogleNotConnectedException();
            return await TokenAsync(new Dictionary<string, string>
            {
                ["grant_type"] = "refresh_token", ["refresh_token"] = refresh, ["client_id"] = clientId, ["client_secret"] = vault.Get(SecretKey) ?? "",
            }, ct);
        }
        finally { _tokenLock.Release(); }
    }

    /// <summary>One authorised request (token refreshed once on 401). The caller disposes the response.</summary>
    public async Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, HttpContent? content, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            var token = await AccessTokenAsync(force: attempt > 0, ct);
            var req = new HttpRequestMessage(method, url) { Content = content };
            req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
            var res = await _http.SendAsync(req, ct);
            if (res.StatusCode == HttpStatusCode.Unauthorized && attempt == 0) { res.Dispose(); continue; }
            return res;
        }
    }
}

public sealed class GoogleNotConnectedException(string? message = null)
    : InvalidOperationException(message ?? "L'account Google non è collegato ad Aurora: collegalo nelle Impostazioni dell'app (sezione Account Google).");
