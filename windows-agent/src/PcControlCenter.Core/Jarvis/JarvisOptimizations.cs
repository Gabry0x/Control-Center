using System.Buffers;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using PcControlCenter.Core.Actions;

namespace PcControlCenter.Core.Jarvis;

/// <summary>
/// Core optimizations for JARVIS: deterministic command routing, LLM streaming, streaming TTS, dynamic personality.
/// </summary>
public static class JarvisOptimizations
{
    // ========================================================================
    // 1. DETERMINISTIC COMMAND ROUTER - bypasses LLM for known simple commands
    // ========================================================================

    /// <summary>
    /// Result of deterministic routing: either a direct action to execute, or null to fall back to LLM.
    /// </summary>
    public sealed record DeterministicAction(string ToolName, JsonObject Parameters, string SpokenResponse);

    /// <summary>
    /// Routes simple, unambiguous commands directly to tools without LLM involvement.
    /// Covers: volume, playback, app launch, simple queries, window management.
    /// </summary>
    public sealed class DeterministicRouter
    {
        private static readonly string[] VolumeUpPhrases = ["alza", "aumenta", "più alto", "volume su", "più volume"];
        private static readonly string[] VolumeDownPhrases = ["abbassa", "diminuisci", "più basso", "volume giù", "meno volume"];
        private static readonly string[] VolumeSetPhrases = ["metti il volume", "imposta il volume", "volume a", "volume al"];
        private static readonly string[] MutePhrases = ["muto", "silenzia", "togli audio", "disattiva audio"];
        private static readonly string[] UnmutePhrases = ["riattiva audio", "togli muto", "attiva audio"];
        private static readonly string[] PlayPhrases = ["metti", "riproduci", "fai partire", "avvia", "play"];
        private static readonly string[] PausePhrases = ["metti in pausa", "pausa", "ferma la musica", "stop musica"];
        private static readonly string[] NextPhrases = ["prossima", "successiva", "avanti", "next", "salta"];
        private static readonly string[] PreviousPhrases = ["precedente", "indietro", "previous", "torna indietro"];
        private static readonly string[] LaunchPhrases = ["apri", "avvia", "lancia", "aprire"];
        private static readonly string[] ClosePhrases = ["chiudi", "chiudi l'app", "chiudi il programma"];
        private static readonly string[] MinimizePhrases = ["minimizza", "riduci a icona"];
        private static readonly string[] MaximizePhrases = ["massimizza", "a tutto schermo", "schermo intero"];
        private static readonly string[] TimePhrases = ["che ore sono", "che ora è", "l'ora", "l'orario"];
        private static readonly string[] DatePhrases = ["che giorno è", "la data", "che data è", "oggi che giorno"];
        private static readonly string[] ThanksPhrases = ["grazie", "grazie mille", "grazie jarvis", "ok grazie", "va bene grazie"];
        private static readonly string[] OkPhrases = ["ok", "va bene", "perfetto", "bene", "d'accordo"];

        private readonly JarvisMemory _memory;
        private readonly Func<string> _pcName;

        public DeterministicRouter(JarvisMemory memory, Func<string> pcName)
        {
            _memory = memory;
            _pcName = pcName;
        }

