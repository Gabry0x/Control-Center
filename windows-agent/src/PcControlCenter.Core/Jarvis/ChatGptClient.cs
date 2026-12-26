using System.Net;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace PcControlCenter.Core.Jarvis;

/// <summary>A ChatGPT access token and the account it belongs to (the "ChatGPT-Account-ID" header).</summary>
public sealed record ChatGptCredential(string AccessToken, string? AccountId);

/// <summary>The user's ChatGPT login, kept by the agent (refresh token protected on disk, never sent to the phone).</summary>
public interface IChatGptCredentials
{
    bool SignedIn { get; }
    /// <summary>A valid access token, refreshed when it is about to expire (or now, with <paramref name="forceRefresh"/>).</summary>
    Task<ChatGptCredential> GetAsync(bool forceRefresh, CancellationToken ct);
}

/// <summary>What the user chose for ChatGPT in Aurora's settings.</summary>
/// <param name="Model">"" = the first model the account offers (it follows the plan: Go, Free, Plus…).</param>
/// <param name="DeepEffort">Reasoning effort for "pensaci bene" requests.</param>
public sealed record ChatGptOptions(bool Enabled, string Model = "", string DeepEffort = "medium");

/// <summary>One model of the account (GET /models): its id, name, order and the reasoning efforts it accepts.</summary>
public sealed record ChatGptModel(string Slug, string Name, int Priority, IReadOnlyList<string> Efforts);

/// <summary>The login is missing or no longer accepted: the user must sign in again from the app.</summary>
public sealed class ChatGptSignedOut(string message) : LlmException(message, userMessage: message);

/// <summary>
/// ChatGPT as Aurora's first model, through the user's own ChatGPT plan (Free, Go, Plus…): the same sign-in and the
/// same endpoint as OpenAI's Codex CLI (chatgpt.com/backend-api/codex, Responses API, streamed). No proxy process: the
/// agent talks to it directly, so it costs no extra RAM. Its answers come in the same chunks as the other endpoints,
/// so the rest of Aurora (tools, voice sentence by sentence) does not know which model answered.
/// When the plan's limit is reached the client pauses itself until the reset time OpenAI gives, and Aurora goes on with
/// Gemini and then FreeLLMAPI (see <see cref="OpenAiCompatibleClient.ChatGpt"/>). The plan is whatever the account has
/// now: when Go ends the account is Free again and the same login keeps working with Free's limits and models.
/// </summary>
public sealed class ChatGptClient(IChatGptCredentials credentials, Func<ChatGptOptions> options, HttpMessageHandler? handler = null)
{
    public const string DefaultBaseUrl = "https://chatgpt.com/backend-api/codex";
    /// <summary>Codex CLI version announced to the endpoint (it decides which models the list returns).</summary>
    public const string ClientVersion = "0.154.0";
    public const string Originator = "codex_cli_rs";

    public string BaseUrl { get; init; } = DefaultBaseUrl;
    /// <summary>Longest wait for the first word, by kind of request: after it Gemini answers instead.</summary>
    public TimeSpan QuickWait { get; init; } = TimeSpan.FromSeconds(8);
    public TimeSpan NormalWait { get; init; } = TimeSpan.FromSeconds(15);
    public TimeSpan DeepWait { get; init; } = TimeSpan.FromSeconds(35);
    /// <summary>Longest silence once the answer has started.</summary>
    public TimeSpan IdleWait { get; init; } = TimeSpan.FromSeconds(30);
    public TimeSpan TotalWait { get; init; } = TimeSpan.FromSeconds(150);
    /// <summary>Pause after a limit reached without a reset time (OpenAI does not always send one).</summary>
    public TimeSpan UnknownResetPause { get; init; } = TimeSpan.FromMinutes(15);
    /// <summary>Pause after ChatGPT was too slow: the next requests go straight to Gemini for a while.</summary>
    public TimeSpan SlowPause { get; init; } = TimeSpan.FromMinutes(2);

