using System.Text.Json.Nodes;
using PcControlCenter.Agent.Services;
using PcControlCenter.Core.Actions;
using PcControlCenter.Core.Jarvis;
using PcControlCenter.Plugins.ChatGpt;

namespace PcControlCenter.Agent.Api;

/// <param name="Rid">Phone's id for this request: the answer's sentences arrive as "speak" events with it while it is written.</param>
/// <param name="Place">Where the phone is (the place of its weather widget), for the weather of the day's briefing.</param>
public sealed record JarvisAskRequest(string Text, string? Rid = null, BriefingPlace? Place = null, bool FollowUp = false);
public sealed record JarvisConfirmRequest(bool Approve);
public sealed record JarvisSayRequest(string Text);
public sealed record JarvisPhrasesRequest(List<AuroraPhrase>? Phrases);
public sealed record JarvisTtsRequest(string Text, string Voice, string Rate = "+0%", string Pitch = "+0Hz");
public sealed record JarvisEvalRequest(List<string>? Models);
public sealed record JarvisSettingsRequest(bool? Enabled, string? BaseUrl, string? Model, List<string>? FallbackModels, int? TimeoutSeconds, string? ApiKey, bool ClearApiKey = false,
    string? Provider = null, string? ReasoningEffort = null,
    string? FastModel = null, bool? LocalIntents = null, bool? SmartToolSelection = null, bool? DisableThinking = null,
    bool? OpenAiBackup = null, string? OpenAiModel = null, string? OpenAiKey = null, bool ClearOpenAiKey = false,
    string? BackupProvider = null, string? FreeLlmApiUrl = null, string? FreeLlmApiModel = null, string? FreeLlmApiKey = null, bool ClearFreeLlmApiKey = false,
    string? NotesFolder = null, bool? LearnFromChats = null, bool? QuickChat = null, string? QuickModel = null, string? DeepModel = null, string? DeepEffort = null,
    bool? ParallelBackup = null, int? ParallelBackupSeconds = null, bool? ChatGptFirst = null, string? ChatGptModel = null, bool? SensitiveGuard = null, string? SensitiveLevel = null, bool? SensitiveRemember = null);

