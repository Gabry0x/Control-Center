using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace PcControlCenter.Core.Jarvis;

/// <summary>
/// Inference endpoint settings. Defaults target FreeLLMAPI (OpenAI-compatible router on localhost:3001):
/// model "auto" lets the router pick and fail over between free providers; [FallbackModels] are tried when the
/// primary model is unavailable or rate-limited. The API key is never stored here in clear (see JarvisSettingsStore).
/// </summary>
public sealed record LlmSettings(string BaseUrl, string? ApiKey, string Model, IReadOnlyList<string> FallbackModels, TimeSpan Timeout)
{
    public static LlmSettings Default => new("http://localhost:3001/v1", null, "auto", new[] { "auto:fast" }, TimeSpan.FromSeconds(60));
}

public sealed record LlmToolCall(string Id, string Name, string Arguments);

/// <summary>One assistant turn. [Message] is the raw assistant message, replayed as-is in the history.</summary>
public sealed record LlmReply(string? Content, IReadOnlyList<LlmToolCall> ToolCalls, JsonObject Message, string Model, string? RoutedVia);

public class LlmException(string message, bool retryable = false) : Exception(message)
{
    public bool Retryable { get; } = retryable;
}

/// <summary>Chat completion with tools. Implementations must be safe to swap (another router, a local model…).</summary>
public interface ILlmClient
{
    Task<LlmReply> CompleteAsync(IReadOnlyList<JsonObject> messages, JsonArray tools, CancellationToken ct);
}

/// <summary>
/// OpenAI Chat Completions client (works with FreeLLMAPI, LM Studio, Ollama's /v1, OpenAI…). Handles rate limits
/// (429, honouring Retry-After up to 5 s), server errors and unknown models by moving to the next model in the chain.
/// </summary>
public sealed class OpenAiCompatibleClient(Func<LlmSettings> settings, HttpMessageHandler? handler = null) : ILlmClient
{
    private readonly HttpClient _http = new(handler ?? new HttpClientHandler()) { Timeout = Timeout.InfiniteTimeSpan };

    public async Task<LlmReply> CompleteAsync(IReadOnlyList<JsonObject> messages, JsonArray tools, CancellationToken ct)
    {
        var s = settings();
        var models = new[] { s.Model }.Concat(s.FallbackModels).Where(m => !string.IsNullOrWhiteSpace(m)).Distinct().ToList();
        LlmException? last = null;
        foreach (var model in models)
        {
            for (var attempt = 0; attempt < 2; attempt++)
            {
                try { return await SendAsync(s, model, messages, tools, ct); }
                catch (LlmException e) when (e.Retryable)
                {
                    last = e;
                    if (attempt == 0) await Task.Delay(e is RateLimited r ? r.RetryAfter : TimeSpan.FromMilliseconds(600), ct);
                }
                catch (ModelUnavailable e) { last = e; break; } // next model
            }
        }
        throw last ?? new LlmException("No model configured");
    }

    private sealed class RateLimited(string message, TimeSpan retryAfter) : LlmException(message, retryable: true) { public TimeSpan RetryAfter { get; } = retryAfter; }
    private sealed class ModelUnavailable(string message) : LlmException(message);

