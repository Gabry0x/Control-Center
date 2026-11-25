using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using PcControlCenter.Agent.Services;
using PcControlCenter.Core.Jarvis;
using Windows.Media.SpeechSynthesis;

namespace PcControlCenter.Agent.Desktop.Voice;

/// <summary>Synthesized audio of one sentence.</summary>
public sealed record AudioClip(WaveFormat Format, byte[] Data);

/// <summary>A text-to-speech engine: text → audio. Playback, queueing and interruption are handled by <see cref="SpeechOutput"/>.</summary>
public interface ISpeechSynthesizer : IDisposable
{
    string Name { get; }
    void Configure(JarvisOptions options);
    Task<AudioClip> SynthesizeAsync(string text, CancellationToken ct);
    /// <summary>Frees models kept in memory (idle). The next synthesis reloads them.</summary>
    void Release() { }
}

/// <summary>
/// Speaks a stream of sentences through ONE audio output per answer: sentence N+1 is synthesized while N plays, there is
/// no device re-open between sentences, and <see cref="Stop"/> silences everything at once — current audio, queued
/// sentences and the synthesis in progress. The level of what is actually played is published (<see cref="Level"/>):
/// it is the echo reference of the barge-in detector.
/// </summary>
public sealed class SpeechOutput(ILogger log) : IDisposable
{
    private const int Rate = 24_000;
    private readonly object _gate = new();
    private CancellationTokenSource? _current;
    private QueueSampleProvider? _queue;
    private WaveOutEvent? _output;

    public ISpeechSynthesizer? Synthesizer { get; set; }
    /// <summary>A SpeakAsync call is active (it may be waiting for the next sentence).</summary>
    public bool IsSpeaking { get; private set; }
    /// <summary>Audio is being synthesized, queued or played right now (not just waiting for text).</summary>
    public bool IsProducingAudio => _synthesizing || (_queue?.HasAudio ?? false);
    private volatile bool _synthesizing;
    public bool PhoneticLexicon { get; set; } = true;
    public float Volume { get; set; } = 0.85f;
    /// <summary>RMS (16-bit scale) of each block sent to the speakers.</summary>
    public event Action<double>? Level;
    public event Action? PlaybackStarted;
    /// <summary>Time from SpeakAsync to the first audio sample (diagnostics).</summary>
    public double? LastFirstAudioMs { get; private set; }