/// <summary>
/// /api/v1/jarvis — the phone talks to JARVIS (text; speech is recognized and spoken on the phone, so the agent loads
/// no audio models), reads its state and history, approves risky actions and edits its settings. Same device authentication as the rest of the API (the endpoints are mapped on the secured group).
/// </summary>
public static class JarvisEndpoints
{
    private static async Task<object> ListModels(LlmSettings s, CancellationToken ct)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        using var req = new HttpRequestMessage(HttpMethod.Get, s.BaseUrl.TrimEnd('/') + "/models");
        if (s.ApiKey is not null) req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", s.ApiKey);
        try
        {
            using var res = await http.SendAsync(req, ct);
            var body = await res.Content.ReadAsStringAsync(ct);
            if (!res.IsSuccessStatusCode) return new { ok = false, error = $"HTTP {(int)res.StatusCode}: {(body.Length > 200 ? body[..200] : body)}", models = new List<string>() };
            // Gemini lists ids as "models/gemini-…": the chat endpoint takes them without the prefix.
            var ids = (JsonNode.Parse(body)?["data"] as JsonArray)?.Select(m => m?["id"]?.ToString()).Where(x => x is not null)
                .Select(x => x!.StartsWith("models/", StringComparison.Ordinal) ? x[7..] : x)
                .Where(x => !s.IsGemini || (x.StartsWith("gemini", StringComparison.Ordinal) && !x.Contains("embedding") && !x.Contains("image") && !x.Contains("tts")))
                .Distinct().Take(200).ToList() ?? new();
            return new { ok = true, models = ids };
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            return new { ok = false, error = $"{s.BaseUrl} unreachable: {e.Message}", models = new List<string>() };
        }
    }

    /// <summary>The list for the app, with the actions it can offer (macro names come from the app itself).</summary>
    private static object PhrasesJson(AuroraPhraseDocument doc) => new
    {
        phrases = doc.Phrases, updatedAt = doc.UpdatedAt, actions = AuroraPhrases.Actions,
        defaultDelay = AuroraPhrases.DefaultDelay, minDelay = AuroraPhrases.MinDelay, maxDelay = AuroraPhrases.MaxDelay,
    };

    private static JsonObject ChatGptStatus(ChatGptAccount account, ChatGptClient chatGpt)
    {
        var status = account.Status();
        status["enabled"] = chatGpt.Enabled;
        status["paused"] = chatGpt.Paused;
        status["pausedUntil"] = chatGpt.Paused ? chatGpt.PausedUntil?.ToString("O") : null;
        status["pauseReason"] = chatGpt.Paused ? chatGpt.PauseReason : null;
        return status;
    }

    private static async Task<object> ChatGptModels(ChatGptClient chatGpt, CancellationToken ct)
    {
        try
        {
            var models = await chatGpt.ModelsAsync(ct, refresh: true);
            return new { ok = true, models = models.Select(m => m.Slug).ToList() };
        }
        catch (LlmException e) { return new { ok = false, error = e.UserMessage ?? e.Brief(), models = new List<string>() }; }
    }

    public static void Map(RouteGroupBuilder secured)
    {
        var j = secured.MapGroup("/jarvis");

        j.MapGet("/state", (JarvisAssistant jarvis, JarvisConfirmations confirm, JarvisSettingsStore settings, ChatGptClient chatGpt) => Results.Ok(new JsonObject
        {
            ["state"] = jarvis.State.ToString().ToLowerInvariant(),
            ["enabled"] = settings.Options.Enabled,
            ["configured"] = settings.HasApiKey || !settings.Llm().IsGemini || chatGpt.Enabled,
            ["model"] = settings.Options.Model,
            ["lines"] = new JsonArray(jarvis.Lines.Select(l =>
            {
                var line = new JsonObject { ["role"] = l.Role, ["text"] = l.Text, ["at"] = l.At.ToString("O") };
                if (l.Deals is not null) line["deals"] = l.Deals.DeepClone();
                if (l.Plan is not null) line["plan"] = l.Plan.DeepClone();
                if (l.Usage is not null) line["usage"] = l.Usage.DeepClone();
                return (JsonNode)line;
            }).ToArray()),
            ["pendingConfirmations"] = new JsonArray(confirm.Pending.Select(p => (JsonNode)p.DeepClone()).ToArray()),
            ["memory"] = new JsonObject(jarvis.Preferences().Select(kv => KeyValuePair.Create(kv.Key, (JsonNode?)kv.Value))),
            ["notesSync"] = jarvis.Notes?.SyncStatus() is { } s ? new JsonObject
            {
                ["online"] = s.Online, ["folder"] = s.Folder, ["notes"] = s.Notes, ["pending"] = s.Pending,
                ["conflicts"] = new JsonArray(s.Conflicts.Select(c => (JsonNode)c).ToArray()),
                ["lastBackup"] = s.LastBackup?.ToString("yyyy-MM-dd"), ["lastScan"] = s.LastScan?.ToString("O"),
            } : null,
        }));

        j.MapPost("/ask", async (JarvisAskRequest req, JarvisAssistant jarvis, JarvisSettingsStore settings, OpenAiCompatibleClient llm, EdgeVoiceService voice, CancellationToken ct) =>
        {
            if (!settings.Options.Enabled) return Results.Json(new { error = "Aurora is disabled on this PC" }, statusCode: 409);
            if (string.IsNullOrWhiteSpace(req.Text) || req.Text.Length > 2000) return Results.BadRequest(new { error = "text is required (max 2000 characters)" });
            // The voice engine starts now, while the answer is being written (only if the phone uses the neural voice).
            voice.Warm();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            double? firstText = null;
            var text = new System.Text.StringBuilder();
            var chunker = new SpeechChunker();
            var rid = req.Rid is { Length: > 0 and <= 64 } r ? r : null;
            if (req.Place is { IsUsable: true } place && (place.Name?.Length ?? 0) <= 100 && (place.Label?.Length ?? 0) <= 100) jarvis.Place = place;
            var spoken = 0;
            await foreach (var chunk in jarvis.AskStreamAsync(req.Text, ct, req.FollowUp))
            {
                if (chunk.Trim().Length > 0) firstText ??= sw.Elapsed.TotalMilliseconds;
                text.Append(chunk);
                if (rid is not null) foreach (var sentence in chunker.Push(chunk)) jarvis.PublishSpeech(rid, spoken++, sentence);
            }
            if (rid is not null) foreach (var rest in chunker.Flush()) jarvis.PublishSpeech(rid, spoken++, rest);
            return Results.Ok(new
            {
                answer = text.ToString().Trim(), ignored = jarvis.LastTurnIgnored, state = jarvis.State.ToString().ToLowerInvariant(),
                spoken,
                // Where the time went, as measured on the PC (the phone adds listening and its voice).
                timing = new
                {
                    totalMs = Math.Round(sw.Elapsed.TotalMilliseconds), firstTextMs = firstText is { } f ? Math.Round(f) : (double?)null,
                    local = jarvis.LastTurnLocal, tier = jarvis.LastTurnLocal ? null : jarvis.LastTier?.ToString().ToLowerInvariant(),
                    model = jarvis.LastTurnLocal ? null : llm.LastModel,
                    // The real errors: why the backup answered instead of the primary, or why nobody did.
                    endpoint = jarvis.LastTurnLocal ? null : llm.LastEndpoint,
                    fallback = jarvis.LastTurnLocal || jarvis.LastError is not null || llm.LastEndpoint == "chatgpt" ? null : llm.LastFallback,
                    // FreeLLMAPI was also asked because Gemini was slow to start (backup in parallel).
                    parallel = !jarvis.LastTurnLocal && llm.LastHedged ? true : (bool?)null,
                    error = jarvis.LastError,
                },
            });
        });

        j.MapPost("/stop", (JarvisAssistant jarvis) => { jarvis.Stop(); return Results.Ok(new { stopped = true }); });

        j.MapPost("/clear", (JarvisAssistant jarvis) => { jarvis.ClearConversation(); return Results.Ok(new { cleared = true }); });

        j.MapDelete("/memory", (JarvisAssistant jarvis) => { jarvis.ClearPreferences(); return Results.Ok(new { cleared = true }); });
        // The memory notes: titles and dates only (the text stays on the PC; the user reads it in the folder).
        j.MapGet("/notes", (JarvisAssistant jarvis) => Results.Ok(new
        {
            folder = jarvis.Notes?.Folder,
            count = jarvis.Notes?.Count ?? 0,
            recent = jarvis.Notes?.All().Take(20).Select(n => new { title = n.Title, updated = n.Updated }) ?? Enumerable.Empty<object>(),
        }));

        j.MapPost("/confirm/{id}", (string id, JarvisConfirmRequest req, JarvisConfirmations confirm) =>
            confirm.Answer(id, req.Approve) ? Results.Ok(new { id, approved = req.Approve }) : Results.NotFound(new { error = "This request has expired or was already answered" }));

        j.MapPost("/confirm/{id}/say", (string id, JarvisSayRequest req, JarvisConfirmations confirm) =>
            confirm.Say(id, req.Text ?? "") is { } answer ? Results.Ok(new { id, answer = answer.ToString().ToLowerInvariant() })
                : Results.NotFound(new { error = "This request has expired or was already answered" }));

        // The user's own phrases ("buonanotte Aurora" → spegni il PC): the app sends the whole list.
        j.MapGet("/phrases", ([Microsoft.AspNetCore.Mvc.FromServices] AuroraPhrases phrases) => Results.Ok(PhrasesJson(phrases.Current)));
        j.MapPut("/phrases", (JarvisPhrasesRequest req, [Microsoft.AspNetCore.Mvc.FromServices] AuroraPhrases phrases) =>
        {
            try { return Results.Ok(PhrasesJson(phrases.Replace(req.Phrases ?? new List<AuroraPhrase>()))); }
            catch (ArgumentException e) { return Results.BadRequest(new { error = e.Message }); }
        });

        j.MapGet("/settings", (JarvisSettingsStore settings) => Results.Ok(settings.ToJson()));

        j.MapPut("/settings", (JarvisSettingsRequest req, JarvisSettingsStore settings) =>
        {
            var o = settings.Options;
            var provider = req.Provider is "gemini" or "freellmapi" or "custom" ? req.Provider : o.Provider;
            var next = new JarvisOptions
            {
                Enabled = req.Enabled ?? o.Enabled,
                Provider = provider,
                // Choosing the Gemini preset always points at the official endpoint.
                BaseUrl = provider == "gemini" ? LlmSettings.GeminiBaseUrl
                    : req.BaseUrl?.Trim() is { Length: > 0 } u ? u
                    // Switching to FreeLLMAPI from another provider: its default local address.
                    : provider == "freellmapi" && o.Provider != "freellmapi" ? LlmSettings.FreeLlmApiBaseUrl : o.BaseUrl,
                Model = req.Model?.Trim() is { Length: > 0 } m ? m[..Math.Min(m.Length, 120)] : o.Model,
                FallbackModels = req.FallbackModels?.Select(x => x.Trim()).Where(x => x.Length > 0).Take(5).ToList() ?? o.FallbackModels,
                TimeoutSeconds = req.TimeoutSeconds is { } t ? Math.Clamp(t, 10, 300) : o.TimeoutSeconds,
                ReasoningEffort = req.ReasoningEffort is { } re ? re.Trim().ToLowerInvariant() : o.ReasoningEffort,
                FastModel = req.FastModel is { } fm ? fm.Trim()[..Math.Min(fm.Trim().Length, 120)] : o.FastModel,
                LocalIntents = req.LocalIntents ?? o.LocalIntents,
                SmartToolSelection = req.SmartToolSelection ?? o.SmartToolSelection,
                DisableThinking = req.DisableThinking ?? o.DisableThinking,
                OpenAiBackup = req.OpenAiBackup ?? o.OpenAiBackup,
                OpenAiModel = req.OpenAiModel?.Trim() is { Length: > 0 } om ? om[..Math.Min(om.Length, 120)] : o.OpenAiModel,
                BackupProvider = req.BackupProvider is "openai" or "freellmapi" ? req.BackupProvider : o.BackupProvider,
                FreeLlmApiUrl = req.FreeLlmApiUrl?.Trim() is { Length: > 0 } fu ? fu : o.FreeLlmApiUrl,
                FreeLlmApiModel = req.FreeLlmApiModel?.Trim() is { Length: > 0 } fmm ? fmm[..Math.Min(fmm.Length, 120)] : o.FreeLlmApiModel,
                NotesFolder = req.NotesFolder is { } nf ? nf.Trim().Trim('"') : o.NotesFolder,
                LearnFromChats = req.LearnFromChats ?? o.LearnFromChats,
                QuickChat = req.QuickChat ?? o.QuickChat,
                QuickModel = req.QuickModel is { } qm ? qm.Trim()[..Math.Min(qm.Trim().Length, 120)] : o.QuickModel,
                DeepModel = req.DeepModel is { } dm ? dm.Trim()[..Math.Min(dm.Trim().Length, 120)] : o.DeepModel,
                DeepEffort = req.DeepEffort?.Trim().ToLowerInvariant() is "low" or "medium" or "high" ? req.DeepEffort.Trim().ToLowerInvariant() : o.DeepEffort,
                ParallelBackup = req.ParallelBackup ?? o.ParallelBackup,
                ParallelBackupSeconds = req.ParallelBackupSeconds is { } pbs ? Math.Clamp(pbs, 2, 30) : o.ParallelBackupSeconds,
                ChatGptFirst = req.ChatGptFirst ?? o.ChatGptFirst,
                ChatGptModel = req.ChatGptModel is { } cm ? cm.Trim()[..Math.Min(cm.Trim().Length, 120)] : o.ChatGptModel,
                SensitiveGuard = req.SensitiveGuard ?? o.SensitiveGuard,
                SensitiveLevel = req.SensitiveLevel is SensitiveData.Strict or SensitiveData.Broad ? req.SensitiveLevel : o.SensitiveLevel,
                SensitiveRemember = req.SensitiveRemember ?? o.SensitiveRemember,
            };
            if (next.NotesFolder.Length > 0)
            {
                // A full path on this PC that can be created and written (e.g. a Google Drive / OneDrive folder).
                if (!Path.IsPathFullyQualified(next.NotesFolder) || next.NotesFolder.Length > 260)
                    return Results.BadRequest(new { error = "Cartella della memoria: scrivi il percorso completo sul PC, per esempio G:\\Il mio Drive\\Aurora" });
                try
                {
                    Directory.CreateDirectory(next.NotesFolder);
                    var probe = Path.Combine(next.NotesFolder, ".aurora-write-test");
                    File.WriteAllText(probe, "ok"); File.Delete(probe);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
                {
                    return Results.BadRequest(new { error = "Non riesco a scrivere nella cartella della memoria: " + e.Message });
                }
            }
            if (!Uri.TryCreate(next.FreeLlmApiUrl, UriKind.Absolute, out var freeUrl) || freeUrl.Scheme is not ("http" or "https"))
                return Results.BadRequest(new { error = "freeLlmApiUrl must be an http(s) URL, e.g. http://127.0.0.1:31415/v1" });
            if (!Uri.TryCreate(next.BaseUrl, UriKind.Absolute, out var url) || url.Scheme is not ("http" or "https"))
                return Results.BadRequest(new { error = "baseUrl must be an http(s) URL, e.g. http://localhost:1234/v1" });
            if (next.ReasoningEffort is not ("" or "none" or "minimal" or "low" or "medium" or "high"))
                return Results.BadRequest(new { error = "reasoningEffort must be empty, none, minimal, low, medium or high" });
            if (req.ApiKey?.Length > 4096 || req.OpenAiKey?.Length > 4096 || req.FreeLlmApiKey?.Length > 4096) return Results.BadRequest(new { error = "API key is too long" });
            // One OpenAI key (the user's own): a pasted list is refused rather than rotated.
            if (req.OpenAiKey?.Trim() is { Length: > 0 } ok && ok.Any(char.IsWhiteSpace)) return Results.BadRequest(new { error = "Enter a single OpenAI API key" });
            settings.Save(next, req.ApiKey, req.ClearApiKey);
            settings.SaveOpenAiKey(req.OpenAiKey, req.ClearOpenAiKey);
            settings.SaveFreeLlmApiKey(req.FreeLlmApiKey, req.ClearFreeLlmApiKey);
            return Results.Ok(settings.ToJson());
        });

        // Checks that the endpoint answers and the key is accepted, and lists its models (Gemini: gemini-flash-latest, …).
        j.MapPost("/test", async (JarvisSettingsStore settings, CancellationToken ct) => Results.Ok(await ListModels(settings.Llm(), ct)));

        // ChatGPT (the user's plan) as first model: the login opens on the PC's browser, the phone only starts it and
        // reads the state. No password or token ever goes through the phone.
        j.MapGet("/chatgpt", (ChatGptAccount account, ChatGptClient chatGpt) => Results.Ok(ChatGptStatus(account, chatGpt)));
        j.MapPost("/chatgpt/login", (ChatGptAccount account, ChatGptClient chatGpt) =>
        {
            try
            {
                var url = account.StartLogin();
                var status = ChatGptStatus(account, chatGpt);
                status["url"] = url;
                return Results.Ok(status);
            }
            catch (InvalidOperationException e) { return Results.BadRequest(new { error = e.Message }); }
        });
        j.MapPost("/chatgpt/logout", (ChatGptAccount account, ChatGptClient chatGpt) => { account.SignOut(); return Results.Ok(ChatGptStatus(account, chatGpt)); });

        // Models of the main endpoint, or of the backup ("?endpoint=backup", FreeLLMAPI/OpenAI): for the pickers in the app.
        j.MapGet("/models", async (string? endpoint, JarvisSettingsStore settings, ChatGptClient chatGpt, CancellationToken ct) =>
        {
            if (endpoint == "chatgpt") return Results.Ok(await ChatGptModels(chatGpt, ct));
            var s = settings.Llm();
            if (endpoint == "backup")
            {
                if (s.Backup is null) return Results.Ok(new { ok = false, error = "Riserva non configurata (manca la chiave)", models = Array.Empty<string>() });
                s = s.Backup;
            }
            return Results.Ok(await ListModels(s, ct));
        });

        // Aurora's Microsoft neural voice: the MP3 of one sentence (base64), read by edge-tts on the PC. The phone falls
        // back to its own voice when this fails.
        j.MapPost("/tts", async (JarvisTtsRequest req, EdgeVoiceService voice, JarvisDiagnostics diagnostics, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(req.Text) || req.Text.Length > 3000) return Results.Ok(new { ok = false, error = "Testo vuoto o troppo lungo" });
            var sw = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                var clip = await voice.SynthesizeAsync(req.Text, req.Voice, req.Rate, req.Pitch, ct);
                var ms = Math.Round(sw.Elapsed.TotalMilliseconds);
                diagnostics.Stage("voice_" + clip.Source, ms);
                // source: "cache" (sentence already read before), "worker" (voice engine running), "cli" (one program per sentence).
                return Results.Ok(new { ok = true, audio = Convert.ToBase64String(clip.Mp3), source = clip.Source, ms });
            }
            catch (Exception e) when (e is EdgeVoiceService.Unavailable or ArgumentException or IOException)
            {
                diagnostics.Stage("voice_failed", sw.Elapsed.TotalMilliseconds, success: false);
                return Results.Ok(new { ok = false, error = e.Message });
            }
        });

        // Diagnostics: real measurements of the pipeline and the agent process.
        j.MapGet("/diagnostics", (JarvisDiagnostics diagnostics, ProcessMetrics process, JarvisSettingsStore settings, HardwareHub hub, OpenAiCompatibleClient llm, EdgeVoiceService voice, ChatGptClient chatGpt) =>
        {
            var snapshot = diagnostics.GetSnapshot();
            var proc = process.Snapshot();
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
                    ["endpoint"] = o.BaseUrl, ["model"] = o.Model, ["fastModel"] = o.FastModel, ["lastServedModel"] = llm.LastModel, ["lastEndpoint"] = llm.LastEndpoint,
                    ["localIntents"] = o.LocalIntents, ["smartToolSelection"] = o.SmartToolSelection, ["invalidToolCalls"] = snapshot.InvalidToolCalls,
                    ["parallelBackup"] = settings.Llm().HedgeAfter is not null, ["lastFirstChunkMs"] = llm.LastFirstChunkMs is double fc ? Math.Round(fc) : null,
                    ["chatGpt"] = chatGpt.Enabled, ["chatGptPaused"] = chatGpt.Paused ? chatGpt.PauseReason : null, ["lastFallback"] = llm.LastFallback,
                },
                ["voice"] = new JsonObject
                {
                    ["engineRunning"] = voice.WorkerRunning, ["engineProblem"] = voice.WorkerProblem,
                    ["cacheHits"] = voice.CacheHits, ["engineClips"] = voice.WorkerClips, ["programClips"] = voice.CliClips,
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