    private readonly HttpClient _http = new(handler ?? new SocketsHttpHandler
    {
        PooledConnectionLifetime = TimeSpan.FromMinutes(10),
        PooledConnectionIdleTimeout = TimeSpan.FromMinutes(5),
        AutomaticDecompression = DecompressionMethods.All,
    }) { Timeout = Timeout.InfiniteTimeSpan };

    /// <summary>Same id for the whole run of the agent: lets OpenAI reuse the cached prompt prefix between requests.</summary>
    private readonly string _session = Guid.NewGuid().ToString();
    private readonly object _lock = new();
    private (DateTimeOffset Until, IReadOnlyList<ChatGptModel> Models)? _catalog;
    private readonly HashSet<string> _refused = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>ChatGPT is not asked before this time (limit reached, login expired, too slow).</summary>
    public DateTimeOffset? PausedUntil { get; private set; }
    /// <summary>Why it is paused, in Italian ("limite del piano Go raggiunto").</summary>
    public string? PauseReason { get; private set; }
    /// <summary>The plan named by the last limit error ("go", "free", "plus").</summary>
    public string? LastPlan { get; private set; }

    public bool Enabled => options().Enabled && credentials.SignedIn;
    public bool Paused => PausedUntil is { } until && until > DateTimeOffset.UtcNow;
    /// <summary>Signed in, switched on and not paused: the next request goes to ChatGPT first.</summary>
    public bool Ready => Enabled && !Paused;

    /// <summary>Called after a new login: the pause and the model list belong to the previous account or plan.</summary>
    public void Reset()
    {
        lock (_lock) { _catalog = null; _refused.Clear(); }
        PausedUntil = null; PauseReason = null;
    }

    private void Pause(TimeSpan forHowLong, string why)
    {
        PausedUntil = DateTimeOffset.UtcNow + forHowLong;
        PauseReason = why;
    }

