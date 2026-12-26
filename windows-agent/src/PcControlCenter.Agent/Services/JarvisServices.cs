using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using PcControlCenter.Core.Actions;
using PcControlCenter.Core.Jarvis;

namespace PcControlCenter.Agent.Services;

/// <summary>JARVIS settings as stored (the API key is kept separately, encrypted with DPAPI).</summary>
public sealed class JarvisOptions
{
    public bool Enabled { get; set; } = true;
    /// <summary>
    /// "gemini" (official Gemini API, AI Studio key), "freellmapi" (FreeLLMAPI router on this PC, its unified key) or
    /// "custom" (any OpenAI-compatible endpoint).
    /// </summary>
    public string Provider { get; set; } = "gemini";
    public string BaseUrl { get; set; } = LlmSettings.Default.BaseUrl;
    public string Model { get; set; } = LlmSettings.Default.Model;
    public List<string> FallbackModels { get; set; } = LlmSettings.Default.FallbackModels.ToList();
    public int TimeoutSeconds { get; set; } = 60;
    /// <summary>OpenAI "reasoning_effort" sent with every request (Gemini thinking level); empty = model default.</summary>
    public string ReasoningEffort { get; set; } = LlmSettings.Default.ReasoningEffort ?? "";

    /// <summary>Model for short requests that still need the AI (e.g. "gemini-flash-lite-latest"); empty = always <see cref="Model"/>.</summary>
    public string FastModel { get; set; } = "";
    /// <summary>Resolve everyday requests locally (open apps, search, volume, messages) without an AI call.</summary>
    public bool LocalIntents { get; set; } = true;
    /// <summary>Offer the model only the tools relevant to the request (fewer tokens: the free Gemini tier also limits tokens per minute).</summary>
    public bool SmartToolSelection { get; set; } = true;
    /// <summary>Send "/no_think" to Qwen3-family models (local endpoints only).</summary>
    public bool DisableThinking { get; set; } = true;
    /// <summary>
    /// When Gemini's quota runs out, continue on OpenAI with the user's own key (jarvis-openai-key.bin). Off without a key.
    /// </summary>
    public bool OpenAiBackup { get; set; } = true;
    /// <summary>OpenAI model for the backup (a cheap one).</summary>
    public string OpenAiModel { get; set; } = LlmSettings.DefaultOpenAiModel;
    /// <summary>Which backup takes over when Gemini runs out: "freellmapi" (router on this PC, default) or "openai" (user's key).</summary>
    public string BackupProvider { get; set; } = "freellmapi";
    /// <summary>FreeLLMAPI address for the backup (its unified key is in jarvis-freellmapi-key.bin).</summary>
    public string FreeLlmApiUrl { get; set; } = LlmSettings.FreeLlmApiBaseUrl;
    /// <summary>FreeLLMAPI model for the backup: "auto" lets its router choose.</summary>
    public string FreeLlmApiModel { get; set; } = LlmSettings.FreeLlmApiModel;
    /// <summary>
    /// Folder of Aurora's memory notes; empty = "jarvis\notes" in the agent's data folder. Can be a folder synchronised by
    /// Google Drive / OneDrive for desktop (e.g. G:\Il mio Drive\Aurora).
    /// </summary>
    public string NotesFolder { get; set; } = "";
    /// <summary>Aurora learns lasting facts about the user from the conversations (saved as notes marked "imparato da Aurora").</summary>
    public bool LearnFromChats { get; set; } = true;
    /// <summary>
    /// Aurora picks the model by request (Gemini): small talk on a light model with no hidden reasoning (about a second),
    /// normal requests on the usual model, hard ones (code, maths, analysis, "pensa bene") with more reasoning.
    /// </summary>
    public bool QuickChat { get; set; } = true;
    /// <summary>
    /// Model for small talk and "rispondi veloce"; empty = automatic (Gemini: gemini-flash-lite-latest; FreeLLMAPI and
    /// others: the usual model). With FreeLLMAPI any model it lists can be named (e.g. a fast Groq model).
    /// </summary>
    public string QuickModel { get; set; } = "";
    /// <summary>Model for hard requests; empty = the usual model, with <see cref="DeepEffort"/> reasoning.</summary>
    public string DeepModel { get; set; } = "";
    /// <summary>Reasoning for hard requests (low, medium, high). "high" can take longer than the 15 s first-word limit.</summary>
    public string DeepEffort { get; set; } = "medium";
    /// <summary>
    /// FreeLLMAPI backup in parallel: when Gemini has said nothing after a few seconds (3.5 s small talk, 6 s normal, 14 s
    /// "pensa bene"), FreeLLMAPI is asked too and the first answer is used. Only for the free FreeLLMAPI backup, never
    /// for OpenAI (paid).
    /// </summary>
    public bool ParallelBackup { get; set; } = true;
    /// <summary>Seconds of silence from Gemini before the backup is asked in parallel (normal requests).</summary>
    public int ParallelBackupSeconds { get; set; } = 6;
    /// <summary>
    /// ChatGPT (the user's own plan, signed in from the app) answers first; Gemini and the backup only when it cannot
    /// (limit reached, slow, offline). No effect until the user signs in.
    /// </summary>
    public bool ChatGptFirst { get; set; } = true;
    /// <summary>ChatGPT model, "" = the first one the account offers (follows the plan: Go, Free…).</summary>
    public string ChatGptModel { get; set; } = "";
    /// <summary>
    /// When ChatGPT cannot answer a request that contains sensitive data, ask on the phone before sending it to Gemini or
    /// FreeLLMAPI (free services that may train on it). Off = the cascade goes on by itself.
    /// </summary>
    public bool SensitiveGuard { get; set; } = true;
    /// <summary>"strict" (only data with a precise shape: IBAN, card, codice fiscale, password with its value, keys, documents, medical reports) or "broad".</summary>
    public string SensitiveLevel { get; set; } = SensitiveData.Strict;
    /// <summary>After a yes, do not ask again for the rest of the conversation.</summary>
    public bool SensitiveRemember { get; set; } = true;
}

