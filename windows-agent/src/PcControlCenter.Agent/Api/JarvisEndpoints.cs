using System.Text.Json.Nodes;
#if WINDOWS_DESKTOP
using PcControlCenter.Agent.Desktop.Voice.Benchmarks;
#endif
using PcControlCenter.Agent.Services;
using PcControlCenter.Core.Actions;
using PcControlCenter.Core.Jarvis;

namespace PcControlCenter.Agent.Api;

public sealed record JarvisAskRequest(string Text);
public sealed record JarvisConfirmRequest(bool Approve);
public sealed record JarvisEvalRequest(List<string>? Models);
public sealed record JarvisSettingsRequest(bool? Enabled, string? BaseUrl, string? Model, List<string>? FallbackModels, int? TimeoutSeconds, string? ApiKey, bool ClearApiKey = false,
    bool? VoiceEnabled = null, bool? WakeWordEnabled = null, string? VoiceName = null, int? SpeechVolume = null, string? WhisperModel = null, int? SilenceMs = null, int? ListenTimeoutSeconds = null, string? TtsProvider = null, string? AzureRegion = null, string? AzureSpeechKey = null, bool ClearAzureSpeechKey = false, string? AzureVoice = null, int? SpeechRatePercent = null, bool? LowResourceMode = null, int? IdleUnloadDelaySeconds = null, int? PersonalityIrony = null, bool? DynamicSpokenResponses = null,
    string? FastModel = null, bool? LocalIntents = null, bool? SmartToolSelection = null, bool? DisableThinking = null,
    string? WakeEngine = null, bool? BargeInEnabled = null, int? BargeInSensitivity = null, bool? PhoneticLexicon = null);