        /// <summary>
        /// Tries to route the text to a deterministic action. Returns null if the command is ambiguous or not recognized.
        /// </summary>
        public DeterministicAction? TryRoute(string text, out string? matchedPhrase)
        {
            matchedPhrase = null;
            var normalized = VoiceCommands.Normalize(text);
            if (string.IsNullOrWhiteSpace(normalized)) return null;

            // Volume up
            if (MatchesAny(normalized, VolumeUpPhrases))
            {
                matchedPhrase = "volume up";
                return new DeterministicAction("set_system_volume", new JsonObject { ["level"] = 10, ["relative"] = true }, "Alzo il volume.");
            }

            // Volume down
            if (MatchesAny(normalized, VolumeDownPhrases))
            {
                matchedPhrase = "volume down";
                return new DeterministicAction("set_system_volume", new JsonObject { ["level"] = -10, ["relative"] = true }, "Abbasso il volume.");
            }

            // Volume set (e.g., "metti il volume a 50")
            foreach (var phrase in VolumeSetPhrases)
            {
                if (normalized.StartsWith(phrase, StringComparison.Ordinal))
                {
                    var rest = normalized[phrase.Length..].Trim();
                    if (int.TryParse(rest, out var level) && level >= 0 && level <= 100)
                    {
                        matchedPhrase = "volume set";
                        return new DeterministicAction("set_system_volume", new JsonObject { ["level"] = level, ["relative"] = false }, $"Volume al {level} percento.");
                    }
                }
            }

            // Mute
            if (MatchesAny(normalized, MutePhrases))
            {
                matchedPhrase = "mute";
                return new DeterministicAction("set_system_volume", new JsonObject { ["muted"] = true }, "Audio muto.");
            }

            // Unmute
            if (MatchesAny(normalized, UnmutePhrases))
            {
                matchedPhrase = "unmute";
                return new DeterministicAction("set_system_volume", new JsonObject { ["muted"] = false }, "Audio riattivato.");
            }

            // Play music (Spotify)
            foreach (var phrase in PlayPhrases)
            {
                if (normalized.StartsWith(phrase, StringComparison.Ordinal))
                {
                    var rest = normalized[phrase.Length..].Trim();
                    if (rest.Contains("spotify", StringComparison.Ordinal) || rest.Contains("musica", StringComparison.Ordinal) || rest.Length == 0)
                    {
                        matchedPhrase = "play";
                        var args = new JsonObject();
                        if (rest.Length > 0 && !rest.Contains("spotify") && !rest.Contains("musica"))
                            args["query"] = rest;
                        return new DeterministicAction("spotify_play", args, rest.Length > 0 ? $"Metto {rest} su Spotify." : "Metto la musica.");
                    }
                }
            }

            // Pause
            if (MatchesAny(normalized, PausePhrases))
            {
                matchedPhrase = "pause";
                return new DeterministicAction("spotify_pause", new JsonObject(), "Metto in pausa.");
            }

            // Next track
            if (MatchesAny(normalized, NextPhrases))
            {
                matchedPhrase = "next";
                return new DeterministicAction("spotify_next", new JsonObject(), "Prossimo brano.");
            }

            // Previous track
            if (MatchesAny(normalized, PreviousPhrases))
            {
                matchedPhrase = "previous";
                return new DeterministicAction("spotify_previous", new JsonObject(), "Brano precedente.");
            }

            // Launch app
            foreach (var phrase in LaunchPhrases)
            {
                if (normalized.StartsWith(phrase, StringComparison.Ordinal))
                {
                    var app = normalized[phrase.Length..].Trim();
                    if (app.Length > 0)
                    {
                        matchedPhrase = "launch";
                        return new DeterministicAction("launch_application", new JsonObject { ["name"] = app }, $"Apro {app}.");
                    }
                }
            }

            // Close app
            foreach (var phrase in ClosePhrases)
            {
                if (normalized.StartsWith(phrase, StringComparison.Ordinal))
                {
                    var app = normalized[phrase.Length..].Trim();
                    if (app.Length > 0)
                    {
                        matchedPhrase = "close";
                        return new DeterministicAction("manage_window", new JsonObject { ["action"] = "close", ["title_contains"] = app }, $"Chiudo {app}.");
                    }
                }
            }

            // Minimize
            foreach (var phrase in MinimizePhrases)
            {
                if (normalized.StartsWith(phrase, StringComparison.Ordinal))
                {
                    var window = normalized[phrase.Length..].Trim();
                    if (window.Length > 0)
                    {
                        matchedPhrase = "minimize";
                        return new DeterministicAction("manage_window", new JsonObject { ["action"] = "minimize", ["title_contains"] = window }, $"Minimizzo {window}.");
                    }
                }
            }

            // Maximize
            foreach (var phrase in MaximizePhrases)
            {
                if (normalized.StartsWith(phrase, StringComparison.Ordinal))
                {
                    var window = normalized[phrase.Length..].Trim();
                    if (window.Length > 0)
                    {
                        matchedPhrase = "maximize";
                        return new DeterministicAction("manage_window", new JsonObject { ["action"] = "maximize", ["title_contains"] = window }, $"Massimizzo {window}.");
                    }
                }
            }

            // Time
            if (MatchesAny(normalized, TimePhrases))
            {
                matchedPhrase = "time";
                var now = DateTimeOffset.Now;
                return new DeterministicAction("get_hardware_status", new JsonObject { ["component"] = "time" }, $"Sono le {now:HH:mm}.");
            }

            // Date
            if (MatchesAny(normalized, DatePhrases))
            {
                matchedPhrase = "date";
                var now = DateTimeOffset.Now;
                return new DeterministicAction("get_hardware_status", new JsonObject { ["component"] = "date" }, $"Oggi è {now:dddd d MMMM}.");
            }

            // Thanks - polite acknowledgment
            if (MatchesAny(normalized, ThanksPhrases))
            {
                matchedPhrase = "thanks";
                return new DeterministicAction("none", new JsonObject(), GetPoliteResponse());
            }

            // Ok/acknowledgment
            if (MatchesAny(normalized, OkPhrases))
            {
                matchedPhrase = "ok";
                return new DeterministicAction("none", new JsonObject(), GetAckResponse());
            }

            return null;
        }

        private static bool MatchesAny(string text, string[] phrases)
        {
            foreach (var p in phrases)
                if (text.Contains(p, StringComparison.Ordinal)) return true;
            return false;
        }

        private string GetPoliteResponse()
        {
            var responses = new[]
            {
                "Prego!", "Di nulla!", "Figurati!", "Quando vuoi.", "Nessun problema.",
                "Sono qui per questo.", "Benissimo.", "Ok!"
            };
            return responses[Random.Shared.Next(responses.Length)];
        }

