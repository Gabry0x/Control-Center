using System.Diagnostics;
using System.Runtime.CompilerServices;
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
public sealed record LlmStreamChunk(string? ContentDelta, IReadOnlyList<LlmToolCall>? ToolCalls, string? FinishReason, string Model, string? RoutedVia, int? Tokens = null);

/// <summary>
/// A client that can be told the current request is a quick one (small talk, "rispondi veloce"): it then gives up on a
/// silent endpoint sooner instead of keeping the phone quiet for the full wait.
/// </summary>
public interface ILlmUrgency
{
    IDisposable Hurry();
}

/// <summary>Streaming version of ILlmClient for token-by-token response processing.</summary>
public interface ILlmStreamingClient
{
    IAsyncEnumerable<LlmStreamChunk> CompleteStreamAsync(IReadOnlyList<JsonObject> messages, JsonArray tools, CancellationToken ct);
}

/// <summary>
/// Inference endpoint settings. Defaults target the official Gemini API through its OpenAI-compatible endpoint, with a
/// (free) Google AI Studio API key; any other OpenAI-compatible server (LM Studio, Ollama, OpenRouter…) works by
/// changing [BaseUrl]. [FallbackModels] are tried when the primary model is unavailable or rate-limited.
/// The API key is never stored here in clear (see JarvisSettingsStore).
/// </summary>
public sealed record LlmSettings(string BaseUrl, string? ApiKey, string Model, IReadOnlyList<string> FallbackModels, TimeSpan Timeout)
{
    public const string GeminiBaseUrl = "https://generativelanguage.googleapis.com/v1beta/openai";

    /// <summary>"-latest" aliases follow Google's current Flash models, so the defaults do not break when a model is retired.</summary>
    public static LlmSettings Default => new(GeminiBaseUrl, null, "gemini-flash-latest", new[] { "gemini-flash-lite-latest", "gemini-2.5-flash" }, TimeSpan.FromSeconds(60))
    {
        ReasoningEffort = "low",
    };

    /// <summary>
    /// OpenAI "reasoning_effort" (none/minimal/low/medium/high) or null to leave the model's default. Gemini maps it to
    /// its thinking level: "low" keeps tool use reliable without seconds of hidden reasoning before every answer.
    /// </summary>
    public string? ReasoningEffort { get; init; }

