using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace PcControlCenter.Agent.Services;

/// <summary>One sentence read aloud: the MP3 and where it came from ("cache", "worker" = voice engine already running, "cli" = one program per sentence).</summary>
public sealed record VoiceClip(byte[] Mp3, string Source);

/// <summary>
/// Aurora's Microsoft neural voice (Elsa, Isabella…), read by the free online service of the Edge browser through the
/// open-source <c>edge-tts</c> library (pip install edge-tts). The phone plays the MP3 of each sentence.
/// <para>
/// Faster since 2.10.3:
/// - a small Python helper ("voice engine") stays running while Aurora is in use and reads every sentence, instead of
///   starting Python and loading edge-tts again for each one (that alone took about a second on Windows). It is started
///   as soon as a request arrives, while the AI is still writing (if a sentence was read in the last week), and closes itself after <see cref="IdleTimeout"/> of
///   silence, so the agent's RAM at rest doesn't change;
/// - short sentences that come back often ("Fatto.", "Musica in pausa.", "Ciao! Dimmi pure.") are kept as MP3 files on
///   the PC (<see cref="CacheFiles"/> at most) and answered at once.
/// When the helper can't start, each sentence is read by the edge-tts program as before.
/// </para>
/// The service is not an official API: when Microsoft changes it, <c>pip install -U edge-tts</c> fixes it without a new
/// Control Center release; meanwhile the phone falls back to its own voice.
/// </summary>
public sealed class EdgeVoiceService : IDisposable
{
    private static readonly string[][] Launchers = { new[] { "edge-tts" }, new[] { "py", "-m", "edge_tts" }, new[] { "python", "-m", "edge_tts" }, new[] { "python3", "-m", "edge_tts" } };
    private static readonly string[][] Pythons = { new[] { "py", "-3" }, new[] { "python" }, new[] { "python3" } };
    private string[]? _launcher;
    private readonly SemaphoreSlim _gate = new(3, 3);
    private readonly string? _cacheDir;
    private readonly object _lock = new();
    private Worker? _worker;
    private Task<Worker?>? _starting;
    private DateTimeOffset _workerBrokenUntil;
    private DateTimeOffset _lastUse = DateTimeOffset.MinValue;
    private DateTimeOffset _warmedAt = DateTimeOffset.MinValue;
    private readonly System.Threading.Timer _idle;

    /// <summary>The voice engine closes after this long without sentences (it is started again by the next request).</summary>
    public TimeSpan IdleTimeout { get; init; } = TimeSpan.FromMinutes(3);
    /// <summary>The voice engine is started at each request only while the phone has used the neural voice this recently.</summary>
    public TimeSpan WarmWindow { get; init; } = TimeSpan.FromMinutes(30);
    /// <summary>
    /// After a longer silence, or after the agent restarted, the engine is still started early if a sentence was read
    /// this recently (the dates of the cached MP3 files remember it).
    /// </summary>
    public TimeSpan RememberWindow { get; init; } = TimeSpan.FromDays(7);
    /// <summary>Sentences up to this long are cached (the recurring ones are short).</summary>
    public const int CacheMaxChars = 160;
    /// <summary>MP3 files kept at most (about 15 KB each); the least recently used go first.</summary>
    public int CacheFiles { get; init; } = 400;

    public sealed class Unavailable(string message) : Exception(message);

    /// <param name="cacheDirectory">Folder of the cached sentences; null = no cache.</param>
    public EdgeVoiceService(string? cacheDirectory = null)
    {
        _cacheDir = cacheDirectory;
        _idle = new System.Threading.Timer(_ => CloseIfIdle(), null, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(30));
    }

    /// <summary>Counters for the diagnostics: sentences answered from the cache, by the running engine, by one program each.</summary>
    public long CacheHits => Interlocked.Read(ref _cacheHits);
    public long WorkerClips => Interlocked.Read(ref _workerClips);
    public long CliClips => Interlocked.Read(ref _cliClips);
    private long _cacheHits, _workerClips, _cliClips;
    /// <summary>The voice engine is running now.</summary>
    public bool WorkerRunning { get { lock (_lock) return _worker is { Alive: true }; } }
    /// <summary>Why the voice engine could not start (then each sentence uses the edge-tts program), null = fine.</summary>
    public string? WorkerProblem { get; private set; }