    public async Task SpeakAsync(IAsyncEnumerable<string> sentences, CancellationToken ct)
    {
        var synth = Synthesizer ?? throw new InvalidOperationException("No speech engine configured");
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var queue = new QueueSampleProvider(WaveFormat.CreateIeeeFloatWaveFormat(Rate, 1));
        var meter = new LevelSampleProvider(new VolumeSampleProvider(queue) { Volume = Volume }, rms => Level?.Invoke(rms));
        var output = new WaveOutEvent { DesiredLatency = 120, NumberOfBuffers = 3 };
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        output.PlaybackStopped += (_, e) => { if (e.Exception is not null) finished.TrySetException(e.Exception); else finished.TrySetResult(); };
        output.Init(new SampleToWaveProvider16(meter));
        lock (_gate) { _current?.Cancel(); _current = cts; _queue = queue; _output = output; }
        var started = false;
        var sw = Stopwatch.StartNew();
        IsSpeaking = true;
        try
        {
            using var stopReg = cts.Token.Register(() => { queue.Clear(); try { output.Stop(); } catch (Exception) { } });
            await foreach (var sentence in sentences.WithCancellation(cts.Token))
            {
                var text = SpeechText.Prepare(sentence, PhoneticLexicon);
                if (text.Length == 0) continue;
                AudioClip clip;
                _synthesizing = true;
                try { clip = await synth.SynthesizeAsync(text, cts.Token); }
                catch (OperationCanceledException) { throw; }
                catch (Exception e) when (e is FileNotFoundException or InvalidOperationException or IOException or System.Runtime.InteropServices.COMException or HttpRequestException)
                {
                    log.LogWarning("Speech engine {Engine} failed: {Message}", synth.Name, e.Message);
                    if (!started) throw;
                    continue;
                }
                finally { _synthesizing = false; }
                cts.Token.ThrowIfCancellationRequested();
                queue.Enqueue(ToMonoFloat(clip));
                if (!started)
                {
                    started = true;
                    LastFirstAudioMs = sw.Elapsed.TotalMilliseconds;
                    output.Play();
                    PlaybackStarted?.Invoke();
                }
            }
            queue.Complete();
            if (started) await finished.Task.WaitAsync(cts.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // Stop() (barge-in, "Jarvis basta"): not an error for the caller, the answer simply ends here.
        }
        finally
        {
            IsSpeaking = false;
            queue.Clear();
            lock (_gate) { if (ReferenceEquals(_current, cts)) { _current = null; _queue = null; _output = null; } }
            try { output.Stop(); } catch (Exception) { }
            output.Dispose();
        }
    }

    public Task SayAsync(string text, CancellationToken ct) => SpeakAsync(One(text), ct);

    private static async IAsyncEnumerable<string> One(string text)
    {
        foreach (var s in Sentences.Split(text)) yield return s;
        await Task.CompletedTask;
    }

    /// <summary>Stops at once: current sound, queued sentences and pending synthesis.</summary>
    public void Stop()
    {
        CancellationTokenSource? cts; QueueSampleProvider? q; WaveOutEvent? o;
        lock (_gate) { cts = _current; q = _queue; o = _output; }
        q?.Clear();
        try { o?.Stop(); } catch (Exception) { }
        try { cts?.Cancel(); } catch (ObjectDisposedException) { }
    }

    /// <summary>Two short rising tones: "I'm listening".</summary>
    public static AudioClip Chime()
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
        return new AudioClip(format, pcm.ToArray());
    }

    public async Task PlayClipAsync(AudioClip clip, CancellationToken ct)
    {
        var queue = new QueueSampleProvider(WaveFormat.CreateIeeeFloatWaveFormat(Rate, 1));
        queue.Enqueue(ToMonoFloat(clip));
        queue.Complete();
        using var output = new WaveOutEvent { DesiredLatency = 100 };
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        output.PlaybackStopped += (_, _) => done.TrySetResult();
        output.Init(new SampleToWaveProvider16(new VolumeSampleProvider(queue) { Volume = Volume }));
        using var reg = ct.Register(() => { try { output.Stop(); } catch (Exception) { } });
        output.Play();
        await done.Task;
    }

    /// <summary>Any clip → 24 kHz mono float samples.</summary>
    public static float[] ToMonoFloat(AudioClip clip)
    {
        using var raw = new RawSourceWaveStream(new MemoryStream(clip.Data, writable: false), clip.Format);
        ISampleProvider sp = raw.ToSampleProvider();
        if (sp.WaveFormat.Channels == 2) sp = new StereoToMonoSampleProvider(sp);
        if (sp.WaveFormat.SampleRate != Rate) sp = new WdlResamplingSampleProvider(sp, Rate);
        var result = new List<float>(clip.Data.Length / 2);
        var buffer = new float[4096];
        int read;
        while ((read = sp.Read(buffer, 0, buffer.Length)) > 0) result.AddRange(buffer.AsSpan(0, read).ToArray());
        return result.ToArray();
    }

    public void Dispose() { Stop(); Synthesizer?.Dispose(); }
}

/// <summary>Plays queued clips back to back; outputs silence while waiting for the next one, ends after Complete().</summary>
internal sealed class QueueSampleProvider(WaveFormat format) : ISampleProvider
{
    private readonly ConcurrentQueue<float[]> _clips = new();
    private float[]? _current;
    private int _position;
    private volatile bool _complete;

    public WaveFormat WaveFormat { get; } = format;

