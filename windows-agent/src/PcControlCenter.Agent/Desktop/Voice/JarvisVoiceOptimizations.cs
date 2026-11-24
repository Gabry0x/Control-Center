using System.Diagnostics;
using Microsoft.Extensions.Logging;
using NAudio.Wave;
using PcControlCenter.Agent.Services;
using PcControlCenter.Core.Jarvis;
using Windows.Media.SpeechSynthesis;

namespace PcControlCenter.Agent.Desktop.Voice;

public interface IStreamingTts : IDisposable
{
    Task SpeakStreamAsync(IAsyncEnumerable<string> sentences, CancellationToken ct);
    void Stop();
    void Configure(string voiceName, int volume, int ratePercent = 100);
    static IReadOnlyList<string> GetAvailableVoices() => Speaker.ItalianVoices();
}

public sealed class StreamingWindowsTts : IStreamingTts
{
    private readonly SpeechSynthesizer _synth = new();
    private readonly object _lock = new();
    private readonly SemaphoreSlim _synthLock = new(1, 1);
    private readonly SemaphoreSlim _speakLock = new(1, 1);
    private WaveOutEvent? _output;
    private float _volume = 0.85f;
    private volatile bool _stopping;

    public void Configure(string voiceName, int volume, int ratePercent = 100)
    {
        _speakLock.Wait();
        try {
        var voices = SpeechSynthesizer.AllVoices;
        var voice = (string.IsNullOrWhiteSpace(voiceName) ? null : voices.FirstOrDefault(v => v.DisplayName.Contains(voiceName, StringComparison.OrdinalIgnoreCase)))
            ?? voices.FirstOrDefault(v => v.Language.StartsWith("it", StringComparison.OrdinalIgnoreCase))
            ?? SpeechSynthesizer.DefaultVoice;
        _synth.Voice = voice;
        _volume = Math.Clamp(volume, 0, 100) / 100f;
        _synth.Options.SpeakingRate = Math.Clamp(ratePercent / 100d, 0.5d, 6.0d);
        } finally { _speakLock.Release(); }
    }

    public static IReadOnlyList<string> GetAvailableVoices() =>
        SpeechSynthesizer.AllVoices.Where(v => v.Language.StartsWith("it", StringComparison.OrdinalIgnoreCase)).Select(v => v.DisplayName).ToList();

    public async Task SpeakStreamAsync(IAsyncEnumerable<string> sentences, CancellationToken ct)
    {
        await _speakLock.WaitAsync(ct);
        try { await SpeakStreamCoreAsync(sentences, ct); }
        finally { _speakLock.Release(); }
    }
private async Task SpeakStreamCoreAsync(IAsyncEnumerable<string> sentences, CancellationToken ct)
    {
        _stopping = false;
        await foreach (var sentence in sentences.WithCancellation(ct))
        {
            ct.ThrowIfCancellationRequested();
            if (_stopping) break;
            if (string.IsNullOrWhiteSpace(sentence)) continue;
            var audio = await SynthesizeAsync(sentence);
            await PlayAsync(new WaveFileReader(audio), ct);
        }
    }

    private async Task<MemoryStream> SynthesizeAsync(string sentence)
    {
        await _synthLock.WaitAsync();
        try { using var stream = await _synth.SynthesizeTextToStreamAsync(sentence); var memoryStream = new MemoryStream(); await stream.AsStreamForRead().CopyToAsync(memoryStream); memoryStream.Position = 0; return memoryStream; }
        finally { _synthLock.Release(); }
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
            using var stopReg = ct.Register(() => { try { output.Stop(); } catch (Exception) { } });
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

    public void Dispose() { Stop(); _synth.Dispose(); _synthLock.Dispose(); _speakLock.Dispose(); }
}

public sealed class AzureSpeechTts : IStreamingTts
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };
    private readonly JarvisSettingsStore _settings;
    private readonly ILogger _log;
    private readonly StreamingWindowsTts _fallback = new();
    private readonly object _gate = new();
    private readonly SemaphoreSlim _speakLock = new(1, 1);
    private WaveOutEvent? _output;
    private string _region = "";
    private string _voice = "it-IT-DiegoNeural";
    private int _rate = 100;
    private float _volume = .85f;
    private volatile bool _stopping;

    public AzureSpeechTts(JarvisSettingsStore settings, ILogger log) { _settings = settings; _log = log; }
    public void Configure(string voiceName, int volume, int ratePercent = 100)
    {
        _speakLock.Wait();
        try {
        var o = _settings.Options;
        _region = o.AzureRegion.Trim().ToLowerInvariant();
        _voice = string.IsNullOrWhiteSpace(o.AzureVoice) ? "it-IT-DiegoNeural" : o.AzureVoice.Trim();
        _rate = Math.Clamp(ratePercent, 50, 200);
        _volume = Math.Clamp(volume, 0, 100) / 100f;
        _fallback.Configure(voiceName, volume, o.SpeechRatePercent);
        } finally { _speakLock.Release(); }
    }
    public async Task SpeakStreamAsync(IAsyncEnumerable<string> sentences, CancellationToken ct)
    {
        await _speakLock.WaitAsync(ct);
        try { await SpeakStreamCoreAsync(sentences, ct); }
        finally { _speakLock.Release(); }
    }
