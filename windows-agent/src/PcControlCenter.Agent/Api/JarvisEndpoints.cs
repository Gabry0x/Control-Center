using System.Text.Json.Nodes;
using PcControlCenter.Agent.Services;
using PcControlCenter.Core.Jarvis;

namespace PcControlCenter.Agent.Api;

public sealed record JarvisAskRequest(string Text);
public sealed record JarvisConfirmRequest(bool Approve);
public sealed record JarvisSettingsRequest(bool? Enabled, string? BaseUrl, string? Model, List<string>? FallbackModels, int? TimeoutSeconds, string? ApiKey, bool ClearApiKey = false);

/// <summary>
/// /api/v1/jarvis — the phone talks to JARVIS (text), reads its state and history, approves risky actions and edits
/// its settings. Same device authentication as the rest of the API (the endpoints are mapped on the secured group).
/// </summary>
public static class JarvisEndpoints
{
    public static void Map(RouteGroupBuilder secured)
    {
        var j = secured.MapGroup("/jarvis");

        j.MapGet("/state", (JarvisAssistant jarvis, JarvisConfirmations confirm, JarvisSettingsStore settings, JarvisMemory memory) => Results.Ok(new JsonObject
        {
            ["state"] = jarvis.State.ToString().ToLowerInvariant(),
            ["enabled"] = settings.Options.Enabled,
            ["lines"] = new JsonArray(jarvis.Lines.Select(l => (JsonNode)new JsonObject { ["role"] = l.Role, ["text"] = l.Text, ["at"] = l.At.ToString("O") }).ToArray()),
            ["pendingConfirmations"] = new JsonArray(confirm.Pending.Select(p => (JsonNode)p.DeepClone()).ToArray()),
            ["memory"] = new JsonObject(memory.All().Select(kv => KeyValuePair.Create(kv.Key, (JsonNode?)kv.Value))),
        }));

        j.MapPost("/ask", async (JarvisAskRequest req, JarvisAssistant jarvis, JarvisSettingsStore settings, CancellationToken ct) =>
        {
            if (!settings.Options.Enabled) return Results.Json(new { error = "JARVIS is disabled on this PC" }, statusCode: 409);
            if (string.IsNullOrWhiteSpace(req.Text) || req.Text.Length > 2000) return Results.BadRequest(new { error = "text is required (max 2000 characters)" });
            var answer = await jarvis.AskAsync(req.Text, ct);
            return Results.Ok(new { answer, state = jarvis.State.ToString().ToLowerInvariant() });
        });

        j.MapPost("/stop", (JarvisAssistant jarvis) => { jarvis.Stop(); return Results.Ok(new { stopped = true }); });

        j.MapPost("/clear", (JarvisAssistant jarvis) => { jarvis.ClearConversation(); return Results.Ok(new { cleared = true }); });

        j.MapDelete("/memory", (JarvisMemory memory) => { memory.Clear(); return Results.Ok(new { cleared = true }); });

        j.MapPost("/confirm/{id}", (string id, JarvisConfirmRequest req, JarvisConfirmations confirm) =>
            confirm.Answer(id, req.Approve) ? Results.Ok(new { id, approved = req.Approve }) : Results.NotFound(new { error = "This request has expired or was already answered" }));

        j.MapGet("/settings", (JarvisSettingsStore settings) => Results.Ok(settings.ToJson()));

        j.MapPut("/settings", (JarvisSettingsRequest req, JarvisSettingsStore settings) =>
        {
            var o = settings.Options;
            var next = new JarvisOptions
            {
                Enabled = req.Enabled ?? o.Enabled,
                BaseUrl = req.BaseUrl?.Trim() is { Length: > 0 } u ? u : o.BaseUrl,
                Model = req.Model?.Trim() is { Length: > 0 } m ? m : o.Model,
                FallbackModels = req.FallbackModels?.Select(x => x.Trim()).Where(x => x.Length > 0).Take(5).ToList() ?? o.FallbackModels,
                TimeoutSeconds = req.TimeoutSeconds is { } t ? Math.Clamp(t, 10, 300) : o.TimeoutSeconds,
            };
            if (!Uri.TryCreate(next.BaseUrl, UriKind.Absolute, out var url) || url.Scheme is not ("http" or "https"))
                return Results.BadRequest(new { error = "baseUrl must be an http(s) URL, e.g. http://localhost:3001/v1" });
            settings.Save(next, req.ApiKey, req.ClearApiKey);
            return Results.Ok(settings.ToJson());
        });

        // Checks that the endpoint answers and lists its models (FreeLLMAPI: auto, auto:fast, auto:smart, …).
        j.MapPost("/test", async (JarvisSettingsStore settings, CancellationToken ct) =>
        {
            var s = settings.Llm();
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
            using var req = new HttpRequestMessage(HttpMethod.Get, s.BaseUrl.TrimEnd('/') + "/models");
            if (s.ApiKey is not null) req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", s.ApiKey);
            try
            {
                using var res = await http.SendAsync(req, ct);
                var body = await res.Content.ReadAsStringAsync(ct);
                if (!res.IsSuccessStatusCode) return Results.Ok(new { ok = false, error = $"HTTP {(int)res.StatusCode}: {(body.Length > 200 ? body[..200] : body)}" });
                var ids = (JsonNode.Parse(body)?["data"] as JsonArray)?.Select(m => m?["id"]?.ToString()).Where(x => x is not null).Take(50).ToList() ?? new();
                return Results.Ok(new { ok = true, models = ids });
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
            {
                return Results.Ok(new { ok = false, error = $"{s.BaseUrl} unreachable: {e.Message}. Is FreeLLMAPI running?" });
            }
        });
    }
}
