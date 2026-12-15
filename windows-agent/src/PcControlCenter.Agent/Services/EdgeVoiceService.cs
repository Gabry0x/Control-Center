using System.Diagnostics;

namespace PcControlCenter.Agent.Services;

/// <summary>
/// Aurora's Microsoft neural voice (Elsa, Isabella…), read by the free online service of the Edge browser through the
/// open-source <c>edge-tts</c> program (pip install edge-tts). The agent only starts it for each sentence and returns the
/// MP3 to the phone: nothing stays loaded, so idle RAM doesn't change. The service is not an official API: when
/// Microsoft changes it, <c>pip install -U edge-tts</c> fixes it without a new Control Center release; meanwhile the
/// phone falls back to its own voice.
/// </summary>
public sealed class EdgeVoiceService
{
    private static readonly string[][] Launchers = { new[] { "edge-tts" }, new[] { "py", "-m", "edge_tts" }, new[] { "python", "-m", "edge_tts" }, new[] { "python3", "-m", "edge_tts" } };
    private string[]? _launcher;
    private readonly SemaphoreSlim _gate = new(2, 2);

    public sealed class Unavailable(string message) : Exception(message);

    /// <summary>MP3 of <paramref name="text"/>. <paramref name="voice"/> e.g. it-IT-ElsaNeural, <paramref name="rate"/> "+8%", <paramref name="pitch"/> "-4Hz".</summary>
    public async Task<byte[]> SynthesizeAsync(string text, string voice, string rate, string pitch, CancellationToken ct)
    {
        if (!IsSafe(voice, @"^[A-Za-z]{2,3}-[A-Za-z]{2,4}-[A-Za-z]+Neural$") || !IsSafe(rate, @"^[+-]\d{1,3}%$") || !IsSafe(pitch, @"^[+-]\d{1,3}Hz$"))
            throw new ArgumentException("Voce, velocità o tono non validi");
        await _gate.WaitAsync(ct);
        var dir = Path.Combine(Path.GetTempPath(), "pcc-voice");
        Directory.CreateDirectory(dir);
        var id = Guid.NewGuid().ToString("N");
        var textFile = Path.Combine(dir, id + ".txt");
        var media = Path.Combine(dir, id + ".mp3");
        try
        {
            await File.WriteAllTextAsync(textFile, text, ct);
            string? lastError = null;
            foreach (var launcher in _launcher is null ? Launchers : new[] { _launcher })
            {
                var (started, error) = await RunAsync(launcher, new[] { "-f", textFile, "-v", voice, "--rate=" + rate, "--pitch=" + pitch, "--write-media", media }, ct);
                if (!started) continue;
                if (error is null && File.Exists(media) && new FileInfo(media).Length > 0)
                {
                    _launcher = launcher;
                    return await File.ReadAllBytesAsync(media, ct);
                }
                // A launcher that runs but has no edge_tts module ("No module named edge_tts") is not the one.
                if (error is not null && error.Contains("No module named", StringComparison.OrdinalIgnoreCase)) continue;
                _launcher = launcher;
                lastError = error ?? "audio vuoto";
                break;
            }
            throw new Unavailable(lastError is null
                ? "edge-tts non è installato sul PC: apri il terminale e scrivi  pip install edge-tts"
                : "Il servizio vocale di Edge non ha risposto (" + lastError + "). Prova  pip install -U edge-tts");
        }
        finally
        {
            _gate.Release();
            TryDelete(textFile);
            TryDelete(media);
        }
    }

    private static bool IsSafe(string value, string pattern) => System.Text.RegularExpressions.Regex.IsMatch(value, pattern);

    /// <returns>started = false when the program doesn't exist; error = last stderr line when it failed.</returns>
    private static async Task<(bool started, string? error)> RunAsync(string[] launcher, string[] args, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(launcher[0]) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true };
        foreach (var a in launcher.Skip(1).Concat(args)) psi.ArgumentList.Add(a);
        Process? p;
        try { p = Process.Start(psi); }
        catch (System.ComponentModel.Win32Exception) { return (false, null); }
        if (p is null) return (false, null);
        using (p)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(20));
            var stderr = p.StandardError.ReadToEndAsync(timeout.Token);
            _ = p.StandardOutput.ReadToEndAsync(timeout.Token);
            try { await p.WaitForExitAsync(timeout.Token); }
            catch (OperationCanceledException)
            {
                try { p.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
                if (ct.IsCancellationRequested) throw;
                return (true, "nessuna risposta in 20 secondi");
            }
            if (p.ExitCode == 0) return (true, null);
            var err = (await stderr).Trim();
            var last = err.Split('\n', StringSplitOptions.RemoveEmptyEntries).LastOrDefault()?.Trim();
            return (true, string.IsNullOrEmpty(last) ? $"codice {p.ExitCode}" : (last.Length > 200 ? last[..200] : last));
        }
    }

    private static void TryDelete(string path) { try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
}
