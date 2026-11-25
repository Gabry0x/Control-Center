using System.Text;
using NAudio.Utils;
using NAudio.Wave;
using PcControlCenter.Core.Jarvis;
using Whisper.net;
using Windows.Media.SpeechRecognition;

namespace PcControlCenter.Agent.Desktop.Voice;

/// <summary>
/// Local wake word / command spotting with the offline Windows recognizers (grammar of fixed phrases, nothing is sent
/// anywhere). Two recognizers run side by side when available:
///  - Italian (it-IT): "Jarvis svegliati", "ehi Jarvis", "Jarvis basta"… including the spellings an Italian recognizer
///    expects for the way Italians say the name ("Giarvis");
///  - English (en-US/en-GB, if installed): "Jarvis wake up", "hey Jarvis" — the Italian recognizer alone recognized
///    the English phrase poorly.
/// </summary>
public sealed class WakeWordListener : IAsyncDisposable
{
    private readonly List<SpeechRecognizer> _recognizers = new();
    private volatile bool _running;

    public event Action<VoiceCommand>? Heard;
    public event Action<string, string>? Rejected; // (text, confidence)
    public string? Error { get; private set; }
    public IReadOnlyList<string> Languages { get; private set; } = Array.Empty<string>();
    public bool IsRunning => _running && _recognizers.Count > 0;

    public async Task StartAsync()
    {
        await StopAsync();
        Error = null;
        var errors = new List<string>();
        var langs = new List<string>();
        var supported = SpeechRecognizer.SupportedGrammarLanguages;
        var italian = supported.FirstOrDefault(l => l.LanguageTag.StartsWith("it", StringComparison.OrdinalIgnoreCase));
        var english = supported.FirstOrDefault(l => l.LanguageTag.StartsWith("en", StringComparison.OrdinalIgnoreCase));
        _running = true;
        if (italian is not null) await TryStart(italian, VoiceCommands.Phrases.Keys, "it");
        if (english is not null) await TryStart(english, VoiceCommands.EnglishPhrases, "en");
        if (italian is null && english is null) await TryStart(SpeechRecognizer.SystemSpeechLanguage, VoiceCommands.Phrases.Keys.Concat(VoiceCommands.EnglishPhrases).Distinct(), "system");
        Languages = langs;
        if (_recognizers.Count == 0)
        {
            _running = false;
            Error = errors.Count > 0 ? string.Join("; ", errors) : "No Windows speech recognizer is installed";
        }
        else if (italian is null) Error = "Italian speech recognition is not installed in Windows (Settings → Time & language → Speech): only the English phrases are recognized";

        async Task TryStart(Windows.Globalization.Language language, IEnumerable<string> phrases, string tag)
        {
            try
            {
                var r = new SpeechRecognizer(language);
                r.Constraints.Add(new SpeechRecognitionListConstraint(phrases.ToList(), "jarvis-" + tag));
                var compiled = await r.CompileConstraintsAsync();
                if (compiled.Status != SpeechRecognitionResultStatus.Success) { errors.Add($"{language.LanguageTag}: {compiled.Status}"); r.Dispose(); return; }
                r.ContinuousRecognitionSession.AutoStopSilenceTimeout = TimeSpan.FromDays(1);
                r.ContinuousRecognitionSession.ResultGenerated += (_, e) =>
                {
                    var cmd = ClassifyResult(e.Result.Status, e.Result.Confidence, e.Result.Text);
                    if (cmd != VoiceCommand.None) Heard?.Invoke(cmd);
                    else if (e.Result.Status == SpeechRecognitionResultStatus.Success) Rejected?.Invoke(e.Result.Text, e.Result.Confidence.ToString());
                };
                r.ContinuousRecognitionSession.Completed += async (_, _) =>
                {
                    // The session ends on audio problems or long inactivity: restart it while we are supposed to listen.
                    if (!_running) return;
                    await Task.Delay(1000);
                    try { if (_running) await r.ContinuousRecognitionSession.StartAsync(); } catch (Exception ex) { Error = "Wake word stopped: " + ex.Message; }
                };
                await r.ContinuousRecognitionSession.StartAsync();
                _recognizers.Add(r);
                langs.Add(language.LanguageTag);
            }
            catch (Exception e) when ((uint)e.HResult == 0x80045509 || e is UnauthorizedAccessException)
            {
                errors.Add("Microphone or speech access blocked: Windows Settings → Privacy → Microphone → allow desktop apps");
            }
            catch (Exception e) { errors.Add($"{language.LanguageTag}: {e.Message}"); }
        }
    }

