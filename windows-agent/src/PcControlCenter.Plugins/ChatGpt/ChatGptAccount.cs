using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using PcControlCenter.Core.Jarvis;
using PcControlCenter.Core.Platform;
using PcControlCenter.Plugins.SmartHome;

namespace PcControlCenter.Plugins.ChatGpt;

/// <summary>
/// The user's ChatGPT account for Aurora (any plan: Free, Go, Plus…), signed in with the same "Sign in with ChatGPT"
/// login as OpenAI's Codex CLI. The login opens in the PC's browser (the password is typed only on OpenAI's page) and
/// comes back to a one-shot listener on localhost:1455, the address that login expects. Refresh token, account id,
/// e-mail and plan live in the protected vault; the access token (1 hour) only in memory. The phone never gets any of them.
/// Note: using a ChatGPT plan from an app that is not Codex is not an official OpenAI integration and could be blocked
/// by OpenAI; the user chose it knowingly (see documentation/CHATGPT.md).
/// </summary>
public sealed class ChatGptAccount(ISecretVault vault, IShellOpener shell, HttpMessageHandler? handler = null) : IChatGptCredentials
{
    public const string ClientId = "app_EMoamEEZ73f0CkXaXp7hrann";
    public const int CallbackPort = 1455;
    public const string RedirectUri = "http://localhost:1455/auth/callback";
    public string Issuer { get; init; } = "https://auth.openai.com";

    private const string RefreshKey = "chatgpt.refresh_token";
    private const string AccountKey = "chatgpt.account_id";
    private const string EmailKey = "chatgpt.email";
    private const string PlanKey = "chatgpt.plan";