/// <summary>jarvis.json + jarvis-key.bin (DPAPI, current user). The key never leaves the PC: the phone can only set it.</summary>
public sealed class JarvisSettingsStore(string dataDirectory)
{
    /// <summary>Gemini's light model, used for small talk when no quick model is set.</summary>
    public const string GeminiQuickModel = "gemini-flash-lite-latest";

    /// <summary>
    /// Model and reasoning effort for a kind of request, on any endpoint (Gemini, FreeLLMAPI, others). Null = the usual
    /// model and effort. On Gemini small talk gets no hidden reasoning ("none"); elsewhere the effort is left to the model.
    /// </summary>
    public static (string Model, string? Effort)? TierModel(JarvisOptions o, bool gemini, PcControlCenter.Core.Jarvis.AiTier tier)
    {
        if (!o.QuickChat) return null;
        var quick = o.QuickModel.Trim();
        // The Gemini default saved by 2.9.2 means "automatic": it is not sent to FreeLLMAPI or other endpoints.
        if (!gemini && quick == GeminiQuickModel) quick = "";
        var deepEffort = string.IsNullOrWhiteSpace(o.DeepEffort) ? "medium" : o.DeepEffort.Trim();
        return tier switch
        {
            PcControlCenter.Core.Jarvis.AiTier.Quick when gemini => (quick.Length > 0 ? quick : GeminiQuickModel, "none"),
            PcControlCenter.Core.Jarvis.AiTier.Quick when quick.Length > 0 => (quick, null),
            PcControlCenter.Core.Jarvis.AiTier.Deep when o.DeepModel.Trim().Length > 0 => (o.DeepModel.Trim(), deepEffort),
            PcControlCenter.Core.Jarvis.AiTier.Deep when gemini => (o.Model, deepEffort),
            _ => null,
        };
    }

    /// <summary>Folder of the memory notes now in use.</summary>
    /// <summary>Local folder of the memory index and of the changes waiting for the memory folder.</summary>
    public string MemoryCacheFolder => Path.Combine(dataDirectory, "jarvis");

    public string NotesFolder => string.IsNullOrWhiteSpace(Options.NotesFolder) ? Path.Combine(dataDirectory, "jarvis", "notes") : Options.NotesFolder.Trim();

    private readonly string _path = Path.Combine(dataDirectory, "jarvis.json");
    private readonly string _keyPath = Path.Combine(dataDirectory, "jarvis-key.bin");
    private readonly SecretFile _openAiKey = new(Path.Combine(dataDirectory, "jarvis-openai-key.bin"));
    private readonly SecretFile _freeLlmApiKey = new(Path.Combine(dataDirectory, "jarvis-freellmapi-key.bin"));

    /// <summary>A backup key, DPAPI-protected on disk, read once.</summary>
    private sealed class SecretFile(string path)
    {
        private string? _value;
        private bool _loaded;

