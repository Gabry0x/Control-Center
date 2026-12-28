using System.Net.Http.Headers;
using System.Text.Json.Nodes;
using PcControlCenter.Core.Actions;
using PcControlCenter.Core.Versioning;

namespace PcControlCenter.Agent.Services;

/// <summary>
/// "Aggiorna il server": the agent runs in a container and cannot update itself, so it only leaves a request file in its
/// data folder. <c>server/update.sh</c>, run every minute on the server, picks it up and installs the latest release.
/// Nothing from the request is read there: it can only ever move to the published release.
/// </summary>
public sealed class ServerUpdate(string dataDirectory, string currentVersion, Func<CancellationToken, Task<string?>> latestTag,
    TimeProvider? time = null)
{
    /// <summary>Waiting for the server to take it; the name is also written in update.sh.</summary>
    public const string RequestFile = "update.request";
    /// <summary>The version the user asked to leave, to tell them when the new one is running.</summary>
    private const string AskedFile = "update.asked";
    private static readonly TimeSpan NotTaken = TimeSpan.FromMinutes(3);

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private string Request => Path.Combine(dataDirectory, RequestFile);
    private string Asked => Path.Combine(dataDirectory, AskedFile);

    public async Task<ActionResult> StartAsync(CancellationToken ct)
    {
        string? tag;
        try { tag = await latestTag(ct); }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException && !ct.IsCancellationRequested)
        {
            return ActionResult.Fail("Non riesco a controllare le release su GitHub, riprova tra poco");
        }
        if (!SemanticVersion.TryParse(tag ?? "", out var latest)) return ActionResult.Fail("Non ho trovato nessuna release");
        if (!(latest! > SemanticVersion.Parse(currentVersion)))
            return ActionResult.Ok($"Il server è già aggiornato (versione {currentVersion})");

        if (File.Exists(Request) && _time.GetUtcNow() - File.GetLastWriteTimeUtc(Request) > NotTaken)
            return ActionResult.Fail("La richiesta è ferma: sul server esegui una volta «sudo ./update.sh» nella cartella " +
                                     "Control-Center/server, poi da lì in avanti basta chiederlo a me");
        File.WriteAllText(Asked, currentVersion);
        if (!File.Exists(Request)) File.WriteAllText(Request, latest!.ToString());
        return ActionResult.Ok($"Aggiorno il server dalla {currentVersion} alla {latest}: parte entro un minuto e ci mette qualche minuto, " +
                               "durante il riavvio non rispondo. Quando ho finito ti mando una notifica.");
    }

    /// <summary>At start: the message for the user when the update they asked for is now running, else null.</summary>
    public string? Finished()
    {
        if (!File.Exists(Asked) || File.ReadAllText(Asked).Trim() == currentVersion) return null;
        File.Delete(Asked);
        return $"Server aggiornato alla versione {currentVersion}";
    }

    public static async Task<string?> LatestTagAsync(string repository, CancellationToken ct)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("PcControlCenter-Agent", UpdateService.CurrentVersionText));
        var json = await http.GetStringAsync($"https://api.github.com/repos/{repository}/releases/latest", ct);
        return JsonNode.Parse(json)?["tag_name"]?.GetValue<string>();
    }
}