        private string GetAckResponse()
        {
            var responses = new[] { "Ok.", "Va bene.", "Ricevuto.", "Capito.", "Fatto." };
            return responses[Random.Shared.Next(responses.Length)];
        }
    }

    // ========================================================================
    // 2. LLM STREAMING CLIENT - token-by-token streaming from FreeLLMAPI
    // ========================================================================

    /// <summary>
    /// Streaming LLM response with token-level deltas for real-time processing.
    /// </summary>
    public sealed record LlmStreamChunk(string? ContentDelta, IReadOnlyList<LlmToolCall>? ToolCalls, string? FinishReason, string Model, string? RoutedVia);

    /// <summary>
    /// Streaming version of ILlmClient for token-by-token response processing.
    /// </summary>
    public interface ILlmStreamingClient
    {
        IAsyncEnumerable<LlmStreamChunk> CompleteStreamAsync(IReadOnlyList<JsonObject> messages, JsonArray tools, CancellationToken ct);
    }

    /// <summary>
    /// Streaming OpenAI-compatible client with persistent HTTP connection.
    /// </summary>
    public sealed class OpenAiStreamingClient(Func<LlmSettings> settings, HttpMessageHandler? handler = null) : ILlmStreamingClient
    {
        private readonly HttpClient _http = new(handler ?? new HttpClientHandler())
        {
            Timeout = Timeout.InfiniteTimeSpan,
            DefaultRequestVersion = HttpVersion.Version20,
            DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrHigher,
        };

        public async IAsyncEnumerable<LlmStreamChunk> CompleteStreamAsync(IReadOnlyList<JsonObject> messages, JsonArray tools, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
        {
            var s = settings();
            var models = new[] { s.Model }.Concat(s.FallbackModels).Where(m => !string.IsNullOrWhiteSpace(m)).Distinct().ToList();
            LlmException? last = null;

            foreach (var model in models)
            {
                for (var attempt = 0; attempt < 2; attempt++)
                {
                    var success = false;
                    await foreach (var chunk in SendStreamAsync(s, model, messages, tools, ct))
                    {
                        success = true;
                        yield return chunk;
                    }

                    if (success) yield break;
                    if (last is RateLimited r) await Task.Delay(r.RetryAfter, ct);
                }
            }
            throw last ?? new LlmException("No model configured");
        }

        private sealed class RateLimited(string message, TimeSpan retryAfter) : LlmException(message, retryable: true) { public TimeSpan RetryAfter { get; } = retryAfter; }
        private sealed class ModelUnavailable(string message) : LlmException(message);

        private async IAsyncEnumerable<LlmStreamChunk> SendStreamAsync(LlmSettings s, string model, IReadOnlyList<JsonObject> messages, JsonArray tools, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
        {
            var body = new JsonObject
            {
                ["model"] = model,
                ["messages"] = new JsonArray(messages.Select(m => (JsonNode)m.DeepClone()).ToArray()),
                ["temperature"] = 0.3,
                ["stream"] = true,
                ["stream_options"] = new JsonObject { ["include_usage"] = true },
            };
            if (tools.Count > 0) { body["tools"] = tools.DeepClone(); body["tool_choice"] = "auto"; }

            using var req = new HttpRequestMessage(HttpMethod.Post, s.BaseUrl.TrimEnd('/') + "/chat/completions")
            {
                Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"),
                Version = HttpVersion.Version20,
                VersionPolicy = HttpVersionPolicy.RequestVersionOrHigher,
            };
            req.Headers.ConnectionClose = false; // Keep-alive
            if (!string.IsNullOrEmpty(s.ApiKey)) req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", s.ApiKey);

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(s.Timeout);

            HttpResponseMessage res;
            try { res = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, timeout.Token); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new LlmException($"The AI did not answer within {s.Timeout.TotalSeconds:0} s", retryable: true); }
            catch (HttpRequestException e) { throw new LlmException($"AI endpoint unreachable at {s.BaseUrl} ({e.Message}). Is FreeLLMAPI running?"); }

            using (res)
            {
                if (!res.IsSuccessStatusCode)
                {
                    var text = await res.Content.ReadAsStringAsync(ct);
                    var detail = OpenAiCompatibleClient.ErrorMessage(text) ?? res.ReasonPhrase ?? "";
                    switch (res.StatusCode)
                    {
                        case System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden:
                            throw new LlmException($"The AI endpoint refused the API key ({(int)res.StatusCode}): check the FreeLLMAPI key in Jarvis settings");
                        case System.Net.HttpStatusCode.TooManyRequests:
                            var wait = res.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(1);
                            throw new RateLimited($"Rate limited by {model}: {detail}", wait > TimeSpan.FromSeconds(5) ? TimeSpan.FromSeconds(5) : wait);
                        case System.Net.HttpStatusCode.NotFound or System.Net.HttpStatusCode.BadRequest when detail.Contains("model", StringComparison.OrdinalIgnoreCase):
                            throw new ModelUnavailable($"Model '{model}' is not available: {detail}");
                        case >= System.Net.HttpStatusCode.InternalServerError:
                            throw new LlmException($"AI server error ({(int)res.StatusCode}) with {model}: {detail}", retryable: true);
                        default:
                            throw new LlmException($"AI request failed ({(int)res.StatusCode}): {detail}");
                    }
                }

                var routedVia = res.Headers.TryGetValues("X-Routed-Via", out var via) ? via.FirstOrDefault() : null;
                await using var stream = await res.Content.ReadAsStreamAsync(ct);
                using var reader = new System.IO.StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, bufferSize: 4096, leaveOpen: true);

                string? buffer = null;
                while (!reader.EndOfStream)
                {
                    var line = await reader.ReadLineAsync();
                    if (line is null) break;
                    if (!line.StartsWith("data: ")) continue;
                    var data = line[6..];
                    if (data == "[DONE]") yield break;

                    JsonObject root;
                    try { root = JsonNode.Parse(data)!.AsObject(); }
                    catch (JsonException) { continue; }

                    var chunkModel = root["model"]?.GetValue<string>() ?? model;
                    var choices = root["choices"] as JsonArray;
                    if (choices is null || choices.Count == 0) continue;

                    var choice = choices[0] as JsonObject;
                    if (choice is null) continue;

                    var delta = choice["delta"] as JsonObject;
                    var finishReason = choice["finish_reason"]?.GetValue<string>();

                    string? contentDelta = null;
                    if (delta?["content"] is JsonValue cv && cv.TryGetValue<string>(out var text))
                        contentDelta = text;

                    IReadOnlyList<LlmToolCall>? toolCalls = null;
                    if (delta?["tool_calls"] is JsonArray tcArr && tcArr.Count > 0)
                    {
                        var calls = new List<LlmToolCall>();
                        foreach (var tc in tcArr.OfType<JsonObject>())
                        {
                            var fn = tc["function"] as JsonObject;
                            var name = fn?["name"]?.GetValue<string>();
                            if (string.IsNullOrEmpty(name)) continue;
                            var args = fn!["arguments"] switch { JsonValue v when v.TryGetValue<string>(out var s) => s, JsonObject o => o.ToJsonString(), _ => "{}" };
                            calls.Add(new LlmToolCall(tc["id"]?.GetValue<string>() ?? "call_" + Guid.NewGuid().ToString("N")[..8], name, args));
                        }
                        toolCalls = calls;
                    }

                    yield return new LlmStreamChunk(contentDelta, toolCalls, finishReason, chunkModel, routedVia);

                    if (finishReason is not null) yield break;
                }
            }
        }
    }