    internal static VoiceCommand ClassifyResult(SpeechRecognitionResultStatus status, SpeechRecognitionConfidence confidence, string text)
    {
        if (status != SpeechRecognitionResultStatus.Success || confidence == SpeechRecognitionConfidence.Rejected)
            return VoiceCommand.None;
        var normalized = VoiceCommands.Normalize(text);
        var command = VoiceCommands.Phrases.TryGetValue(normalized, out var c) ? c
            : VoiceCommands.EnglishPhrases.Contains(normalized) ? (normalized.EndsWith("stop") ? VoiceCommand.Stop : normalized == "jarvis" ? VoiceCommand.None : VoiceCommand.Wake)
            : VoiceCommand.None;
        // Low confidence is accepted for the wake phrase only (a missed wake is worse than a rare false one);
        // stop/standby need medium or high confidence.
        return confidence == SpeechRecognitionConfidence.Low && command != VoiceCommand.Wake ? VoiceCommand.None : command;
    }

    public async Task StopAsync()
    {
        _running = false;
        var list = _recognizers.ToList();
        _recognizers.Clear();
        foreach (var r in list)
        {
            try { await r.ContinuousRecognitionSession.CancelAsync(); } catch (Exception) { }
            r.Dispose();
        }
    }

    public async ValueTask DisposeAsync() => await StopAsync();
}

/// <summary>
/// One shared microphone capture (16 kHz mono, 20 ms frames) for the recorder, the barge-in monitor and the Whisper
/// wake fallback. It runs only while someone listens (opening the device per request added latency and clicks).
/// </summary>
public sealed class MicrophoneHub : IDisposable
{
    public static readonly WaveFormat Format = new(16_000, 16, 1);
    private readonly object _lock = new();
    private readonly List<Action<byte[]>> _listeners = new();
    private WaveInEvent? _mic;
    private readonly Queue<byte[]> _history = new();

    public bool IsCapturing { get { lock (_lock) return _mic is not null; } }
    public string? Error { get; private set; }

    /// <summary>The last ~<paramref name="ms"/> ms captured (pre-roll for a request that began during playback).</summary>
    public IReadOnlyList<byte[]> Recent(int ms)
    {
        lock (_lock) return _history.TakeLast(Math.Max(1, ms / 20)).ToList();
    }

    public IDisposable Listen(Action<byte[]> onFrame)
    {
        lock (_lock)
        {
            _listeners.Add(onFrame);
            if (_mic is null) Start();
        }
        return new Release(() =>
        {
            lock (_lock)
            {
                _listeners.Remove(onFrame);
                if (_listeners.Count == 0) StopCapture();
            }
        });
    }

    private void Start()
    {
        var mic = new WaveInEvent { WaveFormat = Format, BufferMilliseconds = 20, NumberOfBuffers = 4 };
        mic.DataAvailable += (_, a) =>
        {
            var frame = a.Buffer.AsSpan(0, a.BytesRecorded).ToArray();
            Action<byte[]>[] listeners;
            lock (_lock)
            {
                _history.Enqueue(frame);
                while (_history.Count > 75) _history.Dequeue(); // 1.5 s
                listeners = _listeners.ToArray();
            }
            foreach (var l in listeners) { try { l(frame); } catch (Exception) { } }
        };
        mic.RecordingStopped += (_, a) => { if (a.Exception is not null) Error = a.Exception.Message; };
        try { mic.StartRecording(); _mic = mic; Error = null; }
        catch (Exception e) { mic.Dispose(); Error = "Microphone unavailable: " + e.Message; throw; }
    }

    private void StopCapture()
    {
        var mic = _mic;
        _mic = null;
        _history.Clear();
        if (mic is null) return;
        try { mic.StopRecording(); } catch (Exception) { }
        mic.Dispose();
    }

    private sealed class Release(Action action) : IDisposable
    {
        private int _done;
        public void Dispose() { if (Interlocked.Exchange(ref _done, 1) == 0) action(); }
    }

    public void Dispose() { lock (_lock) { _listeners.Clear(); StopCapture(); } }
}