    /// <summary>
    /// A request has just arrived: if the phone is using the neural voice, the voice engine is started now, while the AI
    /// writes, so the first sentence doesn't wait for Python to start.
    /// </summary>
    public void Warm()
    {
        if (DateTimeOffset.UtcNow - _lastUse > WarmWindow && !UsedLately()) return;
        _warmedAt = DateTimeOffset.UtcNow; // not closed as idle while the AI is still writing
        _ = EnsureWorkerAsync();
    }

    /// <summary>MP3 of <paramref name="text"/>. <paramref name="voice"/> e.g. it-IT-ElsaNeural, <paramref name="rate"/> "+8%", <paramref name="pitch"/> "-4Hz".</summary>
    public async Task<VoiceClip> SynthesizeAsync(string text, string voice, string rate, string pitch, CancellationToken ct)
    {
        if (!IsSafe(voice, @"^[A-Za-z]{2,3}-[A-Za-z]{2,4}-[A-Za-z]+Neural$") || !IsSafe(rate, @"^[+-]\d{1,3}%$") || !IsSafe(pitch, @"^[+-]\d{1,3}Hz$"))
            throw new ArgumentException("Voce, velocità o tono non validi");
        _lastUse = DateTimeOffset.UtcNow;
        var cached = CachePath(text, voice, rate, pitch);
        if (cached is not null && TryReadCache(cached) is { } hit)
        {
            Interlocked.Increment(ref _cacheHits);
            return new VoiceClip(hit, "cache");
        }

        await _gate.WaitAsync(ct);
        try
        {
            VoiceClip clip;
            byte[]? mp3 = null;
            if (await EnsureWorkerAsync() is { } worker)
            {
                try { mp3 = await worker.SpeakAsync(text, voice, rate, pitch, ct); }
                catch (Unavailable) when (!worker.Alive) { /* the engine closed (crash, Python updated): this sentence by program */ }
            }
            if (mp3 is not null)
            {
                clip = new VoiceClip(mp3, "worker");
                Interlocked.Increment(ref _workerClips);
            }
            else
            {
                clip = new VoiceClip(await RunCliAsync(text, voice, rate, pitch, ct), "cli");
                Interlocked.Increment(ref _cliClips);
            }
            if (cached is not null) WriteCache(cached, clip.Mp3);
            return clip;
        }
        finally
        {
            _gate.Release();
            _lastUse = DateTimeOffset.UtcNow;
        }
    }

    // ------------------------------------------------------------------ cache