    public bool IsGemini => BaseUrl.Contains("generativelanguage.googleapis.com", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Qwen3-family models "think" before answering unless told not to: for a voice assistant that doubles or triples
    /// the latency and the reasoning must never be spoken. "/no_think" is the documented soft switch.
    /// </summary>
    public bool DisableThinking { get; init; } = true;

    /// <summary>
    /// Sampling temperature: low keeps tool arguments exact, the variety of the wording comes from the prompt.
    /// Null = not sent (OpenAI reasoning models accept only their default).
    /// </summary>
    public double? Temperature { get; init; } = 0.4;

    /// <summary>
    /// Backup endpoint (the user's own OpenAI key) used only when this one has run out of quota or is rate-limited:
    /// one key, one model, no rotation. Null = no backup.
    /// </summary>
    public LlmSettings? Backup { get; init; }

    public const string OpenAiBaseUrl = "https://api.openai.com/v1";
    /// <summary>
    /// FreeLLMAPI (github.com/tashfeenahmed/freellmapi) running on this PC: one endpoint over the user's own free-tier keys.
    /// The Windows/macOS desktop app listens on 127.0.0.1:31415 (Docker and server installs use 3001).
    /// </summary>
    public const string FreeLlmApiBaseUrl = "http://127.0.0.1:31415/v1";
    /// <summary>Default written by 2.8.2, which only fits Docker installs: moved to the desktop app's address.</summary>
    public const string OldFreeLlmApiBaseUrl = "http://localhost:3001/v1";
    /// <summary>FreeLLMAPI's router picks the best available model for each request.</summary>
    public const string FreeLlmApiModel = "auto";

    /// <summary>Settings for the FreeLLMAPI backup: the router does its own model fallover, key tracking and cooldowns.</summary>
    public static LlmSettings FreeLlmApiBackup(string? baseUrl, string apiKey, string? model, TimeSpan timeout) =>
        new(string.IsNullOrWhiteSpace(baseUrl) ? FreeLlmApiBaseUrl : baseUrl.Trim(), apiKey,
            string.IsNullOrWhiteSpace(model) ? FreeLlmApiModel : model.Trim(), Array.Empty<string>(), timeout)
        {
            ReasoningEffort = null,
            AllowModelOverride = false,
            Name = "FreeLLMAPI",
            // Waiting 50 s for "auto" failed when the router's first pick was a provider that stays silent: FreeLLMAPI
            // waits up to 60 s for each one before failing over. Now "auto" gets RouterAutoWait, then the router's ready
            // models are asked one by one with RouterModelWait each (see RouterPlan), within RouterBudget overall.
            FirstTokenTimeout = TimeSpan.FromSeconds(20),
            Timeout = timeout < TimeSpan.FromSeconds(90) ? TimeSpan.FromSeconds(90) : timeout,
            RouterManagesLimits = true,
        };

    /// <summary>Router only: longest wait for the first word from its own pick ("auto").</summary>
    public TimeSpan RouterAutoWait { get; init; } = TimeSpan.FromSeconds(20);
    /// <summary>Router only: longest wait for the first word from each specific model tried after "auto".</summary>
    public TimeSpan RouterModelWait { get; init; } = TimeSpan.FromSeconds(12);
    /// <summary>Router only: no new attempt starts after this long (the phone must not stay silent for minutes).</summary>
    public TimeSpan RouterBudget { get; init; } = TimeSpan.FromSeconds(55);
    /// <summary>Router only: same, for quick requests ("ciao", "rispondi veloce").</summary>
    public TimeSpan RouterQuickBudget { get; init; } = TimeSpan.FromSeconds(22);
    /// <summary>Router only: specific models tried after "auto" at most.</summary>
    public int RouterMaxModels { get; init; } = 4;
    /// <summary>Router only: how long a specific model that failed is skipped.</summary>
    public TimeSpan RouterFailureMemory { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Backup in parallel: when this endpoint has not started answering after this long, the backup is asked too and the
    /// first one that answers is used (the other request is cancelled). Null = the backup only after a failure. Set only
    /// for a free backup (FreeLLMAPI): a paid one (OpenAI) is never asked "just in case".
    /// </summary>
    public TimeSpan? HedgeAfter { get; init; }
    /// <summary>Same, for quick requests ("ciao", "rispondi veloce"): the answer is expected within a second or two.</summary>
    public TimeSpan HedgeQuickAfter { get; init; } = TimeSpan.FromSeconds(3.5);
    /// <summary>Same, for requests that think first (Deep tier, reasoning effort medium/high): silence is normal longer.</summary>
    public TimeSpan HedgeDeepAfter { get; init; } = TimeSpan.FromSeconds(14);

    /// <summary>Name of this endpoint in messages to the user ("Gemini", "OpenAI", "FreeLLMAPI").</summary>
    public string Name { get; init; } = "AI";

    /// <summary>Name shown to the user: the official Gemini endpoint is "Gemini" even when not named explicitly.</summary>
    public string Label => Name == "AI" && IsGemini ? "Gemini" : Name;

    /// <summary>
    /// A router (FreeLLMAPI) tracks its providers' limits and cooldowns itself: no local cooldown of its model ("auto"),
    /// which would refuse requests for seconds without even asking it.
    /// </summary>
    public bool RouterManagesLimits { get; init; }
    public const string DefaultOpenAiModel = "gpt-5-mini";

    /// <summary>Settings for the OpenAI backup with the user's key and <paramref name="model"/>.</summary>
    public static LlmSettings OpenAiBackup(string apiKey, string? model, TimeSpan timeout)
    {
        var m = string.IsNullOrWhiteSpace(model) ? DefaultOpenAiModel : model.Trim();
        var reasoning = IsOpenAiReasoningModel(m);
        return new LlmSettings(OpenAiBaseUrl, apiKey, m, Array.Empty<string>(), timeout)
        {
            // GPT-5 / o-series reject a custom temperature and accept reasoning_effort; older chat models the opposite.
            Temperature = reasoning ? null : 0.4,
            ReasoningEffort = reasoning ? "low" : null,
            AllowModelOverride = false,
            Name = "OpenAI",
            FirstTokenTimeout = TimeSpan.FromSeconds(25),
        };
    }

    public static bool IsOpenAiReasoningModel(string model) =>
        System.Text.RegularExpressions.Regex.IsMatch(model, @"^(?:gpt-5|o\d)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>False for the backup: the per-request model choice (a Gemini model) means nothing there.</summary>
    public bool AllowModelOverride { get; init; } = true;

    /// <summary>
    /// Streaming only: longest wait for the first piece of the answer, and then between two pieces. A healthy endpoint
    /// starts answering in a few seconds; one that is silent this long is overloaded or stuck, and waiting the whole
    /// <see cref="Timeout"/> (then retrying, then trying the next model) left the phone in silence for minutes.
    /// </summary>
    public TimeSpan FirstTokenTimeout { get; init; } = TimeSpan.FromSeconds(15);
}

/// <summary>
/// One tool call. [Extra] is the provider's "extra_content" (Gemini 3 puts the call's thought signature there): it must
/// be sent back unchanged with the call in the history, or the next request is rejected.
/// </summary>
public sealed record LlmToolCall(string Id, string Name, string Arguments, JsonObject? Extra = null);

/// <summary>One assistant turn. [Message] is the raw assistant message, replayed as-is in the history.</summary>
public sealed record LlmReply(string? Content, IReadOnlyList<LlmToolCall> ToolCalls, JsonObject Message, string Model, string? RoutedVia, int? Tokens = null);

public class LlmException(string message, bool retryable = false, string? userMessage = null) : Exception(message)
{
    public bool Retryable { get; } = retryable;
    /// <summary>Short Italian explanation for the user, when the technical message is not suitable.</summary>
    public string? UserMessage { get; } = userMessage;
    /// <summary>HTTP status the endpoint answered with (null: no answer at all, a timeout or a broken stream).</summary>
    public int? Status { get; internal set; }
    /// <summary>The endpoint's own error text, as it sent it.</summary>
    public string? Detail { get; internal set; }
    /// <summary>Endpoint that failed ("Gemini", "FreeLLMAPI"…).</summary>
    public string? Endpoint { get; internal set; }

    /// <summary>
    /// What really happened, short, for the user and the diagnostics log: "429 You exceeded your current quota…",
    /// "nessuna risposta entro 15 s", "non raggiungibile (Connection refused)".
    /// </summary>
    public string Brief(int max = 160)
    {
        static string Clip(string t, int n) { t = System.Text.RegularExpressions.Regex.Replace(t, @"\s+", " ").Trim(); return t.Length > n ? t[..n].TrimEnd() + "…" : t; }
        if (Status is { } code) return string.IsNullOrWhiteSpace(Detail) ? $"errore {code}" : $"errore {code}: {Clip(Detail!, max)}";
        if (!string.IsNullOrWhiteSpace(Detail)) return Clip(Detail!, max);
        return Clip(Message, max);
    }
}

/// <summary>
/// 429. <see cref="Exhausted"/> = the quota is used up ("Resource has been exhausted", a router's "All models exhausted"):
/// retrying the same model before <see cref="ResetAfter"/> is pointless and only adds seconds of silence.
/// </summary>
internal sealed class RateLimited(string message, TimeSpan retryAfter, bool exhausted = false, TimeSpan? resetAfter = null, string? userMessage = null, bool missingKey = false)
    : LlmException(message, retryable: !exhausted, userMessage)
{
    /// <summary>The endpoint has no usable API key for the model: waiting does not help, a key must be added.</summary>
    public bool MissingKey { get; } = missingKey;
    public TimeSpan RetryAfter { get; } = retryAfter;
    public bool Exhausted { get; } = exhausted;
    public TimeSpan? ResetAfter { get; } = resetAfter;
}

internal sealed class ModelUnavailable(string message) : LlmException(message);
/// <summary>The model refused the reasoning_effort sent: the request is repeated without it.</summary>
internal sealed class EffortRejected(string message) : LlmException(message, retryable: true);

/// <summary>The endpoint could not be reached at all (no connection, DNS): the backup can take over.</summary>
internal sealed class EndpointUnreachable(string message) : LlmException(message);

/// <summary>The backup was asked too and failed as well: both real errors are kept for the diagnostics.</summary>
public sealed class BackupFailedException(string message, string userMessage, LlmException primary, LlmException backup)
    : LlmException(message, userMessage: userMessage)
{
    public LlmException Primary { get; } = primary;
    public LlmException Backup { get; } = backup;
}

/// <summary>
/// The endpoint did not answer in time. With a backup configured it takes over at once: retrying the same overloaded
/// endpoint, or its other models, only multiplies the wait.
/// </summary>
internal sealed class TimedOut(string message) : LlmException(message, retryable: true,
    userMessage: "il servizio AI non ha risposto in tempo, probabilmente è sovraccarico. Riprova tra poco");

/// <summary>Chat completion with tools. Implementations must be safe to swap (another router, a local model…).</summary>
public interface ILlmClient
{
    Task<LlmReply> CompleteAsync(IReadOnlyList<JsonObject> messages, JsonArray tools, CancellationToken ct);
}

/// <summary>
/// OpenAI Chat Completions client (works with the Gemini API, LM Studio, Ollama's /v1, OpenRouter, OpenAI…). Handles rate limits
/// (429, honouring Retry-After up to 5 s), server errors and unknown models by moving to the next model in the chain.
/// One pooled HttpClient keeps the connection to the endpoint alive between requests (no TCP/TLS handshake per turn).
/// </summary>
public sealed class OpenAiCompatibleClient(Func<LlmSettings> settings, HttpMessageHandler? handler = null) : ILlmClient, ILlmStreamingClient, ILlmModelScope, ILlmUrgency
{
    private static readonly AsyncLocal<string?> ModelOverride = new();
    private static readonly AsyncLocal<bool> Urgent = new();

    /// <summary>Marks the requests of the current async flow as quick ones (shorter waits on a router backup).</summary>
    public IDisposable Hurry()
    {
        var previous = Urgent.Value;
        Urgent.Value = true;
        return new Restore(() => Urgent.Value = previous);
    }
    private static readonly AsyncLocal<string?> EffortOverride = new();
    /// <summary>"model|effort" pairs the endpoint refused: that effort is no longer sent to that model.</summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> _effortRejected = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Uses <paramref name="model"/> (then the usual fallbacks) for the requests of the current async flow.</summary>
    public IDisposable Use(string model) => Use(model, null);

    /// <summary>
    /// Same, with <paramref name="effort"/> as reasoning_effort for that model (e.g. "none" for small talk: no hidden
    /// reasoning before the first word). A model that refuses the value gets its default from then on.
    /// </summary>
    public IDisposable Use(string model, string? effort)
    {
        var (previousModel, previousEffort) = (ModelOverride.Value, EffortOverride.Value);
        ModelOverride.Value = model;
        EffortOverride.Value = effort;
        return new Restore(() => { ModelOverride.Value = previousModel; EffortOverride.Value = previousEffort; });
    }

    private string? Effort(LlmSettings s, string model)
    {
        string? Ok(string? e) => string.IsNullOrWhiteSpace(e) || _effortRejected.ContainsKey(model + "|" + e.Trim().ToLowerInvariant()) ? null : e.Trim().ToLowerInvariant();
        var wanted = s.AllowModelOverride && EffortOverride.Value is { Length: > 0 } o && string.Equals(model, ModelOverride.Value, StringComparison.OrdinalIgnoreCase) ? o : null;
        return Ok(wanted) ?? Ok(s.ReasoningEffort);
    }

    /// <summary>
    /// A 400 while a reasoning_effort was sent is taken as a refusal of that effort: Gemini often answers only "Request
    /// contains an invalid argument" (e.g. "none" on models that always think). The request is repeated with the next
    /// effort (the configured one, then none at all) before giving up on the model.
    /// </summary>
    private LlmException Rejected(LlmException e, LlmSettings s, string model, HttpStatusCode status)
    {
        if (status != HttpStatusCode.BadRequest || e is ModelUnavailable || e.UserMessage == KeyRejectedMessage) return e;
        if (Effort(s, model) is not { } sent) return e;
        _effortRejected[model + "|" + sent] = true;
        return e as EffortRejected ?? Tag(new EffortRejected($"{model} refused reasoning_effort '{sent}': {e.Message}"), s, e.Status, e.Detail);
    }

    private sealed class Restore(Action undo) : IDisposable { public void Dispose() => undo(); }

    private readonly HttpClient _http = new(handler ?? new SocketsHttpHandler
    {
        PooledConnectionLifetime = TimeSpan.FromMinutes(10),
        PooledConnectionIdleTimeout = TimeSpan.FromMinutes(5),
        KeepAlivePingPolicy = HttpKeepAlivePingPolicy.WithActiveRequests,
        AutomaticDecompression = DecompressionMethods.All,
    }) { Timeout = Timeout.InfiniteTimeSpan };

    private static readonly TimeSpan UsageWait = TimeSpan.FromSeconds(1.5);

    /// <summary>Model that served the last successful request (for diagnostics).</summary>
    public string? LastModel { get; private set; }

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, (DateTimeOffset Until, RateLimited Error)> _cooldown = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Models whose router reported exhausted limits are skipped until their reset time.</summary>
    private List<string> Available(LlmSettings s)
    {
        var now = DateTimeOffset.UtcNow;
        var all = Models(s);
        var ready = all.Where(m => !_cooldown.TryGetValue(CoolKey(s, m), out var c) || c.Until <= now).ToList();
        if (ready.Count > 0) return ready;
        var soonest = all.Select(m => _cooldown[CoolKey(s, m)]).OrderBy(c => c.Until).First();
        var wait = soonest.Until - now;
        // Not asked again before the reset: the error is the one it gave last time, with its real code and text.
        throw Tag(new RateLimited(soonest.Error.Message, TimeSpan.Zero, exhausted: true, wait,
            soonest.Error.MissingKey ? soonest.Error.UserMessage : RateLimitMessage(s, wait, soonest.Error), soonest.Error.MissingKey),
            s, soonest.Error.Status, soonest.Error.Detail);
    }

    private static string CoolKey(LlmSettings s, string model) => s.BaseUrl.TrimEnd('/') + "|" + model;

    private void Cool(LlmSettings s, string model, RateLimited e)
    {
        if (e.Exhausted && !s.RouterManagesLimits) _cooldown[CoolKey(s, model)] = (DateTimeOffset.UtcNow + (e.ResetAfter ?? TimeSpan.FromSeconds(30)), e);
    }

    private static T Tag<T>(T e, LlmSettings s, int? status, string? detail) where T : LlmException
    {
        e.Endpoint = s.Label;
        e.Status = status;
        e.Detail = detail;
        return e;
    }

    /// <summary>
    /// A 429. Only Gemini's own answer is described as Gemini's free-tier limit; anything else is named by its endpoint,
    /// and the real code and text always follow (a router's 429 is not "Gemini's quota").
    /// </summary>
    internal static string RateLimitMessage(LlmSettings s, TimeSpan? reset, LlmException? cause = null)
    {
        var when = reset is { } r && r > TimeSpan.Zero ? $" Riprova tra circa {Math.Max(1, (int)Math.Ceiling(r.TotalSeconds))} secondi." : "";
        var what = s.IsGemini
            ? "Gemini ha rifiutato la richiesta: limite di richieste raggiunto (il piano gratuito ha un tetto al minuto e al giorno per ogni modello)"
            : $"{(s.Label == "AI" ? "il servizio AI" : s.Label)} ha rifiutato la richiesta: limite di richieste raggiunto";
        var real = cause is null ? "" : $" Risposta: {cause.Brief(120)}.";
        return what + "." + real + when + " Puoi scegliere un altro modello nelle impostazioni di Aurora. I comandi comuni funzionano comunque.";
    }

    internal static string MissingKeyMessage(LlmSettings s, string model) => s.RouterManagesLimits
        ? $"{s.Label} non ha una chiave utilizzabile per il modello «{model}»: aggiungi o riattiva le chiavi dei provider nella dashboard di {s.Label}. I comandi comuni funzionano comunque."
        : $"Il servizio AI non ha una chiave API utilizzabile per il modello «{model}». Inserisci la chiave nelle impostazioni di Aurora" +
          " (per Gemini: aistudio.google.com/apikey). I comandi comuni funzionano comunque.";

    internal const string KeyRejectedMessage =
        "la chiave API è stata rifiutata. Controlla la chiave nelle impostazioni di Aurora (per Gemini creala gratis su aistudio.google.com/apikey).";

    /// <summary>Endpoint that served the last successful request: "primary" or "backup".</summary>
    public string? LastEndpoint { get; private set; }

    /// <summary>
    /// Why the last request left the primary for the backup ("Gemini errore 429: …"), null when the primary answered.
    /// Shown in the app's diagnostics log.
    /// </summary>
    public string? LastFallback { get; private set; }

    private void Served(string endpoint, LlmSettings s, LlmException? primaryFailure)
    {
        LastEndpoint = endpoint;
        var fallback = primaryFailure is null ? null
            : $"{s.Label} {primaryFailure.Brief()} → risposto da {s.Backup!.Label}{(s.Backup.RouterManagesLimits && LastModel is { Length: > 0 } m ? $" ({m})" : "")}";
        // ChatGPT was skipped or failed first: the log says why, then where the answer came from.
        LastFallback = SkippedChatGpt.Value is not { } skipped ? fallback
            : fallback is null ? $"{skipped} → risposto da {s.Label}" : $"{skipped} → {fallback}";
    }

    // ── ChatGPT first (the user's ChatGPT plan) ─────────────────────────────────────────────────────────────────
    // When the user has signed in to ChatGPT, every request goes there first. If ChatGPT cannot answer now (plan limit
    // reached, login expired, too slow, offline) the request continues exactly as before: Gemini, then the FreeLLMAPI
    // backup (also in parallel when Gemini is slow). ChatGPT pauses itself until its limit resets, so the following
    // requests do not wait for it.

    /// <summary>ChatGPT through the user's plan, asked before everything else when signed in. Null = not used.</summary>
    public ChatGptClient? ChatGpt { get; set; }

    /// <summary>
    /// Why ChatGPT did not answer the current request ("ChatGPT errore 429: …"), for the diagnostics log. A plain field,
    /// not an AsyncLocal: a value set inside a streaming answer would not survive to its later steps.
    /// </summary>
    private readonly StrongBox<string?> SkippedChatGpt = new();

    /// <summary>The kind of the current request, from the scope set by Aurora (quick small talk, deep reasoning).</summary>
    private static AiTier CurrentTier => Urgent.Value ? AiTier.Quick : EffortOverride.Value is "medium" or "high" ? AiTier.Deep : AiTier.Normal;

    /// <summary>ChatGPT is signed in and switched on but paused (limit, slow): the log says so.</summary>
    private void NoteChatGptPause()
    {
        SkippedChatGpt.Value = ChatGpt is { Enabled: true, Paused: true } gpt ? "ChatGPT in pausa (" + gpt.PauseReason + ")" : null;
    }

    private void ServedByChatGpt(string? model)
    {
        LastEndpoint = "chatgpt";
        LastFallback = null;
        LastHedged = false;
        if (model is not null) LastModel = model;
    }

    private static string ChatGptBrief(LlmException e) => "ChatGPT " + e.Brief();

    /// <summary>
    /// Asks the user (on the phone) whether a request with sensitive data may go to an online model other than ChatGPT
    /// (Gemini, FreeLLMAPI or any other): the text explains why. True = go on. Null = no check.
    /// </summary>
    public Func<string, CancellationToken, Task<bool>>? ApproveSensitiveFallback { get; set; }

    /// <summary>How strict the check is (<see cref="SensitiveData.Strict"/>, Broad, Off) and whether a yes counts for the whole conversation.</summary>
    public Func<(string Level, bool RememberForConversation)> SensitiveOptions { get; set; } = () => (SensitiveData.Strict, true);

    /// <summary>Requests the user already let through (same sensitive message): not asked again at every tool step.</summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, DateTimeOffset> _sensitiveApproved = new(StringComparer.Ordinal);

    /// <summary>
    /// The request contains sensitive data and is about to leave for an online service that may use it for training
    /// (Gemini's free tier, FreeLLMAPI's providers…): the user decides. ChatGPT (training switched off by the user) and
    /// a model running on the PC or the home network are not asked about.
    /// </summary>
    private async Task GuardSensitiveAsync(IReadOnlyList<JsonObject> messages, CancellationToken ct)
    {
        if (ApproveSensitiveFallback is not { } approve) return;
        var s = settings();
        if (StaysAtHome(s) && (s.Backup is null || StaysAtHome(s.Backup))) return;
        var (level, rememberConversation) = SensitiveOptions();
        if (SensitiveData.InUserMessages(messages, level) is not { } found) return;
        // A yes counts for this conversation (identified by its first user message) or, if not, for this message only
        // (the tool steps of the same request are not asked again).
        var scope = rememberConversation
            ? "conv:" + (messages.FirstOrDefault(m => m["role"]?.ToString() == "user")?["content"]?.ToString() ?? found.Text)
            : "msg:" + found.Text;
        var key = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(scope)));
        var now = DateTimeOffset.UtcNow;
        if (_sensitiveApproved.TryGetValue(key, out var until) && until > now) return;
        foreach (var old in _sensitiveApproved.Where(kv => kv.Value <= now).Select(kv => kv.Key).ToList()) _sensitiveApproved.TryRemove(old, out _);
        var targets = s.Backup is { } b ? $"{s.Label} o {b.Label}" : s.Label;
        var skippedChatGpt = ChatGpt is { Enabled: true };
        var why = SkippedChatGpt.Value is { } skipped ? skipped.Replace("ChatGPT ", "", StringComparison.Ordinal) : "non disponibile";
        var question = (skippedChatGpt ? $"ChatGPT non può rispondere ora ({why}). " : "") +
                       $"La richiesta contiene {found.What}: la mando a {targets}? Questo servizio potrebbe usare i dati per addestrare l'AI.";
        if (!await approve(question, ct))
            throw new LlmException("Sensitive request not sent: the user did not approve it",
                userMessage: skippedChatGpt
                    ? $"mi sono fermata: la richiesta contiene {found.What} e ChatGPT non è disponibile, quindi non l'ho mandata ad altri servizi. Riprova quando ChatGPT torna disponibile"
                    : $"mi sono fermata: la richiesta contiene {found.What}, quindi non l'ho mandata a {targets}");
        _sensitiveApproved[key] = now + (rememberConversation ? TimeSpan.FromHours(6) : TimeSpan.FromMinutes(15));
    }

    /// <summary>The endpoint is on this PC or the home network (Ollama and similar): nothing goes online.</summary>
    private static bool StaysAtHome(LlmSettings s)
    {
        if (!Uri.TryCreate(s.BaseUrl, UriKind.Absolute, out var url)) return false;
        if (url.IsLoopback || url.Host.EndsWith(".local", StringComparison.OrdinalIgnoreCase)) return true;
        if (!System.Net.IPAddress.TryParse(url.Host, out var ip) || ip.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork) return false;
        var b = ip.GetAddressBytes();
        return b[0] == 10 || (b[0] == 192 && b[1] == 168) || (b[0] == 172 && b[1] >= 16 && b[1] <= 31);
    }

    /// <summary>The primary endpoint failed and a backup is configured: switch to it.</summary>
    /// <remarks>
    /// Any failure, not only a quota: a 429, a 5xx, a timeout, no connection, but also a 400, an unknown model or a refused
    /// key. Telling 429s apart from the rest guessed wrong too often (a generic Gemini 400 left the user without an
    /// answer while the backup was idle); the primary's real error is kept in <see cref="LastFallback"/> and shown in the
    /// app's diagnostics, so a key or model that needs fixing is still visible.
    /// </remarks>
    private static bool UseBackup(LlmSettings s, LlmException e) => s.Backup is not null;

    public async Task<LlmReply> CompleteAsync(IReadOnlyList<JsonObject> messages, JsonArray tools, CancellationToken ct)
    {
        messages = SensitiveData.RedactForModel(messages);
        NoteChatGptPause();
        if (ChatGpt is { Ready: true } gpt)
        {
            try
            {
                var content = new StringBuilder();
                IReadOnlyList<LlmToolCall> calls = Array.Empty<LlmToolCall>();
                string? model = null;
                int? tokens = null;
                await foreach (var chunk in gpt.StreamAsync(messages, tools, CurrentTier, ct))
                {
                    content.Append(chunk.ContentDelta);
                    if (chunk.ToolCalls is { Count: > 0 } tc) calls = tc;
                    model = chunk.Model;
                    tokens = chunk.Tokens ?? tokens;
                }
                var text = content.Length > 0 ? content.ToString() : null;
                var message = new JsonObject { ["role"] = "assistant", ["content"] = text };
                if (calls.Count > 0) message["tool_calls"] = SerializeCalls(calls);
                ServedByChatGpt(model);
                return new LlmReply(text, calls, message, model ?? "chatgpt", "chatgpt", tokens);
            }
            catch (LlmException e) { SkippedChatGpt.Value = ChatGptBrief(e); }
        }
        await GuardSensitiveAsync(messages, ct);
        var s = settings();
        try
        {
            var reply = await CompleteWithAsync(s, messages, tools, ct);
            Served("primary", s, null);
            return reply;
        }
        catch (LlmException e) when (UseBackup(s, e))
        {
            try
            {
                var reply = await CompleteWithAsync(s.Backup!, messages, tools, ct);
                Served("backup", s, e);
                return reply;
            }
            catch (LlmException b) { throw BackupFailed(s, e, b); }
        }
    }

    /// <summary>
    /// Both failed: the user hears each endpoint's real answer (code and text), not a guess such as "quota exhausted",
    /// and what to check on the backup for that kind of failure.
    /// </summary>
    private static BackupFailedException BackupFailed(LlmSettings s, LlmException primary, LlmException backup)
    {
        var b = s.Backup!;
        var hint = backup switch
        {
            EndpointUnreachable => b.RouterManagesLimits ? $"Controlla che {b.Label} sia avviato sul PC." : "Controlla la connessione a internet.",
            TimedOut when b.RouterManagesLimits => $"Nessun modello di {b.Label} ha risposto in tempo: nella sua dashboard controlla che i provider abbiano chiavi attive (Keys → Test) e guarda i log delle richieste.",
            TimedOut => $"{b.Label} non ha risposto in tempo: riprova tra poco.",
            RateLimited { MissingKey: true } => backup.UserMessage!,
            _ when backup.UserMessage == KeyRejectedMessage => $"Controlla la chiave di {b.Label} nelle impostazioni di Aurora.",
            _ when b.RouterManagesLimits => $"Il dettaglio è nei log di {b.Label}.",
            _ => $"Controlla la riserva {b.Label} nelle impostazioni di Aurora.",
        };
        return new BackupFailedException(
            $"{s.Label}: {primary.Message} — {b.Label} backup failed too: {backup.Message}",
            $"{s.Label} non ha risposto ({primary.Brief(100)}) e anche la riserva {b.Label} ha fallito ({backup.Brief(220)}). {hint}",
            primary, backup);
    }

    private async Task<LlmReply> CompleteWithAsync(LlmSettings s, IReadOnlyList<JsonObject> messages, JsonArray tools, CancellationToken ct)
    {
        if (s.RouterManagesLimits) return await RouterCompleteAsync(s, messages, tools, ct);
        LlmException? last = null;
        foreach (var model in Available(s))
        {
            var effortRetries = 0;
            for (var attempt = 0; attempt < 2; attempt++)
            {
                try
                {
                    var reply = await SendAsync(s, model, messages, tools, ct);
                    LastModel = reply.Model;
                    return reply;
                }
                catch (RateLimited e) when (e.Exhausted) { last = e; Cool(s, model, e); break; } // no capacity: next model, no retry
                catch (TimedOut) when (s.Backup is not null) { throw; }                       // the backup answers sooner
                catch (TimedOut e) { last = e; break; }                                       // next model, no retry of a stuck one
                catch (EffortRejected e) when (effortRetries++ < 2) { last = e; attempt--; }    // same model, next effort
                catch (LlmException e) when (e.Retryable)
                {
                    last = e;
                    if (attempt == 0 && e is not EffortRejected) await Task.Delay(e is RateLimited r ? r.RetryAfter : TimeSpan.FromMilliseconds(600), ct);
                }
                catch (ModelUnavailable e) { last = e; break; } // next model
            }
        }
        throw last ?? new LlmException("No model configured");
    }

    private static List<string> Models(LlmSettings s) =>
        new[] { (s.AllowModelOverride ? ModelOverride.Value : null) ?? s.Model, s.Model }.Concat(s.FallbackModels).Where(m => !string.IsNullOrWhiteSpace(m)).Distinct().ToList();

    /// <summary>Tokens of one call (sent + answer, thinking included) as the service reports them, null when it says nothing.</summary>
    internal static int? TotalTokens(JsonNode? usage)
    {
        if (usage is not JsonObject u) return null;
        static int? Int(JsonNode? n) => n is JsonValue v && v.TryGetValue<int>(out var i) && i >= 0 ? i : null;
        if ((Int(u["total_tokens"]) ?? 0) is var total and > 0) return total;
        var sum = (Int(u["prompt_tokens"]) ?? Int(u["input_tokens"]) ?? 0) + (Int(u["completion_tokens"]) ?? Int(u["output_tokens"]) ?? 0);
        return sum > 0 ? sum : null;
    }

    /// <summary>Services known to accept "stream_options": an unknown field could make another server refuse the request.</summary>
    private static bool ReportsStreamUsage(LlmSettings s) =>
        s.IsGemini || s.RouterManagesLimits || s.BaseUrl.Contains("api.openai.com", StringComparison.OrdinalIgnoreCase);

    private JsonObject Body(LlmSettings s, string model, IReadOnlyList<JsonObject> messages, JsonArray tools, bool stream)
    {
        var body = new JsonObject
        {
            ["model"] = model,
            ["messages"] = new JsonArray(PrepareMessages(s, model, messages).Select(m => (JsonNode)m).ToArray()),
            ["stream"] = stream,
        };
        if (stream && ReportsStreamUsage(s)) body["stream_options"] = new JsonObject { ["include_usage"] = true };
        if (s.Temperature is { } temperature) body["temperature"] = temperature;
        var offered = s.IsGemini ? GeminiTools.Sanitize(tools) : tools.DeepClone().AsArray();
        if (offered.Count > 0) { body["tools"] = offered; body["tool_choice"] = "auto"; }
        if (Effort(s, model) is { } effort) body["reasoning_effort"] = effort;
        return body;
    }

    /// <summary>
    /// Adds the "/no_think" switch to the system prompt of thinking models (Qwen3 family) and sends an empty string
    /// instead of a null content (assistant turns with only tool calls): Ollama rejects null with
    /// "400 invalid message content type: nil". Gemini gets the standard null instead (an empty text part is invalid there).
    /// </summary>
    public static IEnumerable<JsonObject> PrepareMessages(LlmSettings s, string model, IReadOnlyList<JsonObject> messages)
    {
        var noThink = s.DisableThinking && IsThinkingModel(model);
        for (var i = 0; i < messages.Count; i++)
        {
            var m = messages[i].DeepClone().AsObject();
            if (m["content"] is null && !s.IsGemini) m["content"] = "";
            // Gemini's thought signatures ("extra_content" on tool calls) are only understood by Gemini: a history
            // continued on another endpoint (the OpenAI backup) would be rejected with them.
            if (!s.IsGemini && m["tool_calls"] is JsonArray calls)
                foreach (var c in calls.OfType<JsonObject>()) c.Remove("extra_content");
            // Gemini 3 rejects (400 "Function call is missing a thought signature") any replayed functionCall without one:
            // calls that never had it (read from text, history from another backend or an older version) get the
            // documented placeholder instead of failing the whole request.
            if (s.IsGemini && m["tool_calls"] is JsonArray geminiCalls)
                foreach (var c in geminiCalls.OfType<JsonObject>())
                    if (!HasThoughtSignature(c))
                        c["extra_content"] = new JsonObject { ["google"] = new JsonObject { ["thought_signature"] = SkipSignature } };
            if (noThink && i == 0 && m["role"]?.ToString() == "system" && m["content"] is JsonValue v && v.TryGetValue<string>(out var text) && !text.Contains("/no_think"))
                m["content"] = text + "\n/no_think";
            yield return m;
        }
    }

    internal const string SkipSignature = "skip_thought_signature_validator";

    private static bool HasThoughtSignature(JsonObject call) =>
        call["extra_content"]?["google"]?["thought_signature"] is JsonValue v && v.TryGetValue<string>(out var sig) && !string.IsNullOrEmpty(sig);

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
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw NoAnswer(s, model, s.Timeout); }
        catch (HttpRequestException e) { throw Unreachable(s, e); }