private async Task SpeakStreamCoreAsync(IAsyncEnumerable<string> sentences, CancellationToken ct)
    {
        _stopping = false;
        await foreach (var text in sentences.WithCancellation(ct))
        {
            if (_stopping) return;
            if (string.IsNullOrWhiteSpace(text)) continue;
            try { await SpeakAzureAsync(text, ct); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                _log.LogWarning("Azure speech failed ({Reason}); using Windows speech.", ex.GetType().Name);
                await _fallback.SpeakStreamAsync(Single(text), ct);
            }
        }
    }
    private async Task SpeakAzureAsync(string text, CancellationToken ct)
    {
        if (!System.Text.RegularExpressions.Regex.IsMatch(_region, "^[a-z0-9-]{2,64}$")) throw new InvalidOperationException("Invalid Azure speech region");
        var key = _settings.GetAzureSpeechKey();
        if (string.IsNullOrWhiteSpace(key)) throw new InvalidOperationException("Azure speech key is not configured");
        var uri = new Uri($"https://{_region}.tts.speech.microsoft.com/cognitiveservices/v1");
        var escapedText = System.Security.SecurityElement.Escape(text);
        var escapedVoice = System.Security.SecurityElement.Escape(_voice);
        var ssml = $"<speak version=\"1.0\" xmlns=\"http://www.w3.org/2001/10/synthesis\" xml:lang=\"it-IT\"><voice name=\"{escapedVoice}\"><prosody rate=\"{_rate}%\">{escapedText}</prosody></voice></speak>";
        using var request = new HttpRequestMessage(HttpMethod.Post, uri);
        request.Headers.TryAddWithoutValidation("Ocp-Apim-Subscription-Key", key);
        request.Headers.TryAddWithoutValidation("X-Microsoft-OutputFormat", "raw-24khz-16bit-mono-pcm");
        request.Content = new StringContent(ssml, System.Text.Encoding.UTF8, "application/ssml+xml");
        using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        await using var network = await response.Content.ReadAsStreamAsync(ct);
        await PlayAsync(new RawSourceWaveStream(network, new WaveFormat(24000, 16, 1)), ct);
    }
    private async Task PlayAsync(WaveStream source, CancellationToken ct)
    {
        using (source)
        using (var output = new WaveOutEvent())
        {
            var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            output.PlaybackStopped += (_, _) => done.TrySetResult();
            output.Init(source); output.Volume = _volume;
            lock (_gate) _output = output;
            using var reg = ct.Register(() => { try { output.Stop(); } catch { } });
            output.Play(); await done.Task;
            lock (_gate) _output = null;
            ct.ThrowIfCancellationRequested();
        }
    }
    private static async IAsyncEnumerable<string> Single(string text) { yield return text; await Task.CompletedTask; }
    public void Stop() { _stopping = true; lock (_gate) { try { _output?.Stop(); } catch { } } _fallback.Stop(); }
    public void Dispose() { Stop(); _fallback.Dispose(); _speakLock.Dispose(); }
}
public enum JarvisResourceState
{
    Standby,
    Listening,
    Thinking,
    Executing,
    Speaking,
    Error
}

public sealed class ResourceManager : IDisposable
{
    private readonly JarvisSettingsStore _settings;
    private readonly string _dataDirectory;
    private readonly ILogger _log;