    private bool UsedLately()
    {
        if (_cacheDir is null) return false;
        try
        {
            var since = DateTime.UtcNow - RememberWindow;
            return Directory.Exists(_cacheDir) && new DirectoryInfo(_cacheDir).EnumerateFiles("*.mp3").Any(f => f.LastWriteTimeUtc > since);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    private string? CachePath(string text, string voice, string rate, string pitch)
    {
        if (_cacheDir is null || text.Length > CacheMaxChars) return null;
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{voice}|{rate}|{pitch}|{text.Trim()}")))[..32].ToLowerInvariant();
        return Path.Combine(_cacheDir, key + ".mp3");
    }

    private static byte[]? TryReadCache(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            var bytes = File.ReadAllBytes(path);
            if (bytes.Length == 0) return null;
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow); // recently used: kept longer
            return bytes;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    private void WriteCache(string path, byte[] mp3)
    {
        try
        {
            Directory.CreateDirectory(_cacheDir!);
            var tmp = path + "." + Guid.NewGuid().ToString("N")[..6] + ".tmp";
            File.WriteAllBytes(tmp, mp3);
            File.Move(tmp, path, overwrite: true);
            var files = new DirectoryInfo(_cacheDir!).GetFiles("*.mp3");
            if (files.Length > CacheFiles)
                foreach (var old in files.OrderBy(f => f.LastWriteTimeUtc).Take(files.Length - CacheFiles * 3 / 4)) TryDelete(old.FullName);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* the cache only saves time */ }
    }

    // ------------------------------------------------------------------ voice engine (Python helper)

    private async Task<Worker?> EnsureWorkerAsync()
    {
        Task<Worker?> starting;
        lock (_lock)
        {
            if (_worker is { Alive: true } w) return w;
            if (DateTimeOffset.UtcNow < _workerBrokenUntil) return null;
            _starting ??= StartWorkerAsync();
            starting = _starting;
        }
        var worker = await starting;
        lock (_lock)
        {
            if (ReferenceEquals(_starting, starting)) _starting = null;
            if (worker is not null) _worker = worker;
            else _workerBrokenUntil = DateTimeOffset.UtcNow + TimeSpan.FromMinutes(10);
        }
        return worker;
    }

    private async Task<Worker?> StartWorkerAsync()
    {
        string script;
        try
        {
            var dir = Path.Combine(Path.GetTempPath(), "pcc-voice");
            Directory.CreateDirectory(dir);
            script = Path.Combine(dir, "aurora_voice_worker.py");
            await File.WriteAllTextAsync(script, WorkerScript);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { WorkerProblem = e.Message; return null; }

        string? problem = null;
        foreach (var python in Pythons)
        {
            var (worker, error) = await Worker.StartAsync(python, script);
            if (worker is not null) { WorkerProblem = null; return worker; }
            problem ??= error;
            if (error is not null && !error.Contains("No module named", StringComparison.OrdinalIgnoreCase)) problem = error;
        }
        WorkerProblem = problem ?? "Python non trovato";
        return null;
    }

    private void CloseIfIdle()
    {
        Worker? idle = null;
        lock (_lock)
        {
            if (_worker is { } w && (!w.Alive || (w.Busy == 0 && DateTimeOffset.UtcNow - (_warmedAt > _lastUse ? _warmedAt : _lastUse) > IdleTimeout))) { idle = w; _worker = null; }
        }
        idle?.Dispose();
    }

    public void Dispose()
    {
        _idle.Dispose();
        lock (_lock) { _worker?.Dispose(); _worker = null; }
    }

    /// <summary>The running Python helper: one JSON line per sentence in, one JSON line per finished MP3 out.</summary>
    private sealed class Worker : IDisposable
    {
        private readonly Process _p;
        private readonly ConcurrentDictionary<string, TaskCompletionSource<string?>> _pending = new();
        private readonly object _write = new();
        private int _busy;

        private Worker(Process p) { _p = p; }

        public bool Alive { get { try { return !_p.HasExited; } catch (InvalidOperationException) { return false; } } }
        public int Busy => Volatile.Read(ref _busy);

        public static async Task<(Worker? Worker, string? Error)> StartAsync(string[] python, string script)
        {
            var psi = new ProcessStartInfo(python[0])
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8, StandardInputEncoding = new UTF8Encoding(false),
            };
            foreach (var a in python.Skip(1)) psi.ArgumentList.Add(a);
            psi.ArgumentList.Add("-u");
            psi.ArgumentList.Add(script);
            psi.Environment["PYTHONIOENCODING"] = "utf-8";
            Process? p;
            try { p = Process.Start(psi); }
            catch (System.ComponentModel.Win32Exception) { return (null, null); }
            if (p is null) return (null, null);
            _ = p.StandardError.ReadToEndAsync(); // drained, never blocks the helper

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            string? first;
            try { first = await p.StandardOutput.ReadLineAsync(timeout.Token); }
            catch (OperationCanceledException) { first = null; }
            JsonNode? hello = null;
            try { hello = first is null ? null : JsonNode.Parse(first); } catch (System.Text.Json.JsonException) { }
            if (hello?["ready"]?.GetValue<bool>() != true)
            {
                try { p.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
                p.Dispose();
                return (null, hello?["error"]?.ToString() ?? (first is null ? "il motore vocale non si è avviato" : first.Length > 200 ? first[..200] : first));
            }
            var w = new Worker(p);
            _ = Task.Run(w.ReadLoopAsync);
            return (w, null);
        }

        private async Task ReadLoopAsync()
        {
            try
            {
                while (await _p.StandardOutput.ReadLineAsync() is { } line)
                {
                    JsonNode? o;
                    try { o = JsonNode.Parse(line); } catch (System.Text.Json.JsonException) { continue; }
                    if (o?["id"]?.ToString() is not { } id || !_pending.TryRemove(id, out var tcs)) continue;
                    tcs.TrySetResult(o["ok"]?.GetValue<bool>() == true ? null : o["error"]?.ToString() ?? "errore sconosciuto");
                }
            }
            catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException) { }
            foreach (var tcs in _pending.Values) tcs.TrySetResult("il motore vocale si è chiuso");
        }

        public async Task<byte[]> SpeakAsync(string text, string voice, string rate, string pitch, CancellationToken ct)
        {
            var id = Guid.NewGuid().ToString("N");
            var media = Path.Combine(Path.GetTempPath(), "pcc-voice", id + ".mp3");
            var tcs = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
            _pending[id] = tcs;
            Interlocked.Increment(ref _busy);
            try
            {
                var request = new JsonObject { ["id"] = id, ["text"] = text, ["voice"] = voice, ["rate"] = rate, ["pitch"] = pitch, ["out"] = media }.ToJsonString();
                try { lock (_write) { _p.StandardInput.WriteLine(request); _p.StandardInput.Flush(); } }
                catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException) { throw new Unavailable("il motore vocale si è chiuso"); }
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(20));
                string? error;
                try { error = await tcs.Task.WaitAsync(timeout.Token); }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    throw new Unavailable("Il servizio vocale di Edge non ha risposto (nessuna risposta in 20 secondi). Prova  pip install -U edge-tts");
                }
                if (error is not null) throw new Unavailable("Il servizio vocale di Edge non ha risposto (" + (error.Length > 200 ? error[..200] : error) + "). Prova  pip install -U edge-tts");
                var bytes = File.Exists(media) ? await File.ReadAllBytesAsync(media, ct) : Array.Empty<byte>();
                if (bytes.Length == 0) throw new Unavailable("Il servizio vocale di Edge non ha risposto (audio vuoto). Prova  pip install -U edge-tts");
                return bytes;
            }
            finally
            {
                _pending.TryRemove(id, out _);
                Interlocked.Decrement(ref _busy);
                TryDelete(media);
            }
        }