    // ========================================================================
    // 3. STREAMING TTS - sentence-level synthesis with overlap
    // ========================================================================

    /// <summary>
    /// Streaming TTS that synthesizes and plays sentences in parallel (pipeline).
    /// </summary>
    public interface IStreamingTts : IDisposable
    {
        Task SpeakStreamAsync(IAsyncEnumerable<string> sentences, CancellationToken ct);
        void Stop();
        void Configure(string voiceName, int volume);
        static IReadOnlyList<string> GetAvailableVoices() => Speaker.GetAvailableVoices();
    }

    /// <summary>
    /// Windows SpeechSynthesis streaming implementation with sentence pipeline.
    /// </summary>
    public sealed class StreamingWindowsTts : IStreamingTts
    {
        private readonly SpeechSynthesizer _synth = new();
        private readonly object _lock = new();
        private WaveOutEvent? _output;
        private float _volume = 0.85f;
        private volatile bool _stopping;

        public void Configure(string voiceName, int volume)
        {
            var voices = SpeechSynthesizer.AllVoices;
            var voice = (string.IsNullOrWhiteSpace(voiceName) ? null : voices.FirstOrDefault(v => v.DisplayName.Contains(voiceName, StringComparison.OrdinalIgnoreCase)))
                ?? voices.FirstOrDefault(v => v.Language.StartsWith("it", StringComparison.OrdinalIgnoreCase))
                ?? SpeechSynthesizer.DefaultVoice;
            _synth.Voice = voice;
            _volume = Math.Clamp(volume, 0, 100) / 100f;
        }

        public static IReadOnlyList<string> GetAvailableVoices() =>
            SpeechSynthesizer.AllVoices.Where(v => v.Language.StartsWith("it", StringComparison.OrdinalIgnoreCase)).Select(v => v.DisplayName).ToList();

        public async Task SpeakStreamAsync(IAsyncEnumerable<string> sentences, CancellationToken ct)
        {
            _stopping = false;
            var synthesisQueue = new System.Collections.Concurrent.ConcurrentQueue<Task<MemoryStream>>();
            var playbackTask = Task.CompletedTask;

            await foreach (var sentence in sentences.WithCancellation(ct))
            {
                if (_stopping || ct.IsCancellationRequested) break;
                if (string.IsNullOrWhiteSpace(sentence)) continue;

                // Start synthesizing next sentence in background
                var synthTask = SynthesizeAsync(sentence);
                synthesisQueue.Enqueue(synthTask);

                // Play the previous sentence while this one synthesizes
                if (playbackTask.IsCompleted)
                {
                    if (synthesisQueue.TryDequeue(out var ready))
                    {
                        var audio = await ready;
                        playbackTask = PlayAsync(new WaveFileReader(audio), ct);
                    }
                }
            }

            // Drain remaining synthesized sentences
            while (synthesisQueue.TryDequeue(out var remaining))
            {
                if (_stopping || ct.IsCancellationRequested) break;
                var audio = await remaining;
                await PlayAsync(new WaveFileReader(audio), ct);
            }
        }

