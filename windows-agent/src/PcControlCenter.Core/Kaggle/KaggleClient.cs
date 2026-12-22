using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace PcControlCenter.Core.Kaggle;

public sealed record KagglePushed(string User, string Slug);
public sealed record KaggleState(string Status, string? Failure);

/// <summary>
/// The official Kaggle API (the same calls as the kaggle command line), with the user's own key read from the standard
/// place, <c>%USERPROFILE%\.kaggle</c>: <c>kaggle.json</c> (username and key) or <c>access_token</c>. The key is never
/// copied elsewhere, logged or sent anywhere but to api.kaggle.com.
/// </summary>
public sealed class KaggleClient(string? keyFolder = null, HttpMessageHandler? handler = null)
{
    public const string Api = "https://api.kaggle.com/v1/";
    private const string Kernels = "kernels.KernelsApiService/";
    private readonly HttpClient _http = handler is null ? new HttpClient { Timeout = TimeSpan.FromSeconds(60) } : new HttpClient(handler, false);
    private readonly string _folder = keyFolder ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".kaggle");

    public const string NoKey = "Manca la chiave di Kaggle: nelle impostazioni del tuo account Kaggle crea la chiave \"Legacy\" e metti kaggle.json nella cartella .kaggle del tuo utente";

    public bool HasKey => File.Exists(Path.Combine(_folder, "kaggle.json")) || File.Exists(Path.Combine(_folder, "access_token"));

    private async Task<(AuthenticationHeaderValue Auth, string User)> SignInAsync(CancellationToken ct)
    {
        try
        {
            var json = Path.Combine(_folder, "kaggle.json");
            if (File.Exists(json))
            {
                var o = JsonNode.Parse(await File.ReadAllTextAsync(json, ct)) as JsonObject;
                if (o?["username"]?.ToString() is { Length: > 0 } user && o["key"]?.ToString() is { Length: > 0 } key)
                    return (new("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(user + ":" + key))), user);
            }
            var tokenFile = Path.Combine(_folder, "access_token");
            if (File.Exists(tokenFile) && (await File.ReadAllTextAsync(tokenFile, ct)).Trim() is { Length: > 0 } token)
            {
                var auth = new AuthenticationHeaderValue("Bearer", token);
                var who = await SendAsync(auth, "security.OAuthService/IntrospectToken", new JsonObject { ["token"] = token }, ct);
                if (who["username"]?.ToString() is { Length: > 0 } name) return (auth, name);
                throw new InvalidOperationException("La chiave di Kaggle non è più valida: creane una nuova");
            }
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException("Non riesco a leggere la chiave di Kaggle nella cartella .kaggle");
        }
        throw new InvalidOperationException(NoKey);
    }

    private async Task<JsonObject> SendAsync(AuthenticationHeaderValue auth, string call, JsonObject body, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, Api + call) { Content = JsonContent.Create(body) };
        req.Headers.Authorization = auth;
        req.Headers.UserAgent.ParseAdd("PcControlCenter");
        using var res = await _http.SendAsync(req, ct);
        var text = await res.Content.ReadAsStringAsync(ct);
        JsonObject? o = null;
        try { o = JsonNode.Parse(text) as JsonObject; } catch (JsonException) { }
        var code = (int)res.StatusCode;
        if (code is 401 or 403) throw new InvalidOperationException("Kaggle ha rifiutato la chiave (o il telefono non è verificato)");
        if (code == 429) throw new HttpRequestException("Kaggle: troppe richieste, riprovo più tardi");
        if (!res.IsSuccessStatusCode) throw new HttpRequestException($"Kaggle ha risposto {code}");
        return o ?? new JsonObject();
    }

    /// <summary>Creates a private script and runs it on the GPU (with internet, to download the model).</summary>
    public async Task<KagglePushed> PushAsync(string slug, string code, TimeSpan limit, CancellationToken ct)
    {
        var (auth, user) = await SignInAsync(ct);
        var res = await SendAsync(auth, Kernels + "SaveKernel", new JsonObject
        {
            ["slug"] = user + "/" + slug, ["newTitle"] = slug.Replace('-', ' '), ["text"] = code,
            ["language"] = "python", ["kernelType"] = "script", ["isPrivate"] = true, ["enableGpu"] = true,
            ["enableInternet"] = true, ["machineShape"] = "NvidiaTeslaT4", ["sessionTimeoutSeconds"] = (int)limit.TotalSeconds,
        }, ct);
        if (res["error"]?.ToString() is { Length: > 0 } error) throw new InvalidOperationException("Kaggle non ha avviato il lavoro: " + error);
        return new KagglePushed(user, slug);
    }

    private static JsonObject Who(string user, string slug) => new() { ["userName"] = user, ["kernelSlug"] = slug };

    public async Task<KaggleState> StatusAsync(string slug, CancellationToken ct)
    {
        var (auth, user) = await SignInAsync(ct);
        var res = await SendAsync(auth, Kernels + "GetKernelSessionStatus", Who(user, slug), ct);
        return new KaggleState((res["status"]?.ToString() ?? "").ToUpperInvariant(), res["failureMessage"]?.ToString());
    }

    /// <summary>The text of one output file of the last run, or null.</summary>
    public async Task<string?> OutputAsync(string slug, string fileName, CancellationToken ct)
    {
        var (auth, user) = await SignInAsync(ct);
        var res = await SendAsync(auth, Kernels + "ListKernelSessionOutput", Who(user, slug), ct);
        var url = (res["files"] as JsonArray)?.OfType<JsonObject>()
            .FirstOrDefault(f => f["fileName"]?.ToString() == fileName)?["url"]?.ToString();
        if (url is null || !url.StartsWith("https://", StringComparison.Ordinal)) return null;
        // A signed link: the key is not sent with it.
        return await _http.GetStringAsync(url, ct);
    }

    /// <summary>Removes the script, so the text it carried does not stay on Kaggle.</summary>
    public async Task DeleteAsync(string slug, CancellationToken ct)
    {
        var (auth, user) = await SignInAsync(ct);
        await SendAsync(auth, Kernels + "DeleteKernel", Who(user, slug), ct);
    }
}
