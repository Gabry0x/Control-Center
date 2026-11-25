using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace PcControlCenter.Core.Jarvis;

/// <summary>
/// One piece of a streamed answer. Content arrives as deltas; tool calls are delivered only once they are complete
/// (OpenAI-compatible servers send a call's name and its JSON arguments in many fragments, keyed by index).
/// </summary>
public sealed record LlmStreamChunk(string? ContentDelta, IReadOnlyList<LlmToolCall>? ToolCalls, string? FinishReason, string Model, string? RoutedVia);

/// <summary>Streaming version of ILlmClient for token-by-token response processing.</summary>
public interface ILlmStreamingClient
{
    IAsyncEnumerable<LlmStreamChunk> CompleteStreamAsync(IReadOnlyList<JsonObject> messages, JsonArray tools, CancellationToken ct);
}

/// <summary>
/// Inference endpoint settings. Defaults target FreeLLMAPI (OpenAI-compatible router on localhost:3001):
/// model "auto" lets the router pick and fail over between free providers; [FallbackModels] are tried when the
/// primary model is unavailable or rate-limited. The API key is never stored here in clear (see JarvisSettingsStore).
/// </summary>
public sealed record LlmSettings(string BaseUrl, string? ApiKey, string Model, IReadOnlyList<string> FallbackModels, TimeSpan Timeout)
{
    public static LlmSettings Default => new("http://localhost:3001/v1", null, "auto", new[] { "auto:fast" }, TimeSpan.FromSeconds(60));

    /// <summary>
    /// Qwen3-family models "think" before answering unless told not to: for a voice assistant that doubles or triples
    /// the latency and the reasoning must never be spoken. "/no_think" is the documented soft switch.
    /// </summary>
    public bool DisableThinking { get; init; } = true;

    /// <summary>Sampling temperature: low keeps tool arguments exact, the variety of the wording comes from the prompt.</summary>
    public double Temperature { get; init; } = 0.4;
}

public sealed record LlmToolCall(string Id, string Name, string Arguments);

/// <summary>One assistant turn. [Message] is the raw assistant message, replayed as-is in the history.</summary>
public sealed record LlmReply(string? Content, IReadOnlyList<LlmToolCall> ToolCalls, JsonObject Message, string Model, string? RoutedVia);

public class LlmException(string message, bool retryable = false, string? userMessage = null) : Exception(message)
{
    public bool Retryable { get; } = retryable;
    /// <summary>Short Italian explanation for the user (spoken), when the technical message is not suitable.</summary>
    public string? UserMessage { get; } = userMessage;
}

/// <summary>
/// 429. <see cref="Exhausted"/> = the router (FreeLLMAPI "All models exhausted") has no capacity left on any route:
/// retrying the same model before <see cref="ResetAfter"/> is pointless and only adds seconds of silence.
/// </summary>
internal sealed class RateLimited(string message, TimeSpan retryAfter, bool exhausted = false, TimeSpan? resetAfter = null, string? userMessage = null, bool missingKey = false)
    : LlmException(message, retryable: !exhausted, userMessage)
{
    /// <summary>The router has no usable provider API key for the model: waiting does not help, a key must be added.</summary>
    public bool MissingKey { get; } = missingKey;
    public TimeSpan RetryAfter { get; } = retryAfter;
    public bool Exhausted { get; } = exhausted;
    public TimeSpan? ResetAfter { get; } = resetAfter;
}

internal sealed class ModelUnavailable(string message) : LlmException(message);

/// <summary>Chat completion with tools. Implementations must be safe to swap (another router, a local model…).</summary>
public interface ILlmClient
{
    Task<LlmReply> CompleteAsync(IReadOnlyList<JsonObject> messages, JsonArray tools, CancellationToken ct);
}