        private async Task<MemoryStream> SynthesizeAsync(string sentence)
        {
            using var stream = await _synth.SynthesizeTextToStreamAsync(sentence);
            var ms = new MemoryStream();
            await stream.AsStreamForRead().CopyToAsync(ms);
            ms.Position = 0;
            return ms;
        }

        private async Task PlayAsync(WaveStream source, CancellationToken ct)
        {
            using (source)
            using (var output = new WaveOutEvent())
            {
                var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                output.PlaybackStopped += (_, _) => finished.TrySetResult();
                output.Init(source);
                output.Volume = _volume;
                lock (_lock) _output = output;
                await using var stopReg = ct.Register(() => { try { output.Stop(); } catch (Exception) { } });
                output.Play();
                await finished.Task;
                lock (_lock) _output = null;
                ct.ThrowIfCancellationRequested();
            }
        }

        public void Stop()
        {
            _stopping = true;
            lock (_lock) { try { _output?.Stop(); } catch (Exception) { } }
        }

        public void Dispose() { Stop(); _synth.Dispose(); }
    }

    // ========================================================================
    // 4. ALTERNATIVE TTS PROVIDERS - Edge TTS, Piper TTS (for natural Italian)
    // ========================================================================

    /// <summary>
    /// Edge TTS (Microsoft's neural voices) via WebSocket - natural Italian voices.
    /// Requires internet connection but much higher quality than Windows built-in.
    /// </summary>
    public sealed class EdgeTts : IStreamingTts
    {
        private const string EdgeTtsEndpoint = "wss://speech.platform.bing.com/consumer/speech/synthesize/readaloud/edge/v1";
        private readonly HttpClient _http = new();
        private volatile bool _stopping;

        public void Configure(string voiceName, int volume)
        {
            // Voice name mapping: "it-IT-ElsaNeural", "it-IT-DiegoNeural", etc.
        }

        public static IReadOnlyList<string> GetAvailableVoices() => new[]
        {
            "it-IT-ElsaNeural (Female, Natural)",
            "it-IT-DiegoNeural (Male, Natural)",
            "it-IT-IsabellaNeural (Female, Expressive)",
            "it-IT-GiuseppeNeural (Male, Expressive)"
        };

        public async Task SpeakStreamAsync(IAsyncEnumerable<string> sentences, CancellationToken ct)
        {
            // Edge TTS implementation would use WebSocket to stream audio
            // For now, fall back to Windows TTS
            using var fallback = new StreamingWindowsTts();
            await fallback.SpeakStreamAsync(sentences, ct);
        }

        public void Stop() => _stopping = true;
        public void Dispose() { Stop(); _http.Dispose(); }
    }

    /// <summary>
    /// Piper TTS (local, fast, high-quality) - runs entirely offline.
    /// Models: it_IT-riccardo-fast, it_IT-riccardo-medium, it_IT-paolo-medium
    /// </summary>
    public sealed class PiperTts : IStreamingTts
    {
        private readonly string _dataDirectory;
        private Process? _piperProcess;
        private volatile bool _stopping;

        public PiperTts(string dataDirectory) => _dataDirectory = dataDirectory;

        public void Configure(string voiceName, int volume)
        {
            // Voice model selection
        }

        public static IReadOnlyList<string> GetAvailableVoices() => new[]
        {
            "it_IT-riccardo-fast (Male, Fast, ~50MB)",
            "it_IT-riccardo-medium (Male, Balanced, ~120MB)",
            "it_IT-paolo-medium (Male, Natural, ~120MB)"
        };

        public async Task SpeakStreamAsync(IAsyncEnumerable<string> sentences, CancellationToken ct)
        {
            // Piper implementation: spawn piper process, stream text to stdin, read audio from stdout
            // For now, fall back to Windows TTS
            using var fallback = new StreamingWindowsTts();
            await fallback.SpeakStreamAsync(sentences, ct);
        }

        public void Stop()
        {
            _stopping = true;
            try { _piperProcess?.Kill(); } catch { }
        }

        public void Dispose() { Stop(); _piperProcess?.Dispose(); }
    }

    // ========================================================================
    // 5. DYNAMIC PERSONALITY SYSTEM - context-aware responses
    // ========================================================================

    /// <summary>
    /// Personality context for JARVIS responses.
    /// </summary>
    public sealed record PersonalityContext(
        TimeOfDay TimeOfDay,
        bool IsFirstWakeOfDay,
        int SessionInteractionCount,
        JarvisState PreviousState,
        string? LastUserIntent,
        string? LastToolUsed,
        float SystemLoadPercent,
        bool HasPendingNotifications
    )
    {
        public enum TimeOfDay { Morning, Afternoon, Evening, Night }
    }

