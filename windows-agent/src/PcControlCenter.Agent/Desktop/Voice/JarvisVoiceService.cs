using System.Threading.Channels;
using PcControlCenter.Agent.Services;
using PcControlCenter.Core.Jarvis;

namespace PcControlCenter.Agent.Desktop.Voice;

/// <summary>
/// The voice loop of JARVIS on the PC (runs while the agent runs, also when no window is open):
///   standby ── "Jarvis, wake up" (local recognizer) or the app's mic button ──▶ chime + "Pronto, dimmi."
///   ▶ listen until a pause (VAD) ▶ Whisper (local) ▶ JarvisAssistant (LLM + tools) ▶ speak the answer
///   ▶ listen again for a follow-up; silence for a while or "torna in standby" ▶ standby.
/// "Jarvis, stop" interrupts at any moment (speech, listening, a running request).
/// </summary>
public sealed class JarvisVoiceService(JarvisAssistant jarvis, JarvisSettingsStore settings, AgentOptions agent, ILogger<JarvisVoiceService> log)
    : BackgroundService, IJarvisVoice
{
    private readonly Channel<bool> _activations = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });
    private readonly WakeWordListener _wake = new();
    private readonly Speaker _speaker = new();
    private readonly WhisperTranscriber _whisper = new(agent.DataDirectory);
    private readonly object _lock = new();
    private CancellationTokenSource? _session;
    private CancellationToken _stopping;
    private string? _error;

    public bool Available => settings.Options.VoiceEnabled && _error is null;

    public string? Status => !settings.Options.VoiceEnabled ? "Voice is disabled in JARVIS settings" : _error ?? _whisper.Status ?? _wake.Error;

    public void Activate() => _activations.Writer.TryWrite(true);

    public void Stop()
    {
        _speaker.Stop();
        jarvis.Stop();
        lock (_lock) _session?.Cancel();
    }

    public void Reload() => _ = Task.Run(ConfigureAsync, _stopping);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _stopping = stoppingToken;
        _wake.Heard += OnHeard;
        await ConfigureAsync();
        // Get the speech model ready in the background, so the first request is not slowed by the download.
        _ = Task.Run(async () =>
        {
            try { await _whisper.EnsureModelAsync(settings.Options.WhisperModel, stoppingToken); }
            catch (Exception e) when (e is not OperationCanceledException) { log.LogWarning("Whisper model not ready: {Message}", e.Message); }
        }, stoppingToken);

        try
        {
            await foreach (var activation in _activations.Reader.ReadAllAsync(stoppingToken))
            {
                if (!settings.Options.VoiceEnabled || !settings.Options.Enabled) continue;
                await SessionAsync(stoppingToken);
            }
        }
        catch (OperationCanceledException) { }
        finally
        {
            await _wake.DisposeAsync();
            _speaker.Dispose();
            _whisper.Dispose();
        }
    }

    private async Task ConfigureAsync()
    {
        var o = settings.Options;
        try { _speaker.Configure(o.VoiceName, o.SpeechVolume); _error = null; }
        catch (Exception e) { _error = "No Windows voice available: " + e.Message; }
        await _wake.StopAsync();
        if (o.Enabled && o.VoiceEnabled && o.WakeWordEnabled) await _wake.StartAsync();
        if (_wake.Error is { } err) log.LogWarning("JARVIS wake word: {Error}", err);
    }

    private void OnHeard(VoiceCommand command)
    {
        switch (command)
        {
            case VoiceCommand.Wake: Activate(); break;
            case VoiceCommand.Stop: Stop(); break;
            case VoiceCommand.Standby:
                Stop();
                _ = Task.Run(() => SayAsync("Torno in standby.", _stopping));
                break;
        }
    }

    private async Task SessionAsync(CancellationToken stoppingToken)
    {
        using var session = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        lock (_lock) _session = session;
        var ct = session.Token;
        var o = settings.Options;
        try
        {
            await _speaker.ChimeAsync(ct);
            await SayAsync("Pronto, dimmi.", ct);
            var misses = 0;
            while (!ct.IsCancellationRequested)
            {
                jarvis.SetState(JarvisState.Listening);
                var vad = new VoiceActivityDetector { SilenceMs = o.SilenceMs, NoSpeechTimeoutMs = o.ListenTimeoutSeconds * 1000 };
                var wav = await MicRecorder.RecordAsync(vad, ct);
                if (wav is null) break; // nobody spoke: back to standby

                jarvis.SetState(JarvisState.Thinking, "transcribing");
                var text = await _whisper.TranscribeAsync(wav, o.WhisperModel, ct);
                if (text.Length == 0)
                {
                    if (++misses >= 2) break;
                    await SayAsync("Non ho capito, puoi ripetere?", ct);
                    continue;
                }
                misses = 0;

                switch (VoiceCommands.Classify(text))
                {
                    case VoiceCommand.Stop: return;
                    case VoiceCommand.Standby: await SayAsync("Torno in standby.", ct); return;
                }

                var answer = await jarvis.AskAsync(text, ct);
                await SayAsync(answer, ct);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception e)
        {
            log.LogWarning(e, "JARVIS voice session failed");
            jarvis.SetState(JarvisState.Error, e.Message);
            try { await SayAsync("Ho avuto un problema con l'audio.", stoppingToken); } catch (Exception) { }
        }
        finally
        {
            lock (_lock) _session = null;
            if (jarvis.State != JarvisState.Error) jarvis.SetState(JarvisState.Standby);
        }
    }

    private async Task SayAsync(string text, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        jarvis.SetState(JarvisState.Speaking);
        try { await _speaker.SpeakAsync(text, ct); }
        finally { if (jarvis.State == JarvisState.Speaking) jarvis.SetState(JarvisState.Standby); }
    }
}