        public string? Value
        {
            get
            {
                if (_loaded) return _value;
                _loaded = true;
                try { _value = File.Exists(path) ? Encoding.UTF8.GetString(SecretProtector.ReadProtected(path)) : null; }
                catch (CryptographicException) { _value = null; }
                return _value;
            }
        }

        public void Save(string? newValue, bool clear)
        {
            if (clear) { if (File.Exists(path)) File.Delete(path); _value = null; _loaded = true; }
            else if (!string.IsNullOrWhiteSpace(newValue))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                SecretProtector.WriteProtected(path, Encoding.UTF8.GetBytes(newValue.Trim()));
                _value = newValue.Trim(); _loaded = true;
            }
        }
    }
    private readonly object _lock = new();
    private JarvisOptions? _options;
    private string? _key;
    private bool _keyLoaded;

    public JarvisOptions Options
    {
        get
        {
            lock (_lock) return _options ??= Load();
        }
    }

    /// <summary>
    /// Reads jarvis.json. A file written by JARVIS ≤ 2.3 (no "provider": FreeLLMAPI on localhost:3001 and its key) is
    /// moved to the Gemini defaults, keeping only the behaviour switches; the old router key is deleted.
    /// </summary>
    private JarvisOptions Load()
    {
        if (!File.Exists(_path)) return new();
        var json = File.ReadAllText(_path);
        var options = JsonSerializer.Deserialize<JarvisOptions>(json, JsonOptions.Default) ?? new();
        if (JsonNode.Parse(json) is JsonObject raw && !raw.ContainsKey("provider") && !raw.ContainsKey("Provider"))
        {
            var fresh = new JarvisOptions { Enabled = options.Enabled, LocalIntents = options.LocalIntents, SmartToolSelection = options.SmartToolSelection };
            try
            {
                File.WriteAllText(_path, JsonSerializer.Serialize(fresh, JsonOptions.Indented));
                if (File.Exists(_keyPath)) File.Delete(_keyPath);
            }
            catch (IOException) { }
            return fresh;
        }
        // 2.8.2 defaulted FreeLLMAPI to Docker's localhost:3001; the desktop app (what Windows users install) is on 31415.
        if (options.FreeLlmApiUrl == LlmSettings.OldFreeLlmApiBaseUrl) options.FreeLlmApiUrl = LlmSettings.FreeLlmApiBaseUrl;
        if (options.Provider == "freellmapi" && options.BaseUrl == LlmSettings.OldFreeLlmApiBaseUrl) options.BaseUrl = LlmSettings.FreeLlmApiBaseUrl;
        // FreeLLMAPI is the default backup since 2.8.3; "openai" saved by 2.8.2 stays only if an OpenAI key was entered.
        if (options.BackupProvider == "openai" && _openAiKey.Value is null) options.BackupProvider = "freellmapi";
        return options;
    }

    public bool HasApiKey { get { lock (_lock) return ApiKey is not null; } }

    private string? ApiKey
    {
        get
        {
            if (_keyLoaded) return _key;
            _options ??= Load(); // migrates (and deletes) an old FreeLLMAPI key first
            _keyLoaded = true;
            try { _key = File.Exists(_keyPath) ? Encoding.UTF8.GetString(SecretProtector.ReadProtected(_keyPath)) : null; }
            catch (CryptographicException) { _key = null; } // written by another Windows user: ask for it again
            return _key;
        }
    }

    public bool HasOpenAiKey { get { lock (_lock) return _openAiKey.Value is not null; } }
    public bool HasFreeLlmApiKey { get { lock (_lock) return _freeLlmApiKey.Value is not null; } }

    /// <summary>Stores (DPAPI) or deletes the user's OpenAI key for the backup. One key only.</summary>
    public void SaveOpenAiKey(string? newKey, bool clear) { lock (_lock) _openAiKey.Save(newKey, clear); }

    /// <summary>Stores (DPAPI) or deletes FreeLLMAPI's unified key (freellmapi-…) for the backup.</summary>
    public void SaveFreeLlmApiKey(string? newKey, bool clear) { lock (_lock) _freeLlmApiKey.Save(newKey, clear); }

    public void Save(JarvisOptions options, string? newApiKey, bool clearApiKey)
    {
        lock (_lock)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.WriteAllText(_path, JsonSerializer.Serialize(options, JsonOptions.Indented));
            _options = options;
            if (clearApiKey) { if (File.Exists(_keyPath)) File.Delete(_keyPath); _key = null; _keyLoaded = true; }
            else if (!string.IsNullOrWhiteSpace(newApiKey)) { SecretProtector.WriteProtected(_keyPath, Encoding.UTF8.GetBytes(newApiKey.Trim())); _key = newApiKey.Trim(); _keyLoaded = true; }
        }
    }

    public LlmSettings Llm()
    {
        var o = Options;
        string? key, openAiKey, freeKey;
        lock (_lock) { key = ApiKey; openAiKey = _openAiKey.Value; freeKey = _freeLlmApiKey.Value; }
        var timeout = TimeSpan.FromSeconds(Math.Clamp(o.TimeoutSeconds, 10, 300));
        // The backup is for the Gemini preset (a custom endpoint may already be OpenAI or a local server).
        var backup = !o.OpenAiBackup || o.Provider != "gemini" ? null
            : o.BackupProvider == "freellmapi" ? (freeKey is null ? null : LlmSettings.FreeLlmApiBackup(o.FreeLlmApiUrl, freeKey, o.FreeLlmApiModel, timeout))
            : openAiKey is null ? null : LlmSettings.OpenAiBackup(openAiKey, o.OpenAiModel, timeout);
        return new LlmSettings(o.BaseUrl, key, o.Model, o.FallbackModels, timeout)
        {
            DisableThinking = o.DisableThinking,
            Name = o.Provider == "freellmapi" ? "FreeLLMAPI" : "AI",
            RouterManagesLimits = o.Provider == "freellmapi",
            ReasoningEffort = string.IsNullOrWhiteSpace(o.ReasoningEffort) ? null : o.ReasoningEffort,
            Backup = backup,
            // In parallel only with the free router: an OpenAI backup costs money and stays a failover.
            HedgeAfter = o.ParallelBackup && backup is { RouterManagesLimits: true } ? TimeSpan.FromSeconds(Math.Clamp(o.ParallelBackupSeconds, 2, 30)) : null,
        };
    }

    /// <summary>What the ChatGPT client needs from the settings (read at every request).</summary>
    public ChatGptOptions ChatGpt()
    {
        var o = Options;
        return new ChatGptOptions(o.ChatGptFirst, o.ChatGptModel.Trim(), string.IsNullOrWhiteSpace(o.DeepEffort) ? "medium" : o.DeepEffort.Trim());
    }

    public JsonObject ToJson()
    {
        var o = Options;
        return new JsonObject
        {
            ["enabled"] = o.Enabled, ["provider"] = o.Provider, ["baseUrl"] = o.BaseUrl, ["model"] = o.Model,
            ["fallbackModels"] = new JsonArray(o.FallbackModels.Select(m => (JsonNode)m).ToArray()),
            ["timeoutSeconds"] = o.TimeoutSeconds, ["hasApiKey"] = HasApiKey, ["reasoningEffort"] = o.ReasoningEffort,
            ["fastModel"] = o.FastModel, ["localIntents"] = o.LocalIntents, ["smartToolSelection"] = o.SmartToolSelection, ["disableThinking"] = o.DisableThinking,
            ["openAiBackup"] = o.OpenAiBackup, ["openAiModel"] = o.OpenAiModel, ["hasOpenAiKey"] = HasOpenAiKey,
            ["backupProvider"] = o.BackupProvider, ["freeLlmApiUrl"] = o.FreeLlmApiUrl, ["freeLlmApiModel"] = o.FreeLlmApiModel, ["hasFreeLlmApiKey"] = HasFreeLlmApiKey,
            ["notesFolder"] = o.NotesFolder, ["notesFolderInUse"] = NotesFolder, ["learnFromChats"] = o.LearnFromChats, ["quickChat"] = o.QuickChat, ["quickModel"] = o.QuickModel, ["deepModel"] = o.DeepModel, ["deepEffort"] = o.DeepEffort,
            ["parallelBackup"] = o.ParallelBackup, ["parallelBackupSeconds"] = o.ParallelBackupSeconds,
            ["chatGptFirst"] = o.ChatGptFirst, ["chatGptModel"] = o.ChatGptModel, ["sensitiveGuard"] = o.SensitiveGuard, ["sensitiveLevel"] = o.SensitiveLevel, ["sensitiveRemember"] = o.SensitiveRemember,
        };
    }
}

