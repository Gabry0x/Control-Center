using System.Diagnostics;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using PcControlCenter.Agent.Services;
using PcControlCenter.Core.Jarvis;

namespace PcControlCenter.Agent.Desktop.Voice;

public enum ActivationSource { WakeWord, AppButton, Test }

/// <summary>
/// The voice loop of JARVIS on the PC.
///
///   STANDBY ── wake word ("Jarvis, svegliati" / "Jarvis, wake up" / "ehi Jarvis") or the app's mic button ──▶ greeting
///   ▶ LISTENING (VAD) ▶ Whisper (local) ▶ THINKING ▶ EXECUTING (tools) ▶ SPEAKING (sentence by sentence, while the
///   answer is still being generated) ▶ LISTENING for a follow-up … silence or "torna in standby" ▶ STANDBY.
///
/// Barge-in: while JARVIS speaks, the microphone is monitored. When the user's voice is detected above JARVIS's own echo
/// (<see cref="BargeInDetector"/>), playback stops at once, the queued sentences and the synthesis are dropped, the AI
/// request still running is cancelled, the state goes to INTERRUPTED and the new request is recorded — including the
/// words already spoken over JARVIS. "Jarvis basta / fermati / stop / aspetta / interrompi" do the same through the
/// local recognizer.
///
/// Confirmations (e.g. sending a WhatsApp message) are asked aloud during a voice session and answered by voice
/// ("confermo" / "no"); the phone can still answer. Heavy resources (Whisper, Kokoro/Piper models) are loaded on first
/// use and released after <c>IdleUnloadDelaySeconds</c> in standby when low-resource mode is on.
/// </summary>
public sealed class JarvisVoiceService : BackgroundService, IJarvisVoice
{
    private readonly JarvisAssistant _jarvis;
    private readonly JarvisSettingsStore _settings;
    private readonly JarvisConfirmations _confirmations;
    private readonly JarvisDiagnostics _diagnostics;
    private readonly ILogger<JarvisVoiceService> _log;
    private readonly string _dataDirectory;
    private readonly Channel<ActivationSource> _activations = Channel.CreateBounded<ActivationSource>(new BoundedChannelOptions(2) { FullMode = BoundedChannelFullMode.DropWrite });
    private readonly WakeWordListener _wake = new();
    private readonly MicrophoneHub _mic = new();
    private readonly WhisperWakeListener _whisperWake;
    private readonly WhisperTranscriber _whisper;
    private readonly SpeechOutput _speech;
    private readonly BargeInDetector _bargeIn = new();
    private readonly object _lock = new();
    private readonly SemaphoreSlim _configure = new(1, 1);
    private CancellationTokenSource? _session;
    private CancellationTokenSource? _turn;
    private ChannelWriter<string>? _turnSentences;
    private CancellationTokenSource? _unload;
    private CancellationToken _stopping;
    private volatile bool _sessionActive;
    private volatile bool _answeringConfirmation;
    private string? _error;
    private string _wakeEngine = "off";
    private ISpeechSynthesizer? _synth;
    private string? _synthKey;
    private string? _synthConfig;

    public bool IsRunning { get; private set; }
    public JarvisDiagnostics DiagnosticsService => _diagnostics;

    public JarvisVoiceService(JarvisAssistant jarvis, JarvisSettingsStore settings, JarvisConfirmations confirmations, JarvisDiagnostics diagnostics,
        AgentOptions agent, ILogger<JarvisVoiceService> log)
    {
        _jarvis = jarvis; _settings = settings; _confirmations = confirmations; _diagnostics = diagnostics; _log = log;
        _dataDirectory = agent.DataDirectory;
        _whisper = new WhisperTranscriber(_dataDirectory);
        _whisperWake = new WhisperWakeListener(_mic, _dataDirectory);
        _speech = new SpeechOutput(log);
        _speech.Level += _bargeIn.FeedPlayback;
        _speech.PlaybackStarted += _bargeIn.PlaybackStarted;
        _wake.Heard += OnHeard;
        _wake.Rejected += (_, _) => _diagnostics.WakeRejected();
        _whisperWake.Heard += OnHeard;
        _confirmations.Requested += OnConfirmationRequested;
    }

