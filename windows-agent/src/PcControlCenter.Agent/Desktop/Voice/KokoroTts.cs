using KokoroSharp.Core;
using KokoroSharp.Processing;
using NAudio.Wave;
using PcControlCenter.Agent.Services;

namespace PcControlCenter.Agent.Desktop.Voice;

/// <summary>
/// Kokoro (local neural TTS on the CPU) with the Italian male voice Nicola. The ONNX model is ~300 MB in memory: it is
/// loaded on first use and released by <see cref="Release"/> when JARVIS has been idle (low-resource mode).
/// </summary>
public sealed class KokoroTts(string dataDirectory) : ISpeechSynthesizer
{
    private readonly string _modelPath = Path.Combine(dataDirectory, "kokoro", "kokoro.onnx");
    private readonly string _voicePath = Path.Combine(AppContext.BaseDirectory, "voices", "im_nicola.npy");
    private readonly SemaphoreSlim _lock = new(1, 1);
    private KokoroModel? _model;
    private KokoroVoice? _voice;
    private float _speed = 1f;

    public string Name => "kokoro:im_nicola";

    public void Configure(JarvisOptions o) => _speed = Math.Clamp(o.SpeechRatePercent, 50, 200) / 100f;

    public async Task<AudioClip> SynthesizeAsync(string text, CancellationToken ct)
    {
        await _lock.WaitAsync(ct);
        try
        {
            var segments = await Task.Run(() => Prepare(text), ct);
            var all = new List<float>();
            foreach (var segment in segments)
            {
                ct.ThrowIfCancellationRequested();
                var samples = await Task.Run(() => _model!.Infer(segment, _voice!.Features, _speed), ct);
                all.AddRange(samples);
            }
            if (all.Count == 0) throw new InvalidOperationException("Kokoro non ha prodotto audio.");
            var bytes = new byte[all.Count * sizeof(float)];
            Buffer.BlockCopy(all.ToArray(), 0, bytes, 0, bytes.Length);
            return new AudioClip(WaveFormat.CreateIeeeFloatWaveFormat(24000, 1), bytes);
        }
        finally { _lock.Release(); }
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

    public void Release()
    {
        if (!_lock.Wait(0)) return;
        try { _model?.Dispose(); _model = null; }
        finally { _lock.Release(); }
    }

    public void Dispose()
    {
        _lock.Wait();
        try { _model?.Dispose(); _model = null; }
        finally { _lock.Release(); _lock.Dispose(); }
    }
}