/// <summary>Records one spoken request (16 kHz mono, what Whisper expects).</summary>
public static class MicRecorder
{
    /// <summary>
    /// WAV bytes of the request, or null when the user did not speak before the timeout. <paramref name="preRoll"/> is
    /// audio already captured (the start of a request spoken over JARVIS): recording then starts "in speech".
    /// </summary>
    public static async Task<byte[]?> RecordAsync(MicrophoneHub hub, VoiceActivityDetector vad, CancellationToken ct, IReadOnlyList<byte[]>? preRoll = null, double noiseFloor = 300)
    {
        var format = MicrophoneHub.Format;
        var pcm = new MemoryStream();
        var pending = new Queue<byte[]>();   // ~300 ms before speech starts, so the first syllable is not cut
        var started = false;
        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new object();
        if (preRoll is { Count: > 0 })
        {
            started = true;
            vad.ForceSpeech(noiseFloor);
            foreach (var p in preRoll) pcm.Write(p);
        }
        using var listen = hub.Listen(frame =>
        {
            lock (gate)
            {
                if (done.Task.IsCompleted) return;
                var ev = vad.Feed(frame);
                if (!started)
                {
                    if (ev == VadEvent.SpeechStarted) { started = true; foreach (var p in pending) pcm.Write(p); pending.Clear(); pcm.Write(frame); }
                    else { pending.Enqueue(frame); if (pending.Count > 15) pending.Dequeue(); }
                }
                else pcm.Write(frame);
                if (ev is VadEvent.SpeechEnded or VadEvent.TooLong) done.TrySetResult(true);
                else if (ev == VadEvent.NoSpeech) done.TrySetResult(false);
            }
        });
        await using var cancelReg = ct.Register(() => done.TrySetCanceled(ct));
        var spoke = await done.Task;
        lock (gate)
        {
            if (!spoke || pcm.Length < format.AverageBytesPerSecond / 3) return null; // under ~0.3 s: a noise, not a request
            var wav = new MemoryStream();
            using (var writer = new WaveFileWriter(new IgnoreDisposeStream(wav), format)) { pcm.Position = 0; pcm.CopyTo(writer); }
            return wav.ToArray();
        }
    }
}

/// <summary>
/// Local speech-to-text with whisper.cpp (Whisper.net, CPU). The model is downloaded once into the agent's data folder;
/// audio never leaves the PC. An initial prompt with the names JARVIS hears most (apps, technical words) biases the
/// decoder towards the right spelling ("KiCad", "ESP32", "WhatsApp" instead of "chi cad", "esp 32", "wats app").
/// </summary>
public sealed class WhisperTranscriber(string dataDirectory) : IDisposable
{
    private readonly SemaphoreSlim _lock = new(1, 1);
    private WhisperFactory? _factory;
    private string? _loaded;

    public const string Prompt = "Jarvis, apri WhatsApp. Cerca su Google tutorial KiCad. Apri Chrome e cerca ESP32. Arduino, Discord, Spotify, YouTube, GitHub.";

    public string? Status { get; private set; }
    public bool IsLoaded => _factory is not null;
    public string? LoadedModel => _loaded;

    public static string ModelUrl(string model) => $"https://huggingface.co/ggerganov/whisper.cpp/resolve/main/ggml-{model}.bin";

    public async Task EnsureModelAsync(string model, CancellationToken ct)
    {
        await _lock.WaitAsync(ct);
        try
        {
            if (_factory is not null && _loaded == model) return;
            var dir = Path.Combine(dataDirectory, "whisper");
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, $"ggml-{model}.bin");
            if (!File.Exists(path))
            {
                Status = $"Downloading the speech model ({model})…";
                using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
                var tmp = path + ".part";
                await using (var src = await http.GetStreamAsync(ModelUrl(model), ct))
                await using (var dst = File.Create(tmp)) await src.CopyToAsync(dst, ct);
                File.Move(tmp, path, overwrite: true);
            }
            _factory?.Dispose();
            _factory = WhisperFactory.FromPath(path);
            _loaded = model;
            Status = null;
        }
        catch (Exception e) when (e is HttpRequestException or IOException)
        {
            Status = "Speech model not available: " + e.Message;
            throw;
        }
        finally { _lock.Release(); }
    }

    public async Task<string> TranscribeAsync(byte[] wav, string model, CancellationToken ct, string? prompt = Prompt)
    {
        await EnsureModelAsync(model, ct);
        var builder = _factory!.CreateBuilder().WithLanguage("it").WithThreads(Math.Clamp(Environment.ProcessorCount - 1, 1, 8)).WithNoContext();
        if (!string.IsNullOrEmpty(prompt)) builder = builder.WithPrompt(prompt);
        using var processor = builder.Build();
        using var audio = new MemoryStream(wav);
        var text = new StringBuilder();
        await foreach (var segment in processor.ProcessAsync(audio, ct)) text.Append(segment.Text);
        return CleanTranscript(text.ToString());
    }

    /// <summary>Whisper invents subtitle credits on silence or noise, and may echo the prompt: those are not requests.</summary>
    public static string CleanTranscript(string text)
    {
        var t = text.Trim();
        if (t.Contains("sottotitoli", StringComparison.OrdinalIgnoreCase) || t.Contains("amara.org", StringComparison.OrdinalIgnoreCase)
            || t is "[BLANK_AUDIO]" or "(musica)" or "[Musica]" or "[MUSICA]" or "..." or "Grazie per la visione." or "Grazie a tutti.") return "";
        if (Prompt.Contains(t, StringComparison.OrdinalIgnoreCase) && t.Length > 20) return ""; // prompt echoed on silence
        return t;
    }

    public void Unload()
    {
        _lock.Wait();
        try { _factory?.Dispose(); _factory = null; _loaded = null; }
        finally { _lock.Release(); }
    }

    public void Dispose() { _factory?.Dispose(); _lock.Dispose(); }
}