    public void Enqueue(float[] samples) { if (samples.Length > 0) _clips.Enqueue(samples); }
    public bool HasAudio => !_clips.IsEmpty || (_current is { } c && _position < c.Length);
    public void Complete() => _complete = true;
    public void Clear() { _complete = true; while (_clips.TryDequeue(out _)) { } _current = null; }

    public int Read(float[] buffer, int offset, int count)
    {
        var written = 0;
        while (written < count)
        {
            if (_current is null || _position >= _current.Length)
            {
                if (!_clips.TryDequeue(out _current)) { _current = null; break; }
                _position = 0;
            }
            var n = Math.Min(count - written, _current.Length - _position);
            Array.Copy(_current, _position, buffer, offset + written, n);
            _position += n;
            written += n;
        }
        if (written < count)
        {
            if (_complete && _clips.IsEmpty) return written; // end of the answer
            Array.Clear(buffer, offset + written, count - written); // waiting for the next sentence
            written = count;
        }
        return written;
    }
}

/// <summary>Publishes the RMS of what is played (the echo reference for barge-in).</summary>
internal sealed class LevelSampleProvider(ISampleProvider source, Action<double> level) : ISampleProvider
{
    public WaveFormat WaveFormat => source.WaveFormat;

    public int Read(float[] buffer, int offset, int count)
    {
        var read = source.Read(buffer, offset, count);
        if (read > 0) level(AudioMath.Rms(buffer.AsSpan(offset, read)));
        return read;
    }
}

// ============================================================================ engines

/// <summary>Windows OneCore voices (Cosimo is the Italian male voice). Offline, lowest quality.</summary>
public sealed class WindowsSynthesizer : ISpeechSynthesizer
{
    private readonly SpeechSynthesizer _synth = new();
    private readonly SemaphoreSlim _lock = new(1, 1);
    public string Name => "windows:" + (_synth.Voice?.DisplayName ?? "default");

    public void Configure(JarvisOptions o)
    {
        _lock.Wait();
        try
        {
            var voices = SpeechSynthesizer.AllVoices;
            var italian = voices.Where(v => v.Language.StartsWith("it", StringComparison.OrdinalIgnoreCase)).ToList();
            _synth.Voice = (string.IsNullOrWhiteSpace(o.VoiceName) ? null : voices.FirstOrDefault(v => v.DisplayName.Contains(o.VoiceName, StringComparison.OrdinalIgnoreCase)))
                ?? italian.FirstOrDefault(v => v.Gender == VoiceGender.Male)
                ?? italian.FirstOrDefault()
                ?? SpeechSynthesizer.DefaultVoice;
            _synth.Options.SpeakingRate = Math.Clamp(o.SpeechRatePercent / 100d, 0.5d, 3.0d);
            _synth.Options.AppendedSilence = SpeechAppendedSilence.Min;
            _synth.Options.PunctuationSilence = SpeechPunctuationSilence.Default;
        }
        finally { _lock.Release(); }
    }

    public static IReadOnlyList<string> ItalianVoices() =>
        SpeechSynthesizer.AllVoices.Where(v => v.Language.StartsWith("it", StringComparison.OrdinalIgnoreCase)).Select(v => v.DisplayName).ToList();

    public async Task<AudioClip> SynthesizeAsync(string text, CancellationToken ct)
    {
        await _lock.WaitAsync(ct);
        try
        {
            using var stream = await _synth.SynthesizeTextToStreamAsync(text);
            using var ms = new MemoryStream();
            await stream.AsStreamForRead().CopyToAsync(ms, ct);
            ms.Position = 0;
            using var wav = new WaveFileReader(ms);
            var data = new byte[wav.Length];
            var read = wav.Read(data, 0, data.Length);
            return new AudioClip(wav.WaveFormat, data[..read]);
        }
        finally { _lock.Release(); }
    }

    public void Dispose() { _synth.Dispose(); _lock.Dispose(); }
}

