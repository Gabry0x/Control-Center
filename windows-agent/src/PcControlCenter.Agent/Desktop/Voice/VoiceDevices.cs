using System.Text;
using NAudio.Utils;
using NAudio.Wave;
using PcControlCenter.Core.Jarvis;
using Whisper.net;
using Windows.Media.SpeechRecognition;
using Windows.Media.SpeechSynthesis;

namespace PcControlCenter.Agent.Desktop.Voice;

/// <summary>
/// Local wake word / command spotting with the offline Windows recognizer (it-IT, grammar of fixed phrases).
/// Nothing is sent anywhere; only the phrases in <see cref="VoiceCommands.Phrases"/> can be recognized.
/// </summary>
public sealed class WakeWordListener : IAsyncDisposable
{
    private SpeechRecognizer? _recognizer;
    private volatile bool _running;

    public event Action<VoiceCommand>? Heard;
    public string? Error { get; private set; }

    public async Task StartAsync()
    {
        await StopAsync();
        Error = null;
        try
        {
            var language = SpeechRecognizer.SupportedGrammarLanguages.FirstOrDefault(l => l.LanguageTag.StartsWith("it", StringComparison.OrdinalIgnoreCase))
                ?? SpeechRecognizer.SystemSpeechLanguage;
            var r = new SpeechRecognizer(language);
            r.Constraints.Add(new SpeechRecognitionListConstraint(VoiceCommands.Phrases.Keys, "jarvis-commands"));
            var compiled = await r.CompileConstraintsAsync();
            if (compiled.Status != SpeechRecognitionResultStatus.Success) { Error = $"Wake word unavailable ({compiled.Status})"; r.Dispose(); return; }
            r.ContinuousRecognitionSession.AutoStopSilenceTimeout = TimeSpan.FromDays(1);
            r.ContinuousRecognitionSession.ResultGenerated += (_, e) =>
            {
                var cmd = ClassifyResult(e.Result.Status, e.Result.Confidence, e.Result.Text);
                if (cmd != VoiceCommand.None) Heard?.Invoke(cmd);
            };
            r.ContinuousRecognitionSession.Completed += async (_, e) =>
            {
                // The session ends on audio problems or long inactivity: restart it while we are supposed to listen.
                if (!_running) return;
                await Task.Delay(1000);
                try { if (_running) await r.ContinuousRecognitionSession.StartAsync(); } catch (Exception ex) { Error = "Wake word stopped: " + ex.Message; }
            };
            await r.ContinuousRecognitionSession.StartAsync();
            _recognizer = r;
            _running = true;
        }
        catch (Exception e) when ((uint)e.HResult == 0x80045509 || e is UnauthorizedAccessException)
        {
            Error = "Microphone or speech access blocked: Windows Settings → Privacy → Microphone → allow desktop apps";
        }
        catch (Exception e) { Error = "Wake word unavailable: " + e.Message; }
    }

    internal static VoiceCommand ClassifyResult(SpeechRecognitionResultStatus status, SpeechRecognitionConfidence confidence, string text)
    {
        if (status != SpeechRecognitionResultStatus.Success || confidence == SpeechRecognitionConfidence.Rejected)
            return VoiceCommand.None;
        if (!VoiceCommands.Phrases.TryGetValue(VoiceCommands.Normalize(text), out var command))
            return VoiceCommand.None;
        return confidence == SpeechRecognitionConfidence.Low && command != VoiceCommand.Wake ? VoiceCommand.None : command;
    }

    public async Task StopAsync()
    {
        _running = false;
        var r = _recognizer;
        _recognizer = null;
        if (r is null) return;
        try { await r.ContinuousRecognitionSession.CancelAsync(); } catch (Exception) { }
        r.Dispose();
    }

    public async ValueTask DisposeAsync() => await StopAsync();
}