/// <summary>
/// Wake word without the Windows recognizers (not installed, or blocked): short utterances (0.4–2.5 s) detected by the
/// VAD on the local microphone are transcribed locally by Whisper (tiny model, ~75 MB) and matched with the tolerant
/// matcher. Nothing is sent to the cloud; longer speech (conversations, TV) is ignored without being transcribed.
/// </summary>
public sealed class WhisperWakeListener(MicrophoneHub mic, string dataDirectory) : IDisposable
{
    private readonly WhisperTranscriber _whisper = new(dataDirectory);
    private IDisposable? _listen;
    private CancellationTokenSource? _cts;
    private readonly object _gate = new();
    private MemoryStream? _utterance;
    private VoiceActivityDetector _vad = NewVad();
    private int _busy;

    public event Action<VoiceCommand>? Heard;
    public string Model { get; set; } = "tiny";
    public string? Error { get; private set; }
    public bool IsRunning => _listen is not null;
    public bool Paused { get; set; }

    private static VoiceActivityDetector NewVad() => new() { SilenceMs = 450, NoSpeechTimeoutMs = int.MaxValue, MaxUtteranceMs = 3000 };

    public async Task StartAsync(CancellationToken ct)
    {
        Stop();
        try { await _whisper.EnsureModelAsync(Model, ct); }
        catch (Exception e) { Error = "Whisper wake model unavailable: " + e.Message; return; }
        _cts = new CancellationTokenSource();
        try { _listen = mic.Listen(OnFrame); Error = null; }
        catch (Exception e) { Error = e.Message; }
    }

    private void OnFrame(byte[] frame)
    {
        if (Paused) return;
        byte[]? done = null;
        lock (_gate)
        {
            var ev = _vad.Feed(frame);
            if (ev == VadEvent.SpeechStarted) { _utterance = new MemoryStream(); foreach (var p in mic.Recent(300)) _utterance.Write(p); }
            if (_utterance is not null) _utterance.Write(frame);
            if (ev == VadEvent.TooLong) { _utterance = null; _vad = NewVad(); }
            else if (ev == VadEvent.SpeechEnded && _utterance is not null)
            {
                var len = _utterance.Length;
                if (len is > 16_000 * 2 * 4 / 10 and < 16_000 * 2 * 25 / 10) done = _utterance.ToArray();
                _utterance = null;
            }
        }
        if (done is null || Interlocked.Exchange(ref _busy, 1) == 1) return;
        var token = _cts?.Token ?? CancellationToken.None;
        _ = Task.Run(async () =>
        {
            try
            {
                var wav = new MemoryStream();
                using (var w = new WaveFileWriter(new IgnoreDisposeStream(wav), MicrophoneHub.Format)) w.Write(done, 0, done.Length);
                var text = await _whisper.TranscribeAsync(wav.ToArray(), Model, token, prompt: "Jarvis, svegliati. Jarvis, wake up. Ehi Jarvis.");
                var cmd = VoiceCommands.MatchWake(text) ? VoiceCommand.Wake : VoiceCommands.Classify(text) is VoiceCommand.Stop && VoiceCommands.Normalize(text).Contains("jarvis") ? VoiceCommand.Stop : VoiceCommand.None;
                if (cmd != VoiceCommand.None) Heard?.Invoke(cmd);
            }
            catch (Exception e) when (e is not OperationCanceledException) { Error = "Whisper wake: " + e.Message; }
            catch (OperationCanceledException) { }
            finally { Interlocked.Exchange(ref _busy, 0); }
        }, token);
    }

    public void Stop()
    {
        _cts?.Cancel(); _cts?.Dispose(); _cts = null;
        _listen?.Dispose(); _listen = null;
    }

    public void Dispose() { Stop(); _whisper.Dispose(); }
}