/// <summary>
/// Azure Neural TTS (it-IT-DiegoNeural: adult male, natural prosody, correct English loanwords). Needs a Speech key and
/// region (free tier: 0.5 M characters/month). SSML with rate and a short pause after commas. Falls back to the Windows
/// voice when Azure fails, saying so in the log.
/// </summary>
public sealed class AzureSynthesizer(JarvisSettingsStore settings, ILogger log) : ISpeechSynthesizer
{
    private static readonly HttpClient Http = new(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(10) }) { Timeout = TimeSpan.FromSeconds(15) };
    private readonly WindowsSynthesizer _fallback = new();
    private string _region = "", _voice = "it-IT-DiegoNeural";
    private int _rate = 100;
    public string Name => "azure:" + _voice;

    public void Configure(JarvisOptions o)
    {
        _region = o.AzureRegion.Trim().ToLowerInvariant();
        _voice = string.IsNullOrWhiteSpace(o.AzureVoice) ? "it-IT-DiegoNeural" : o.AzureVoice.Trim();
        _rate = Math.Clamp(o.SpeechRatePercent, 50, 200);
        _fallback.Configure(o);
    }

    public async Task<AudioClip> SynthesizeAsync(string text, CancellationToken ct)
    {
        try
        {
            if (!System.Text.RegularExpressions.Regex.IsMatch(_region, "^[a-z0-9-]{2,64}$")) throw new InvalidOperationException("Invalid Azure speech region");
            var key = settings.GetAzureSpeechKey() ?? throw new InvalidOperationException("Azure speech key is not configured");
            var body = System.Security.SecurityElement.Escape(text)!.Replace(", ", ",<break time=\"120ms\"/> ");
            var ssml = $"<speak version=\"1.0\" xmlns=\"http://www.w3.org/2001/10/synthesis\" xml:lang=\"it-IT\"><voice name=\"{System.Security.SecurityElement.Escape(_voice)}\">" +
                       $"<prosody rate=\"{(_rate - 100).ToString("+0;-0;+0", CultureInfo.InvariantCulture)}%\">{body}</prosody></voice></speak>";
            using var request = new HttpRequestMessage(HttpMethod.Post, $"https://{_region}.tts.speech.microsoft.com/cognitiveservices/v1");
            request.Headers.TryAddWithoutValidation("Ocp-Apim-Subscription-Key", key);
            request.Headers.TryAddWithoutValidation("X-Microsoft-OutputFormat", "raw-24khz-16bit-mono-pcm");
            request.Headers.TryAddWithoutValidation("User-Agent", "PcControlCenter");
            request.Content = new StringContent(ssml, Encoding.UTF8, "application/ssml+xml");
            using var response = await Http.SendAsync(request, ct);
            response.EnsureSuccessStatusCode();
            return new AudioClip(new WaveFormat(24000, 16, 1), await response.Content.ReadAsByteArrayAsync(ct));
        }
        catch (Exception e) when (e is HttpRequestException or InvalidOperationException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            log.LogWarning("Azure speech failed ({Reason}); using the Windows voice for this sentence.", e.Message);
            return await _fallback.SynthesizeAsync(text, ct);
        }
    }

    public void Dispose() => _fallback.Dispose();
}

/// <summary>
/// Piper (local neural TTS). The engine runs as ONE persistent process with --output_dir: each line written to stdin
/// produces a WAV file whose path is printed on stdout. The voice model is therefore loaded once, not for every
/// sentence (before: one process per sentence ≈ model load + 0.5–1 s of extra latency each time).
/// Any Italian voice placed in the piper folder is used (riccardo x_low by default, a "medium" model if present).
/// </summary>
public sealed class PiperSynthesizer(string dataDirectory) : ISpeechSynthesizer
{
    private readonly string _dir = Path.Combine(dataDirectory, "piper");
    private readonly SemaphoreSlim _lock = new(1, 1);
    private Process? _process;
    private string? _model;
    private int _sampleRate = 22050;
    private int _rate = 100;
    private string _voiceHint = "";
    public string Name => "piper:" + (Path.GetFileNameWithoutExtension(_model ?? FindModel() ?? "missing"));

