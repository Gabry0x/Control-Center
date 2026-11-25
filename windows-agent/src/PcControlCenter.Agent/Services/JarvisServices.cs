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
    public string BaseUrl { get; set; } = LlmSettings.Default.BaseUrl;
    public string Model { get; set; } = LlmSettings.Default.Model;
    public List<string> FallbackModels { get; set; } = LlmSettings.Default.FallbackModels.ToList();
    public int TimeoutSeconds { get; set; } = 60;

    // ---- voice (desktop agent)
    public bool VoiceEnabled { get; set; } = true;
    /// <summary>Listen for "Jarvis, wake up" in the background (local recognizer, no audio leaves the PC).</summary>
    public bool WakeWordEnabled { get; set; } = true;
    /// <summary>Part of the Windows voice name, e.g. "Elsa" or "Cosimo"; empty = first Italian voice.</summary>
    public string VoiceName { get; set; } = "";
    public int SpeechVolume { get; set; } = 85;
    /// <summary>Whisper model: "base" (fast, ~150 MB) or "small" (more accurate, ~470 MB).</summary>
    public string WhisperModel { get; set; } = "base";
    /// <summary>Pause that ends a request.</summary>
    public int SilenceMs { get; set; } = 1000;
    /// <summary>How long to wait for the user to start speaking (also between follow-up requests).</summary>
    public int ListenTimeoutSeconds { get; set; } = 8;
    public string TtsProvider { get; set; } = "windows";
    public string AzureRegion { get; set; } = "";
    public string AzureVoice { get; set; } = "it-IT-DiegoNeural";
    public int SpeechRatePercent { get; set; } = 100;
    public bool LowResourceMode { get; set; } = true;
    public int IdleUnloadDelaySeconds { get; set; } = 180;
    public int PersonalityIrony { get; set; } = 15;
    public bool DynamicSpokenResponses { get; set; } = true;

    // ---- intelligence & latency
    /// <summary>Model for short requests that still need the AI (e.g. "auto:fast"); empty = always <see cref="Model"/>.</summary>
    public string FastModel { get; set; } = "";
    /// <summary>Resolve everyday requests locally (open apps, search, volume, messages) without an AI call.</summary>
    public bool LocalIntents { get; set; } = true;
    /// <summary>Offer the model only the tools relevant to the request (strongly recommended for 3–8 B models).</summary>
    public bool SmartToolSelection { get; set; } = true;
    /// <summary>Send "/no_think" to Qwen3-family models (no hidden reasoning: 2–3× faster, nothing to strip).</summary>
    public bool DisableThinking { get; set; } = true;

    // ---- voice: wake word, barge-in, pronunciation
    /// <summary>"auto" = Windows grammar recognizers (it + en) with the Whisper fallback when they are unavailable; "windows"; "whisper".</summary>
    public string WakeEngine { get; set; } = "auto";
    /// <summary>Stop speaking as soon as the user talks over JARVIS.</summary>
    public bool BargeInEnabled { get; set; } = true;
    /// <summary>1 (only clear, loud speech) … 10 (very sensitive). 5 = default.</summary>
    public int BargeInSensitivity { get; set; } = 5;
    /// <summary>Rewrite English/technical words phonetically for the Italian voices (WhatsApp, ESP32, KiCad…).</summary>
    public bool PhoneticLexicon { get; set; } = true;
}

/// <summary>jarvis.json + jarvis-key.bin (DPAPI, current user). The key never leaves the PC: the phone can only set it.</summary>
public sealed class JarvisSettingsStore(string dataDirectory)
{
    private readonly string _path = Path.Combine(dataDirectory, "jarvis.json");
    private readonly string _keyPath = Path.Combine(dataDirectory, "jarvis-key.bin");
    private readonly string _azureKeyPath = Path.Combine(dataDirectory, "jarvis-azure-speech-key.bin");
    private readonly object _lock = new();
    private JarvisOptions? _options;
    private string? _key;
    private bool _keyLoaded;
    private string? _azureKey;
    private bool _azureKeyLoaded;

    public JarvisOptions Options
    {
        get
        {
            lock (_lock)
                return _options ??= File.Exists(_path) ? JsonSerializer.Deserialize<JarvisOptions>(File.ReadAllText(_path), JsonOptions.Default) ?? new() : new();
        }
    }

    public bool HasApiKey { get { lock (_lock) return ApiKey is not null; } }
    public bool HasAzureSpeechKey { get { lock (_lock) return GetAzureSpeechKey() is not null; } }

    public string? GetAzureSpeechKey()
    {
        lock (_lock)
        {
            if (_azureKeyLoaded) return _azureKey;
            _azureKeyLoaded = true;
            try { _azureKey = File.Exists(_azureKeyPath) ? Encoding.UTF8.GetString(SecretProtector.ReadProtected(_azureKeyPath)) : null; }
            catch (CryptographicException) { _azureKey = null; }
            return _azureKey;
        }
    }

    private string? ApiKey
    {
        get
        {
            if (_keyLoaded) return _key;
            _keyLoaded = true;
            try { _key = File.Exists(_keyPath) ? Encoding.UTF8.GetString(SecretProtector.ReadProtected(_keyPath)) : null; }
            catch (CryptographicException) { _key = null; } // written by another Windows user: ask for it again
            return _key;
        }
    }