        using (res)
        {
            string text;
            try { text = await res.Content.ReadAsStringAsync(timeout.Token); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw NoAnswer(s, model, s.Timeout); }
            if (!res.IsSuccessStatusCode) throw Rejected(Failure(s, res, text, model), s, model, res.StatusCode);
            return Parse(text, model, res.Headers.TryGetValues("X-Routed-Via", out var via) ? via.FirstOrDefault() : null);
        }
    }

    private static TimedOut NoAnswer(LlmSettings s, string model, TimeSpan after, string? what = null) =>
        Tag(new TimedOut(what ?? $"The AI did not answer within {after.TotalSeconds:0} s"), s, null, $"nessuna risposta da {model} entro {after.TotalSeconds:0} s");

    private static EndpointUnreachable Unreachable(LlmSettings s, HttpRequestException e) =>
        Tag(new EndpointUnreachable($"AI endpoint unreachable at {s.BaseUrl} ({e.Message}). Check the internet connection and the Aurora endpoint."),
            s, null, $"{s.BaseUrl} non raggiungibile ({e.Message})");

    private static LlmException Failure(LlmSettings s, HttpResponseMessage res, string body, string model)
    {
        var detail = ErrorMessage(body) ?? res.ReasonPhrase ?? "";
        return Tag(FailureOf(s, res, detail, model), s, (int)res.StatusCode, detail);
    }

    private static LlmException FailureOf(LlmSettings s, HttpResponseMessage res, string detail, string model)
    {
        return res.StatusCode switch
        {
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden =>
                new LlmException($"The AI endpoint refused the API key ({(int)res.StatusCode}): {detail}", userMessage: KeyRejectedMessage),
            // Gemini answers 400 "API key not valid" (not 401) for a wrong key.
            HttpStatusCode.BadRequest when System.Text.RegularExpressions.Regex.IsMatch(detail, @"api[ _-]?key", System.Text.RegularExpressions.RegexOptions.IgnoreCase) =>
                new LlmException($"The AI endpoint refused the API key: {detail}", userMessage: KeyRejectedMessage),
            HttpStatusCode.TooManyRequests => RateLimit(s, res, model, detail),
            // A reasoning_effort the model does not support ("minimal"/"none" on some Gemini versions): retried without it.
            HttpStatusCode.BadRequest when System.Text.RegularExpressions.Regex.IsMatch(detail, @"reasoning|thinking", System.Text.RegularExpressions.RegexOptions.IgnoreCase) =>
                new EffortRejected($"{model} refused the reasoning effort: {detail}"),
            HttpStatusCode.NotFound or HttpStatusCode.BadRequest when detail.Contains("model", StringComparison.OrdinalIgnoreCase) =>
                new ModelUnavailable($"Model '{model}' is not available: {detail}"),
            // Some routers answer 5xx (not 429) when no route has a usable key: same handling, no pointless retries.
            >= HttpStatusCode.InternalServerError when RouterExhausted(detail) => RateLimit(s, res, model, detail),
            >= HttpStatusCode.InternalServerError => new LlmException($"AI server error ({(int)res.StatusCode}) with {model}: {detail}", retryable: true),
            _ => new LlmException($"AI request failed ({(int)res.StatusCode}) with {model}: {detail}"),
        };
    }

    private static RateLimited RateLimit(LlmSettings s, HttpResponseMessage res, string model, string detail)
    {
        var exhausted = RouterExhausted(detail);
        var missingKey = System.Text.RegularExpressions.Regex.IsMatch(detail, @"no candidate model|no usable key|usable provider key", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        // "reset in 30s" (routers) or "Please retry in 23.4s" (Gemini).
        var m = System.Text.RegularExpressions.Regex.Match(detail, @"(?:reset|retry)\D{0,12}?(\d+(?:\.\d+)?)\s*(ms|s|sec|m|min)?", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        TimeSpan? reset = res.Headers.RetryAfter?.Delta;
        if (m.Success && double.TryParse(m.Groups[1].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var n))
            reset = m.Groups[2].Value.ToLowerInvariant() switch { "ms" => TimeSpan.FromMilliseconds(n), "m" or "min" => TimeSpan.FromMinutes(n), _ => TimeSpan.FromSeconds(n) };
        if (missingKey) return new RateLimited($"No usable provider key for {model}: {detail}", TimeSpan.Zero, exhausted: true, reset, MissingKeyMessage(s, model), missingKey: true);
        var cause = new LlmException(detail) { Status = (int)res.StatusCode, Detail = detail };
        return new RateLimited($"Rate limited by {model} ({(int)res.StatusCode}): {detail}", RetryDelay(res), exhausted, reset, RateLimitMessage(s, reset, cause));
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
                calls.Add(new LlmToolCall(c["id"]?.GetValue<string>() ?? "call_" + Guid.NewGuid().ToString("N")[..8], name, args, c["extra_content"] as JsonObject));
            }
        var raw = message["content"] is JsonValue cv && cv.TryGetValue<string>(out var text) ? text : null;
        var content = raw is null ? null : ThinkFilter.StripAll(raw);
        // Some small models write the tool call as text instead of using the tool_calls field.
        if (calls.Count == 0 && content is not null && TextToolCalls.TryExtract(content, out var inline, out var remaining)) { calls.AddRange(inline); content = remaining; }
        var clean = new JsonObject { ["role"] = "assistant", ["content"] = content };
        if (calls.Count > 0) clean["tool_calls"] = SerializeCalls(calls);
        return new LlmReply(content, calls, clean, root["model"]?.GetValue<string>() ?? model, routedVia, TotalTokens(root["usage"]));
    }

    public static JsonArray SerializeCalls(IEnumerable<LlmToolCall> calls) => new(calls.Select(c =>
    {
        var o = new JsonObject { ["id"] = c.Id, ["type"] = "function", ["function"] = new JsonObject { ["name"] = c.Name, ["arguments"] = c.Arguments } };
        if (c.Extra is not null) o["extra_content"] = c.Extra.DeepClone();
        return (JsonNode)o;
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
        messages = SensitiveData.RedactForModel(messages);
        LastHedged = false;
        NoteChatGptPause();
        if (ChatGpt is { Ready: true } gpt)
        {
            var gptClock = Stopwatch.StartNew();
            var gptEmitted = false;
            string? gptModel = null;
            await using (var answer = gpt.StreamAsync(messages, tools, CurrentTier, ct).GetAsyncEnumerator(ct))
            {
                while (true)
                {
                    bool hasNext;
                    // Before the first word Gemini can still take over; after it, the answer is ChatGPT's.
                    try { hasNext = await answer.MoveNextAsync(); }
                    catch (LlmException e) when (!gptEmitted) { SkippedChatGpt.Value = ChatGptBrief(e); break; }
                    if (!gptEmitted) LastFirstChunkMs = gptClock.Elapsed.TotalMilliseconds;
                    if (!hasNext) { ServedByChatGpt(gptModel); yield break; }
                    gptEmitted = true;
                    gptModel = answer.Current.Model ?? gptModel;
                    yield return answer.Current;
                }
            }
        }
        await GuardSensitiveAsync(messages, ct);
        var s = settings();
        if (HedgeDelay(s, out var kind) is { } hedge)
        {
            await foreach (var chunk in HedgedStreamAsync(s, hedge, kind, messages, tools, ct)) yield return chunk;
            yield break;
        }
        LlmException? switchToBackup = null;
        var clock = Stopwatch.StartNew();
        await using (var primary = CompleteStreamWithAsync(s, messages, tools, ct).GetAsyncEnumerator(ct))
        {
            var emitted = false;
            while (true)
            {
                bool hasNext;
                try { hasNext = await primary.MoveNextAsync(); }
                catch (LlmException e) when (!emitted && UseBackup(s, e)) { switchToBackup = e; break; }
                if (!emitted) LastFirstChunkMs = clock.Elapsed.TotalMilliseconds;
                if (!hasNext) { Served("primary", s, null); yield break; }
                emitted = true;
                yield return primary.Current;
            }
        }
        await using var backup = CompleteStreamWithAsync(s.Backup!, messages, tools, ct).GetAsyncEnumerator(ct);
        var backupEmitted = false;
        while (true)
        {
            bool hasNext;
            try { hasNext = await backup.MoveNextAsync(); }
            catch (LlmException b) { throw BackupFailed(s, switchToBackup!, b); }
            if (!backupEmitted) { LastFirstChunkMs = clock.Elapsed.TotalMilliseconds; backupEmitted = true; }
            if (!hasNext) { Served("backup", s, switchToBackup); yield break; }
            yield return backup.Current;
        }
    }

    // ── Backup in parallel (hedging) ────────────────────────────────────────────────────────────────────────────
    // Gemini sometimes stays silent for many seconds (overloaded, long hidden thinking) without failing: the backup was
    // asked only after FirstTokenTimeout, so the user waited for both. Now, when the primary has said nothing after a few
    // seconds, the free backup is asked too and whichever starts answering first is used; the other request is cancelled
    // before anything of it is used, so a tool is never run twice. Fast answers (most of them) never reach the backup.

    /// <summary>The last request was also sent to the backup because the primary was slow to start.</summary>
    public bool LastHedged { get; private set; }

    /// <summary>Milliseconds until the first piece of the last answer (from whichever endpoint answered).</summary>
    public double? LastFirstChunkMs { get; private set; }

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, LatencyWindow> _firstChunk = new(StringComparer.Ordinal);

    /// <summary>
    /// How long the primary may stay silent before the backup is asked too, null = no backup in parallel. It depends on
    /// the kind of request (quick small talk, normal, thinking first) and grows when the primary is usually slower than
    /// that (75th percentile of its recent first answers × 1.3, at most 2.5× the base), so the backup is not asked for
    /// requests the primary would have answered in time.
    /// </summary>
    private TimeSpan? HedgeDelay(LlmSettings s, out string kind)
    {
        kind = Urgent.Value ? "quick" : EffortOverride.Value is "medium" or "high" ? "deep" : "normal";
        if (s.Backup is null || s.HedgeAfter is not { } normal) return null;
        var floor = kind switch { "quick" => s.HedgeQuickAfter, "deep" => s.HedgeDeepAfter, _ => normal };
        if (_firstChunk.TryGetValue(kind, out var window) && window.Percentile(0.75) is { } p75)
        {
            var learned = p75 * 1.3;
            var cap = floor * 2.5;
            if (learned > floor) return learned < cap ? learned : cap;
        }
        return floor;
    }

    private static async Task<(bool Has, LlmException? Error)> Step(IAsyncEnumerator<LlmStreamChunk> e)
    {
        try { return (await e.MoveNextAsync(), null); }
        catch (LlmException x) { return (false, x); }
    }

    /// <summary>Cancels the request that lost the race and releases it once it has stopped, without delaying the winner.</summary>
    private static void Abandon(IAsyncEnumerator<LlmStreamChunk>? e, Task? pending, CancellationTokenSource cts)
    {
        cts.Cancel();
        _ = Task.Run(async () =>
        {
            try { if (pending is not null) await pending; } catch (Exception) { /* cancelled or failed: it lost anyway */ }
            try { if (e is not null) await e.DisposeAsync(); } catch (Exception) { }
            cts.Dispose();
        });
    }

    private async IAsyncEnumerable<LlmStreamChunk> HedgedStreamAsync(LlmSettings s, TimeSpan hedge, string kind, IReadOnlyList<JsonObject> messages, JsonArray tools,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        var clock = Stopwatch.StartNew();
        var primaryCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var backupCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var primary = CompleteStreamWithAsync(s, messages, tools, primaryCts.Token).GetAsyncEnumerator(primaryCts.Token);
        IAsyncEnumerator<LlmStreamChunk>? backup = null;
        Task<(bool Has, LlmException? Error)>? primaryStep = Step(primary), backupStep = null;
        LlmException? primaryError = null, backupError = null;
        using var timerCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var timer = Task.Delay(hedge, timerCts.Token);

        void StartBackup()
        {
            backup = CompleteStreamWithAsync(s.Backup!, messages, tools, backupCts.Token).GetAsyncEnumerator(backupCts.Token);
            backupStep = Step(backup);
        }

        IAsyncEnumerator<LlmStreamChunk> winner;
        CancellationTokenSource winnerCts;
        bool first;
        var fromBackup = false;
        try
        {
            while (true)
            {
                var waits = new List<Task>(3);
                if (primaryStep is not null) waits.Add(primaryStep);
                if (backupStep is not null) waits.Add(backupStep);
                if (backup is null && primaryStep is not null) waits.Add(timer);
                var done = await Task.WhenAny(waits);
                ct.ThrowIfCancellationRequested();
                if (done == timer)
                {
                    if (backup is null) { LastHedged = true; StartBackup(); }
                    continue;
                }
                if (done == primaryStep)
                {
                    var (has, error) = await primaryStep;
                    primaryStep = null;
                    if (error is null)
                    {
                        _firstChunk.GetOrAdd(kind, _ => new LatencyWindow()).Add(clock.Elapsed);
                        winner = primary; winnerCts = primaryCts; first = has;
                        Abandon(backup, backupStep, backupCts);
                        break;
                    }
                    primaryError = error;
                    if (!UseBackup(s, error)) { Abandon(backup, backupStep, backupCts); throw error; }
                    if (backup is null) StartBackup();        // failed before the hedge: the usual switch
                    else if (backupStep is null) throw BackupFailed(s, primaryError, backupError!);
                    continue;
                }
                var (bHas, bError) = await backupStep!;
                backupStep = null;
                if (bError is null)
                {
                    winner = backup!; winnerCts = backupCts; first = bHas; fromBackup = true;
                    Abandon(primary, primaryStep, primaryCts);
                    break;
                }
                backupError = bError;
                if (primaryStep is null) throw BackupFailed(s, primaryError!, backupError); // both failed
                // The backup failed while the primary is still working on it: keep waiting for the primary.
            }
        }
        catch
        {
            Abandon(primary, primaryStep, primaryCts);
            if (backup is not null) Abandon(backup, backupStep, backupCts); else backupCts.Dispose();
            throw;
        }
        finally { timerCts.Cancel(); }

        LastFirstChunkMs = clock.Elapsed.TotalMilliseconds;
        string? model = null;
        try
        {
            var has = first;
            while (has)
            {
                model = winner.Current.Model ?? model;
                yield return winner.Current;
                has = await winner.MoveNextAsync();
            }
        }
        finally
        {
            await winner.DisposeAsync();
            winnerCts.Dispose();
        }
        if (model is not null) LastModel = model;
        // The backup answered while the primary was only slow: the log says so (its first word did not come in time).
        var why = primaryError ?? Tag(new TimedOut($"no answer within {hedge.TotalSeconds:0.#} s, backup asked in parallel"), s, null,
            $"lenta (nessuna risposta in {hedge.TotalSeconds:0.#} s), chiesto in parallelo");
        Served(fromBackup ? "backup" : "primary", s, fromBackup ? why : null);
    }

    /// <summary>The last few durations of something, for a percentile.</summary>
    private sealed class LatencyWindow
    {
        private readonly Queue<double> _ms = new();
        public void Add(TimeSpan t) { lock (_ms) { _ms.Enqueue(t.TotalMilliseconds); while (_ms.Count > 20) _ms.Dequeue(); } }
        public TimeSpan? Percentile(double p)
        {
            double[] v;
            lock (_ms) v = _ms.ToArray();
            if (v.Length < 3) return null;
            Array.Sort(v);
            return TimeSpan.FromMilliseconds(v[Math.Min(v.Length - 1, (int)Math.Ceiling(p * v.Length) - 1)]);
        }
    }

    private async IAsyncEnumerable<LlmStreamChunk> CompleteStreamWithAsync(LlmSettings s, IReadOnlyList<JsonObject> messages, JsonArray tools, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        if (s.RouterManagesLimits)
        {
            await foreach (var chunk in RouterStreamAsync(s, messages, tools, ct)) yield return chunk;
            yield break;
        }
        LlmException? last = null;
        foreach (var model in Available(s))
        {
            var effortRetries = 0;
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
                        catch (RateLimited e) when (e.Exhausted && !emitted) { failure = e; Cool(s, model, e); break; }
                        catch (LlmException e) when (e.Retryable && !emitted) { failure = e; break; }
                        if (!hasNext) { LastModel = model; yield break; }
                        emitted = true;
                        yield return enumerator.Current;
                    }
                }
                last = failure;
                if (failure is EffortRejected && effortRetries++ < 2) { attempt--; continue; } // same model, next effort
                if (failure is TimedOut && s.Backup is not null) throw failure; // the backup answers sooner
                if (failure is ModelUnavailable or RateLimited { Exhausted: true } or TimedOut) break;
                if (attempt == 0 && failure is not EffortRejected) await Task.Delay(failure is RateLimited r ? r.RetryAfter : TimeSpan.FromMilliseconds(600), ct);
            }
        }
        throw last ?? new LlmException("No model configured");
    }

    // ── Router backup (FreeLLMAPI) ──────────────────────────────────────────────────────────────────────────────
    // One long wait for "auto" was not enough: when the router's first pick is a provider that stays silent, FreeLLMAPI
    // waits up to 60 s for it before failing over, and the request was lost. Now "auto" gets a short wait, then the
    // router's ready models are asked one by one (each with a short wait), within one overall budget. Models that fail
    // are skipped for a few minutes; the last one that answered is tried first while "auto" keeps failing.

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, DateTimeOffset> _routerFailed = new(StringComparer.OrdinalIgnoreCase);
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> _routerLastGood = new(StringComparer.OrdinalIgnoreCase);
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, (DateTimeOffset Until, IReadOnlyList<RouterModel> Models)> _routerCatalog = new(StringComparer.OrdinalIgnoreCase);

    internal sealed record RouterModel(string Id, bool Tools);

    private bool RecentlyFailed(LlmSettings s, string model) =>
        _routerFailed.TryGetValue(CoolKey(s, model), out var until) && until > DateTimeOffset.UtcNow;

    /// <summary>
    /// The router's models that can serve a request now (GET /models?execution_status=ready), cached for a few minutes.
    /// "auto", "fusion", named chains and alias entries are left out: only real models are worth a direct attempt.
    /// </summary>
    private async Task<IReadOnlyList<RouterModel>> RouterModelsAsync(LlmSettings s, TimeSpan wait, CancellationToken ct)
    {
        var key = s.BaseUrl.TrimEnd('/');
        if (_routerCatalog.TryGetValue(key, out var cached) && cached.Until > DateTimeOffset.UtcNow) return cached.Models;
        var models = new List<RouterModel>();
        var ok = false;
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, key + "/models?execution_status=ready");
            if (!string.IsNullOrEmpty(s.ApiKey)) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", s.ApiKey);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(wait < TimeSpan.FromSeconds(5) ? wait : TimeSpan.FromSeconds(5));
            using var res = await _http.SendAsync(req, timeout.Token);
            if (res.IsSuccessStatusCode && JsonNode.Parse(await res.Content.ReadAsStringAsync(timeout.Token))?["data"] is JsonArray data)
            {
                ok = true;
                foreach (var m in data.OfType<JsonObject>())
                {
                    var id = m["id"] is JsonValue v && v.TryGetValue<string>(out var t) ? t.Trim() : "";
                    if (id.Length == 0 || id is "auto" or "fusion" || id.StartsWith("auto:", StringComparison.OrdinalIgnoreCase)) continue;
                    if (m["owned_by"]?.ToString() == "freellmapi") continue;                                         // aliases of "auto"
                    if (m["available"] is JsonValue a && a.TryGetValue<bool>(out var available) && !available) continue;
                    if (m["execution_status"] is JsonValue es && es.TryGetValue<string>(out var status) && !string.Equals(status, "ready", StringComparison.OrdinalIgnoreCase)) continue;
                    var tools = m["supported_parameters"] is not JsonArray p || p.Any(x => x?.ToString() == "tools");
                    models.Add(new RouterModel(id, tools));
                }
            }
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or JsonException or InvalidOperationException && !ct.IsCancellationRequested) { }
        _routerCatalog[key] = (DateTimeOffset.UtcNow + (ok ? TimeSpan.FromMinutes(5) : TimeSpan.FromMinutes(1)), models);
        return models;
    }

    /// <summary>The attempts of one request on the router: which model next, how long to wait for it, when to stop.</summary>
    private sealed class RouterPlan(OpenAiCompatibleClient client, LlmSettings s, bool tools, bool urgent)
    {
        private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
        private readonly List<(string Model, LlmException Error)> _failures = new();
        private readonly HashSet<string> _tried = new(StringComparer.OrdinalIgnoreCase);
        private Queue<string>? _next;
        private bool _catalogRead;

        private TimeSpan Budget => urgent && s.RouterQuickBudget < s.RouterBudget ? s.RouterQuickBudget : s.RouterBudget;
        private TimeSpan Remaining => Budget - _clock.Elapsed;
        /// <summary>Less than this left: not worth starting another model.</summary>
        private TimeSpan Least => s.RouterModelWait / 2 < TimeSpan.FromSeconds(2) ? s.RouterModelWait / 2 : TimeSpan.FromSeconds(2);

        public async Task<(string Model, TimeSpan Wait)?> NextAsync(CancellationToken ct)
        {
            if (_next is null)
            {
                _next = new Queue<string>();
                // "auto" timed out a moment ago: the model that answered last time goes first.
                if (client.RecentlyFailed(s, s.Model) && client._routerLastGood.TryGetValue(s.BaseUrl.TrimEnd('/'), out var good) && !client.RecentlyFailed(s, good))
                    _next.Enqueue(good);
                _next.Enqueue(s.Model);
            }
            while (true)
            {
                if (_next.Count == 0)
                {
                    if (_catalogRead || Remaining < Least) return null;
                    _catalogRead = true;
                    var ready = await client.RouterModelsAsync(s, Remaining, ct);
                    foreach (var m in ready.Where(m => (m.Tools || !tools) && !_tried.Contains(m.Id) && !client.RecentlyFailed(s, m.Id)).Take(s.RouterMaxModels))
                        _next.Enqueue(m.Id);
                    if (_next.Count == 0) return null;
                }
                var model = _next.Dequeue();
                if (!_tried.Add(model)) continue;
                var left = Remaining;
                if (left < Least) return null;
                var wait = string.Equals(model, s.Model, StringComparison.OrdinalIgnoreCase) ? s.RouterAutoWait : s.RouterModelWait;
                if (urgent) wait = wait / 2;
                return (model, wait < left ? wait : left);
            }
        }

        public void Succeeded(string model)
        {
            client._routerFailed.TryRemove(CoolKey(s, model), out _);
            if (!string.Equals(model, s.Model, StringComparison.OrdinalIgnoreCase)) client._routerLastGood[s.BaseUrl.TrimEnd('/')] = model;
        }

        /// <summary>Records the failure; true when trying other models is pointless (router down, key refused, all exhausted).</summary>
        public bool Failed(string model, LlmException e)
        {
            _failures.Add((model, e));
            var isAuto = string.Equals(model, s.Model, StringComparison.OrdinalIgnoreCase);
            if (e is EndpointUnreachable || e.UserMessage == KeyRejectedMessage) return true;
            if (isAuto && e is RateLimited { Exhausted: true }) return true; // the router itself says nothing is available
            client._routerFailed[CoolKey(s, model)] = DateTimeOffset.UtcNow + s.RouterFailureMemory;
            return false;
        }

        /// <summary>The error the user hears: the only one, or a short list of what each model did.</summary>
        public LlmException Final()
        {
            if (_failures.Count == 0) return Tag(new TimedOut("No router model could be tried in time"), s, null, "nessun modello provato in tempo");
            if (_failures.Count == 1) return _failures[0].Error;
            string What((string Model, LlmException Error) f) => f.Error is TimedOut ? $"{f.Model} muto" : $"{f.Model} {f.Error.Brief(50)}";
            var summary = $"provati {_failures.Count} modelli in {_clock.Elapsed.TotalSeconds:0} s: " + string.Join(", ", _failures.Select(What));
            var message = "No router model answered: " + string.Join("; ", _failures.Select(f => $"{f.Model}: {f.Error.Message}"));
            LlmException final = _failures.All(f => f.Error is TimedOut) ? new TimedOut(message) : new LlmException(message);
            return Tag(final, s, null, summary);
        }
    }

    private async Task<LlmReply> RouterCompleteAsync(LlmSettings s, IReadOnlyList<JsonObject> messages, JsonArray tools, CancellationToken ct)
    {
        var plan = new RouterPlan(this, s, tools.Count > 0, Urgent.Value);
        while (await plan.NextAsync(ct) is { } next)
        {
            try
            {
                // Not streamed: the whole answer must arrive, so a little more than the first-word wait.
                var reply = await SendAsync(s with { Timeout = next.Wait * 2 }, next.Model, messages, tools, ct);
                plan.Succeeded(next.Model);
                LastModel = reply.Model;
                return reply;
            }
            catch (LlmException e) { if (plan.Failed(next.Model, e)) break; }
        }
        throw plan.Final();
    }

    private async IAsyncEnumerable<LlmStreamChunk> RouterStreamAsync(LlmSettings s, IReadOnlyList<JsonObject> messages, JsonArray tools, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        var plan = new RouterPlan(this, s, tools.Count > 0, Urgent.Value);
        while (await plan.NextAsync(ct) is { } next)
        {
            LlmException? failure = null;
            var emitted = false;
            await using (var enumerator = SendStreamAsync(s with { FirstTokenTimeout = next.Wait }, next.Model, messages, tools, ct).GetAsyncEnumerator(ct))
            {
                while (true)
                {
                    bool hasNext;
                    try { hasNext = await enumerator.MoveNextAsync(); }
                    catch (LlmException e) when (!emitted) { failure = e; break; } // nothing said yet: the next model can still answer
                    if (!hasNext) { plan.Succeeded(next.Model); yield break; }
                    if (!emitted) { emitted = true; LastModel = enumerator.Current.Model; }
                    yield return enumerator.Current;
                }
            }
            if (plan.Failed(next.Model, failure!)) break;
        }
        throw plan.Final();
    }

    private async IAsyncEnumerable<LlmStreamChunk> SendStreamAsync(LlmSettings s, string model, IReadOnlyList<JsonObject> messages, JsonArray tools, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        using var req = Request(s, Body(s, model, messages, tools, stream: true));
        // Two clocks: the whole answer within Timeout, and no silence longer than FirstTokenTimeout (before the first
        // piece and between pieces), so an overloaded endpoint is left after seconds, not after the whole Timeout.
        using var total = CancellationTokenSource.CreateLinkedTokenSource(ct);
        total.CancelAfter(s.Timeout);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(total.Token);
        var silence = s.FirstTokenTimeout < s.Timeout ? s.FirstTokenTimeout : s.Timeout;
        timeout.CancelAfter(silence);
        string TimeoutMessage(bool started) => total.IsCancellationRequested
            ? $"The AI did not finish within {s.Timeout.TotalSeconds:0} s"
            : started ? $"The AI stopped answering for {silence.TotalSeconds:0} s" : $"The AI did not start answering within {silence.TotalSeconds:0} s";
        var started = false;

        HttpResponseMessage res;
        try { res = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, timeout.Token); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw NoAnswer(s, model, total.IsCancellationRequested ? s.Timeout : silence, TimeoutMessage(false)); }
        catch (HttpRequestException e) { throw Unreachable(s, e); }

        using (res)
        {
            if (!res.IsSuccessStatusCode) throw Rejected(Failure(s, res, await res.Content.ReadAsStringAsync(ct), model), s, model, res.StatusCode);

            var routedVia = res.Headers.TryGetValues("X-Routed-Via", out var via) ? via.FirstOrDefault() : null;
            await using var stream = await res.Content.ReadAsStreamAsync(ct);
            using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, bufferSize: 4096, leaveOpen: true);
            var acc = new StreamAccumulator();
            var chunkModel = model;
            int? tokens = null;

            while (true)
            {
                string? line;
                try { line = await reader.ReadLineAsync(timeout.Token); }
                // The answer is complete: only the token count was still awaited, and it is not worth an error.
                catch (Exception e) when (e is OperationCanceledException or IOException && acc.FinishReason is not null && !ct.IsCancellationRequested) { break; }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw NoAnswer(s, model, total.IsCancellationRequested ? s.Timeout : silence, TimeoutMessage(started)); }
                catch (IOException e) { throw Tag(new LlmException("The AI stream was interrupted: " + e.Message, retryable: true), s, null, "risposta interrotta: " + e.Message); }
                if (line is null) break;
                // Any line (data, keep-alive comment, separator) shows the endpoint is alive: restart the silence clock.
                if (!total.IsCancellationRequested) timeout.CancelAfter(silence);
                if (!line.StartsWith("data:", StringComparison.Ordinal)) continue;
                var data = line[5..].TrimStart();
                if (data == "[DONE]") break;
                started = true;

                JsonObject root;
                try { root = JsonNode.Parse(data)!.AsObject(); }
                catch (Exception e) when (e is JsonException or InvalidOperationException or NullReferenceException) { continue; }
                if (root["error"] is { } err)
                {
                    var text = err["message"]?.ToString() ?? err.ToJsonString();
                    throw Tag(new LlmException("AI stream error: " + text, retryable: true), s, err["code"] is JsonValue cv && cv.TryGetValue<int>(out var code) ? code : null, text);
                }

                chunkModel = root["model"]?.GetValue<string>() ?? chunkModel;
                tokens = TotalTokens(root["usage"]) ?? tokens;
                if (root["choices"] is not JsonArray { Count: > 0 } choices || choices[0] is not JsonObject choice)
                {
                    if (acc.FinishReason is not null && tokens is not null) break;
                    continue;
                }

                var delta = acc.Feed(choice);
                if (!string.IsNullOrEmpty(delta)) yield return new LlmStreamChunk(delta, null, null, chunkModel, routedVia);
                if (acc.FinishReason is null) continue;
                if (tokens is not null || !ReportsStreamUsage(s)) break;
                // The count comes in one more message after the last words: wait for it, but only a moment.
                timeout.CancelAfter(UsageWait);
            }

            var tail = acc.Flush();
            if (!string.IsNullOrEmpty(tail)) yield return new LlmStreamChunk(tail, null, null, chunkModel, routedVia);
            var calls = acc.ToolCalls();
            if (calls.Count == 0 && TextToolCalls.TryExtract(acc.Content, out var inline, out _)) calls = inline;
            yield return new LlmStreamChunk(null, calls.Count > 0 ? calls : null, calls.Count > 0 ? "tool_calls" : acc.FinishReason ?? "stop", chunkModel, routedVia, tokens);
        }
    }
}

