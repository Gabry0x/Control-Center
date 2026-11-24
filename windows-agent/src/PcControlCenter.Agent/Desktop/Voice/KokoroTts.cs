using KokoroSharp.Core;
using KokoroSharp.Processing;
using NAudio.Wave;

namespace PcControlCenter.Agent.Desktop.Voice;

public sealed class KokoroTts(string dataDirectory) : IStreamingTts
{
    private readonly string _modelPath = Path.Combine(dataDirectory, "kokoro", "kokoro.onnx");
    private readonly string _voicePath = Path.Combine(AppContext.BaseDirectory, "voices", "im_nicola.npy");
    private readonly SemaphoreSlim _speakLock = new(1, 1);
    private readonly object _gate = new();
    private KokoroModel? _model;
    private KokoroVoice? _voice;
    private CancellationTokenSource? _active;
    private WaveOutEvent? _output;
    private float _volume = .85f;
    private float _speed = 1f;

    public void Configure(string voiceName, int volume, int ratePercent = 100)
    {
        lock (_gate)
        {
            _volume = Math.Clamp(volume, 0, 100) / 100f;
            _speed = Math.Clamp(ratePercent, 50, 200) / 100f;
        }
    }

    public async Task SpeakStreamAsync(IAsyncEnumerable<string> sentences, CancellationToken ct)
    {
        await _speakLock.WaitAsync(ct);
        try
        {
            using var active = CancellationTokenSource.CreateLinkedTokenSource(ct);
            lock (_gate) _active = active;
            try
            {
                await foreach (var sentence in sentences.WithCancellation(active.Token))
                {
                    if (string.IsNullOrWhiteSpace(sentence)) continue;
                    active.Token.ThrowIfCancellationRequested();
                    var segments = await Task.Run(() => Prepare(sentence), active.Token);
                    foreach (var segment in segments)
                    {
                        active.Token.ThrowIfCancellationRequested();
                        float volume, speed;
                        lock (_gate) { volume = _volume; speed = _speed; }
                        var samples = await Task.Run(() => _model!.Infer(segment, _voice!.Features, speed), active.Token);
                        active.Token.ThrowIfCancellationRequested();
                        if (samples.Length == 0) throw new InvalidOperationException("Kokoro non ha prodotto audio.");
                        await PlayAsync(samples, volume, active.Token);
                    }
                }
            }
            finally { lock (_gate) _active = null; }
        }
        finally { _speakLock.Release(); }
    }

    private List<int[]> Prepare(string text)
    {
        if (!File.Exists(_modelPath))
            throw new FileNotFoundException("Modello Kokoro non installato. Consulta le istruzioni di configurazione.", _modelPath);
        if (!File.Exists(_voicePath))
            throw new FileNotFoundException("Voce Kokoro Nicola non trovata nell'installazione dell'agent.", _voicePath);
        _voice ??= KokoroVoice.FromPath(_voicePath);
        _model ??= new KokoroModel(_modelPath);
        var tokens = Tokenizer.Tokenize(text, "it");
        var segments = SplitTokens(tokens);
        if (segments.Count == 0) throw new InvalidOperationException("Kokoro non ha riconosciuto testo pronunciabile.");
        return segments;
    }

    internal static List<int[]> SplitTokens(int[] tokens)
    {
        var segments = new List<int[]>();
        var space = Tokenizer.Vocab[' '];
        for (var start = 0; start < tokens.Length;)
        {
            var limit = Math.Min(tokens.Length, start + (segments.Count == 0 ? 200 : KokoroModel.maxTokens));
            var end = limit;
            if (limit < tokens.Length)
            {
                for (var i = limit - 1; i >= start + (limit - start) / 2; i--)
                {
                    if (tokens[i] == space || Tokenizer.PunctuationTokens.Contains(tokens[i]))
                    {
                        end = i + 1;
                        break;
                    }
                }
            }
            segments.Add(tokens[start..end]);
            start = end;
        }
        return segments;
    }

    private async Task PlayAsync(float[] samples, float volume, CancellationToken ct)
    {
        var bytes = new byte[samples.Length * sizeof(float)];
        Buffer.BlockCopy(samples, 0, bytes, 0, bytes.Length);
        using var audio = new MemoryStream(bytes, writable: false);
        using var source = new RawSourceWaveStream(audio, WaveFormat.CreateIeeeFloatWaveFormat(24000, 1));
        using var output = new WaveOutEvent();
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        output.PlaybackStopped += (_, e) =>
        {
            if (e.Exception is not null) finished.TrySetException(e.Exception);
            else finished.TrySetResult();
        };
        output.Init(source);
        output.Volume = volume;
        lock (_gate) _output = output;
        try
        {
            using var registration = ct.Register(output.Stop);
            ct.ThrowIfCancellationRequested();
            output.Play();
            await finished.Task;
            ct.ThrowIfCancellationRequested();
        }
        finally { lock (_gate) _output = null; }
    }

    public void Stop()
    {
        lock (_gate)
        {
            _active?.Cancel();
            _output?.Stop();
        }
    }

    public void Dispose()
    {
        Stop();
        _speakLock.Wait();
        try { _model?.Dispose(); }
        finally { _speakLock.Release(); _speakLock.Dispose(); }
    }
}