    public void Save(JarvisOptions options, string? newApiKey, bool clearApiKey, string? newAzureSpeechKey = null, bool clearAzureSpeechKey = false)
    {
        lock (_lock)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.WriteAllText(_path, JsonSerializer.Serialize(options, JsonOptions.Indented));
            _options = options;
            if (clearApiKey) { if (File.Exists(_keyPath)) File.Delete(_keyPath); _key = null; _keyLoaded = true; }
            else if (!string.IsNullOrWhiteSpace(newApiKey)) { SecretProtector.WriteProtected(_keyPath, Encoding.UTF8.GetBytes(newApiKey.Trim())); _key = newApiKey.Trim(); _keyLoaded = true; }
            if (clearAzureSpeechKey) { if (File.Exists(_azureKeyPath)) File.Delete(_azureKeyPath); _azureKey = null; _azureKeyLoaded = true; }
            else if (!string.IsNullOrWhiteSpace(newAzureSpeechKey)) { SecretProtector.WriteProtected(_azureKeyPath, Encoding.UTF8.GetBytes(newAzureSpeechKey.Trim())); _azureKey = newAzureSpeechKey.Trim(); _azureKeyLoaded = true; }
        }
    }

    public LlmSettings Llm()
    {
        var o = Options;
        string? key;
        lock (_lock) key = ApiKey;
        return new LlmSettings(o.BaseUrl, key, o.Model, o.FallbackModels, TimeSpan.FromSeconds(Math.Clamp(o.TimeoutSeconds, 10, 300))) { DisableThinking = o.DisableThinking };
    }

    public JsonObject ToJson()
    {
        var o = Options;
        return new JsonObject
        {
            ["enabled"] = o.Enabled, ["baseUrl"] = o.BaseUrl, ["model"] = o.Model,
            ["fallbackModels"] = new JsonArray(o.FallbackModels.Select(m => (JsonNode)m).ToArray()),
            ["timeoutSeconds"] = o.TimeoutSeconds, ["hasApiKey"] = HasApiKey,
            ["voiceEnabled"] = o.VoiceEnabled, ["wakeWordEnabled"] = o.WakeWordEnabled, ["voiceName"] = o.VoiceName, ["speechVolume"] = o.SpeechVolume,
            ["whisperModel"] = o.WhisperModel, ["silenceMs"] = o.SilenceMs, ["listenTimeoutSeconds"] = o.ListenTimeoutSeconds,
            ["ttsProvider"] = o.TtsProvider, ["azureRegion"] = o.AzureRegion, ["hasAzureSpeechKey"] = HasAzureSpeechKey,
            ["azureVoice"] = o.AzureVoice, ["speechRatePercent"] = o.SpeechRatePercent, ["lowResourceMode"] = o.LowResourceMode,
            ["idleUnloadDelaySeconds"] = o.IdleUnloadDelaySeconds, ["personalityIrony"] = o.PersonalityIrony,
            ["dynamicSpokenResponses"] = o.DynamicSpokenResponses,
            ["fastModel"] = o.FastModel, ["localIntents"] = o.LocalIntents, ["smartToolSelection"] = o.SmartToolSelection, ["disableThinking"] = o.DisableThinking,
            ["wakeEngine"] = o.WakeEngine, ["bargeInEnabled"] = o.BargeInEnabled, ["bargeInSensitivity"] = o.BargeInSensitivity, ["phoneticLexicon"] = o.PhoneticLexicon,
        };
    }
}

/// <summary>
/// Risky actions requested by JARVIS wait here for the user's decision: on the phone ("jarvis" confirm event →
/// POST /api/v1/jarvis/confirm/{id}) or by voice (the voice loop listens to the <see cref="Requested"/> event, asks
/// aloud and calls <see cref="Answer"/>). The first answer wins. Unanswered requests are refused after <see cref="Timeout"/>.
/// </summary>
public sealed class JarvisConfirmations : IConfirmationBroker
{
    private readonly ConcurrentDictionary<string, (TaskCompletionSource<bool> Answer, JsonObject Info)> _pending = new();
    public TimeSpan Timeout { get; init; } = TimeSpan.FromMinutes(2);

    public event Action<JsonObject>? Requested;
    public event Action<string>? Resolved;

    public IReadOnlyList<JsonObject> Pending => _pending.Values.Select(p => p.Info).ToList();

    public async Task<bool> ConfirmAsync(string title, string message, RiskLevel risk, CancellationToken ct)
    {
        var id = Convert.ToHexString(RandomNumberGenerator.GetBytes(8));
        var info = new JsonObject { ["id"] = id, ["title"] = title, ["message"] = message, ["risk"] = risk.ToString().ToLowerInvariant() };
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

/// <summary>Voice side of JARVIS (microphone, wake word, Whisper, speech). Real only in the Windows desktop agent.</summary>
public interface IJarvisVoice
{
    bool Available { get; }
    /// <summary>Why voice is not working (microphone blocked, model downloading…), or null.</summary>
    string? Status { get; }
    /// <summary>Starts listening now, as if the wake word had been said (button in the app).</summary>
    void Activate();
    /// <summary>Stops speaking and listening, back to standby.</summary>
    void Stop();
    /// <summary>Settings changed: restart the recognizer with the new options.</summary>
    void Reload();
}

public sealed class NoJarvisVoice : IJarvisVoice
{
    public bool Available => false;
    public string? Status => "Voice needs the Windows desktop agent";
    public void Activate() { }
    public void Stop() { }
    public void Reload() { }
}