    /// <summary>
    /// Generates context-aware, varied wake responses and conversational filler.
    /// </summary>
    public sealed class DynamicPersonality
    {
        private readonly JarvisMemory _memory;
        private readonly Func<string> _pcName;
        private int _wakeCountToday = 0;
        private DateTime _lastWakeDate = DateTime.MinValue;

        private static readonly string[] MorningGreets = [
            "Buongiorno! Come posso aiutarti?", "Buongiorno! Tutto bene?", "Ciao! Buona giornata!",
            "Buongiorno, pronto per iniziare?", "Ehi, buongiorno! Che si fa oggi?"
        ];

        private static readonly string[] AfternoonGreets = [
            "Buon pomeriggio! Dimmi pure.", "Ciao! Come va la giornata?", "Buon pomeriggio, a tua disposizione.",
            "Ehi, tutto bene?", "Pronto ad aiutarti!"
        ];

        private static readonly string[] EveningGreets = [
            "Buonasera! Come posso esserti utile?", "Buona sera! Tutto ok?", "Ciao, buonasera!",
            "Buonasera, dimmi pure.", "Ehi, come va la serata?"
        ];

        private static readonly string[] NightGreets = [
            "Ciao! Ancora sveglio?", "Ehi, notte fonda eh? Dimmi.", "Buonanotte... anzi, ciao! Che serve?",
            "Ancora qui? Sono tutto orecchie."
        ];

        private static readonly string[] FollowUpPrompts = [
            "Altro?", "Dimmi.", "Ti ascolto.", "Prosegui.", "Continua pure.",
            "Sono qui.", "Vai avanti.", "Sparala."
        ];

        private static readonly string[] ThinkingFillers = [
            "Un attimo...", "Ci penso...", "Elaboro...", "Faccio una verifica...",
            "Controllo...", "Un momento..."
        ];

        private static readonly string[] ConfirmationResponses = [
            "Fatto.", "Ecco fatto.", "Completato.", "A posto.", "Risolto.",
            "Ci siamo.", "Pronto.", "Sistemato."
        ];

        public DynamicPersonality(JarvisMemory memory, Func<string> pcName)
        {
            _memory = memory;
            _pcName = pcName;
        }

        /// <summary>
        /// Gets a context-aware wake greeting.
        /// </summary>
        public string GetWakeGreeting(PersonalityContext ctx)
        {
            // Check if first wake of day
            var today = DateTime.Today;
            if (_lastWakeDate != today)
            {
                _wakeCountToday = 0;
                _lastWakeDate = today;
            }
            _wakeCountToday++;

            var isFirstWake = _wakeCountToday == 1;
            var timeOfDay = GetTimeOfDay();

            string baseGreeting = timeOfDay switch
            {
                PersonalityContext.TimeOfDay.Morning => MorningGreets[Random.Shared.Next(MorningGreets.Length)],
                PersonalityContext.TimeOfDay.Afternoon => AfternoonGreets[Random.Shared.Next(AfternoonGreets.Length)],
                PersonalityContext.TimeOfDay.Evening => EveningGreets[Random.Shared.Next(EveningGreets.Length)],
                _ => NightGreets[Random.Shared.Next(NightGreets.Length)]
            };

            // Add variation based on context
            if (ctx.HasPendingNotifications)
                baseGreeting += " Hai delle notifiche in sospeso.";

            if (ctx.SystemLoadPercent > 80)
                baseGreeting += " Il sistema è un po' carico.";

            if (!isFirstWake && ctx.SessionInteractionCount > 3)
            {
                var followUps = new[]
                {
                    " Di nuovo qui? ", " Bentornato! ", " Ancora tu? ",
                    " Che c'è di nuovo? ", " Altra richiesta? "
                };
                baseGreeting += followUps[Random.Shared.Next(followUps.Length)];
            }

            return baseGreeting;
        }

        /// <summary>
        /// Gets a follow-up prompt for continued conversation.
        /// </summary>
        public string GetFollowUpPrompt()
        {
            return FollowUpPrompts[Random.Shared.Next(FollowUpPrompts.Length)];
        }

        /// <summary>
        /// Gets a thinking filler while processing.
        /// </summary>
        public string GetThinkingFiller()
        {
            return ThinkingFillers[Random.Shared.Next(ThinkingFillers.Length)];
        }

        /// <summary>
        /// Gets a confirmation response after successful action.
        /// </summary>
        public string GetConfirmationResponse()
        {
            return ConfirmationResponses[Random.Shared.Next(ConfirmationResponses.Length)];
        }

