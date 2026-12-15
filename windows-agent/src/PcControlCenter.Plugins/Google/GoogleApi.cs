using System.Net;
using System.Text;
using System.Text.Json.Nodes;

namespace PcControlCenter.Plugins.Google;

/// <summary>
/// Google API Manager: every Gmail and Calendar call goes through here. Adds the user's token (refreshed when it
/// expires), retries rate limits and temporary errors with backoff (honouring Retry-After), and turns Google's errors
/// into short Italian messages Aurora can say. Nothing about the token reaches the caller.
/// </summary>
public sealed class GoogleApi(GoogleAccount account)
{
    public const int MaxRetries = 3;
    /// <summary>Wait before retry N (1, 2, 4 s); tests set it to zero.</summary>
    public static Func<int, TimeSpan> Backoff { get; set; } = n => TimeSpan.FromSeconds(Math.Pow(2, n));

    public GoogleAccount Account => account;

    public Task<JsonNode> GetAsync(string url, CancellationToken ct) => SendJsonAsync(HttpMethod.Get, url, null, ct);

    public Task<JsonNode> PostAsync(string url, JsonNode? body, CancellationToken ct) => SendJsonAsync(HttpMethod.Post, url, body, ct);

    /// <summary>Calls the API and returns the JSON answer ({} for an empty 204).</summary>
    public async Task<JsonNode> SendJsonAsync(HttpMethod method, string url, JsonNode? body, CancellationToken ct, string? requiredScope = null)
    {
        if (!account.IsConnected) throw new GoogleNotConnectedException();
        requiredScope ??= RequiredScope(method, url);
        if (requiredScope is not null && account.GrantedScopes.Count > 0 && !account.Has(requiredScope)) throw GoogleApiException.MissingScope(requiredScope);
        for (var attempt = 0; ; attempt++)
        {
            using var res = await account.SendAsync(method, url, body is null ? null : new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"), ct);
            var text = await res.Content.ReadAsStringAsync(ct);
            if (res.IsSuccessStatusCode)
            {
                if (string.IsNullOrWhiteSpace(text)) return new JsonObject();
                try { return JsonNode.Parse(text) ?? new JsonObject(); }
                catch (System.Text.Json.JsonException) { throw new GoogleApiException((int)res.StatusCode, "", "Google ha risposto in un formato inatteso"); }
            }
            var error = GoogleApiException.From((int)res.StatusCode, text);
            if (error.Retryable && attempt < MaxRetries)
            {
                var wait = res.Headers.RetryAfter?.Delta ?? Backoff(attempt);
                if (wait > TimeSpan.FromSeconds(10)) throw error; // longer than a tool may wait: say it instead
                if (wait > TimeSpan.Zero) await Task.Delay(wait, ct);
                continue;
            }
            throw error;
        }
    }

    /// <summary>
    /// Permission Manager, scope side: the Google scope an API call needs, checked against what the user granted before the
    /// call is made, so a missing permission is explained instead of failing at Google.
    /// </summary>
    public static string? RequiredScope(HttpMethod method, string url)
    {
        var read = method == HttpMethod.Get;
        if (url.Contains("/gmail/v1/", StringComparison.Ordinal)) return read ? GoogleAccount.GmailRead : GoogleAccount.GmailModify;
        if (url.Contains("/calendar/v3/", StringComparison.Ordinal)) return read ? GoogleAccount.CalendarRead : GoogleAccount.CalendarWrite;
        return null;
    }

    /// <summary>Query string from the non-empty values.</summary>
    public static string Query(params (string Key, string? Value)[] values) =>
        string.Join("&", values.Where(v => !string.IsNullOrEmpty(v.Value)).Select(v => $"{v.Key}={Uri.EscapeDataString(v.Value!)}"));
}

/// <summary>A Google API error with a message Aurora can say as it is.</summary>
public sealed class GoogleApiException(int status, string reason, string message) : Exception(message)
{
    public int Status { get; } = status;
    public string Reason { get; } = reason;
    /// <summary>Rate limits and temporary server errors.</summary>
    public bool Retryable => Status is 429 or 500 or 502 or 503 or 504 || Status == 403 && Reason is "rateLimitExceeded" or "userRateLimitExceeded";

    public static GoogleApiException MissingScope(string scope) => new(403, "insufficientPermissions",
        "Aurora non ha il permesso Google per questa operazione (" + Describe(scope) + "): ricollega l'account nelle Impostazioni dell'app e concedi l'accesso.");

    private static string Describe(string scope) => scope switch
    {
        _ when scope.Contains("gmail.readonly") => "leggere la posta",
        _ when scope.Contains("gmail") => "modificare e inviare la posta",
        _ when scope.Contains("readonly") => "leggere il calendario",
        _ => "modificare il calendario",
    };

    public static GoogleApiException From(int status, string body)
    {
        string? reason = null, text = null;
        try
        {
            var error = JsonNode.Parse(body)?["error"];
            reason = error?["errors"]?[0]?["reason"]?.ToString() ?? error?["status"]?.ToString();
            text = error?["message"]?.ToString();
        }
        catch (System.Text.Json.JsonException) { }
        reason ??= "";
        var say = status switch
        {
            404 or 410 => "Google non trova l'elemento richiesto (forse è stato eliminato o l'id non è giusto)",
            429 => "Google sta limitando le richieste (troppe in poco tempo): riprova tra un minuto",
            403 when reason is "rateLimitExceeded" or "userRateLimitExceeded" or "quotaExceeded" or "dailyLimitExceeded" => "Google sta limitando le richieste: riprova tra poco",
            403 when reason is "insufficientPermissions" or "ACCESS_TOKEN_SCOPE_INSUFFICIENT" || (text ?? "").Contains("authentication scopes", StringComparison.OrdinalIgnoreCase)
                => "Aurora non ha il permesso Google per questa operazione: ricollega l'account nelle Impostazioni dell'app e concedi l'accesso",
            403 when (text ?? "").Contains("has not been used in project", StringComparison.OrdinalIgnoreCase) || reason == "accessNotConfigured"
                => "l'API Google necessaria non è attivata nel tuo progetto Cloud (attiva Gmail API e Google Calendar API dalla Console)",
            403 => "Google ha negato l'accesso" + (text is null ? "" : ": " + text),
            400 => "Google ha rifiutato la richiesta" + (text is null ? "" : ": " + text),
            >= 500 => "i server di Google non rispondono in questo momento: riprova tra poco",
            _ => $"errore di Google {status}" + (text is null ? "" : ": " + text),
        };
        return new GoogleApiException(status, reason, say);
    }
}
