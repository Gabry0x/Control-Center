using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace PcControlCenter.Core.Circuits;

/// <summary>The <c>docker</c> command line (tests: fake).</summary>
public interface IDocker
{
    Task<bool> RunAsync(IReadOnlyList<string> args, CancellationToken ct);
}

public sealed class DockerCli : IDocker
{
    public async Task<bool> RunAsync(IReadOnlyList<string> args, CancellationToken ct)
    {
        var psi = new ProcessStartInfo("docker") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in args) psi.ArgumentList.Add(a);
        try
        {
            using var p = Process.Start(psi)!;
            var output = p.StandardOutput.ReadToEndAsync(ct);
            var error = p.StandardError.ReadToEndAsync(ct);
            await p.WaitForExitAsync(ct);
            await Task.WhenAll(output, error);
            return p.ExitCode == 0;
        }
        catch (Win32Exception) { return false; }
    }
}

/// <summary>
/// The Velxio simulator in Docker on this PC. It runs only when a circuit needs it: together with the big local model
/// it does not fit, so it is stopped (with Docker Desktop, when Aurora started it) before the model is loaded again.
/// With another address (<paramref name="elsewhere"/>) the simulator is on a second PC: Docker here is not touched.
/// </summary>
public sealed class VelxioSimulator(IDocker? docker = null, HttpMessageHandler? handler = null, Func<string?>? elsewhere = null)
{
    public const string Container = "velxio";
    public const string Url = "http://127.0.0.1:3080";

    private readonly IDocker _docker = docker ?? new DockerCli();
    private readonly HttpClient _http = handler is null ? new HttpClient { Timeout = Timeout.InfiniteTimeSpan } : new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
    private readonly SemaphoreSlim _one = new(1, 1);
    private bool _startedDesktop;
    private bool _running;
    private bool _looked;

    /// <summary>The address written by the user; null = the simulator is on this PC. Read every time: no restart needed.</summary>
    private string? Other => elsewhere?.Invoke()?.Trim() is { Length: > 0 } a ? a : null;

    public bool Remote => Other is not null;

    public string Address
    {
        get
        {
            if (Other is not { } other) return Url;
            if (!Uri.TryCreate(other, UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https"))
                throw new InvalidOperationException("L'indirizzo del simulatore in velxio.txt non è valido: serve qualcosa come https://nome-pc.tailnet.ts.net");
            return other.TrimEnd('/');
        }
    }

    /// <summary>The address in a text file: the first line that is not empty or a # comment.</summary>
    public static string? ReadAddress(string file)
    {
        try { return File.ReadLines(file).Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0 && l[0] != '#'); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    public TimeSpan StartWait { get; init; } = TimeSpan.FromMinutes(2);
    public TimeSpan Poll { get; init; } = TimeSpan.FromSeconds(1);
    /// <summary>A first build of an ESP32 program takes some minutes.</summary>
    public TimeSpan CompileWait { get; init; } = TimeSpan.FromMinutes(10);

    public async Task StartAsync(CancellationToken ct)
    {
        await _one.WaitAsync(ct);
        try
        {
            if (Remote)
            {
                await AnswersAsync(Address, "Il simulatore sull'altro PC non risponde: controlla che sia acceso, con Tailscale e Docker avviati", ct);
                return;
            }
            if (!await _docker.RunAsync(new[] { "info" }, ct))
            {
                if (!await _docker.RunAsync(new[] { "desktop", "start" }, ct))
                    throw new InvalidOperationException("Docker non si avvia: è installato Docker Desktop?");
                _startedDesktop = true;
            }
            if (!await _docker.RunAsync(new[] { "start", Container }, ct))
                throw new InvalidOperationException("Il simulatore non è installato: segui la guida in documentation/CIRCUITI.md");
            _running = true;
            await AnswersAsync(Url, "Il simulatore non risponde", ct);
        }
        finally { _one.Release(); }
    }

    private async Task AnswersAsync(string address, string otherwise, CancellationToken ct)
    {
        var until = DateTime.UtcNow + StartWait;
        while (true)
        {
            try
            {
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
                limit.CancelAfter(TimeSpan.FromSeconds(5));
                using var r = await _http.GetAsync(address + "/", limit.Token);
                if (r.IsSuccessStatusCode) return;
            }
            catch (HttpRequestException) { }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
            if (DateTime.UtcNow > until) throw new InvalidOperationException(otherwise);
            await Task.Delay(Poll, ct);
        }
    }

    /// <summary>
    /// Frees the memory. The first time it also stops a simulator left running from before Aurora restarted; after that
    /// it does nothing when Aurora did not start it.
    /// </summary>
    public async Task StopAsync(CancellationToken ct)
    {
        await _one.WaitAsync(ct);
        try
        {
            // The one on the other PC costs no memory here and stays on; only one Aurora started here is stopped.
            if (Remote && !_running) return;
            if (_running && !await _docker.RunAsync(new[] { "stop", Container }, ct))
                throw new InvalidOperationException("Il simulatore non si ferma: chiudilo da Docker Desktop");
            // Fails harmlessly when Docker is off or the simulator is not installed.
            else if (!_running && !_looked) await _docker.RunAsync(new[] { "stop", Container }, ct);
            _looked = true;
            _running = false;
            if (_startedDesktop) await _docker.RunAsync(new[] { "desktop", "stop" }, ct);
            _startedDesktop = false;
        }
        finally { _one.Release(); }
    }

    /// <summary>Builds the program with the simulator's own tool chain; null when it builds, else the compiler's words.</summary>
    public async Task<string?> CompileAsync(string sketch, string fqbn, CancellationToken ct)
    {
        var body = new JsonObject
        {
            ["board_fqbn"] = fqbn,
            ["files"] = new JsonArray(new JsonObject { ["name"] = "sketch.ino", ["content"] = sketch }),
        };
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(CompileWait);
        try
        {
            using var r = await _http.PostAsync(Address + "/api/compile/", new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"), limit.Token);
            var o = JsonNode.Parse(await r.Content.ReadAsStringAsync(limit.Token)) as JsonObject;
            if (o?["success"] is JsonValue v && v.TryGetValue<bool>(out var ok))
            {
                if (ok) return null;
                var words = $"{o["stderr"]}\n{o["error"]}".Trim();
                return words.Length > 1500 ? words[..1500] : words;
            }
            throw new InvalidOperationException($"Il simulatore non ha compilato (errore {(int)r.StatusCode})");
        }
        catch (Exception e) when (e is HttpRequestException or JsonException || e is OperationCanceledException && !ct.IsCancellationRequested)
        {
            throw new InvalidOperationException("Il simulatore non ha risposto alla compilazione");
        }
    }
}