    private WhisperTranscriber? _whisper;
    private Speaker? _speaker;
    private IStreamingTts? _streamingTts;
    private readonly SemaphoreSlim _whisperLock = new(1, 1);
    private readonly SemaphoreSlim _whisperUseLock = new(1, 1);
    private readonly SemaphoreSlim _ttsLock = new(1, 1);
    private readonly SemaphoreSlim _ttsSessionLock = new(1, 1);
    private readonly object _unloadGate = new();
    private CancellationTokenSource? _unloadCts;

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
        if (newState == JarvisResourceState.Standby)
        {
            _state = JarvisResourceState.Standby;
            if (_settings.Options.LowResourceMode) ScheduleWhisperUnload();
            else CancelWhisperUnload();
            return;
        }
        CancelWhisperUnload();
        if (newState == JarvisResourceState.Error)
        {
            _state = newState;
            await ReleaseHeavyResourcesAsync();
            return;
        }
        switch (newState)
        {
            case JarvisResourceState.Listening:
                await EnsureWhisperLoadedAsync(ct);
                break;
            case JarvisResourceState.Thinking:
                await EnsureWhisperLoadedAsync(ct);
                await EnsureTtsReadyAsync();
                break;
            case JarvisResourceState.Executing:
            case JarvisResourceState.Speaking:
                await EnsureTtsReadyAsync();
                break;
        }
        _state = newState;
    }

    public void ConfigureSpeech()
    {
        _ttsSessionLock.Wait();
        try
        {
            var options = _settings.Options;
            Speaker? speaker;
            lock (_ttsLock) speaker = _speaker;
            speaker?.Configure(options.VoiceName, options.SpeechVolume, options.SpeechRatePercent);
            EnsureTtsReadyAsync().GetAwaiter().GetResult();
        }
        finally { _ttsSessionLock.Release(); }
        if (_state == JarvisResourceState.Standby && _settings.Options.LowResourceMode) ScheduleWhisperUnload();
        else CancelWhisperUnload();
    }

    public async Task SpeakStreamAsync(IAsyncEnumerable<string> sentences, CancellationToken ct)
    {
        await _ttsSessionLock.WaitAsync(ct);
        try
        {
            await EnsureTtsReadyAsync();
            await _streamingTts!.SpeakStreamAsync(sentences, ct);
        }
        finally { _ttsSessionLock.Release(); }
    }
    private void ScheduleWhisperUnload()
    {
        CancelWhisperUnload();
        var cts = new CancellationTokenSource();
        lock (_unloadGate) _unloadCts = cts;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(Math.Clamp(_settings.Options.IdleUnloadDelaySeconds, 0, 900)), cts.Token);
                if (_state == JarvisResourceState.Standby && _settings.Options.LowResourceMode)
                    await ReleaseHeavyResourcesAsync();
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { _log.LogWarning(ex, "Delayed Whisper unload failed"); }
            finally
            {
                lock (_unloadGate) if (ReferenceEquals(_unloadCts, cts)) _unloadCts = null;
                cts.Dispose();
            }
        });
    }

    private void CancelWhisperUnload()
    {
        lock (_unloadGate)
        {
            _unloadCts?.Cancel();
            _unloadCts = null;
        }
    }
    public void StopSpeech()
    {
        Speaker? speaker;
        IStreamingTts? tts;
        lock (_ttsLock) { speaker = _speaker; tts = _streamingTts; }
        speaker?.Stop();
        tts?.Stop();
    }
    public async Task<string> TranscribeAsync(byte[] wav, string model, CancellationToken ct)
    {
        await _whisperUseLock.WaitAsync(ct);
        try { await EnsureWhisperLoadedAsync(ct); return await _whisper!.TranscribeAsync(wav, model, ct); }
        finally { _whisperUseLock.Release(); }
    }

    public async Task<WhisperTranscriber> GetWhisperAsync(CancellationToken ct)
    {
        await EnsureWhisperLoadedAsync(ct);
        return _whisper!;
    }

    public async Task<IStreamingTts> GetStreamingTtsAsync()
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
                var options = _settings.Options;
                _speaker.Configure(options.VoiceName, options.SpeechVolume, options.SpeechRatePercent);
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
            var options = _settings.Options;
            var matchesProvider = options.TtsProvider switch
            {
                "azure" => _streamingTts is AzureSpeechTts,
                "piper" => _streamingTts is PiperTts,
                "kokoro" => _streamingTts is KokoroTts,
                _ => _streamingTts is StreamingWindowsTts,
            };
            if (!matchesProvider)
            {
                _streamingTts?.Dispose();
                _streamingTts = options.TtsProvider switch
                {
                    "azure" => new AzureSpeechTts(_settings, _log),
                    "piper" => new PiperTts(_dataDirectory),
                    "kokoro" => new KokoroTts(_dataDirectory),
                    _ => new StreamingWindowsTts(),
                };
            }
            var tts = _streamingTts ?? throw new InvalidOperationException("Speech provider was not initialized.");
            tts.Configure(options.VoiceName, options.SpeechVolume, options.SpeechRatePercent);
        }
        return Task.CompletedTask;
    }
    private async Task ReleaseHeavyResourcesAsync()
    {
        await _whisperUseLock.WaitAsync();
        try {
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
        }
        finally { _whisperUseLock.Release(); }
    }

    public void Dispose()
    {
        CancelWhisperUnload();
        _whisperUseLock.Wait();
        try
        {
            _whisperLock.Wait();
            try { _whisper?.Dispose(); _whisper = null; }
            finally { _whisperLock.Release(); }
        }
        finally { _whisperUseLock.Release(); }
        _ttsSessionLock.Wait();
        try { _speaker?.Dispose(); _streamingTts?.Dispose(); _speaker = null; _streamingTts = null; }
        finally { _ttsSessionLock.Release(); }
    }
}
