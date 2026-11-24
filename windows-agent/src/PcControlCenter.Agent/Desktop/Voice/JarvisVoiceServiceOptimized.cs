using System.Buffers;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using PcControlCenter.Agent.Services;
using PcControlCenter.Core.Jarvis;
using PcControlCenter.Core.Actions;

namespace PcControlCenter.Agent.Desktop.Voice;

/// <summary>
/// Optimized JARVIS voice service with:
/// - Lazy loading via ResourceManager (STANDBY = minimal RAM)
/// - Deterministic command routing (bypasses LLM for simple commands)
/// - Streaming LLM responses (token-by-token)
/// - Streaming TTS with sentence pipeline (overlap synthesis + playback)
/// - Dynamic personality (context-aware, varied responses)
/// - Real-time diagnostics metrics
/// </summary>
public sealed class JarvisVoiceServiceOptimized : BackgroundService, IJarvisVoice
{
    private readonly JarvisAssistant jarvis;
    private readonly JarvisSettingsStore settings;
    private readonly AgentOptions agent;
    private readonly ILogger<JarvisVoiceServiceOptimized> log;
    private readonly Channel<ActivationSource> _activations = Channel.CreateBounded<ActivationSource>(
        new BoundedChannelOptions(4) { FullMode = BoundedChannelFullMode.DropWrite });
    private readonly WakeWordListener _wake = new();
    private readonly ResourceManager _resources;
    private readonly DeterministicRouter _router;
    private readonly DynamicPersonality _personality;
    private readonly JarvisDiagnostics _diagnostics;
    private readonly CancellationTokenSource _stoppingCts = new();
    private readonly object _sessionLock = new();
    private CancellationTokenSource? _sessionCts;
    private JarvisResourceState _lastResourceState = JarvisResourceState.Standby;
    private string? _error;
    private string? _sessionError;
    private bool _disposed;
    private volatile bool _isRunning;
    public bool IsRunning => _isRunning;

    public bool Available => settings.Options.VoiceEnabled && _error is null;

    public string? Status => !settings.Options.VoiceEnabled
        ? "Voice is disabled in JARVIS settings"
        : _error ?? _sessionError ?? _resources.State switch
        {
            JarvisResourceState.Standby => "Ready",
            JarvisResourceState.Listening => "Listening...",
            JarvisResourceState.Thinking => "Thinking...",
            JarvisResourceState.Executing => "Executing...",
            JarvisResourceState.Speaking => "Speaking...",
            JarvisResourceState.Error => "Error",
            _ => "Unknown"
        };

    public JarvisDiagnostics.DiagnosticsSnapshot Diagnostics => _diagnostics.GetSnapshot();
    public JarvisDiagnostics DiagnosticsService => _diagnostics;

    public JarvisVoiceServiceOptimized(JarvisAssistant jarvis, JarvisSettingsStore settings, AgentOptions agent, ILogger<JarvisVoiceServiceOptimized> log)
        : this(jarvis, settings, agent, log, new JarvisDiagnostics()) { }

    public JarvisVoiceServiceOptimized(JarvisAssistant jarvis, JarvisSettingsStore settings, AgentOptions agent,
        ILogger<JarvisVoiceServiceOptimized> log, JarvisDiagnostics diagnostics)
        : this(jarvis, settings, agent, log,
              new ResourceManager(settings, agent.DataDirectory, log),
              new DeterministicRouter(new JarvisMemory(Path.Combine(agent.DataDirectory, "jarvis", "memory.json")), () => agent.AgentName),
              new DynamicPersonality(new JarvisMemory(Path.Combine(agent.DataDirectory, "jarvis", "memory.json")), () => agent.AgentName),
              diagnostics)
    {
    }

    private JarvisVoiceServiceOptimized(
        JarvisAssistant jarvis,
        JarvisSettingsStore settings,
        AgentOptions agent,
        ILogger<JarvisVoiceServiceOptimized> log,
        ResourceManager resources,
        DeterministicRouter router,
        DynamicPersonality personality,
        JarvisDiagnostics diagnostics)
        : base()
    {
        this.jarvis = jarvis;
        this.settings = settings;
        this.agent = agent;
        this.log = log;
        _resources = resources;
        _router = router;
        _personality = personality;
        _diagnostics = diagnostics;
    }

    public void Activate() => _activations.Writer.TryWrite(ActivationSource.WakeWord);

    public void Stop()
    {
        if (_disposed) return;
        _resources.StopSpeech();
        jarvis.Stop();
        lock (_sessionLock) _sessionCts?.Cancel();
    }

    public void Reload() => _ = Task.Run(ConfigureAsync, _stoppingCts.Token);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _wake.Heard += OnHeard;
        await ConfigureAsync();

        _isRunning = true;