    public void Configure(JarvisOptions o) { _rate = Math.Clamp(o.SpeechRatePercent, 50, 200); _voiceHint = o.VoiceName; Release(); }

    private string Engine => Path.Combine(_dir, "piper", "piper.exe");

    private string? FindModel()
    {
        if (!Directory.Exists(_dir)) return null;
        var models = Directory.GetFiles(_dir, "*.onnx").Where(m => File.Exists(m + ".json")).ToList();
        return models.FirstOrDefault(m => _voiceHint.Length > 0 && Path.GetFileName(m).Contains(_voiceHint, StringComparison.OrdinalIgnoreCase))
            ?? models.Where(m => Path.GetFileName(m).StartsWith("it_IT", StringComparison.OrdinalIgnoreCase))
                     .OrderByDescending(m => m.Contains("high") ? 3 : m.Contains("medium") ? 2 : m.Contains("low") && !m.Contains("x_low") ? 1 : 0).FirstOrDefault()
            ?? models.FirstOrDefault();
    }

    private void EnsureProcess()
    {
        if (_process is { HasExited: false }) return;
        _model = FindModel();
        if (!File.Exists(Engine) || _model is null)
            throw new FileNotFoundException("Piper o una voce italiana non sono installati. Consulta le istruzioni di configurazione.");
        try { _sampleRate = JsonNode.Parse(File.ReadAllText(_model + ".json"))?["audio"]?["sample_rate"]?.GetValue<int>() ?? 22050; } catch (Exception) { _sampleRate = 22050; }
        var outDir = Path.Combine(Path.GetTempPath(), "pcc-piper");
        Directory.CreateDirectory(outDir);
        var start = new ProcessStartInfo(Engine)
        {
            WorkingDirectory = Path.GetDirectoryName(Engine)!, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8,
        };
        foreach (var a in new[] { "--model", _model, "--output_dir", outDir, "--length_scale", (100d / _rate).ToString("0.###", CultureInfo.InvariantCulture), "--sentence_silence", "0.1" })
            start.ArgumentList.Add(a);
        _process = Process.Start(start) ?? throw new InvalidOperationException("Impossibile avviare Piper.");
        _process.ErrorDataReceived += (_, _) => { }; // drain
        _process.BeginErrorReadLine();
    }

    public async Task<AudioClip> SynthesizeAsync(string text, CancellationToken ct)
    {
        await _lock.WaitAsync(ct);
        try
        {
            EnsureProcess();
            var p = _process!;
            await p.StandardInput.WriteLineAsync(text.Replace('\r', ' ').Replace('\n', ' '));
            await p.StandardInput.FlushAsync(ct);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(20));
            string? path;
            try { path = await p.StandardOutput.ReadLineAsync(timeout.Token); }
            catch (OperationCanceledException) { Kill(); throw; }
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path.Trim())) { Kill(); throw new InvalidOperationException("Piper non ha prodotto audio."); }
            path = path.Trim();
            try
            {
                using var wav = new WaveFileReader(path);
                var data = new byte[wav.Length];
                var read = wav.Read(data, 0, data.Length);
                return new AudioClip(wav.WaveFormat, data[..read]);
            }
            finally { try { File.Delete(path); } catch (IOException) { } }
        }
        finally { _lock.Release(); }
    }

    private void Kill()
    {
        try { if (_process is { HasExited: false }) _process.Kill(entireProcessTree: true); } catch (Exception) { }
        _process?.Dispose();
        _process = null;
    }

    public void Release() { if (_lock.Wait(0)) { try { Kill(); } finally { _lock.Release(); } } }

    public void Dispose() { Kill(); _lock.Dispose(); }
}