/// <summary>
/// Risky actions requested by JARVIS wait here for the user's decision: on the phone ("jarvis" confirm event →
/// POST /api/v1/jarvis/confirm/{id}). The first answer wins. Unanswered requests are refused after <see cref="Timeout"/>.
/// </summary>
public sealed class JarvisConfirmations : IConfirmationBroker
{
    private readonly ConcurrentDictionary<string, (TaskCompletionSource<bool> Answer, JsonObject Info)> _pending = new();
    public TimeSpan Timeout { get; init; } = TimeSpan.FromMinutes(2);

    public event Action<JsonObject>? Requested;
    public event Action<string>? Resolved;
    /// <summary>A browser task moved on ("browse" event).</summary>
    public event Action<JsonObject>? Progressed;

    public void Progress(PcControlCenter.Core.Browser.BrowserProgress p)
    {
        var info = new JsonObject
        {
            ["site"] = p.Site, ["steps"] = new JsonArray(p.Steps.Select(s => (JsonNode)s).ToArray()), ["now"] = p.Now,
            ["step"] = p.Step, ["max"] = PcControlCenter.Core.Browser.BrowserAgent.MaxSteps,
            ["running"] = p.Running, ["done"] = p.Done, ["open"] = p.Open, ["answer"] = p.Answer,
        };
        if (p.Screenshot is not null) info["image"] = Convert.ToBase64String(p.Screenshot);
        Progressed?.Invoke(info);
    }