    // ── Models ─────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The account's models (cached for an hour: the list changes with the plan).</summary>
    public async Task<IReadOnlyList<ChatGptModel>> ModelsAsync(CancellationToken ct, bool refresh = false)
    {
        lock (_lock) if (!refresh && _catalog is { } c && c.Until > DateTimeOffset.UtcNow) return c.Models;
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var cred = await credentials.GetAsync(forceRefresh: attempt > 0, ct);
            using var req = new HttpRequestMessage(HttpMethod.Get, BaseUrl.TrimEnd('/') + "/models?client_version=" + ClientVersion);
            Authorize(req, cred);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            HttpResponseMessage res;
            try { res = await _http.SendAsync(req, timeout.Token); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw Named(new TimedOut("ChatGPT model list did not answer within 10 s"), null, "elenco modelli: nessuna risposta in 10 s"); }
            catch (HttpRequestException e) { throw Named(new EndpointUnreachable("chatgpt.com unreachable: " + e.Message), null, "chatgpt.com non raggiungibile (" + e.Message + ")"); }
            using (res)
            {
                var body = await res.Content.ReadAsStringAsync(ct);
                if (res.StatusCode == HttpStatusCode.Unauthorized && attempt == 0) continue;
                if (!res.IsSuccessStatusCode) throw Failure((int)res.StatusCode, body, null);
                var models = ParseModels(body);
                lock (_lock) _catalog = (DateTimeOffset.UtcNow + TimeSpan.FromHours(1), models);
                return models;
            }
        }
        throw Failure(401, "", null);
    }

    public static IReadOnlyList<ChatGptModel> ParseModels(string json)
    {
        var list = new List<ChatGptModel>();
        JsonNode? root;
        try { root = JsonNode.Parse(json); }
        catch (JsonException) { return list; }
        var items = root?["models"] as JsonArray ?? root?["data"] as JsonArray;
        if (items is null) return list;
        foreach (var m in items.OfType<JsonObject>())
        {
            var slug = Str(m["slug"]) ?? Str(m["id"]);
            if (string.IsNullOrWhiteSpace(slug)) continue;
            if (Str(m["visibility"]) is { } v && v != "list") continue;
            if (m["supported_in_api"] is JsonValue api && api.TryGetValue<bool>(out var inApi) && !inApi) continue;
            var efforts = (m["supported_reasoning_levels"] as JsonArray)?.Select(l => Str(l?["effort"]) ?? Str(l)).Where(e => !string.IsNullOrEmpty(e)).Select(e => e!).ToList() ?? new List<string>();
            var priority = m["priority"] is JsonValue p && p.TryGetValue<int>(out var n) ? n : 1000;
            list.Add(new ChatGptModel(slug, Str(m["display_name"]) ?? slug, priority, efforts));
        }
        return list.OrderBy(m => m.Priority).ToList();
    }

    private static string? Str(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    /// <summary>The configured model if the account has it, otherwise the account's first one (e.g. after Go → Free).</summary>
    internal ChatGptModel? Pick(IReadOnlyList<ChatGptModel> models, string configured)
    {
        List<ChatGptModel> usable;
        lock (_lock) usable = models.Where(m => !_refused.Contains(m.Slug)).ToList();
        if (configured.Trim() is { Length: > 0 } wanted && usable.FirstOrDefault(m => string.Equals(m.Slug, wanted, StringComparison.OrdinalIgnoreCase)) is { } chosen) return chosen;
        return usable.FirstOrDefault();
    }

    /// <summary>
    /// Reasoning effort for the kind of request: the least the model allows for small talk, "low" for normal requests
    /// (tools stay reliable without seconds of silence), the configured one for "pensaci bene". Null = model default.
    /// </summary>
    public static string? EffortFor(ChatGptModel model, AiTier tier, string deepEffort)
    {
        var e = model.Efforts;
        if (e.Count == 0) return null;
        string? Has(string x) => e.FirstOrDefault(y => string.Equals(y, x, StringComparison.OrdinalIgnoreCase));
        var lowest = Has("none") ?? Has("minimal") ?? Has("low") ?? e[0];
        return tier switch
        {
            AiTier.Quick => lowest,
            AiTier.Deep => Has(deepEffort) ?? Has("medium") ?? Has("high") ?? lowest,
            _ => Has("low") ?? lowest,
        };
    }

    // ── Request ────────────────────────────────────────────────────────────────────────────────────────────────

    private void Authorize(HttpRequestMessage req, ChatGptCredential cred)
    {
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cred.AccessToken);
        if (!string.IsNullOrEmpty(cred.AccountId)) req.Headers.TryAddWithoutValidation("ChatGPT-Account-ID", cred.AccountId);
        req.Headers.TryAddWithoutValidation("originator", Originator);
        req.Headers.TryAddWithoutValidation("User-Agent", $"{Originator}/{ClientVersion} (Windows; x86_64) PcControlCenter");
        req.Headers.TryAddWithoutValidation("session_id", _session);
    }

    /// <summary>The Responses API body for Aurora's chat messages and tools.</summary>
    public JsonObject Body(string model, string? effort, IReadOnlyList<JsonObject> messages, JsonArray tools)
    {
        var (instructions, input) = ToInput(messages);
        var body = new JsonObject
        {
            ["model"] = model,
            ["instructions"] = instructions,
            ["input"] = input,
            ["store"] = false,
            ["stream"] = true,
            ["prompt_cache_key"] = _session,
        };
        var offered = ToTools(tools);
        if (offered.Count > 0) { body["tools"] = offered; body["tool_choice"] = "auto"; body["parallel_tool_calls"] = true; }
        if (effort is not null) body["reasoning"] = new JsonObject { ["effort"] = effort };
        return body;
    }

    /// <summary>
    /// Chat Completions messages → Responses input items. The first system message becomes "instructions" (the endpoint
    /// rejects system items); later ones are developer messages. Tool calls and their results keep their ids.
    /// </summary>
    public static (string Instructions, JsonArray Input) ToInput(IReadOnlyList<JsonObject> messages)
    {
        var instructions = new StringBuilder();
        var input = new JsonArray();
        static JsonObject Message(string role, string type, string text) => new()
        {
            ["type"] = "message", ["role"] = role,
            ["content"] = new JsonArray(new JsonObject { ["type"] = type, ["text"] = text }),
        };
        for (var i = 0; i < messages.Count; i++)
        {
            var m = messages[i];
            var role = Str(m["role"]) ?? "user";
            var text = Text(m["content"]);
            switch (role)
            {
                case "system" when input.Count == 0:
                    if (instructions.Length > 0) instructions.Append("\n\n");
                    instructions.Append(text);
                    break;
                case "system" or "developer":
                    if (text.Length > 0) input.Add(Message("developer", "input_text", text));
                    break;
                case "assistant":
                    if (text.Length > 0) input.Add(Message("assistant", "output_text", text));
                    if (m["tool_calls"] is JsonArray calls)
                        foreach (var c in calls.OfType<JsonObject>())
                        {
                            var fn = c["function"] as JsonObject;
                            if (Str(fn?["name"]) is not { Length: > 0 } name) continue;
                            var args = fn!["arguments"] switch { JsonValue v when v.TryGetValue<string>(out var s) => s, JsonObject o => o.ToJsonString(), _ => "{}" };
                            input.Add(new JsonObject { ["type"] = "function_call", ["call_id"] = Str(c["id"]) ?? "call_" + i, ["name"] = name, ["arguments"] = args });
                        }
                    break;
                case "tool":
                    input.Add(new JsonObject { ["type"] = "function_call_output", ["call_id"] = Str(m["tool_call_id"]) ?? "", ["output"] = text });
                    break;
                default:
                    input.Add(Message("user", "input_text", text));
                    break;
            }
        }
        return (instructions.ToString(), input);
    }

    private static string Text(JsonNode? content) => content switch
    {
        JsonValue v when v.TryGetValue<string>(out var s) => s,
        JsonArray parts => string.Join("\n", parts.Select(p => Str(p?["text"]) ?? Str(p)).Where(t => !string.IsNullOrEmpty(t))),
        null => "",
        _ => content.ToJsonString(),
    };

    /// <summary>Chat Completions tools ({type, function:{…}}) → Responses tools ({type, name, description, parameters}).</summary>
    public static JsonArray ToTools(JsonArray tools)
    {
        var result = new JsonArray();
        foreach (var t in tools.OfType<JsonObject>())
        {
            var fn = t["function"] as JsonObject ?? t;
            if (Str(fn["name"]) is not { Length: > 0 } name) continue;
            var tool = new JsonObject { ["type"] = "function", ["name"] = name, ["strict"] = false };
            if (Str(fn["description"]) is { } d) tool["description"] = d;
            tool["parameters"] = fn["parameters"]?.DeepClone() ?? new JsonObject { ["type"] = "object", ["properties"] = new JsonObject() };
            result.Add(tool);
        }
        return result;
    }

    // ── Streaming ──────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// One answer from ChatGPT: text deltas as they arrive, then a last chunk with the tool calls (if any). Fails with an
    /// <see cref="LlmException"/> before the first chunk when ChatGPT cannot answer now (limit, login, slow, offline):
    /// the caller then asks Gemini.
    /// </summary>
    public async IAsyncEnumerable<LlmStreamChunk> StreamAsync(IReadOnlyList<JsonObject> messages, JsonArray tools, AiTier tier, [EnumeratorCancellation] CancellationToken ct)
    {
        var o = options();
        if (Paused) throw Named(new RateLimited("ChatGPT paused: " + PauseReason, TimeSpan.Zero, exhausted: true, PausedUntil - DateTimeOffset.UtcNow, PauseReason), null, PauseReason);
        if (!credentials.SignedIn) throw new ChatGptSignedOut("ChatGPT non è collegato: accedi dalle impostazioni di Aurora.");

        var models = await ModelsAsync(ct);
        var model = Pick(models, o.Model) ?? throw Named(new ModelUnavailable("The ChatGPT account lists no usable model"), null, "l'account non offre modelli utilizzabili");
        var firstWait = tier switch { AiTier.Quick => QuickWait, AiTier.Deep => DeepWait, _ => NormalWait };

        using var total = CancellationTokenSource.CreateLinkedTokenSource(ct);
        total.CancelAfter(TotalWait);
        using var silence = CancellationTokenSource.CreateLinkedTokenSource(total.Token);
        silence.CancelAfter(firstWait);
        var (res, servedModel) = await SendAsync(model, tier, messages, tools, silence.Token, ct, firstWait);
        using (res)
        {
            await using var stream = await res.Content.ReadAsStreamAsync(ct);
            using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, bufferSize: 4096, leaveOpen: true);
            var calls = new List<LlmToolCall>();
            var started = false;
            string? finish = null;
            var served = servedModel;
            int? tokens = null;
            while (true)
            {
                string? line;
                try { line = await reader.ReadLineAsync(silence.Token); }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw Slow(started ? IdleWait : firstWait, started); }
                catch (IOException e) { throw Named(new LlmException("ChatGPT stream interrupted: " + e.Message, retryable: true), null, "risposta interrotta: " + e.Message); }
                if (line is null) break;
                if (started && !total.IsCancellationRequested) silence.CancelAfter(IdleWait);
                if (!line.StartsWith("data:", StringComparison.Ordinal)) continue;
                var data = line[5..].TrimStart();
                if (data == "[DONE]") break;
                JsonObject ev;
                try { ev = JsonNode.Parse(data)!.AsObject(); }
                catch (Exception e) when (e is JsonException or InvalidOperationException or NullReferenceException) { continue; }
                var type = Str(ev["type"]) ?? "";
                switch (type)
                {
                    case "response.output_text.delta":
                        if (Str(ev["delta"]) is { Length: > 0 } delta)
                        {
                            if (!started) { started = true; silence.CancelAfter(IdleWait); }
                            yield return new LlmStreamChunk(delta, null, null, served, "chatgpt");
                        }
                        break;
                    case "response.output_item.added" when Str(ev["item"]?["type"]) == "function_call":
                        // A tool call is being written: the answer has started even without text.
                        if (!started) { started = true; silence.CancelAfter(IdleWait); }
                        break;
                    case "response.output_item.done" when ev["item"] is JsonObject item && Str(item["type"]) == "function_call":
                        if (Str(item["name"]) is { Length: > 0 } name)
                            calls.Add(new LlmToolCall(Str(item["call_id"]) ?? Str(item["id"]) ?? "call_" + Guid.NewGuid().ToString("N")[..8], name, Str(item["arguments"]) ?? "{}"));
                        break;
                    case "response.completed":
                        served = Str(ev["response"]?["model"]) ?? served;
                        tokens = OpenAiCompatibleClient.TotalTokens(ev["response"]?["usage"]);
                        finish = "stop";
                        break;
                    case "response.incomplete":
                        tokens = OpenAiCompatibleClient.TotalTokens(ev["response"]?["usage"]);
                        finish = "length";
                        break;
                    case "response.failed":
                        throw StreamFailure(ev["response"]?["error"] as JsonObject);
                    case "error":
                        throw StreamFailure(ev["error"] as JsonObject ?? ev);
                }
                if (finish is not null) break;
            }
            if (finish is null && !started && calls.Count == 0)
                throw Named(new LlmException("ChatGPT closed the stream without an answer", retryable: true), null, "risposta vuota");
            yield return new LlmStreamChunk(null, calls.Count > 0 ? calls : null, calls.Count > 0 ? "tool_calls" : finish ?? "stop", served, "chatgpt", tokens);
        }
    }

    /// <summary>Sends the request (refreshing the login once on 401; another model once if the chosen one is refused).</summary>
    private async Task<(HttpResponseMessage Response, string Model)> SendAsync(ChatGptModel model, AiTier tier, IReadOnlyList<JsonObject> messages, JsonArray tools,
        CancellationToken wait, CancellationToken ct, TimeSpan firstWait)
    {
        var o = options();
        var refreshed = false;
        var switched = false;
        while (true)
        {
            var cred = await credentials.GetAsync(forceRefresh: false, ct);
            using var req = new HttpRequestMessage(HttpMethod.Post, BaseUrl.TrimEnd('/') + "/responses")
            {
                Content = new StringContent(Body(model.Slug, EffortFor(model, tier, o.DeepEffort), messages, tools).ToJsonString(), Encoding.UTF8, "application/json"),
            };
            Authorize(req, cred);
            req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
            HttpResponseMessage res;
            try { res = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, wait); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw Slow(firstWait, started: false); }
            catch (HttpRequestException e) { throw Named(new EndpointUnreachable("chatgpt.com unreachable: " + e.Message), null, "chatgpt.com non raggiungibile (" + e.Message + ")"); }
            if (res.IsSuccessStatusCode) return (res, model.Slug);
            var body = await res.Content.ReadAsStringAsync(ct);
            var status = (int)res.StatusCode;
            res.Dispose();
            if (status == 401 && !refreshed)
            {
                refreshed = true;
                await credentials.GetAsync(forceRefresh: true, ct);
                continue;
            }
            var failure = Failure(status, body, model.Slug);
            if (failure is ModelUnavailable && !switched)
            {
                // The plan changed (Go → Free) or the model was retired: the account's list says what is left.
                switched = true;
                lock (_lock) _refused.Add(model.Slug);
                var next = Pick(await ModelsAsync(ct, refresh: true), o.Model);
                if (next is null || next.Slug == model.Slug) throw failure;
                model = next;
                continue;
            }
            throw failure;
        }
    }

    private TimedOut Slow(TimeSpan after, bool started)
    {
        Pause(SlowPause, $"ChatGPT è stato lento (nessuna risposta in {after.TotalSeconds:0} s): per qualche minuto risponde Gemini");
        return Named(new TimedOut(started ? $"ChatGPT stopped answering for {after.TotalSeconds:0} s" : $"ChatGPT did not start answering within {after.TotalSeconds:0} s"), null,
            started ? $"si è fermato per {after.TotalSeconds:0} s" : $"nessuna risposta entro {after.TotalSeconds:0} s");
    }

    private static T Named<T>(T e, int? status, string? detail) where T : LlmException
    {
        e.Endpoint = "ChatGPT";
        e.Status = status;
        e.Detail = detail;
        return e;
    }

    /// <summary>An HTTP error from the endpoint, with the pause it calls for.</summary>
    internal LlmException Failure(int status, string body, string? model)
    {
        JsonObject? error = null;
        string? detail = null;
        try
        {
            var root = JsonNode.Parse(body.Length > 0 ? body : "{}");
            error = root?["error"] as JsonObject;
            detail = Str(error?["message"]) ?? Str(root?["detail"]) ?? Str(root?["error"]) ?? Str(root?["message"]);
        }
        catch (JsonException) { detail = body.Length > 200 ? body[..200] : body; }
        detail ??= status.ToString();
        var code = (Str(error?["type"]) + " " + Str(error?["code"])).Trim();
        return Classify(status, code, detail, error, model);
    }

    /// <summary>An error event inside the stream ("response.failed", "error") before anything was said.</summary>
    private LlmException StreamFailure(JsonObject? error)
    {
        var code = (Str(error?["type"]) + " " + Str(error?["code"])).Trim();
        var detail = Str(error?["message"]) ?? code;
        var status = code.Contains("usage_limit", StringComparison.OrdinalIgnoreCase) || code.Contains("rate_limit", StringComparison.OrdinalIgnoreCase) ? 429 : 0;
        return Classify(status, code, detail, error, null);
    }

    private LlmException Classify(int status, string code, string detail, JsonObject? error, string? model)
    {
        int? shown = status == 0 ? null : status;
        var plan = Str(error?["plan_type"]);
        if (plan is not null) LastPlan = plan;
        var planName = plan is null ? "" : " " + PlanName(plan);

        if (status == 429 || code.Contains("usage_limit", StringComparison.OrdinalIgnoreCase))
        {
            var reset = ResetAfter(error);
            var limit = code.Contains("usage_limit", StringComparison.OrdinalIgnoreCase) || code.Contains("usage_not", StringComparison.OrdinalIgnoreCase)
                || detail.Contains("usage limit", StringComparison.OrdinalIgnoreCase);
            var pause = reset ?? (limit ? UnknownResetPause : TimeSpan.FromSeconds(30));
            var why = limit
                ? $"limite del piano ChatGPT{planName} raggiunto{(reset is { } r ? ", torna disponibile tra " + Human(r) : "")}: nel frattempo risponde Gemini"
                : "ChatGPT ha chiesto di rallentare: per qualche secondo risponde Gemini";
            Pause(pause, why);
            return Named(new RateLimited($"ChatGPT limit ({status}): {detail}", TimeSpan.Zero, exhausted: true, pause, why), shown, detail);
        }
        if (status == 401 || code.Contains("invalid_user", StringComparison.OrdinalIgnoreCase))
        {
            const string why = "l'accesso a ChatGPT è scaduto o è stato revocato: accedi di nuovo dalle impostazioni di Aurora";
            Pause(TimeSpan.FromMinutes(10), why);
            return Named(new ChatGptSignedOut(why), shown, detail);
        }
        if (code.Contains("usage_not_included", StringComparison.OrdinalIgnoreCase) || code.Contains("not_eligible", StringComparison.OrdinalIgnoreCase))
        {
            var why = $"il piano ChatGPT{planName} non permette questo uso: risponde Gemini";
            Pause(TimeSpan.FromHours(6), why);
            return Named(new LlmException("ChatGPT plan not eligible: " + detail, userMessage: why), shown, detail);
        }
        if (status is 400 or 404 && model is not null && detail.Contains("model", StringComparison.OrdinalIgnoreCase))
            return Named(new ModelUnavailable($"ChatGPT model '{model}' is not available: {detail}"), shown, detail);
        if (status == 403)
        {
            var why = "ChatGPT ha rifiutato la richiesta (403): risponde Gemini";
            Pause(TimeSpan.FromMinutes(30), why);
            return Named(new LlmException("ChatGPT refused the request (403): " + detail, userMessage: why), shown, detail);
        }
        return Named(new LlmException($"ChatGPT error {status}: {detail}", retryable: status >= 500 || status == 0), shown, detail);
    }

    /// <summary>When the limit resets: "resets_at" (Unix seconds) or "resets_in_seconds" in the error.</summary>
    private static TimeSpan? ResetAfter(JsonObject? error)
    {
        if (error is null) return null;
        if (error["resets_at"] is JsonValue at && at.TryGetValue<long>(out var unix) && unix > 0)
        {
            var left = DateTimeOffset.FromUnixTimeSeconds(unix) - DateTimeOffset.UtcNow;
            return left > TimeSpan.Zero ? left : TimeSpan.FromSeconds(30);
        }
        if (error["resets_in_seconds"] is JsonValue s && s.TryGetValue<double>(out var seconds) && seconds > 0) return TimeSpan.FromSeconds(seconds);
        return null;
    }

    public static string PlanName(string plan) => plan.ToLowerInvariant() switch
    {
        "free" => "Free", "go" => "Go", "plus" => "Plus", "pro" => "Pro", "team" or "business" => "Business",
        _ => plan,
    };

    private static string Human(TimeSpan t) => t.TotalMinutes < 1 ? "meno di un minuto"
        : t.TotalHours < 1 ? $"{Math.Ceiling(t.TotalMinutes):0} minuti"
        : t.TotalHours < 48 ? $"circa {Math.Round(t.TotalHours):0} ore"
        : $"circa {Math.Round(t.TotalDays):0} giorni";
}