/// <summary>Records one spoken request from the default microphone (16 kHz mono, what Whisper expects).</summary>
public static class MicRecorder
{
    /// <summary>WAV bytes of the request, or null when the user did not speak before the timeout.</summary>
    public static async Task<byte[]?> RecordAsync(VoiceActivityDetector vad, CancellationToken ct)
    {
        var format = new WaveFormat(16_000, 16, 1);
        var pcm = new MemoryStream();
        var preRoll = new Queue<byte[]>();   // ~300 ms before speech starts, so the first syllable is not cut
        var started = false;
        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var mic = new WaveInEvent { WaveFormat = format, BufferMilliseconds = 20 };
        mic.DataAvailable += (_, a) =>
        {
            var buffer = a.Buffer.AsSpan(0, a.BytesRecorded);
            var ev = vad.Feed(buffer);
            if (!started)
            {
                if (ev == VadEvent.SpeechStarted) { started = true; foreach (var p in preRoll) pcm.Write(p); preRoll.Clear(); pcm.Write(buffer); }
                else { preRoll.Enqueue(buffer.ToArray()); if (preRoll.Count > 15) preRoll.Dequeue(); }
            }
            else pcm.Write(buffer);
            if (ev is VadEvent.SpeechEnded or VadEvent.TooLong) done.TrySetResult(true);
            else if (ev == VadEvent.NoSpeech) done.TrySetResult(false);
        };
        mic.RecordingStopped += (_, a) => { if (a.Exception is not null) done.TrySetException(a.Exception); else done.TrySetResult(started); };
        await using var cancelReg = ct.Register(() => done.TrySetCanceled(ct));
        mic.StartRecording();
        bool spoke;
        try { spoke = await done.Task; }
        finally { mic.StopRecording(); }
        if (!spoke || pcm.Length < format.AverageBytesPerSecond / 3) return null; // under ~0.3 s: a noise, not a request

        var wav = new MemoryStream();
        using (var writer = new WaveFileWriter(new IgnoreDisposeStream(wav), format)) { pcm.Position = 0; pcm.CopyTo(writer); }
        return wav.ToArray();
    }
}

/// <summary>
/// Local speech-to-text with whisper.cpp (Whisper.net, CPU). The model is downloaded once into the agent's data folder;
/// audio never leaves the PC.
/// </summary>
public sealed class WhisperTranscriber(string dataDirectory) : IDisposable
{
    private readonly SemaphoreSlim _lock = new(1, 1);
    private WhisperFactory? _factory;
    private string? _loaded;

    public string? Status { get; private set; }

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

    public async Task<string> TranscribeAsync(byte[] wav, string model, CancellationToken ct)
    {
        await EnsureModelAsync(model, ct);
        using var processor = _factory!.CreateBuilder().WithLanguage("it").Build();
        using var audio = new MemoryStream(wav);
        var text = new StringBuilder();
        await foreach (var segment in processor.ProcessAsync(audio, ct)) text.Append(segment.Text);
        return CleanTranscript(text.ToString());
    }

    /// <summary>Whisper invents subtitle credits on silence or noise: those are not requests.</summary>
    public static string CleanTranscript(string text)
    {
        var t = text.Trim();
        if (t.Contains("sottotitoli", StringComparison.OrdinalIgnoreCase) || t.Contains("amara.org", StringComparison.OrdinalIgnoreCase) || t is "[BLANK_AUDIO]" or "(musica)" or "[Musica]") return "";
        return t;
    }

    public void Dispose() { _factory?.Dispose(); _lock.Dispose(); }
}

/// <summary>
/// Italian speech with the Windows voices (Elsa, Cosimo…), played through NAudio so it can be stopped instantly.
/// Long answers are spoken sentence by sentence: the next sentence is synthesized while the current one plays.
/// </summary>
public sealed class Speaker : IDisposable
{
    private readonly SpeechSynthesizer _synth = new();
    private readonly object _lock = new();
    private readonly SemaphoreSlim _synthesisLock = new(1, 1);
    private readonly SemaphoreSlim _speakGate = new(1, 1);
    private WaveOutEvent? _output;
    private float _volume = 0.85f;