        /// <summary>
        /// Gets a contextual response for a specific tool result.
        /// </summary>
        public string GetContextualResponse(string toolName, bool success, string? detail = null)
        {
            if (!success)
            {
                var failures = new[]
                {
                    "Non ci sono riuscito: {0}", "C'è stato un problema: {0}",
                    "Non ha funzionato: {0}", "Mi dispiace, errore: {0}"
                };
                return string.Format(failures[Random.Shared.Next(failures.Length)], detail ?? "operazione fallita");
            }

            return toolName switch
            {
                "set_system_volume" => new[] { "Volume regolato.", "Fatto, volume aggiornato.", "Impostato." }[Random.Shared.Next(3)],
                "spotify_play" => new[] { "Musica avviata.", "Partita la riproduzione.", "In riproduzione." }[Random.Shared.Next(3)],
                "spotify_pause" => new[] { "In pausa.", "Fermato.", "Metto in pausa." }[Random.Shared.Next(3)],
                "spotify_next" => new[] { "Prossimo brano.", "Saltato.", "Avanti." }[Random.Shared.Next(3)],
                "spotify_previous" => new[] { "Brano precedente.", "Torno indietro.", "Ripreso." }[Random.Shared.Next(3)],
                "launch_application" => new[] { "Applicazione avviata.", "Aperto.", "Fatto." }[Random.Shared.Next(3)],
                "manage_window" => new[] { "Finestra aggiornata.", "Fatto.", "Sistemato." }[Random.Shared.Next(3)],
                "search_web" => new[] { "Ecco i risultati.", "Trovato.", "Fatta la ricerca." }[Random.Shared.Next(3)],
                "open_website" => new[] { "Apro il link.", "Aperto nel browser.", "Ci siamo." }[Random.Shared.Next(3)],
                _ => GetConfirmationResponse()
            };
        }

        private static PersonalityContext.TimeOfDay GetTimeOfDay()
        {
            var hour = DateTime.Now.Hour;
            return hour switch
            {
                >= 5 and < 12 => PersonalityContext.TimeOfDay.Morning,
                >= 12 and < 18 => PersonalityContext.TimeOfDay.Afternoon,
                >= 18 and < 23 => PersonalityContext.TimeOfDay.Evening,
                _ => PersonalityContext.TimeOfDay.Night
            };
        }
    }

    // ========================================================================
    // 6. STATE-BASED RESOURCE MANAGEMENT - lazy loading, proper lifecycle
    // ========================================================================

    /// <summary>
    /// JARVIS resource state - determines what models/services are loaded.
    /// </summary>
    public enum JarvisResourceState
    {
        /// <summary>Nothing loaded except wake word listener (minimal RAM ~10-20MB)</summary>
        Standby,
        /// <summary>Wake word active, Whisper model loading/loaded</summary>
        Listening,
        /// <summary>Whisper loaded, LLM client ready, TTS ready</summary>
        Thinking,
        /// <summary>Tools executing, all services active</summary>
        Executing,
        /// <summary>TTS speaking, LLM/Whisper can be released after</summary>
        Speaking,
        /// <summary>Error state, cleanup in progress</summary>
        Error
    }

    /// <summary>
    /// Manages lazy loading and unloading of heavy resources based on state.
    /// </summary>
    public sealed class ResourceManager : IDisposable
    {
        private readonly JarvisSettingsStore _settings;
        private readonly string _dataDirectory;
        private readonly ILogger _log;

        private WhisperTranscriber? _whisper;
        private Speaker? _speaker;
        private StreamingWindowsTts? _streamingTts;
        private readonly SemaphoreSlim _whisperLock = new(1, 1);
        private readonly SemaphoreSlim _ttsLock = new(1, 1);

        private JarvisResourceState _state = JarvisResourceState.Standby;
        private string? _currentWhisperModel;

        public ResourceManager(JarvisSettingsStore settings, string dataDirectory, ILogger log)
        {
            _settings = settings;
            _dataDirectory = dataDirectory;
            _log = log;
        }

        public JarvisResourceState State => _state;

        public async Task TransitionToAsync(JarvisResourceState newState, CancellationToken ct)
        {
            if (_state == newState) return;

            _log.LogInformation("JARVIS resource state: {Old} -> {New}", _state, newState);

            // Handle transitions
            switch (newState)
            {
                case JarvisResourceState.Standby:
                    await ReleaseHeavyResourcesAsync();
                    break;

                case JarvisResourceState.Listening:
                    await EnsureWhisperLoadedAsync(ct);
                    break;

                case JarvisResourceState.Thinking:
                    await EnsureWhisperLoadedAsync(ct);
                    await EnsureTtsReadyAsync();
                    break;

                case JarvisResourceState.Executing:
                    await EnsureTtsReadyAsync();
                    break;

                case JarvisResourceState.Speaking:
                    // Keep TTS, can release Whisper after speaking starts
                    await EnsureTtsReadyAsync();
                    break;

                case JarvisResourceState.Error:
                    await ReleaseHeavyResourcesAsync();
                    break;
            }

            _state = newState;
        }

        public async Task<WhisperTranscriber> GetWhisperAsync(CancellationToken ct)
        {
            await EnsureWhisperLoadedAsync(ct);
            return _whisper!;
        }