    private readonly HttpClient _http = new(handler ?? new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) }) { Timeout = TimeSpan.FromSeconds(30) };
    private readonly SemaphoreSlim _tokenLock = new(1, 1);
    private readonly object _lock = new();
    private string? _accessToken;
    private DateTimeOffset _expires;
    private CancellationTokenSource? _login;

    /// <summary>Raised after a successful login (the client then forgets the old pause and model list).</summary>
    public event Action? SignedInChanged;

    public bool SignedIn => !string.IsNullOrEmpty(vault.Get(RefreshKey));
    public string? Email => vault.Get(EmailKey);
    /// <summary>The plan in the account's last token ("free", "go", "plus"…): it follows the subscription by itself.</summary>
    public string? Plan => vault.Get(PlanKey);
    public string LoginState { get; private set; } = "idle";
    public string? LoginError { get; private set; }

    public JsonObject Status() => new()
    {
        ["connected"] = SignedIn, ["email"] = Email, ["plan"] = Plan, ["planName"] = Plan is { } p ? ChatGptClient.PlanName(p) : null,
        ["login"] = LoginState, ["error"] = LoginError,
    };

    // ------------------------------------------------------------------ login (authorization code + PKCE, loopback)

    /// <summary>Opens OpenAI's login page in the PC's browser and waits (in the background, up to 10 minutes) for the redirect.</summary>
    public string StartLogin()
    {
        var (verifier, challenge) = OAuthLoopback.Pkce();
        var state = OAuthLoopback.State();
        var url = $"{Issuer}/oauth/authorize?response_type=code&client_id={ClientId}&redirect_uri={Uri.EscapeDataString(RedirectUri)}" +
                  $"&scope={Uri.EscapeDataString("openid profile email offline_access")}&code_challenge={challenge}&code_challenge_method=S256" +
                  $"&id_token_add_organizations=true&codex_cli_simplified_flow=true&state={state}&originator={ChatGptClient.Originator}";

        // "localhost" may resolve to IPv4 or IPv6 in the browser: both loopback addresses are listened to.
        var listeners = new List<TcpListener>();
        foreach (var address in new[] { IPAddress.Loopback, IPAddress.IPv6Loopback })
        {
            var l = new TcpListener(address, CallbackPort);
            try { l.Start(); listeners.Add(l); }
            catch (SocketException) { /* no IPv6, or that address is taken */ }
        }
        if (listeners.Count == 0)
            throw new InvalidOperationException($"La porta {CallbackPort} del PC è occupata (forse da Codex aperto in un terminale): chiudilo e riprova.");
        CancellationTokenSource cts;
        lock (_lock) { _login?.Cancel(); _login = cts = new CancellationTokenSource(TimeSpan.FromMinutes(10)); }
        LoginState = "waiting"; LoginError = null;
        _ = Task.Run(() => WaitForRedirectAsync(listeners, verifier, state, cts));
        shell.Open(url);
        return url;
    }

    private async Task WaitForRedirectAsync(List<TcpListener> listeners, string verifier, string state, CancellationTokenSource cts)
    {
        var ct = cts.Token;
        try
        {
            var accepts = listeners.Select(l => l.AcceptTcpClientAsync(ct).AsTask()).ToList();
            while (!ct.IsCancellationRequested)
            {
                var done = await Task.WhenAny(accepts);
                var index = accepts.IndexOf(done);
                using var client = await done;
                accepts[index] = listeners[index].AcceptTcpClientAsync(ct).AsTask();
                await using var stream = client.GetStream();
                var line = await OAuthLoopback.ReadRequestLineAsync(stream, ct);
                var target = line?.Split(' ') is { Length: >= 2 } parts ? parts[1] : "";
                if (!target.StartsWith("/auth/callback", StringComparison.Ordinal)) { await OAuthLoopback.RespondAsync(stream, 404, "Not found", ct); continue; }
                var query = System.Web.HttpUtility.ParseQueryString(new Uri("http://localhost" + target).Query);
                if (query["state"] != state) { await OAuthLoopback.RespondAsync(stream, 400, Page("Richiesta non valida. Riprova dall'app."), ct); continue; }
                if (query["error"] is { } error)
                {
                    Fail(error == "access_denied" ? "accesso annullato su ChatGPT" : query["error_description"] ?? error);
                    await OAuthLoopback.RespondAsync(stream, 200, Page("Accesso annullato. Puoi chiudere questa pagina."), ct);
                    return;
                }
                try
                {
                    await TokenAsync(new Dictionary<string, string>
                    {
                        ["grant_type"] = "authorization_code", ["code"] = query["code"] ?? "", ["redirect_uri"] = RedirectUri,
                        ["client_id"] = ClientId, ["code_verifier"] = verifier,
                    }, ct);
                    LoginState = "connected";
                    var plan = Plan is { } p ? " (piano " + ChatGptClient.PlanName(p) + ")" : "";
                    await OAuthLoopback.RespondAsync(stream, 200, Page($"ChatGPT è collegato ad Aurora{WebUtility.HtmlEncode(plan)}. Puoi chiudere questa pagina."), ct);
                    try { SignedInChanged?.Invoke(); } catch (Exception) { }
                }
                catch (Exception e) when (e is HttpRequestException or InvalidOperationException or TaskCanceledException)
                {
                    Fail(e.Message);
                    await OAuthLoopback.RespondAsync(stream, 200, Page("Accesso non riuscito: " + WebUtility.HtmlEncode(e.Message)), ct);
                }
                return;
            }
        }
        catch (OperationCanceledException) { if (LoginState == "waiting") Fail("tempo scaduto, riprova dall'app"); }
        catch (Exception e) { Fail(e.Message); }
        finally
        {
            foreach (var l in listeners) l.Stop();
            lock (_lock) if (_login == cts) _login = null;
        }
    }

    /// <summary>Forgets the login (the refresh token stops being used; it can also be removed at chatgpt.com → Settings → Security).</summary>
    public void SignOut()
    {
        foreach (var key in new[] { RefreshKey, AccountKey, EmailKey, PlanKey }) vault.Set(key, null);
        lock (_lock) { _accessToken = null; _login?.Cancel(); _login = null; }
        LoginState = "idle"; LoginError = null;
        try { SignedInChanged?.Invoke(); } catch (Exception) { }
    }

    private void Fail(string message) { LoginState = "error"; LoginError = message; }

    private static string Page(string message) => OAuthLoopback.Page("ChatGPT", message);

    // ------------------------------------------------------------------ tokens

    private async Task<string> TokenAsync(Dictionary<string, string> form, CancellationToken ct)
    {
        using var res = await _http.PostAsync(Issuer + "/oauth/token", new FormUrlEncodedContent(form), ct);
        var text = await res.Content.ReadAsStringAsync(ct);
        JsonObject json;
        try { json = JsonNode.Parse(text.Length > 0 ? text : "{}") as JsonObject ?? new(); }
        catch (JsonException) { json = new(); }
        if (!res.IsSuccessStatusCode)
        {
            var error = json["error"] is JsonObject eo ? eo["code"]?.ToString() ?? eo["message"]?.ToString() : json["error"]?.ToString();
            var description = json["error_description"]?.ToString() ?? (json["error"] as JsonObject)?["message"]?.ToString();
            var code = error ?? "";
            var unusable = code.Contains("invalid_grant", StringComparison.OrdinalIgnoreCase) || code.Contains("refresh_token", StringComparison.OrdinalIgnoreCase)
                || code.Contains("expired", StringComparison.OrdinalIgnoreCase);
            if (form["grant_type"] == "refresh_token" && (int)res.StatusCode is 400 or 401 && unusable)
            {
                // Expired (30 days unused), revoked, or used by another program: a new login is needed.
                vault.Set(RefreshKey, null);
                lock (_lock) _accessToken = null;
                throw new ChatGptSignedOut("L'accesso a ChatGPT è scaduto o è stato revocato: accedi di nuovo dalle impostazioni di Aurora.");
            }
            throw new InvalidOperationException("OpenAI ha rifiutato l'accesso: " + (description ?? error ?? ((int)res.StatusCode).ToString()));
        }
        var access = json["access_token"]?.ToString() ?? throw new InvalidOperationException("OpenAI non ha restituito un token");
        var seconds = json["expires_in"] is { } e && int.TryParse(e.ToString(), out var s) ? s : 3600;
        if (json["refresh_token"]?.ToString() is { Length: > 0 } refresh) vault.Set(RefreshKey, refresh);
        if (json["id_token"]?.ToString() is { Length: > 0 } idToken) RememberIdentity(idToken);
        else if (Claims(access) is { } claims) RememberAuthClaims(claims);
        lock (_lock) { _accessToken = access; _expires = DateTimeOffset.UtcNow.AddSeconds(Math.Max(120, seconds) - 90); }
        return access;
    }

    /// <summary>E-mail, account id and plan from the ID token (refreshed with every token: a plan change shows up by itself).</summary>
    private void RememberIdentity(string idToken)
    {
        if (Claims(idToken) is not { } claims) return;
        if (claims["email"]?.ToString() is { Length: > 0 } email) vault.Set(EmailKey, email);
        RememberAuthClaims(claims);
    }

    private void RememberAuthClaims(JsonObject claims)
    {
        if (claims["https://api.openai.com/auth"] is not JsonObject auth) return;
        if (auth["chatgpt_account_id"]?.ToString() is { Length: > 0 } account) vault.Set(AccountKey, account);
        if (auth["chatgpt_plan_type"]?.ToString() is { Length: > 0 } plan) vault.Set(PlanKey, plan);
    }

    /// <summary>The payload of a JWT (no signature check: the token comes straight from OpenAI over HTTPS).</summary>
    public static JsonObject? Claims(string jwt)
    {
        var parts = jwt.Split('.');
        if (parts.Length < 2) return null;
        var payload = parts[1].Replace('-', '+').Replace('_', '/');
        payload = payload.PadRight(payload.Length + (4 - payload.Length % 4) % 4, '=');
        try { return JsonNode.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(payload))) as JsonObject; }
        catch (Exception e) when (e is FormatException or JsonException) { return null; }
    }

    public async Task<ChatGptCredential> GetAsync(bool forceRefresh, CancellationToken ct)
    {
        lock (_lock) if (!forceRefresh && _accessToken is not null && DateTimeOffset.UtcNow < _expires) return new(_accessToken, vault.Get(AccountKey));
        await _tokenLock.WaitAsync(ct);
        try
        {
            lock (_lock) if (!forceRefresh && _accessToken is not null && DateTimeOffset.UtcNow < _expires) return new(_accessToken, vault.Get(AccountKey));
            var refresh = vault.Get(RefreshKey);
            if (string.IsNullOrEmpty(refresh)) throw new ChatGptSignedOut("ChatGPT non è collegato: accedi dalle impostazioni di Aurora.");
            string access;
            try
            {
                access = await TokenAsync(new Dictionary<string, string>
                {
                    ["grant_type"] = "refresh_token", ["client_id"] = ClientId, ["refresh_token"] = refresh, ["scope"] = "openid profile email",
                }, ct);
            }
            catch (InvalidOperationException e) { throw new LlmException("ChatGPT token refresh failed: " + e.Message, retryable: true, userMessage: e.Message); }
            catch (HttpRequestException e) { throw new LlmException("auth.openai.com unreachable: " + e.Message, retryable: true); }
            catch (TaskCanceledException) when (!ct.IsCancellationRequested) { throw new LlmException("auth.openai.com did not answer in time", retryable: true); }
            return new(access, vault.Get(AccountKey));
        }
        finally { _tokenLock.Release(); }
    }
}