        try
        {
            await foreach (var activation in _activations.Reader.ReadAllAsync(stoppingToken))
            {
                if (!settings.Options.VoiceEnabled || !settings.Options.Enabled) continue;
                await SessionAsync(activation, stoppingToken);
            }
        }
        catch (OperationCanceledException) { }
        finally
        {
            _isRunning = false;
            await _wake.DisposeAsync();
            _resources.Dispose();
            _disposed = true;
        }
    }

    private async Task ConfigureAsync()
    {
        var o = settings.Options;
        try
        {
            _resources.ConfigureSpeech();
            _error = null;
        }
        catch (Exception e)
        {
            _error = "No Windows voice available: " + e.Message;
        }

        await _wake.StopAsync();
        if (o.Enabled && o.VoiceEnabled && o.WakeWordEnabled)
            await _wake.StartAsync();

        if (_wake.Error is { } err)
            log.LogWarning("JARVIS wake word: {Error}", err);

        // Update resource state to standby
        await _resources.TransitionToAsync(JarvisResourceState.Standby, _stoppingCts.Token);
    }

    private void OnHeard(VoiceCommand command)
    {
        switch (command)
        {
            case VoiceCommand.Wake:
                if (settings.Options.Enabled && settings.Options.VoiceEnabled && settings.Options.WakeWordEnabled)
                {
                    jarvis.NotifyVoiceWake();
                    _activations.Writer.TryWrite(ActivationSource.WakeWord);
                }
                break;
            case VoiceCommand.Stop:
                Stop();
                break;
            case VoiceCommand.Standby:
                Stop();
                _ = Task.Run(() => SayWithPersonalityAsync("Torno in standby.", _stoppingCts.Token));
                break;
        }
    }

    private async Task SessionAsync(ActivationSource source, CancellationToken stoppingToken)
    {
        using var session = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        lock (_sessionLock) _sessionCts = session;
        var ct = session.Token;
        var o = settings.Options;
        var sw = Stopwatch.StartNew();
        Stopwatch? requestTimer = null;
        var requestInProgress = false;

        try
        {
            _sessionError = null;
            // Transition to listening state (loads Whisper)
            await _resources.TransitionToAsync(JarvisResourceState.Listening, ct);
            _diagnostics.UpdateSystemMetrics(GetProcessMemoryMB(), GetProcessCpuPercent());

            // Chime + personality-aware greeting
            await _resources.GetLegacySpeaker().ChimeAsync(ct);

            var ctx = BuildPersonalityContext(source);
            var greeting = o.DynamicSpokenResponses ? _personality.GetWakeGreeting(ctx) : "Pronto, dimmi.";
            await SayWithPersonalityAsync(greeting, ct);
            _diagnostics.RecordMetric(new JarvisDiagnostics.PipelineMetric("activation_greeting", sw.Elapsed.TotalMilliseconds, true, sw.Elapsed.TotalMilliseconds, DateTimeOffset.UtcNow));
            sw.Restart();

            var misses = 0;
            while (!ct.IsCancellationRequested)
            {
                // Check if we should auto-standby
                if (misses >= 2)
                {
                    await SayWithPersonalityAsync("Torno in standby.", ct);
                    break;
                }

                jarvis.SetState(JarvisState.Listening);
                _diagnostics.UpdateSystemMetrics(GetProcessMemoryMB(), GetProcessCpuPercent());

                // Record VAD + recording
                var vad = new VoiceActivityDetector { SilenceMs = o.SilenceMs, NoSpeechTimeoutMs = o.ListenTimeoutSeconds * 1000 };
                var recordSw = Stopwatch.StartNew();
                var wav = await MicRecorder.RecordAsync(vad, ct);
                _diagnostics.RecordMetric(new JarvisDiagnostics.PipelineMetric("vad+record", recordSw.Elapsed.TotalMilliseconds, wav != null, sw.Elapsed.TotalMilliseconds, DateTimeOffset.UtcNow));

                if (wav is null)
                {
                    misses++;
                    var followUp = _personality.GetFollowUpPrompt();
                    await SayWithPersonalityAsync(followUp, ct);
                    continue;
                }

                misses = 0;
                requestTimer = Stopwatch.StartNew();
                requestInProgress = true;

                // Transcription
                jarvis.SetState(JarvisState.Thinking, "transcribing");
                _diagnostics.UpdateSystemMetrics(GetProcessMemoryMB(), GetProcessCpuPercent());
                var transcribeSw = Stopwatch.StartNew();
                var text = await _resources.TranscribeAsync(wav, o.WhisperModel, ct);
                _diagnostics.RecordMetric(new JarvisDiagnostics.PipelineMetric("transcribe", transcribeSw.Elapsed.TotalMilliseconds, text.Length > 0, sw.Elapsed.TotalMilliseconds, DateTimeOffset.UtcNow));

                if (text.Length == 0)
                {
                    _diagnostics.RecordRequestOutcome(false, requestTimer!.Elapsed.TotalMilliseconds);
                    requestInProgress = false;
                    misses++;
                    await SayWithPersonalityAsync("Non ho capito, puoi ripetere?", ct);
                    continue;
                }

                // Check for stop/standby commands
                var cmd = VoiceCommands.Classify(text);
                if (cmd == VoiceCommand.Stop) { _diagnostics.RecordRequestOutcome(true, requestTimer!.Elapsed.TotalMilliseconds); requestInProgress = false; break; }
                if (cmd == VoiceCommand.Standby)
                {
                    await SayWithPersonalityAsync("Torno in standby.", ct);
                    _diagnostics.RecordRequestOutcome(true, requestTimer!.Elapsed.TotalMilliseconds); requestInProgress = false; break;
                }

                // Deterministic routing check (before LLM)
                var routingSw = Stopwatch.StartNew();
                var deterministicAction = _router.TryRoute(text, out var matchedPhrase);
                _diagnostics.RecordMetric(new JarvisDiagnostics.PipelineMetric("routing", routingSw.Elapsed.TotalMilliseconds, deterministicAction != null, sw.Elapsed.TotalMilliseconds, DateTimeOffset.UtcNow));

                string answer;
                if (deterministicAction != null)
                {
                    // Execute deterministic action directly
                    jarvis.SetState(JarvisState.Executing, deterministicAction.ToolName);
                    _diagnostics.UpdateSystemMetrics(GetProcessMemoryMB(), GetProcessCpuPercent());
                    var execSw = Stopwatch.StartNew();

                    answer = await ExecuteDeterministicAsync(deterministicAction, ct);

                    _diagnostics.RecordMetric(new JarvisDiagnostics.PipelineMetric("execute", execSw.Elapsed.TotalMilliseconds, true, sw.Elapsed.TotalMilliseconds, DateTimeOffset.UtcNow));
                }
                else
                {
                    // Fall back to LLM with streaming
                    jarvis.SetState(JarvisState.Thinking);
                    var thinkingFiller = _personality.GetThinkingFiller();
                    using var fillerCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    var fillerTask = SayWithPersonalityAsync(thinkingFiller, fillerCts.Token);

                    _diagnostics.UpdateSystemMetrics(GetProcessMemoryMB(), GetProcessCpuPercent());
                    var llmSw = Stopwatch.StartNew();

                    // Use streaming AskAsync
                    var streamingAnswer = new StringBuilder();
                    await foreach (var chunk in jarvis.AskStreamAsync(text, ct))
                    {
                        streamingAnswer.Append(chunk);
                    }
                    answer = streamingAnswer.ToString();
                    fillerCts.Cancel();
                    try { await fillerTask; } catch (OperationCanceledException) { }

                    _diagnostics.RecordMetric(new JarvisDiagnostics.PipelineMetric("llm", llmSw.Elapsed.TotalMilliseconds, answer.Length > 0, sw.Elapsed.TotalMilliseconds, DateTimeOffset.UtcNow));
                }

                // Speak with personality (streaming TTS)
                await _resources.TransitionToAsync(JarvisResourceState.Speaking, ct);
                _diagnostics.UpdateSystemMetrics(GetProcessMemoryMB(), GetProcessCpuPercent());
                var ttsSw = Stopwatch.StartNew();

                var contextualResponse = _personality.GetContextualResponse(
                    deterministicAction?.ToolName ?? "llm",
                    answer.Length > 0,
                    deterministicAction?.SpokenResponse);

                var spokenText = string.IsNullOrWhiteSpace(answer) ? contextualResponse : answer;
                if (o.DynamicSpokenResponses && o.PersonalityIrony > 0 && Random.Shared.Next(100) < Math.Clamp(o.PersonalityIrony, 0, 50))
                    spokenText += " Va detto: anche i circuiti ogni tanto fanno una bella figura.";
                await SayWithPersonalityAsync(spokenText, ct);
                _diagnostics.RecordRequestOutcome(true, requestTimer!.Elapsed.TotalMilliseconds);
                requestInProgress = false;

                _diagnostics.RecordMetric(new JarvisDiagnostics.PipelineMetric("tts", ttsSw.Elapsed.TotalMilliseconds, true, sw.Elapsed.TotalMilliseconds, DateTimeOffset.UtcNow));

                // Record total latency
                _diagnostics.RecordMetric(new JarvisDiagnostics.PipelineMetric("total", sw.Elapsed.TotalMilliseconds, true, sw.Elapsed.TotalMilliseconds, DateTimeOffset.UtcNow));
                _diagnostics.UpdateSystemMetrics(GetProcessMemoryMB(), GetProcessCpuPercent());
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception e)
        {
            if (requestInProgress && requestTimer is not null) _diagnostics.RecordRequestOutcome(false, requestTimer.Elapsed.TotalMilliseconds);
            log.LogWarning(e, "JARVIS voice session failed");
            _sessionError = e is FileNotFoundException && e.Message.Contains("Native Library", StringComparison.OrdinalIgnoreCase)
                ? "Whisper non disponibile: librerie native mancanti. Reinstalla l'agent completo."
                : "JARVIS voice session failed: " + e.Message;
            try { await _resources.GetLegacySpeaker().SpeakAsync("Non riesco ad avviare la sessione vocale. Controlla lo stato di JARVIS nell'app.", stoppingToken); }
            catch (Exception speechError) { log.LogWarning(speechError, "JARVIS could not speak the session error"); }
            jarvis.SetState(JarvisState.Error, _sessionError);
        }
        finally
        {
            lock (_sessionLock) _sessionCts = null;
            await _resources.TransitionToAsync(JarvisResourceState.Standby, stoppingToken);
            if (jarvis.State != JarvisState.Error) jarvis.SetState(JarvisState.Standby);
        }
    }

    private async Task<string> ExecuteDeterministicAsync(DeterministicAction action, CancellationToken ct)
    {
        if (action.ToolName == "none") return action.SpokenResponse;

        try
        {
            var request = new ActionRequest
            {
                Action = new ActionDefinition { Id = "det_" + Guid.NewGuid().ToString("N")[..8], Type = "jarvis", Name = action.ToolName, Parameters = action.Parameters },
                Source = ActionSource.Ai
            };

            var engine = jarvis.GetType().GetField("_engine", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)?.GetValue(jarvis) as ActionEngine;
            if (engine is null) return action.SpokenResponse;

            var result = await engine.ExecuteAsync(request, ct);
            if (result.Status == ActionStatus.ConfirmationRequired)
            {
                // For deterministic actions, we can't easily show confirmation on phone
                // Fall back to LLM path or deny
                return "Serve conferma sul telefono per questa azione.";
            }
            return result.Status == ActionStatus.Succeeded ? action.SpokenResponse : $"Non ci sono riuscito: {result.Message}";
        }
        catch (Exception e)
        {
            log.LogWarning(e, "Deterministic action {Tool} failed", action.ToolName);
            return $"Errore: {e.Message}";
        }
    }

    private async Task SayWithPersonalityAsync(string text, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        jarvis.SetState(JarvisState.Speaking);

        try
        {
            var sentences = Sentences.Split(text);
            await _resources.SpeakStreamAsync(ToAsyncSentences(sentences), ct);
        }
        finally
        {
            if (jarvis.State == JarvisState.Speaking) jarvis.SetState(JarvisState.Standby);
        }
    }

    private static async IAsyncEnumerable<string> ToAsyncSentences(IEnumerable<string> sentences)
    {
        foreach (var sentence in sentences) yield return sentence;
        await Task.CompletedTask;
    }

    private PersonalityContext BuildPersonalityContext(ActivationSource source)
    {
        var isFirstWake = source == ActivationSource.WakeWord; // Simplified
        return new PersonalityContext(
            TimeOfDay: GetTimeOfDay(),
            IsFirstWakeOfDay: isFirstWake,
            SessionInteractionCount: 0, // Could track from jarvis.Lines
            PreviousState: jarvis.State,
            LastUserIntent: null,
            LastToolUsed: null,
            SystemLoadPercent: (float)GetProcessCpuPercent(),
            HasPendingNotifications: false // Could integrate with Windows notifications
        );
    }

    private static PersonalityContext.PeriodOfDay GetTimeOfDay()
    {
        var hour = DateTime.Now.Hour;
        return hour switch
        {
            >= 5 and < 12 => PersonalityContext.PeriodOfDay.Morning,
            >= 12 and < 18 => PersonalityContext.PeriodOfDay.Afternoon,
            >= 18 and < 23 => PersonalityContext.PeriodOfDay.Evening,
            _ => PersonalityContext.PeriodOfDay.Night
        };
    }

    private static long GetProcessMemoryMB()
    {
        using var proc = Process.GetCurrentProcess();
        return proc.WorkingSet64 / 1024 / 1024;
    }

    private static double GetProcessCpuPercent()
    {
        using var proc = Process.GetCurrentProcess();
        return proc.TotalProcessorTime.TotalMilliseconds / Environment.ProcessorCount / 1000.0; // Approximate
    }

    public override void Dispose()
    {
        if (!_disposed)
        {
            _stoppingCts.Cancel();
            _stoppingCts.Dispose();
            _resources.Dispose();
            _disposed = true;
        }
        base.Dispose();
    }
}

public enum ActivationSource { WakeWord, AppButton, Test }