    private async Task<LlmReply> SendAsync(LlmSettings s, string model, IReadOnlyList<JsonObject> messages, JsonArray tools, CancellationToken ct)
    {
        var body = new JsonObject
        {
            ["model"] = model,
            ["messages"] = new JsonArray(messages.Select(m => (JsonNode)m.DeepClone()).ToArray()),
            ["temperature"] = 0.3,
            ["stream"] = false,
        };
        if (tools.Count > 0) { body["tools"] = tools.DeepClone(); body["tool_choice"] = "auto"; }

        using var req = new HttpRequestMessage(HttpMethod.Post, s.BaseUrl.TrimEnd('/') + "/chat/completions")
        {
            Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        if (!string.IsNullOrEmpty(s.ApiKey)) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", s.ApiKey);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(s.Timeout);
        HttpResponseMessage res;
        try { res = await _http.SendAsync(req, timeout.Token); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new LlmException($"The AI did not answer within {s.Timeout.TotalSeconds:0} s", retryable: true); }
        catch (HttpRequestException e) { throw new LlmException($"AI endpoint unreachable at {s.BaseUrl} ({e.Message}). Is FreeLLMAPI running?"); }

        using (res)
        {
            var text = await res.Content.ReadAsStringAsync(ct);
            if (!res.IsSuccessStatusCode)
            {
                var detail = ErrorMessage(text) ?? res.ReasonPhrase ?? "";
                switch (res.StatusCode)
                {
                    case HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden:
                        throw new LlmException($"The AI endpoint refused the API key ({(int)res.StatusCode}): check the FreeLLMAPI key in Jarvis settings");
                    case HttpStatusCode.TooManyRequests:
                        var wait = res.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(1);
                        throw new RateLimited($"Rate limited by {model}: {detail}", wait > TimeSpan.FromSeconds(5) ? TimeSpan.FromSeconds(5) : wait);
                    case HttpStatusCode.NotFound or HttpStatusCode.BadRequest when detail.Contains("model", StringComparison.OrdinalIgnoreCase):
                        throw new ModelUnavailable($"Model '{model}' is not available: {detail}");
                    case >= HttpStatusCode.InternalServerError:
                        throw new LlmException($"AI server error ({(int)res.StatusCode}) with {model}: {detail}", retryable: true);
                    default:
                        throw new LlmException($"AI request failed ({(int)res.StatusCode}): {detail}");
                }
            }
            return Parse(text, model, res.Headers.TryGetValues("X-Routed-Via", out var via) ? via.FirstOrDefault() : null);
        }
    }

    public static LlmReply Parse(string json, string model, string? routedVia)
    {
        JsonObject root;
        try { root = JsonNode.Parse(json)!.AsObject(); }
        catch (JsonException) { throw new LlmException("The AI returned an invalid response", retryable: true); }
        var message = root["choices"]?[0]?["message"] as JsonObject ?? throw new LlmException("The AI returned no message", retryable: true);
        var calls = new List<LlmToolCall>();
        if (message["tool_calls"] is JsonArray arr)
            foreach (var c in arr.OfType<JsonObject>())
            {
                var fn = c["function"] as JsonObject;
                var name = fn?["name"]?.GetValue<string>();
                if (string.IsNullOrEmpty(name)) continue;
                var args = fn!["arguments"] switch { JsonValue v when v.TryGetValue<string>(out var s) => s, JsonObject o => o.ToJsonString(), _ => "{}" };
                calls.Add(new LlmToolCall(c["id"]?.GetValue<string>() ?? "call_" + Guid.NewGuid().ToString("N")[..8], name, args));
            }
        var content = message["content"] is JsonValue cv && cv.TryGetValue<string>(out var text) ? text : null;
        var clean = new JsonObject { ["role"] = "assistant", ["content"] = content };
        if (calls.Count > 0)
            clean["tool_calls"] = new JsonArray(calls.Select(c => (JsonNode)new JsonObject
            {
                ["id"] = c.Id, ["type"] = "function", ["function"] = new JsonObject { ["name"] = c.Name, ["arguments"] = c.Arguments },
            }).ToArray());
        return new LlmReply(content, calls, clean, root["model"]?.GetValue<string>() ?? model, routedVia);
    }

    private static string? ErrorMessage(string body)
    {
        try
        {
            var o = JsonNode.Parse(body);
            return o?["error"]?["message"]?.GetValue<string>() ?? (o?["error"] is JsonValue v ? v.ToString() : null) ?? o?["message"]?.GetValue<string>();
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { return body.Length > 200 ? body[..200] : body; }
    }
}