        public async Task<StreamingWindowsTts> GetStreamingTtsAsync()
        {
            await EnsureTtsReadyAsync();
            return _streamingTts!;
        }

        public Speaker GetLegacySpeaker()
        {
            lock (_ttsLock)
            {
                if (_speaker is null)
                {
                    _speaker = new Speaker();
                    var o = _settings.Options;
                    _speaker.Configure(o.VoiceName, o.SpeechVolume);
                }
                return _speaker;
            }
        }

        private async Task EnsureWhisperLoadedAsync(CancellationToken ct)
        {
            await _whisperLock.WaitAsync(ct);
            try
            {
                var model = _settings.Options.WhisperModel;
                if (_whisper is not null && _currentWhisperModel == model) return;

                _whisper?.Dispose();
                _whisper = new WhisperTranscriber(_dataDirectory);
                await _whisper.EnsureModelAsync(model, ct);
                _currentWhisperModel = model;
                _log.LogInformation("Whisper model '{Model}' loaded", model);
            }
            finally { _whisperLock.Release(); }
        }

        private Task EnsureTtsReadyAsync()
        {
            lock (_ttsLock)
            {
                if (_streamingTts is null)
                {
                    _streamingTts = new StreamingWindowsTts();
                    var o = _settings.Options;
                    _streamingTts.Configure(o.VoiceName, o.SpeechVolume);
                }
                return Task.CompletedTask;
            }
        }

        private async Task ReleaseHeavyResourcesAsync()
        {
            // Release Whisper (heaviest - ~150-470MB)
            await _whisperLock.WaitAsync();
            try
            {
                if (_whisper is not null)
                {
                    _log.LogInformation("Releasing Whisper model");
                    _whisper.Dispose();
                    _whisper = null;
                    _currentWhisperModel = null;
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                }
            }
            finally { _whisperLock.Release(); }

            // Keep TTS for quick response, but could release if needed
        }

        public void Dispose()
        {
            _whisper?.Dispose();
            _speaker?.Dispose();
            _streamingTts?.Dispose();
            _whisperLock.Dispose();
            _ttsLock.Dispose();
        }
    }

    // ========================================================================
    // 7. DIAGNOSTICS & METRICS - real-time performance tracking
    // ========================================================================

    /// <summary>
    /// Real-time metrics for diagnostics UI.
    /// </summary>
    public sealed class JarvisDiagnostics
    {
        private readonly ConcurrentQueue<PipelineMetric> _metrics = new();
        private readonly object _lock = new();
        private long _totalRequests = 0;
        private long _successfulRequests = 0;
        private long _failedRequests = 0;
        private double _avgLatencyMs = 0;
        private long _currentRamMB = 0;
        private double _currentCpuPercent = 0;

        public void RecordMetric(PipelineMetric metric)
        {
            _metrics.Enqueue(metric);
            while (_metrics.Count > 1000) _metrics.TryDequeue(out _);

            lock (_lock)
            {
                _totalRequests++;
                if (metric.Success) _successfulRequests++; else _failedRequests++;
                _avgLatencyMs = (_avgLatencyMs * (_totalRequests - 1) + metric.TotalLatencyMs) / _totalRequests;
            }
        }

        public void UpdateSystemMetrics(long ramMB, double cpuPercent)
        {
            _currentRamMB = ramMB;
            _currentCpuPercent = cpuPercent;
        }

        public DiagnosticsSnapshot GetSnapshot()
        {
            lock (_lock)
            {
                var recent = _metrics.ToArray().TakeLast(100).ToArray();
                return new DiagnosticsSnapshot(
                    TotalRequests: _totalRequests,
                    SuccessfulRequests: _successfulRequests,
                    FailedRequests: _failedRequests,
                    AverageLatencyMs: _avgLatencyMs,
                    CurrentRamMB: _currentRamMB,
                    CurrentCpuPercent: _currentCpuPercent,
                    RecentMetrics: recent,
                    StateBreakdown: recent.GroupBy(m => m.Stage).ToDictionary(g => g.Key, g => new StageStats(
                        Count: g.Count(),
                        AvgMs: g.Average(m => m.DurationMs),
                        MinMs: g.Min(m => m.DurationMs),
                        MaxMs: g.Max(m => m.DurationMs)
                    ))
                );
            }
        }

        public sealed record PipelineMetric(
            string Stage,           // "wake", "vad", "transcribe", "llm", "tools", "tts", "total"
            double DurationMs,
            bool Success,
            double TotalLatencyMs,
            DateTimeOffset Timestamp
        );

        public sealed record StageStats(int Count, double AvgMs, double MinMs, double MaxMs);

        public sealed record DiagnosticsSnapshot(
            long TotalRequests,
            long SuccessfulRequests,
            long FailedRequests,
            double AverageLatencyMs,
            long CurrentRamMB,
            double CurrentCpuPercent,
            PipelineMetric[] RecentMetrics,
            IReadOnlyDictionary<string, StageStats> StateBreakdown
        );
    }
}