using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using PcControlCenter.Core.Jarvis;

namespace PcControlCenter.Core.Documents;

/// <summary>
/// Gemini looking at one picture, used only after the user's yes for that picture. It calls Gemini directly, without the
/// chain of backup services of the chat, so the picture goes exactly where the user was told.
/// </summary>
public sealed class GeminiVision(Func<LlmSettings> settings, HttpMessageHandler? handler = null)
{
    private readonly HttpClient _http = handler is null ? new HttpClient { Timeout = TimeSpan.FromSeconds(60) } : new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(60) };

    public bool IsConfigured => settings() is { IsGemini: true, ApiKey.Length: > 0 };

    public async Task<string> LookAsync(string system, string user, byte[] jpeg, CancellationToken ct)
    {
        var s = settings();
        if (!IsConfigured) throw new InvalidOperationException("Gemini non è configurato");
        var body = new JsonObject
        {
            ["model"] = s.Model,
            ["messages"] = new JsonArray(
                new JsonObject { ["role"] = "system", ["content"] = system },
                new JsonObject { ["role"] = "user", ["content"] = new JsonArray(
                    new JsonObject { ["type"] = "text", ["text"] = user },
                    new JsonObject { ["type"] = "image_url", ["image_url"] = new JsonObject { ["url"] = "data:image/jpeg;base64," + Convert.ToBase64String(jpeg) } }) }),
        };
        using var req = new HttpRequestMessage(HttpMethod.Post, s.BaseUrl.TrimEnd('/') + "/chat/completions")
        {
            Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", s.ApiKey);
        using var resp = await _http.SendAsync(req, ct);
        var text = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
            throw new InvalidOperationException((int)resp.StatusCode == 429 ? "Gemini ha finito le richieste gratuite per ora" : $"Gemini: errore {(int)resp.StatusCode}");
        return JsonNode.Parse(text)?["choices"]?[0]?["message"]?["content"]?.ToString() ?? "";
    }
}