        public void Dispose()
        {
            try { lock (_write) _p.StandardInput.Close(); } catch (Exception e) when (e is IOException or InvalidOperationException) { }
            try { if (!_p.WaitForExit(2000)) _p.Kill(entireProcessTree: true); } catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            _p.Dispose();
        }
    }

    /// <summary>
    /// The voice engine: reads sentences from stdin (one JSON per line), writes each MP3 with edge-tts and answers on stdout.
    /// Sentences are read in parallel; it ends when the agent closes stdin.
    /// </summary>
    internal const string WorkerScript = """
        import asyncio, json, sys, threading
        try:
            sys.stdin.reconfigure(encoding="utf-8")
            sys.stdout.reconfigure(encoding="utf-8")
        except Exception:
            pass
        try:
            import edge_tts
        except Exception as e:
            print(json.dumps({"ready": False, "error": "%s: %s" % (type(e).__name__, e)}), flush=True)
            sys.exit(3)

        _out = threading.Lock()

        def send(o):
            with _out:
                sys.stdout.write(json.dumps(o) + "\n")
                sys.stdout.flush()

        async def speak(req):
            try:
                c = edge_tts.Communicate(req["text"], req["voice"], rate=req["rate"], pitch=req["pitch"])
                await c.save(req["out"])
                send({"id": req["id"], "ok": True})
            except Exception as e:
                send({"id": req["id"], "ok": False, "error": ("%s: %s" % (type(e).__name__, e))[:300]})

        async def main():
            loop = asyncio.get_running_loop()
            lines = asyncio.Queue()
            def reader():
                for line in sys.stdin:
                    loop.call_soon_threadsafe(lines.put_nowait, line)
                loop.call_soon_threadsafe(lines.put_nowait, None)
            threading.Thread(target=reader, daemon=True).start()
            send({"ready": True, "version": getattr(edge_tts, "__version__", "?")})
            tasks = set()
            while True:
                line = await lines.get()
                if line is None:
                    break
                line = line.strip()
                if not line:
                    continue
                try:
                    req = json.loads(line)
                except ValueError:
                    continue
                t = asyncio.create_task(speak(req))
                tasks.add(t)
                t.add_done_callback(tasks.discard)

        asyncio.run(main())
        """;

    // ------------------------------------------------------------------ one program per sentence (fallback)

    private async Task<byte[]> RunCliAsync(string text, string voice, string rate, string pitch, CancellationToken ct)
    {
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
            TryDelete(textFile);
            TryDelete(media);
        }
    }

    private static bool IsSafe(string value, string pattern) => Regex.IsMatch(value, pattern);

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