/// <summary>
/// Rebuilds an assistant message from SSE deltas. Tool calls are keyed by "index": the first fragment carries id and
/// name, the following ones only pieces of the arguments string, which must be concatenated before parsing.
/// </summary>
internal sealed class StreamAccumulator
{
    private readonly SortedDictionary<int, (string? Id, string? Name, StringBuilder Args, JsonObject? Extra)> _calls = new();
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
                var current = _calls.TryGetValue(index, out var c) ? c : (null, null, new StringBuilder(), null);
                if (!string.IsNullOrEmpty(id)) current.Id = id;
                if (!string.IsNullOrEmpty(name)) current.Name = name;
                if (tc["extra_content"] is JsonObject extra) current.Extra = extra.DeepClone().AsObject();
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
        .Select(c => new LlmToolCall(c.Id ?? "call_" + Guid.NewGuid().ToString("N")[..8], c.Name!, c.Args.Length == 0 ? "{}" : c.Args.ToString(), c.Extra))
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

/// <summary>
/// Gemini accepts only a subset of JSON Schema in function declarations: it rejects "additionalProperties", string
/// formats other than "enum"/"date-time", and OBJECT parameters without properties. Tools are adapted before they are
/// sent: unsupported keywords are dropped, a tool without parameters is declared without "parameters", and tools that
/// take free-form nested objects (macros, raw module commands) are left out.
/// </summary>
public static class GeminiTools
{
    public static JsonArray Sanitize(JsonArray tools)
    {
        var result = new JsonArray();
        foreach (var tool in tools.OfType<JsonObject>())
        {
            var t = tool.DeepClone().AsObject();
            if (t["function"] is not JsonObject fn) continue;
            if (fn["parameters"] is JsonObject parameters)
            {
                if (HasFreeFormObject(parameters, root: true)) continue;
                Clean(parameters);
                if (parameters["properties"] is not JsonObject { Count: > 0 }) fn.Remove("parameters");
            }
            result.Add(t);
        }
        return result;
    }

    private static bool HasFreeFormObject(JsonObject schema, bool root)
    {
        if (!root && schema["type"]?.ToString() == "object" && schema["properties"] is not JsonObject { Count: > 0 }) return true;
        if (schema["properties"] is JsonObject props && props.Any(p => p.Value is JsonObject child && HasFreeFormObject(child, false))) return true;
        return schema["items"] is JsonObject items && HasFreeFormObject(items, false);
    }

    private static void Clean(JsonObject schema)
    {
        schema.Remove("additionalProperties");
        schema.Remove("$schema");
        if (schema["format"] is JsonValue f && f.ToString() is not ("enum" or "date-time")) schema.Remove("format");
        if (schema["required"] is JsonArray { Count: 0 }) schema.Remove("required");
        if (schema["properties"] is JsonObject props) foreach (var (_, child) in props) if (child is JsonObject c) Clean(c);
        if (schema["items"] is JsonObject items) Clean(items);
    }
}