/// <summary>
/// /api/v1/jarvis — the phone talks to JARVIS (text), reads its state and history, approves risky actions and edits
/// its settings. Same device authentication as the rest of the API (the endpoints are mapped on the secured group).
/// </summary>
public static class JarvisEndpoints
{
    public static void Map(RouteGroupBuilder secured)
    {
        var j = secured.MapGroup("/jarvis");

        j.MapGet("/state", (JarvisAssistant jarvis, JarvisConfirmations confirm, JarvisSettingsStore settings, JarvisMemory memory, IJarvisVoice voice) => Results.Ok(new JsonObject
        {
            ["state"] = jarvis.State.ToString().ToLowerInvariant(),
            ["enabled"] = settings.Options.Enabled,
            ["voice"] = new JsonObject { ["available"] = voice.Available, ["status"] = voice.Status },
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

        j.MapPost("/stop", (JarvisAssistant jarvis, IJarvisVoice voice) => { jarvis.Stop(); voice.Stop(); return Results.Ok(new { stopped = true }); });

        // The microphone button in the app: listen on the PC now, without the wake word.
        j.MapPost("/listen", (IJarvisVoice voice) =>
        {
            if (!voice.Available) return Results.Json(new { error = voice.Status }, statusCode: 409);
            voice.Activate();
            return Results.Ok(new { listening = true });
        });

        j.MapPost("/clear", (JarvisAssistant jarvis) => { jarvis.ClearConversation(); return Results.Ok(new { cleared = true }); });

        j.MapDelete("/memory", (JarvisMemory memory) => { memory.Clear(); return Results.Ok(new { cleared = true }); });

        j.MapPost("/confirm/{id}", (string id, JarvisConfirmRequest req, JarvisConfirmations confirm) =>
            confirm.Answer(id, req.Approve) ? Results.Ok(new { id, approved = req.Approve }) : Results.NotFound(new { error = "This request has expired or was already answered" }));

        j.MapGet("/settings", (JarvisSettingsStore settings) => Results.Ok(settings.ToJson()));

        j.MapPut("/settings", (JarvisSettingsRequest req, JarvisSettingsStore settings, IJarvisVoice voice) =>
        {
            var o = settings.Options;
            var next = new JarvisOptions
            {
                Enabled = req.Enabled ?? o.Enabled,
                BaseUrl = req.BaseUrl?.Trim() is { Length: > 0 } u ? u : o.BaseUrl,
                Model = req.Model?.Trim() is { Length: > 0 } m ? m : o.Model,
                FallbackModels = req.FallbackModels?.Select(x => x.Trim()).Where(x => x.Length > 0).Take(5).ToList() ?? o.FallbackModels,
                TimeoutSeconds = req.TimeoutSeconds is { } t ? Math.Clamp(t, 10, 300) : o.TimeoutSeconds,
                VoiceEnabled = req.VoiceEnabled ?? o.VoiceEnabled,
                WakeWordEnabled = req.WakeWordEnabled ?? o.WakeWordEnabled,
                VoiceName = req.VoiceName?.Trim() ?? o.VoiceName,
                SpeechVolume = req.SpeechVolume is { } v ? Math.Clamp(v, 0, 100) : o.SpeechVolume,
                WhisperModel = req.WhisperModel is "base" or "small" or "tiny" ? req.WhisperModel : o.WhisperModel,
                SilenceMs = req.SilenceMs is { } sm ? Math.Clamp(sm, 400, 4000) : o.SilenceMs,
                ListenTimeoutSeconds = req.ListenTimeoutSeconds is { } lt ? Math.Clamp(lt, 3, 60) : o.ListenTimeoutSeconds,
                TtsProvider = req.TtsProvider is "windows" or "azure" or "piper" or "kokoro" ? req.TtsProvider : o.TtsProvider,
                AzureRegion = req.AzureRegion?.Trim() is { Length: > 0 } region ? region[..Math.Min(region.Length, 64)] : o.AzureRegion,
                AzureVoice = req.AzureVoice?.Trim() is { Length: > 0 } azureVoice ? azureVoice[..Math.Min(azureVoice.Length, 128)] : o.AzureVoice,
                SpeechRatePercent = req.SpeechRatePercent is { } rate ? Math.Clamp(rate, 50, 200) : o.SpeechRatePercent,
                LowResourceMode = req.LowResourceMode ?? o.LowResourceMode,
                IdleUnloadDelaySeconds = req.IdleUnloadDelaySeconds is { } unload ? Math.Clamp(unload, 0, 900) : o.IdleUnloadDelaySeconds,
                PersonalityIrony = req.PersonalityIrony is { } irony ? Math.Clamp(irony, 0, 50) : o.PersonalityIrony,
                DynamicSpokenResponses = req.DynamicSpokenResponses ?? o.DynamicSpokenResponses,
                FastModel = req.FastModel is { } fm ? fm.Trim()[..Math.Min(fm.Trim().Length, 80)] : o.FastModel,
                LocalIntents = req.LocalIntents ?? o.LocalIntents,
                SmartToolSelection = req.SmartToolSelection ?? o.SmartToolSelection,
                DisableThinking = req.DisableThinking ?? o.DisableThinking,
                WakeEngine = req.WakeEngine is "auto" or "windows" or "whisper" ? req.WakeEngine : o.WakeEngine,
                BargeInEnabled = req.BargeInEnabled ?? o.BargeInEnabled,
                BargeInSensitivity = req.BargeInSensitivity is { } bs ? Math.Clamp(bs, 1, 10) : o.BargeInSensitivity,
                PhoneticLexicon = req.PhoneticLexicon ?? o.PhoneticLexicon,
            };
            if (!Uri.TryCreate(next.BaseUrl, UriKind.Absolute, out var url) || url.Scheme is not ("http" or "https"))
                return Results.BadRequest(new { error = "baseUrl must be an http(s) URL, e.g. http://localhost:3001/v1" });
            if (req.TtsProvider is not null and not ("windows" or "azure" or "piper" or "kokoro")) return Results.BadRequest(new { error = "ttsProvider must be windows, azure, piper or kokoro" });
            if (req.AzureSpeechKey?.Length > 4096 || req.ApiKey?.Length > 4096) return Results.BadRequest(new { error = "API key is too long" });
            if (next.TtsProvider == "azure" && string.IsNullOrWhiteSpace(req.AzureRegion) && string.IsNullOrWhiteSpace(o.AzureRegion))
                return Results.BadRequest(new { error = "azureRegion is required for Azure speech" });
            settings.Save(next, req.ApiKey, req.ClearApiKey, req.AzureSpeechKey, req.ClearAzureSpeechKey);
            voice.Reload();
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

#if WINDOWS_DESKTOP
        // Benchmark endpoints
        j.MapPost("/benchmark/quick", async (JarvisBenchmark benchmark, CancellationToken ct) =>
        {
            var report = await benchmark.RunQuickBenchmarkAsync(ct);
            return Results.Ok(report);
        });

        j.MapPost("/benchmark/full", async (JarvisBenchmark benchmark, CancellationToken ct) =>
        {
            var report = await benchmark.RunFullBenchmarkAsync(ct);
            return Results.Ok(report);
        });

        j.MapGet("/benchmark/report", (JarvisBenchmark benchmark) =>
        {
            // Return last run report if available (stored in benchmark)
            return Results.Ok(new { message = "Run POST /benchmark/quick or /benchmark/full first" });
        });
#endif

        // Diagnostics: real measurements of the pipeline, the agent process and the voice loop.
        j.MapGet("/diagnostics", (JarvisDiagnostics diagnostics, ProcessMetrics process, JarvisSettingsStore settings, HardwareHub hub, IJarvisVoice voice, OpenAiCompatibleClient llm) =>
        {
            var snapshot = diagnostics.GetSnapshot();
            var proc = process.Snapshot();
            var v = diagnostics.Voice;
            var o = settings.Options;
            return Results.Ok(new JsonObject
            {
                ["totalRequests"] = snapshot.TotalRequests,
                ["successfulRequests"] = snapshot.SuccessfulRequests,
                ["failedRequests"] = snapshot.FailedRequests,
                ["localRequests"] = snapshot.LocalRequests,
                ["aiRequests"] = snapshot.AiRequests,
                ["successRate"] = snapshot.TotalRequests > 0 ? (double)snapshot.SuccessfulRequests / snapshot.TotalRequests : 0,
                ["averageLatencyMs"] = Math.Round(snapshot.AverageLatencyMs, 1),
                ["lastLatencyMs"] = snapshot.LastLatencyMs is double l ? Math.Round(l, 1) : null,
                ["currentRamMB"] = proc["agent"]!["workingSetMB"]!.DeepClone(),
                ["currentCpuPercent"] = proc["agent"]!["cpuPercent"]!.DeepClone(),
                ["process"] = proc,
                ["ai"] = new JsonObject
                {
                    ["endpoint"] = o.BaseUrl, ["model"] = o.Model, ["fastModel"] = o.FastModel, ["lastServedModel"] = llm.LastModel,
                    ["localIntents"] = o.LocalIntents, ["smartToolSelection"] = o.SmartToolSelection, ["invalidToolCalls"] = snapshot.InvalidToolCalls,
                },
                ["voice"] = new JsonObject
                {
                    ["available"] = voice.Available, ["status"] = voice.Status, ["state"] = v.State,
                    ["wakeEngine"] = v.WakeEngine, ["wakeStatus"] = v.WakeStatus, ["wakeDetections"] = snapshot.WakeDetections, ["wakeRejected"] = snapshot.WakeRejected,
                    ["stt"] = v.SttEngine, ["tts"] = v.TtsEngine, ["vad"] = v.VadStatus, ["echoControl"] = v.EchoControl, ["echoCoupling"] = v.EchoCoupling,
                    ["bargeIns"] = snapshot.BargeIns, ["stopCommands"] = snapshot.StopCommands, ["error"] = v.Error,
                },
                ["connection"] = new JsonObject
                {
                    ["dashboards"] = hub.Subscribers, ["lastHardwareSample"] = hub.LastSampleAt?.ToString("O"), ["hardwareError"] = hub.LastError,
                },
                ["stateBreakdown"] = new JsonObject(snapshot.StateBreakdown.Select(kv =>
                    KeyValuePair.Create(kv.Key, (JsonNode?)new JsonObject
                    {
                        ["count"] = kv.Value.Count,
                        ["avgMs"] = Math.Round(kv.Value.AvgMs, 1),
                        ["minMs"] = Math.Round(kv.Value.MinMs, 1),
                        ["maxMs"] = Math.Round(kv.Value.MaxMs, 1)
                    })).ToArray()),
                ["recentMetrics"] = new JsonArray(snapshot.RecentMetrics.TakeLast(30).Select(m => (JsonNode)new JsonObject
                {
                    ["stage"] = m.Stage,
                    ["durationMs"] = Math.Round(m.DurationMs, 1),
                    ["success"] = m.Success,
                    ["timestamp"] = m.Timestamp.ToString("O")
                }).ToArray()),
                ["timestamp"] = DateTimeOffset.UtcNow.ToString("O")
            });
        });

        // The last tool executions (what was called, with which arguments, result, duration).
        j.MapGet("/trace", (JarvisDiagnostics diagnostics) => Results.Ok(diagnostics.Trace.Reverse().Select(t => new
        {
            at = t.At.ToString("O"), t.Tool, t.Args, t.Status, t.Message, t.DurationMs, t.Origin,
        })));

        // Comparative test of models on JARVIS's real tool schema (tool choice, arguments, JSON, latency). Real requests.
        j.MapPost("/eval", async (JarvisEvalRequest req, ActionEngine engine, OpenAiCompatibleClient llm, JarvisSettingsStore settings, CancellationToken ct) =>
        {
            var models = (req.Models is { Count: > 0 } m ? m : new List<string> { settings.Options.Model }).Select(x => x.Trim()).Where(x => x.Length > 0).Distinct().Take(6).ToList();
            var tools = PcControlCenter.Core.Ai.ToolCatalog.Build(engine.GetDescriptors());
            var reports = new List<ModelReport>();
            foreach (var model in models) reports.Add(await ModelEvaluator.RunAsync(llm, model, tools, ct: ct));
            return Results.Ok(reports.OrderByDescending(r => r.Score).ThenBy(r => r.AvgLatencyMs).Select(r => new
            {
                r.Model, r.Score, r.Cases, r.ToolCorrect, r.ArgsCorrect, r.ValidJson, r.AvgLatencyMs, r.P90LatencyMs, r.Results,
            }));
        });

        j.MapGet("/diagnostics/memory", (ProcessMetrics process) => Results.Ok(process.Snapshot()));

        j.MapGet("/diagnostics/latency", (JarvisDiagnostics diagnostics) =>
        {
            var snapshot = diagnostics.GetSnapshot();
            return Results.Ok(new
            {
                averageLatencyMs = Math.Round(snapshot.AverageLatencyMs, 1),
                stateBreakdown = snapshot.StateBreakdown.ToDictionary(
                    kv => kv.Key,
                    kv => new { avgMs = Math.Round(kv.Value.AvgMs, 1), minMs = Math.Round(kv.Value.MinMs, 1), maxMs = Math.Round(kv.Value.MaxMs, 1), count = kv.Value.Count }),
                timestamp = DateTimeOffset.UtcNow.ToString("O")
            });
        });
    }
}