    public IReadOnlyList<JsonObject> Pending => _pending.Values.Select(p => p.Info).ToList();

    public Task<bool> ConfirmAsync(string title, string message, RiskLevel risk, CancellationToken ct) => ConfirmAsync(title, message, risk, null, ct);

    /// <summary>A send from the browser: the phone shows site, data and a picture, reads it out and takes a spoken yes too.</summary>
    public Task<bool> AskAsync(PcControlCenter.Core.Browser.BrowserQuestion q, CancellationToken ct)
    {
        var extra = new JsonObject
        {
            ["voice"] = true,
            ["site"] = q.Site,
            ["yes"] = q.Yes,
            ["no"] = q.No,
            ["done"] = q.Done,
            ["fields"] = new JsonArray(q.Fields.Select(f => (JsonNode)new JsonObject { ["label"] = f.Label, ["value"] = f.Value }).ToArray()),
        };
        if (q.Screenshot is not null) extra["image"] = Convert.ToBase64String(q.Screenshot);
        return ConfirmAsync(q.Title, q.Message, RiskLevel.Sensitive, extra, ct);
    }

    /// <summary>
    /// What the user said to a question that can be answered by voice: yes or no are decided here from their words
    /// (never by a model); anything else leaves the question waiting. Null = no such question.
    /// </summary>
    public PcControlCenter.Core.Jarvis.ConfirmationAnswer? Say(string id, string text)
    {
        if (!_pending.TryGetValue(id, out var p) || p.Info["voice"] is null) return null;
        var answer = PcControlCenter.Core.Jarvis.PendingActions.Classify(text);
        if (answer == PcControlCenter.Core.Jarvis.ConfirmationAnswer.Other && p.Info["done"]?.GetValue<bool>() == true
            && System.Text.RegularExpressions.Regex.IsMatch(text.Trim(), @"^(?:(?:s[iì]|ok|ho)[, ]+)?(?:l'ho )?fatto[.!]?$", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            answer = PcControlCenter.Core.Jarvis.ConfirmationAnswer.Yes;
        if (answer != PcControlCenter.Core.Jarvis.ConfirmationAnswer.Other)
            p.Answer.TrySetResult(answer == PcControlCenter.Core.Jarvis.ConfirmationAnswer.Yes);
        return answer;
    }

    private async Task<bool> ConfirmAsync(string title, string message, RiskLevel risk, JsonObject? extra, CancellationToken ct)
    {
        var id = Convert.ToHexString(RandomNumberGenerator.GetBytes(8));
        var info = new JsonObject { ["id"] = id, ["title"] = title, ["message"] = message, ["risk"] = risk.ToString().ToLowerInvariant() };
        foreach (var (key, value) in extra ?? new JsonObject()) info[key] = value?.DeepClone();
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = (tcs, info);
        Requested?.Invoke(info);
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(Timeout);
            await using var _ = timeout.Token.Register(() => tcs.TrySetResult(false));
            return await tcs.Task;
        }
        finally
        {
            _pending.TryRemove(id, out _);
            Resolved?.Invoke(id);
        }
    }

    /// <summary>The user's answer from the phone. False when the request no longer exists (expired or already answered).</summary>
    public bool Answer(string id, bool approve) => _pending.TryGetValue(id, out var p) && p.Answer.TrySetResult(approve);
}