/// <summary>
/// OpenAI Chat Completions client (works with FreeLLMAPI, LM Studio, Ollama's /v1, OpenAI…). Handles rate limits
/// (429, honouring Retry-After up to 5 s), server errors and unknown models by moving to the next model in the chain.
/// One pooled HttpClient keeps the connection to the endpoint alive between requests (no TCP/TLS handshake per turn).
/// </summary>
public sealed class OpenAiCompatibleClient(Func<LlmSettings> settings, HttpMessageHandler? handler = null) : ILlmClient, ILlmStreamingClient, ILlmModelScope
{
    private static readonly AsyncLocal<string?> ModelOverride = new();

    /// <summary>Uses <paramref name="model"/> (then the usual fallbacks) for the requests of the current async flow.</summary>
    public IDisposable Use(string model)
    {
        var previous = ModelOverride.Value;
        ModelOverride.Value = model;
        return new Restore(() => ModelOverride.Value = previous);
    }

    private sealed class Restore(Action undo) : IDisposable { public void Dispose() => undo(); }

    private readonly HttpClient _http = new(handler ?? new SocketsHttpHandler
    {
        PooledConnectionLifetime = TimeSpan.FromMinutes(10),
        PooledConnectionIdleTimeout = TimeSpan.FromMinutes(5),
        KeepAlivePingPolicy = HttpKeepAlivePingPolicy.WithActiveRequests,
        AutomaticDecompression = DecompressionMethods.All,
    }) { Timeout = Timeout.InfiniteTimeSpan };

    /// <summary>Model that served the last successful request (for diagnostics).</summary>
    public string? LastModel { get; private set; }

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, (DateTimeOffset Until, RateLimited Error)> _cooldown = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Models whose router reported exhausted limits are skipped until their reset time.</summary>
    private List<string> Available(LlmSettings s)
    {
        var now = DateTimeOffset.UtcNow;
        var all = Models(s);
        var ready = all.Where(m => !_cooldown.TryGetValue(m, out var c) || c.Until <= now).ToList();
        if (ready.Count > 0) return ready;
        var soonest = all.Select(m => _cooldown[m]).OrderBy(c => c.Until).First();
        var wait = soonest.Until - now;
        throw new RateLimited(soonest.Error.Message, TimeSpan.Zero, exhausted: true, wait,
            soonest.Error.MissingKey ? soonest.Error.UserMessage : RateLimitMessage(wait), soonest.Error.MissingKey);
    }

    private void Cool(string model, RateLimited e)
    {
        if (e.Exhausted) _cooldown[model] = (DateTimeOffset.UtcNow + (e.ResetAfter ?? TimeSpan.FromSeconds(30)), e);
    }

    internal static string RateLimitMessage(TimeSpan? reset)
    {
        var when = reset is { } r && r > TimeSpan.Zero ? $" Riprova tra circa {Math.Max(1, (int)Math.Ceiling(r.TotalSeconds))} secondi." : "";
        return "i modelli gratuiti di FreeLLMAPI hanno esaurito i limiti di richieste." + when +
               " Per evitarlo aggiungi altre chiavi API in FreeLLMAPI o imposta un modello locale nelle impostazioni di JARVIS. I comandi comuni funzionano comunque.";
    }

    internal static string MissingKeyMessage(string model) =>
        $"FreeLLMAPI non ha una chiave API utilizzabile per il modello «{model}». Aggiungi la chiave del suo provider nella dashboard di FreeLLMAPI" +
        " oppure imposta il modello «auto» nelle impostazioni di JARVIS. I comandi comuni funzionano comunque.";