    public bool Available => _settings.Options.VoiceEnabled && _error is null;

    public string? Status => !_settings.Options.VoiceEnabled ? "Voice is disabled in JARVIS settings"
        : _error ?? _whisper.Status ?? (_settings.Options.WakeWordEnabled ? WakeError() : null);

    private string? WakeError() => _wakeEngine == "whisper" ? _whisperWake.Error : _wake.IsRunning ? null : _wake.Error;

    public void Activate(ActivationSource source) => _activations.Writer.TryWrite(source);
    public void Activate() => Activate(ActivationSource.AppButton);

    /// <summary>Stops speaking and listening at once and goes back to standby.</summary>
    public void Stop()
    {
        _speech.Stop();
        _jarvis.Stop();
        lock (_lock) { _turn?.Cancel(); _session?.Cancel(); }
    }

    public void Reload() => _ = Task.Run(() => ConfigureAsync(_stopping), _stopping);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _stopping = stoppingToken;
        await Task.Yield(); // never block the host start-up (Kestrel starts after the hosted services)
        await ConfigureAsync(stoppingToken);
        IsRunning = true;
        try
        {
            await foreach (var source in _activations.Reader.ReadAllAsync(stoppingToken))
            {
                if (!_settings.Options.VoiceEnabled || !_settings.Options.Enabled) continue;
                await SessionAsync(source, stoppingToken);
            }
        }
        catch (OperationCanceledException) { }
        finally
        {
            IsRunning = false;
            await _wake.DisposeAsync();
            _whisperWake.Dispose();
            _mic.Dispose();
        }
    }

    // ============================================================ configuration

    private async Task ConfigureAsync(CancellationToken ct)
    {
        await _configure.WaitAsync(ct);
        try
        {
            var o = _settings.Options;
            _jarvis.UseLocalIntents = o.LocalIntents;
            _jarvis.SmartToolSelection = o.SmartToolSelection;
            _jarvis.Composer.Irony = o.DynamicSpokenResponses ? o.PersonalityIrony : 0;
            _speech.Volume = Math.Clamp(o.SpeechVolume, 0, 100) / 100f;
            _speech.PhoneticLexicon = o.PhoneticLexicon;
            ApplyBargeInSensitivity(o.BargeInSensitivity);
            try { EnsureSynthesizer(); _error = null; }
            catch (Exception e) { _error = "Speech engine unavailable: " + e.Message; }

            await _wake.StopAsync();
            _whisperWake.Stop();
            _wakeEngine = "off";
            if (o.Enabled && o.VoiceEnabled && o.WakeWordEnabled)
            {
                if (o.WakeEngine is "auto" or "windows") await _wake.StartAsync();
                if (_wake.IsRunning) _wakeEngine = "windows (" + string.Join("+", _wake.Languages) + ")";
                if (o.WakeEngine == "whisper" || (o.WakeEngine == "auto" && !_wake.IsRunning))
                {
                    await _whisperWake.StartAsync(ct);
                    if (_whisperWake.IsRunning) _wakeEngine = _wake.IsRunning ? _wakeEngine + " + whisper" : "whisper";
                }
                if (WakeError() is { } err) _log.LogWarning("JARVIS wake word: {Error}", err);
            }
            Publish("standby");
        }
        finally { _configure.Release(); }
    }

    private void ApplyBargeInSensitivity(int level)
    {
        var s = Math.Clamp(level, 1, 10);
        // 1 = only loud, clear speech; 10 = very sensitive.
        _bargeIn.EchoMargin = 4.0 - s * 0.3;           // 3.7 … 1.0
        _bargeIn.NoiseMargin = 5.0 - s * 0.3;          // 4.7 … 2.0
        _bargeIn.MinRms = 1300 - s * 100;              // 1200 … 300
        _bargeIn.TriggerMs = 320 - s * 20;             // 300 … 120 ms
    }

    private ISpeechSynthesizer EnsureSynthesizer()
    {
        var o = _settings.Options;
        var provider = o.TtsProvider;
        if (provider == "auto")
            provider = !string.IsNullOrWhiteSpace(o.AzureRegion) && _settings.HasAzureSpeechKey ? "azure"
                : File.Exists(Path.Combine(_dataDirectory, "kokoro", "kokoro.onnx")) ? "kokoro"
                : File.Exists(Path.Combine(_dataDirectory, "piper", "piper", "piper.exe")) ? "piper" : "windows";
        lock (_lock)
        {
            if (_synth is null || _synthKey != provider)
            {
                _synth?.Dispose();
                _synth = provider switch
                {
                    "azure" => new AzureSynthesizer(_settings, _log),
                    "piper" => new PiperSynthesizer(_dataDirectory),
                    "kokoro" => new KokoroTts(_dataDirectory),
                    _ => new WindowsSynthesizer(),
                };
                _synthKey = provider;
                _synthConfig = null;
            }
            // Reconfigure only when the voice settings changed (Piper restarts its process on a new configuration).
            var config = string.Join('|', o.VoiceName, o.SpeechRatePercent, o.AzureRegion, o.AzureVoice);
            if (config != _synthConfig) { _synth.Configure(o); _synthConfig = config; }
            _speech.Synthesizer = _synth;
            return _synth;
        }
    }

    // ============================================================ wake & commands

    private void OnHeard(VoiceCommand command)
    {
        var o = _settings.Options;
        switch (command)
        {
            case VoiceCommand.Wake:
                if (!o.Enabled || !o.VoiceEnabled || !o.WakeWordEnabled) return;
                _diagnostics.WakeDetected();
                if (_sessionActive)
                {
                    // Already awake: "Jarvis" while it speaks = the user wants the floor.
                    if (_speech.IsSpeaking) Interrupt("wake phrase");
                    return;
                }
                _jarvis.NotifyVoiceWake();
                Activate(ActivationSource.WakeWord);
                break;
            case VoiceCommand.Stop:
                _diagnostics.StopCommand();
                if (_sessionActive) Interrupt("stop command", listenAfter: true);
                else Stop();
                break;
            case VoiceCommand.Standby:
                Stop();
                break;
        }
    }

    private volatile bool _interrupted;
    private IReadOnlyList<byte[]>? _bargePreRoll;

    /// <summary>Barge-in: silence JARVIS, drop the queue, cancel the AI request, listen to the user.</summary>
    private void Interrupt(string reason, bool listenAfter = true, IReadOnlyList<byte[]>? preRoll = null)
    {
        _interrupted = listenAfter;
        _bargePreRoll = preRoll;
        _speech.Stop();
        _jarvis.Stop();
        lock (_lock) _turn?.Cancel();
        _diagnostics.BargeIn();
        _jarvis.SetState(JarvisState.Interrupted, reason);
        Publish("interrupted");
        _log.LogInformation("JARVIS interrupted ({Reason})", reason);
    }

    // ============================================================ session

    private async Task SessionAsync(ActivationSource source, CancellationToken stoppingToken)
    {
        using var session = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        lock (_lock) { _session = session; _unload?.Cancel(); }
        var ct = session.Token;
        var o = _settings.Options;
        _sessionActive = true;
        _whisperWake.Paused = true;
        try
        {
            EnsureSynthesizer();
            var load = Task.Run(() => _whisper.EnsureModelAsync(o.WhisperModel, ct), ct); // load while greeting
            var greeting = o.DynamicSpokenResponses ? _jarvis.Composer.Say(Situation.Wake) : "Pronto, dimmi.";
            await SpeakAsync(Single(greeting), ct, allowBargeIn: true);
            await load;

            var misses = 0;
            while (!ct.IsCancellationRequested)
            {
                var preRoll = _bargePreRoll;
                _bargePreRoll = null;
                var wasInterrupted = _interrupted;
                _interrupted = false;

                _jarvis.SetState(JarvisState.Listening);
                Publish("listening");
                var vad = new VoiceActivityDetector { SilenceMs = o.SilenceMs, NoSpeechTimeoutMs = o.ListenTimeoutSeconds * 1000 };
                var recSw = Stopwatch.StartNew();
                var wav = await MicRecorder.RecordAsync(_mic, vad, ct, preRoll, _bargeIn.NoiseFloor);
                _diagnostics.Stage("record", recSw.Elapsed.TotalMilliseconds, wav is not null);
                if (wav is null)
                {
                    if (wasInterrupted) continue;
                    if (++misses >= 2) { await SpeakAsync(Single(_jarvis.Composer.Say(Situation.Standby)), ct, allowBargeIn: true); break; }
                    await SpeakAsync(Single(_jarvis.Composer.Say(Situation.StillThere)), ct, allowBargeIn: true);
                    continue;
                }
                misses = 0;

                _jarvis.SetState(JarvisState.Thinking, "transcribing");
                Publish("transcribing");
                var sttSw = Stopwatch.StartNew();
                var text = await _whisper.TranscribeAsync(wav, o.WhisperModel, ct);
                _diagnostics.Stage("transcribe", sttSw.Elapsed.TotalMilliseconds, text.Length > 0);
                if (text.Length == 0) { await SpeakAsync(Single(_jarvis.Composer.Say(Situation.NotUnderstood)), ct, allowBargeIn: true); continue; }

                switch (VoiceCommands.Classify(text))
                {
                    case VoiceCommand.Stop: _jarvis.SetState(JarvisState.Standby); continue;
                    case VoiceCommand.Standby: await SpeakAsync(Single(_jarvis.Composer.Say(Situation.Standby)), ct, allowBargeIn: false); return;
                    case VoiceCommand.Wake: await SpeakAsync(Single(_jarvis.Composer.Say(Situation.Interrupted)), ct, allowBargeIn: true); continue;
                }

                await AnswerAsync(text, ct);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception e)
        {
            _log.LogWarning(e, "JARVIS voice session failed");
            var message = e is FileNotFoundException && e.Message.Contains("Native Library", StringComparison.OrdinalIgnoreCase)
                ? "Whisper non disponibile: librerie native mancanti. Reinstalla l'agent completo."
                : "Sessione vocale interrotta: " + e.Message;
            _jarvis.SetState(JarvisState.Error, message);
            Publish("error", message);
            try { await _speech.SayAsync("Non riesco a continuare la sessione vocale. Controlla lo stato di JARVIS nell'app.", stoppingToken); }
            catch (Exception speechError) { _log.LogWarning(speechError, "JARVIS could not speak the session error"); }
        }
        finally
        {
            _sessionActive = false;
            _whisperWake.Paused = false;
            lock (_lock) _session = null;
            if (_jarvis.State != JarvisState.Error) _jarvis.SetState(JarvisState.Standby);
            Publish("standby");
            ScheduleUnload();
        }
    }

    /// <summary>One request: AI/local answer streamed into speech, sentence by sentence, with barge-in.</summary>
    private async Task AnswerAsync(string text, CancellationToken sessionCt)
    {
        using var turn = CancellationTokenSource.CreateLinkedTokenSource(sessionCt);
        lock (_lock) _turn = turn;
        var ct = turn.Token;
        var sw = Stopwatch.StartNew();
        var sentences = Channel.CreateUnbounded<string>();
        lock (_lock) _turnSentences = sentences.Writer;
        var firstSentence = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var producer = Task.Run(async () =>
        {
            var splitter = new SentenceStream();
            try
            {
                await foreach (var chunk in _jarvis.AskStreamAsync(text, ct))
                    foreach (var s in splitter.Push(chunk)) { firstSentence.TrySetResult(); await sentences.Writer.WriteAsync(s, ct); }
                foreach (var s in splitter.Flush()) { firstSentence.TrySetResult(); await sentences.Writer.WriteAsync(s, ct); }
            }
            catch (OperationCanceledException) { }
            finally { firstSentence.TrySetResult(); lock (_lock) _turnSentences = null; sentences.Writer.TryComplete(); }
        }, CancellationToken.None);

        // A long AI request gets one short "working on it" line, never repeated within the request.
        var filler = Task.Run(async () =>
        {
            var done = await Task.WhenAny(firstSentence.Task, Task.Delay(1800, ct)) == firstSentence.Task;
            if (!done && !ct.IsCancellationRequested && !_speech.IsProducingAudio && !_answeringConfirmation)
                await sentences.Writer.WriteAsync(_jarvis.Composer.Say(Situation.Working), ct);
        }, CancellationToken.None);

        try
        {
            await SpeakAsync(sentences.Reader.ReadAllAsync(ct), ct, allowBargeIn: true, onFirstAudio: () => _diagnostics.Stage("first_audio", sw.Elapsed.TotalMilliseconds));
        }
        catch (OperationCanceledException) when (!sessionCt.IsCancellationRequested) { /* barge-in: the loop records the new request */ }
        finally
        {
            turn.Cancel();
            try { await producer; } catch (Exception) { }
            try { await filler; } catch (Exception) { }
            lock (_lock) { if (ReferenceEquals(_turn, turn)) _turn = null; _turnSentences = null; }
            _diagnostics.Stage("voice_turn", sw.Elapsed.TotalMilliseconds, !_interrupted);
        }
    }

    /// <summary>Speaks, monitoring the microphone for barge-in when allowed.</summary>
    private async Task SpeakAsync(IAsyncEnumerable<string> sentences, CancellationToken ct, bool allowBargeIn, Action? onFirstAudio = null)
    {
        EnsureSynthesizer();
        IDisposable? monitor = null;
        var o = _settings.Options;
        if (allowBargeIn && o.BargeInEnabled)
        {
            try
            {
                monitor = _mic.Listen(frame =>
                {
                    if (!_speech.IsSpeaking || _answeringConfirmation) return;
                    if (_bargeIn.FeedMic(AudioMath.Rms(frame), 20))
                        Interrupt("user speech", listenAfter: true, preRoll: _mic.Recent(700));
                });
            }
            catch (Exception e) { _log.LogDebug("Barge-in monitor unavailable: {Message}", e.Message); }
        }
        void FirstAudio()
        {
            // SPEAKING when sound actually starts (before that the assistant reports THINKING/EXECUTING itself).
            _jarvis.SetState(JarvisState.Speaking);
            Publish("speaking");
            onFirstAudio?.Invoke();
        }
        _speech.PlaybackStarted += FirstAudio;
        var sw = Stopwatch.StartNew();
        try { await _speech.SpeakAsync(sentences, ct); }
        finally
        {
            _speech.PlaybackStarted -= FirstAudio;
            monitor?.Dispose();
            _diagnostics.Stage("tts", sw.Elapsed.TotalMilliseconds);
            PublishEcho();
        }
    }

    private static async IAsyncEnumerable<string> Single(string text)
    {
        foreach (var s in Sentences.Split(text)) yield return s;
        await Task.CompletedTask;
    }

    // ============================================================ voice confirmations

    private void OnConfirmationRequested(JsonObject info)
    {
        if (!_sessionActive) return; // not talking with the user: the phone answers
        var id = info["id"]?.ToString();
        if (id is null) return;
        var ct = _session?.Token ?? CancellationToken.None;
        _ = Task.Run(async () =>
        {
            _answeringConfirmation = true;
            try
            {
                var question = _jarvis.Composer.Say(Situation.ConfirmQuestion, Slots.Of(("message", info["message"]?.ToString())));
                await AskAloudAsync(question, ct);
                for (var attempt = 0; attempt < 2; attempt++)
                {
                    if (attempt > 0) await AskAloudAsync("Scusa, confermi? Rispondi sì o no.", ct);
                    _jarvis.SetState(JarvisState.Listening, "confirmation");
                    var wav = await MicRecorder.RecordAsync(_mic, new VoiceActivityDetector { SilenceMs = 700, NoSpeechTimeoutMs = 8000, MaxUtteranceMs = 6000 }, ct);
                    if (wav is null) break;
                    var answer = VoiceCommands.ClassifyConfirmation(await _whisper.TranscribeAsync(wav, _settings.Options.WhisperModel, ct, prompt: "Confermo. Sì. No, annulla."));
                    if (answer is null) continue;
                    _confirmations.Answer(id, answer.Value);
                    return;
                }
                _confirmations.Answer(id, false); // no clear yes: never send
            }
            catch (Exception e) when (e is not OperationCanceledException) { _log.LogWarning(e, "Voice confirmation failed"); _confirmations.Answer(id, false); }
            catch (OperationCanceledException) { _confirmations.Answer(id, false); }
            finally { _answeringConfirmation = false; }
        }, CancellationToken.None);
    }

    /// <summary>
    /// Speaks a question in the middle of an answer: it is appended to the sentences of the current turn (starting a
    /// second playback would cancel the turn waiting for this very confirmation), then waits until it has been heard.
    /// </summary>
    private async Task AskAloudAsync(string question, CancellationToken ct)
    {
        ChannelWriter<string>? writer;
        lock (_lock) writer = _turnSentences;
        if (writer is null || !writer.TryWrite(question))
        {
            for (var i = 0; i < 100 && _speech.IsSpeaking; i++) await Task.Delay(100, ct);
            await _speech.SayAsync(question, ct);
            return;
        }
        await Task.Delay(250, ct);
        var quiet = 0;
        for (var i = 0; i < 300 && quiet < 3; i++)   // max 30 s
        {
            quiet = _speech.IsProducingAudio ? 0 : quiet + 1;
            await Task.Delay(100, ct);
        }
    }

    // ============================================================ resources & diagnostics

    private void ScheduleUnload()
    {
        var o = _settings.Options;
        if (!o.LowResourceMode) return;
        var cts = new CancellationTokenSource();
        lock (_lock) { _unload?.Cancel(); _unload = cts; }
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(Math.Clamp(o.IdleUnloadDelaySeconds, 0, 900)), cts.Token);
                if (_sessionActive) return;
                _whisper.Unload();
                lock (_lock) _synth?.Release();
                GC.Collect(2, GCCollectionMode.Optimized, blocking: false, compacting: true);
                _log.LogInformation("JARVIS idle: speech models released");
                Publish("standby");
            }
            catch (OperationCanceledException) { }
        });
    }

    private void Publish(string state, string? error = null)
    {
        var o = _settings.Options;
        _diagnostics.Voice = new VoiceStatus
        {
            State = state,
            WakeEngine = o.WakeWordEnabled ? _wakeEngine : "off",
            WakeStatus = !o.WakeWordEnabled ? "disabled" : WakeError() ?? (_wakeEngine == "off" ? "not running" : "listening"),
            SttEngine = "whisper.cpp " + o.WhisperModel + (_whisper.IsLoaded ? " (loaded)" : " (not loaded)"),
            TtsEngine = _synth?.Name ?? o.TtsProvider,
            VadStatus = _sessionActive ? state : "idle",
            EchoControl = o.BargeInEnabled ? "barge-in with adaptive echo gate" : "barge-in disabled",
            EchoCoupling = Math.Round(_bargeIn.Coupling, 3),
            WhisperLoaded = _whisper.IsLoaded,
            Error = error ?? _error,
        };
    }

    private void PublishEcho() => _diagnostics.Voice = _diagnostics.Voice with { EchoCoupling = Math.Round(_bargeIn.Coupling, 3) };

    public override void Dispose()
    {
        _confirmations.Requested -= OnConfirmationRequested;
        _speech.Dispose();
        _whisper.Dispose();
        _whisperWake.Dispose();
        _mic.Dispose();
        lock (_lock) _synth?.Dispose();
        base.Dispose();
    }
}
