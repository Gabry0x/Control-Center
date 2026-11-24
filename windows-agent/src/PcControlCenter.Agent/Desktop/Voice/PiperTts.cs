using System.Diagnostics;
using System.Globalization;
using System.Text;
using NAudio.Wave;

namespace PcControlCenter.Agent.Desktop.Voice;

/// <summary>Local Piper synthesis using the separately installed Italian Riccardo voice.</summary>
public sealed class PiperTts(string dataDirectory) : IStreamingTts
{
    private readonly string _engine = Path.Combine(dataDirectory, "piper", "piper", "piper.exe");
    private readonly string _model = Path.Combine(dataDirectory, "piper", "it_IT-riccardo-x_low.onnx");
    private readonly SemaphoreSlim _speakLock = new(1, 1);
    private readonly object _gate = new();
    private CancellationTokenSource? _active;
    private WaveOutEvent? _output;
    private float _volume = .85f;
    private int _rate = 100;

    public void Configure(string voiceName, int volume, int ratePercent = 100)
    {
        _volume = Math.Clamp(volume, 0, 100) / 100f;
        _rate = Math.Clamp(ratePercent, 50, 200);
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
                    using var audio = await SynthesizeAsync(sentence, active.Token);
                    await PlayAsync(audio, active.Token);
                }
            }
            finally { lock (_gate) _active = null; }
        }
        finally { _speakLock.Release(); }
    }

    private async Task<MemoryStream> SynthesizeAsync(string text, CancellationToken ct)
    {
        if (!File.Exists(_engine) || !File.Exists(_model) || !File.Exists(_model + ".json"))
            throw new FileNotFoundException("Piper o la voce italiana Riccardo non sono installati. Consulta le istruzioni di configurazione.");

        var start = new ProcessStartInfo(_engine)
        {
            WorkingDirectory = Path.GetDirectoryName(_engine)!,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false),
        };
        start.ArgumentList.Add("--model"); start.ArgumentList.Add(_model);
        start.ArgumentList.Add("--output_raw");
        start.ArgumentList.Add("--length_scale"); start.ArgumentList.Add((100d / _rate).ToString("0.###", CultureInfo.InvariantCulture));
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Impossibile avviare Piper.");
        using var registration = ct.Register(() =>
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { }
        });
        try
        {
            var errorTask = process.StandardError.ReadToEndAsync();
            using var audio = new MemoryStream();
            var copyTask = process.StandardOutput.BaseStream.CopyToAsync(audio, ct);
            await process.StandardInput.WriteLineAsync(text.Replace('\r', ' ').Replace('\n', ' '));
            process.StandardInput.Close();
            await copyTask;
            await process.WaitForExitAsync(ct);
            var error = await errorTask;
            ct.ThrowIfCancellationRequested();
            if (process.ExitCode != 0 || audio.Length == 0)
                throw new InvalidOperationException($"Piper non è riuscito a sintetizzare la voce (codice {process.ExitCode}): {error.Trim()}");
            return new MemoryStream(audio.ToArray(), writable: false);
        }
        catch (Exception e) when (ct.IsCancellationRequested && e is IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            throw new OperationCanceledException("Piper synthesis was cancelled.", e, ct);
        }
        finally
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
        }
    }

    private async Task PlayAsync(Stream audio, CancellationToken ct)
    {
        using var source = new RawSourceWaveStream(audio, new WaveFormat(16000, 16, 1));
        using var output = new WaveOutEvent();
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        output.PlaybackStopped += (_, e) =>
        {
            if (e.Exception is not null) finished.TrySetException(e.Exception);
            else finished.TrySetResult();
        };
        output.Init(source);
        output.Volume = _volume;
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

    public void Dispose() { Stop(); _speakLock.Dispose(); }
}