    public void Configure(string voiceName, int volume, int ratePercent = 100)
    {
        _speakGate.Wait();
        _synthesisLock.Wait();
        try {
        var voices = SpeechSynthesizer.AllVoices;
        var voice = (string.IsNullOrWhiteSpace(voiceName) ? null : voices.FirstOrDefault(v => v.DisplayName.Contains(voiceName, StringComparison.OrdinalIgnoreCase)))
            ?? voices.FirstOrDefault(v => v.Language.StartsWith("it", StringComparison.OrdinalIgnoreCase))
            ?? SpeechSynthesizer.DefaultVoice;
        _synth.Voice = voice;
        _volume = Math.Clamp(volume, 0, 100) / 100f;
        _synth.Options.SpeakingRate = Math.Clamp(ratePercent / 100d, 0.5d, 6.0d);
        } finally { _synthesisLock.Release(); _speakGate.Release(); }
    }

    public static IReadOnlyList<string> ItalianVoices() =>
        SpeechSynthesizer.AllVoices.Where(v => v.Language.StartsWith("it", StringComparison.OrdinalIgnoreCase)).Select(v => v.DisplayName).ToList();

    public async Task SpeakAsync(string text, CancellationToken ct)
    {
        await _speakGate.WaitAsync(ct);
        try { await SpeakCoreAsync(text, ct); }
        finally { _speakGate.Release(); }
    }

    private async Task SpeakCoreAsync(string text, CancellationToken ct)
    {
        var sentences = Sentences.Split(text);
        if (sentences.Count == 0) return;
        var next = SynthesizeAsync(sentences[0]);
        for (var i = 0; i < sentences.Count; i++)
        {
            var audio = await next;
            next = i + 1 < sentences.Count ? SynthesizeAsync(sentences[i + 1]) : null!;
            await PlayAsync(new WaveFileReader(audio), ct);
        }
    }

    private async Task<MemoryStream> SynthesizeAsync(string sentence)
    {
        await _synthesisLock.WaitAsync();
        try {
        using var stream = await _synth.SynthesizeTextToStreamAsync(sentence);
        var ms = new MemoryStream();
        await stream.AsStreamForRead().CopyToAsync(ms);
        ms.Position = 0;
        return ms;
        } finally { _synthesisLock.Release(); }
    }

    /// <summary>Two short rising tones: "I'm listening".</summary>
    public async Task ChimeAsync(CancellationToken ct)
    {
        await _speakGate.WaitAsync(ct);
        try { await ChimeCoreAsync(ct); }
        finally { _speakGate.Release(); }
    }

    private Task ChimeCoreAsync(CancellationToken ct)
    {
        var format = new WaveFormat(16_000, 16, 1);
        var pcm = new MemoryStream();
        foreach (var (freq, ms) in new[] { (880.0, 90), (1320.0, 120) })
        {
            var n = format.SampleRate * ms / 1000;
            for (var i = 0; i < n; i++)
            {
                var fade = Math.Min(1.0, Math.Min(i, n - i) / 160.0);
                var s = (short)(9000 * fade * Math.Sin(2 * Math.PI * freq * i / format.SampleRate));
                pcm.WriteByte((byte)s); pcm.WriteByte((byte)(s >> 8));
            }
        }
        pcm.Position = 0;
        return PlayAsync(new RawSourceWaveStream(pcm, format), ct);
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

    /// <summary>Stops the sentence being spoken right now.</summary>
    public void Stop() { lock (_lock) { try { _output?.Stop(); } catch (Exception) { } } }

    public void Dispose() { Stop(); _synth.Dispose(); _synthesisLock.Dispose(); _speakGate.Dispose(); }
}