    public async Task<LlmReply> CompleteAsync(IReadOnlyList<JsonObject> messages, JsonArray tools, CancellationToken ct)
    {
        var s = settings();
        LlmException? last = null;
        foreach (var model in Available(s))
        {
            for (var attempt = 0; attempt < 2; attempt++)
            {
                try
                {
                    var reply = await SendAsync(s, model, messages, tools, ct);
                    LastModel = reply.Model;
                    return reply;
                }
                catch (RateLimited e) when (e.Exhausted) { last = e; Cool(model, e); break; } // no capacity: next model, no retry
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

    private static List<string> Models(LlmSettings s) =>
        new[] { ModelOverride.Value ?? s.Model, s.Model }.Concat(s.FallbackModels).Where(m => !string.IsNullOrWhiteSpace(m)).Distinct().ToList();

    private static JsonObject Body(LlmSettings s, string model, IReadOnlyList<JsonObject> messages, JsonArray tools, bool stream)
    {
        var body = new JsonObject
        {
            ["model"] = model,
            ["messages"] = new JsonArray(PrepareMessages(s, model, messages).Select(m => (JsonNode)m).ToArray()),
            ["temperature"] = s.Temperature,
            ["stream"] = stream,
        };
        if (tools.Count > 0) { body["tools"] = tools.DeepClone(); body["tool_choice"] = "auto"; }
        return body;
    }

    /// <summary>
    /// Adds the "/no_think" switch to the system prompt of thinking models (Qwen3 family) and sends an empty string
    /// instead of a null content (assistant turns with only tool calls): Ollama rejects null with
    /// "400 invalid message content type: nil".
    /// </summary>
    public static IEnumerable<JsonObject> PrepareMessages(LlmSettings s, string model, IReadOnlyList<JsonObject> messages)
    {
        var noThink = s.DisableThinking && IsThinkingModel(model);
        for (var i = 0; i < messages.Count; i++)
        {
            var m = messages[i].DeepClone().AsObject();
            if (m["content"] is null) m["content"] = "";
            if (noThink && i == 0 && m["role"]?.ToString() == "system" && m["content"] is JsonValue v && v.TryGetValue<string>(out var text) && !text.Contains("/no_think"))
                m["content"] = text + "\n/no_think";
            yield return m;
        }
    }

    public static bool IsThinkingModel(string model) =>
        model.Contains("qwen3", StringComparison.OrdinalIgnoreCase) || model.Contains("qwen-3", StringComparison.OrdinalIgnoreCase)
        || model.Contains("qwq", StringComparison.OrdinalIgnoreCase);

    private HttpRequestMessage Request(LlmSettings s, JsonObject body)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, s.BaseUrl.TrimEnd('/') + "/chat/completions")
        {
            Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"),
            Version = HttpVersion.Version11,
            VersionPolicy = HttpVersionPolicy.RequestVersionOrHigher,
        };
        if (!string.IsNullOrEmpty(s.ApiKey)) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", s.ApiKey);
        return req;
    }

    private async Task<LlmReply> SendAsync(LlmSettings s, string model, IReadOnlyList<JsonObject> messages, JsonArray tools, CancellationToken ct)
    {
        using var req = Request(s, Body(s, model, messages, tools, stream: false));
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(s.Timeout);
        HttpResponseMessage res;
        try { res = await _http.SendAsync(req, timeout.Token); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new LlmException($"The AI did not answer within {s.Timeout.TotalSeconds:0} s", retryable: true); }
        catch (HttpRequestException e) { throw new LlmException($"AI endpoint unreachable at {s.BaseUrl} ({e.Message}). Is FreeLLMAPI running?"); }

        using (res)
        {
            string text;
            try { text = await res.Content.ReadAsStringAsync(timeout.Token); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new LlmException($"The AI did not answer within {s.Timeout.TotalSeconds:0} s", retryable: true); }
            if (!res.IsSuccessStatusCode) throw Failure(res, text, model);
            return Parse(text, model, res.Headers.TryGetValues("X-Routed-Via", out var via) ? via.FirstOrDefault() : null);
        }
    }

    private static LlmException Failure(HttpResponseMessage res, string body, string model)
    {
        var detail = ErrorMessage(body) ?? res.ReasonPhrase ?? "";
        return res.StatusCode switch
        {
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden =>
                new LlmException($"The AI endpoint refused the API key ({(int)res.StatusCode}): check the FreeLLMAPI key in Jarvis settings"),
            HttpStatusCode.TooManyRequests => RateLimit(res, model, detail),
            HttpStatusCode.NotFound or HttpStatusCode.BadRequest when detail.Contains("model", StringComparison.OrdinalIgnoreCase) =>
                new ModelUnavailable($"Model '{model}' is not available: {detail}"),
            // FreeLLMAPI answers 5xx (not 429) when no route has a usable key: same handling, no pointless retries.
            >= HttpStatusCode.InternalServerError when RouterExhausted(detail) => RateLimit(res, model, detail),
            >= HttpStatusCode.InternalServerError => new LlmException($"AI server error ({(int)res.StatusCode}) with {model}: {detail}", retryable: true),
            _ => new LlmException($"AI request failed ({(int)res.StatusCode}): {detail}"),
        };
    }

    private static RateLimited RateLimit(HttpResponseMessage res, string model, string detail)
    {
        var exhausted = RouterExhausted(detail);
        var missingKey = System.Text.RegularExpressions.Regex.IsMatch(detail, @"no candidate model|no usable key|usable provider key", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        var m = System.Text.RegularExpressions.Regex.Match(detail, @"reset\D{0,12}?(\d+(?:\.\d+)?)\s*(ms|s|sec|m|min)?", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        TimeSpan? reset = res.Headers.RetryAfter?.Delta;
        if (m.Success && double.TryParse(m.Groups[1].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var n))
            reset = m.Groups[2].Value.ToLowerInvariant() switch { "ms" => TimeSpan.FromMilliseconds(n), "m" or "min" => TimeSpan.FromMinutes(n), _ => TimeSpan.FromSeconds(n) };
        if (missingKey) return new RateLimited($"No usable provider key for {model}: {detail}", TimeSpan.Zero, exhausted: true, reset, MissingKeyMessage(model), missingKey: true);
        return new RateLimited($"Rate limited by {model}: {detail}", RetryDelay(res), exhausted, reset, exhausted ? RateLimitMessage(reset) : null);
    }

    private static bool RouterExhausted(string detail) =>
        System.Text.RegularExpressions.Regex.IsMatch(detail, @"exhausted|all models|no (?:available )?route|no candidate model|no usable key", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    private static TimeSpan RetryDelay(HttpResponseMessage res)
    {
        var wait = res.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(1);
        return wait > TimeSpan.FromSeconds(5) ? TimeSpan.FromSeconds(5) : wait < TimeSpan.Zero ? TimeSpan.Zero : wait;
    }

    public static LlmReply Parse(string json, string model, string? routedVia)
    {
        JsonObject root;
        try { root = JsonNode.Parse(json)!.AsObject(); }
        catch (Exception e) when (e is JsonException or InvalidOperationException or NullReferenceException) { throw new LlmException("The AI returned an invalid response", retryable: true); }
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
        var raw = message["content"] is JsonValue cv && cv.TryGetValue<string>(out var text) ? text : null;
        var content = raw is null ? null : ThinkFilter.StripAll(raw);
        // Some small models write the tool call as text instead of using the tool_calls field.
        if (calls.Count == 0 && content is not null && TextToolCalls.TryExtract(content, out var inline, out var remaining)) { calls.AddRange(inline); content = remaining; }
        var clean = new JsonObject { ["role"] = "assistant", ["content"] = content };
        if (calls.Count > 0) clean["tool_calls"] = SerializeCalls(calls);
        return new LlmReply(content, calls, clean, root["model"]?.GetValue<string>() ?? model, routedVia);
    }

    public static JsonArray SerializeCalls(IEnumerable<LlmToolCall> calls) => new(calls.Select(c => (JsonNode)new JsonObject
    {
        ["id"] = c.Id, ["type"] = "function", ["function"] = new JsonObject { ["name"] = c.Name, ["arguments"] = c.Arguments },
    }).ToArray());

    internal static string? ErrorMessage(string body)
    {
        try
        {
            var o = JsonNode.Parse(body);
            return o?["error"]?["message"]?.GetValue<string>() ?? (o?["error"] is JsonValue v ? v.ToString() : null) ?? o?["message"]?.GetValue<string>();
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { return body.Length > 200 ? body[..200] : body; }
    }

    /// <summary>
    /// Streaming completion: content deltas are yielded as they arrive (with any &lt;think&gt; block removed), tool calls
    /// once complete in a final chunk. A failure before the first chunk moves to the next attempt/model; after it, the
    /// error is propagated (the caller already used part of the answer).
    /// </summary>
    public async IAsyncEnumerable<LlmStreamChunk> CompleteStreamAsync(IReadOnlyList<JsonObject> messages, JsonArray tools, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        var s = settings();
        LlmException? last = null;
        foreach (var model in Available(s))
        {
            for (var attempt = 0; attempt < 2; attempt++)
            {
                var emitted = false;
                LlmException? failure = null;
                await using (var enumerator = SendStreamAsync(s, model, messages, tools, ct).GetAsyncEnumerator(ct))
                {
                    while (true)
                    {
                        bool hasNext;
                        try { hasNext = await enumerator.MoveNextAsync(); }
                        catch (ModelUnavailable e) when (!emitted) { failure = e; break; }
                        catch (RateLimited e) when (e.Exhausted && !emitted) { failure = e; Cool(model, e); break; }
                        catch (LlmException e) when (e.Retryable && !emitted) { failure = e; break; }
                        if (!hasNext) { LastModel = model; yield break; }
                        emitted = true;
                        yield return enumerator.Current;
                    }
                }
                last = failure;
                if (failure is ModelUnavailable or RateLimited { Exhausted: true }) break;
                if (attempt == 0) await Task.Delay(failure is RateLimited r ? r.RetryAfter : TimeSpan.FromMilliseconds(600), ct);
            }
        }
        throw last ?? new LlmException("No model configured");
    }

    private async IAsyncEnumerable<LlmStreamChunk> SendStreamAsync(LlmSettings s, string model, IReadOnlyList<JsonObject> messages, JsonArray tools, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        using var req = Request(s, Body(s, model, messages, tools, stream: true));
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(s.Timeout);

        HttpResponseMessage res;
        try { res = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, timeout.Token); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new LlmException($"The AI did not answer within {s.Timeout.TotalSeconds:0} s", retryable: true); }
        catch (HttpRequestException e) { throw new LlmException($"AI endpoint unreachable at {s.BaseUrl} ({e.Message}). Is FreeLLMAPI running?"); }

        using (res)
        {
            if (!res.IsSuccessStatusCode) throw Failure(res, await res.Content.ReadAsStringAsync(ct), model);

            var routedVia = res.Headers.TryGetValues("X-Routed-Via", out var via) ? via.FirstOrDefault() : null;
            await using var stream = await res.Content.ReadAsStreamAsync(ct);
            using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, bufferSize: 4096, leaveOpen: true);
            var acc = new StreamAccumulator();
            var chunkModel = model;

            while (true)
            {
                string? line;
                try { line = await reader.ReadLineAsync(timeout.Token); }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new LlmException($"The AI stopped answering (timeout {s.Timeout.TotalSeconds:0} s)", retryable: true); }
                catch (IOException e) { throw new LlmException("The AI stream was interrupted: " + e.Message, retryable: true); }
                if (line is null) break;
                if (!line.StartsWith("data:", StringComparison.Ordinal)) continue;
                var data = line[5..].TrimStart();
                if (data == "[DONE]") break;

                JsonObject root;
                try { root = JsonNode.Parse(data)!.AsObject(); }
                catch (Exception e) when (e is JsonException or InvalidOperationException or NullReferenceException) { continue; }
                if (root["error"] is { } err) throw new LlmException("AI stream error: " + (err["message"]?.ToString() ?? err.ToJsonString()), retryable: true);

                chunkModel = root["model"]?.GetValue<string>() ?? chunkModel;
                if (root["choices"] is not JsonArray { Count: > 0 } choices || choices[0] is not JsonObject choice) continue;

                var delta = acc.Feed(choice);
                if (!string.IsNullOrEmpty(delta)) yield return new LlmStreamChunk(delta, null, null, chunkModel, routedVia);
                if (acc.FinishReason is not null) break;
            }

            var tail = acc.Flush();
            if (!string.IsNullOrEmpty(tail)) yield return new LlmStreamChunk(tail, null, null, chunkModel, routedVia);
            var calls = acc.ToolCalls();
            if (calls.Count == 0 && TextToolCalls.TryExtract(acc.Content, out var inline, out _)) calls = inline;
            yield return new LlmStreamChunk(null, calls.Count > 0 ? calls : null, calls.Count > 0 ? "tool_calls" : acc.FinishReason ?? "stop", chunkModel, routedVia);
        }
    }
}

/// <summary>
/// Rebuilds an assistant message from SSE deltas. Tool calls are keyed by "index": the first fragment carries id and
/// name, the following ones only pieces of the arguments string, which must be concatenated before parsing.
/// </summary>
internal sealed class StreamAccumulator
{
    private readonly SortedDictionary<int, (string? Id, string? Name, StringBuilder Args)> _calls = new();
    private readonly ThinkFilter _think = new();
    private readonly StringBuilder _content = new();

    public string? FinishReason { get; private set; }
    public string Content => _content.ToString();

    /// <summary>Applies one choice and returns the visible content delta (without reasoning), if any.</summary>
    public string? Feed(JsonObject choice)
    {
        var delta = choice["delta"] as JsonObject ?? choice["message"] as JsonObject;
        if (choice["finish_reason"] is JsonValue fr && fr.TryGetValue<string>(out var reason) && reason.Length > 0) FinishReason = reason;

        if (delta?["tool_calls"] is JsonArray arr)
        {
            foreach (var tc in arr.OfType<JsonObject>())
            {
                var id = tc["id"]?.GetValue<string>();
                var fn = tc["function"] as JsonObject;
                var name = fn?["name"]?.GetValue<string>();
                int index;
                if (tc["index"] is JsonValue iv && iv.TryGetValue<int>(out var i)) index = i;
                else if (_calls.Count == 0) index = 0;
                else if (!string.IsNullOrEmpty(id) && !string.IsNullOrEmpty(name) && _calls.Values.All(c => c.Id != id)) index = _calls.Keys.Max() + 1; // no index, new call
                else index = _calls.Keys.Max();
                var current = _calls.TryGetValue(index, out var c) ? c : (null, null, new StringBuilder());
                if (!string.IsNullOrEmpty(id)) current.Id = id;
                if (!string.IsNullOrEmpty(name)) current.Name = name;
                switch (fn?["arguments"])
                {
                    case JsonValue v when v.TryGetValue<string>(out var piece): current.Args.Append(piece); break;
                    case JsonObject o: current.Args.Clear().Append(o.ToJsonString()); break;
                }
                _calls[index] = current;
            }
        }

        string? text = delta?["content"] is JsonValue cv && cv.TryGetValue<string>(out var t) ? t : null;
        if (text is null) return null;
        var visible = _think.Push(text);
        _content.Append(visible);
        return visible;
    }

    public string Flush()
    {
        var rest = _think.Flush();
        _content.Append(rest);
        return rest;
    }

    public List<LlmToolCall> ToolCalls() => _calls.Values
        .Where(c => !string.IsNullOrEmpty(c.Name))
        .Select(c => new LlmToolCall(c.Id ?? "call_" + Guid.NewGuid().ToString("N")[..8], c.Name!, c.Args.Length == 0 ? "{}" : c.Args.ToString()))
        .ToList();
}

/// <summary>
/// Removes &lt;think&gt;…&lt;/think&gt; reasoning from streamed text. Tags may be split across deltas, so a partial tag
/// at the end of a delta is held back until the next one.
/// </summary>
public sealed class ThinkFilter
{
    private const string Open = "<think>", Close = "</think>";
    private readonly StringBuilder _pending = new();
    private bool _inside;

    public string Push(string text)
    {
        _pending.Append(text);
        var output = new StringBuilder();
        while (true)
        {
            var s = _pending.ToString();
            if (_inside)
            {
                var end = s.IndexOf(Close, StringComparison.OrdinalIgnoreCase);
                if (end < 0) { KeepTail(s, Close); break; }
                _pending.Remove(0, end + Close.Length);
                _inside = false;
                continue;
            }
            var start = s.IndexOf(Open, StringComparison.OrdinalIgnoreCase);
            if (start < 0)
            {
                var keep = PartialSuffix(s, Open);
                output.Append(s, 0, s.Length - keep);
                _pending.Remove(0, s.Length - keep);
                break;
            }
            output.Append(s, 0, start);
            _pending.Remove(0, start + Open.Length);
            _inside = true;
        }
        return output.ToString();
    }

    public string Flush()
    {
        var rest = _inside ? "" : _pending.ToString();
        _pending.Clear();
        _inside = false;
        return rest;
    }

    private void KeepTail(string s, string tag)
    {
        var keep = PartialSuffix(s, tag);
        _pending.Clear().Append(s, s.Length - keep, keep);
    }

    private static int PartialSuffix(string s, string tag)
    {
        for (var n = Math.Min(tag.Length - 1, s.Length); n > 0; n--)
            if (s.EndsWith(tag[..n], StringComparison.OrdinalIgnoreCase)) return n;
        return 0;
    }

    /// <summary>Whole-text version for non-streaming replies.</summary>
    public static string StripAll(string text)
    {
        var f = new ThinkFilter();
        return (f.Push(text) + f.Flush()).Trim();
    }
}

/// <summary>
/// Small models sometimes print the call instead of using tool_calls: &lt;tool_call&gt;{"name":…,"arguments":{…}}&lt;/tool_call&gt;
/// (Qwen/Hermes format) or a bare JSON object with name + arguments. Both are converted to real tool calls.
/// </summary>
public static class TextToolCalls
{
    public static bool TryExtract(string content, out List<LlmToolCall> calls, out string? remaining)
    {
        calls = new List<LlmToolCall>();
        remaining = content;
        var text = content;
        var tagged = System.Text.RegularExpressions.Regex.Matches(text, @"<tool_call>\s*(\{.*?\})\s*</tool_call>", System.Text.RegularExpressions.RegexOptions.Singleline);
        var candidates = tagged.Count > 0 ? tagged.Select(m => m.Groups[1].Value).ToList()
            : text.TrimStart().StartsWith('{') && text.TrimEnd().EndsWith('}') ? new List<string> { text.Trim() } : new List<string>();
        foreach (var json in candidates)
        {
            try
            {
                if (JsonNode.Parse(json) is not JsonObject o) continue;
                var name = o["name"]?.GetValue<string>() ?? o["function"]?.GetValue<string>();
                if (string.IsNullOrEmpty(name)) continue;
                var args = o["arguments"] ?? o["parameters"];
                calls.Add(new LlmToolCall("call_" + Guid.NewGuid().ToString("N")[..8], name, args switch
                {
                    JsonValue v when v.TryGetValue<string>(out var s) => s,
                    JsonObject a => a.ToJsonString(),
                    _ => "{}",
                }));
            }
            catch (Exception e) when (e is JsonException or InvalidOperationException) { }
        }
        if (calls.Count == 0) return false;
        remaining = tagged.Count > 0 ? System.Text.RegularExpressions.Regex.Replace(text, @"<tool_call>.*?</tool_call>", "", System.Text.RegularExpressions.RegexOptions.Singleline).Trim() : null;
        if (string.IsNullOrWhiteSpace(remaining)) remaining = null;
        return true;
    }
}
