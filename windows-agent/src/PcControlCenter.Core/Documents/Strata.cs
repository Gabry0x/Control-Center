using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace PcControlCenter.Core.Documents;

/// <summary>Strata's command line on this PC (the "Terminal" install, <c>strata.cmd</c>).</summary>
public interface IStrataTerminal
{
    bool Installed { get; }
    /// <summary>
    /// Runs <c>strata</c> hidden and returns when the command itself ends (a server it leaves in the background goes on).
    /// Cancelling ends a command that is only asking; a launch is run without a token, so it is never cut in half.
    /// </summary>
    Task<(int ExitCode, string Output)> RunAsync(IReadOnlyList<string> args, CancellationToken ct);
}

public sealed class StrataTerminal : IStrataTerminal
{
    /// <summary>A launch may fetch a missing piece of Strata first; after this long Aurora stops watching it.</summary>
    private static readonly TimeSpan Limit = TimeSpan.FromMinutes(30);

    private static string? Path
    {
        get
        {
            var data = Environment.GetEnvironmentVariable("STRATA_DATA_DIR");
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return new[] { data, local.Length == 0 ? null : System.IO.Path.Combine(local, "Strata") }
                .Where(r => !string.IsNullOrWhiteSpace(r))
                .Select(r => System.IO.Path.Combine(r!, "terminal", "current", "bin", "strata.cmd"))
                .FirstOrDefault(File.Exists);
        }
    }

    public bool Installed => OperatingSystem.IsWindows() && Path is not null;

    public async Task<(int ExitCode, string Output)> RunAsync(IReadOnlyList<string> args, CancellationToken ct)
    {
        if (Path is not { } cmd) return (-1, "");
        var psi = new ProcessStartInfo(cmd)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("Strata non si avvia");
        p.StandardInput.Close(); // it never asks anything
        var output = p.StandardOutput.ReadToEndAsync(CancellationToken.None);
        _ = p.StandardError.ReadToEndAsync(CancellationToken.None).ContinueWith(static t => _ = t.Exception, TaskScheduler.Default);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(Limit);
        try { await p.WaitForExitAsync(limit.Token); }
        catch (OperationCanceledException)
        {
            if (!ct.IsCancellationRequested) return (-1, "");
            try { p.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            throw;
        }
        // The server left running could keep the pipe open: do not wait for its end.
        await Task.WhenAny(output, Task.Delay(TimeSpan.FromSeconds(2), CancellationToken.None));
        return (p.ExitCode, output.IsCompletedSuccessfully ? output.Result : "");
    }
}

public sealed record StrataCheck(LocalModelState State, string? Detail);

/// <summary>
/// Qwen4 35B-A3B Compact in Strata (github.com/Niko1221/Strata), as an alternative to Ollama for the documents. The model
/// is loaded when a document needs it and Strata frees the memory by itself two minutes after the last answer; only its
/// small server stays. Aurora starts it on its own port, reachable from this PC only. She never downloads a model here:
/// when it is not on the PC she says so.
/// </summary>
public sealed partial class StrataEngine
{
    public const string Prefix = "strata:";
    public const string Model = "strata:qwen4-35b-compact";
    public const string Label = "Qwen4 35B Compact";
    /// <summary>About 20,000 tokens of Italian: leaves room in the 32k context for the instructions, the answer and dense text.</summary>
    public const int ReadChars = 60_000;
    private const string Family = "qwen4-35b-a3b";
    /// <summary>What the running server calls the same family in <c>/health</c>.</summary>
    private const string ServedFamily = "qwen4";
    /// <summary>Small pieces Strata may fetch by itself when it starts; more than this means that the model is not on the PC.</summary>
    private const double SmallDownloadGb = 1.5;

    private enum Server { Down, Silent, Other, Ours }

    private readonly Func<DocumentSettings> _settings;
    private readonly IStrataTerminal _terminal;
    private readonly HttpClient _http;
    private readonly object _lock = new();
    private Task<(int ExitCode, string Output)>? _launch;
    private Task<StrataCheck>? _checking;
    private (StrataCheck Check, DateTimeOffset At)? _checked;
    /// <summary>Aurora's Strata server is (or may be) running; null = not looked yet since the agent started.</summary>
    private bool? _up;
    private volatile bool _seesPictures;

    public StrataEngine(Func<DocumentSettings> settings, IStrataTerminal? terminal = null, HttpMessageHandler? handler = null)
    {
        _settings = settings;
        _terminal = terminal ?? new StrataTerminal();
        _http = handler is null ? new HttpClient { Timeout = Timeout.InfiniteTimeSpan } : new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
    }

    public TimeProvider Time { get; init; } = TimeProvider.System;
    public TimeSpan Poll { get; init; } = TimeSpan.FromMilliseconds(500);
    /// <summary>One answer, with the time to load the model.</summary>
    public TimeSpan AnswerWait { get; init; } = TimeSpan.FromMinutes(10);

    public static bool Is(string model) => model.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase);

    private string Url(string path) => $"http://127.0.0.1:{_settings().StrataPort}{path}";

    /// <summary>The picture reader works in RAM (cpu): the graphics card has no room left for it.</summary>
    private string[] LaunchArgs(params string[] more) => new[]
    {
        "launch", "--family", Family, "--model", "Compact", "--context", "32k", "--kv", "int8", "--vision", "cpu", "--access", "local",
        "--port", _settings().StrataPort.ToString(System.Globalization.CultureInfo.InvariantCulture),
        "--set", "idle-unload=" + (int)OllamaTextModel.KeepAliveSpan.TotalSeconds, "--no-tui", "--output", "json",
    }.Concat(more).ToArray();

    // ---- Is it there? ------------------------------------------------------------------------------------------
    /// <summary>
    /// Asks Strata whether the model is on the PC (<c>--plan</c>, which changes nothing). It takes some seconds, so the
    /// answer is kept; null when it is not known yet after <paramref name="wait"/> (the question goes on by itself).
    /// </summary>
    public async Task<StrataCheck?> CheckAsync(TimeSpan wait, CancellationToken ct)
    {
        if (!_terminal.Installed)
            return new StrataCheck(LocalModelState.NotInstalled, null);
        Task<StrataCheck> checking;
        lock (_lock)
        {
            if (_checked is { } c && Time.GetUtcNow() - c.At < (c.Check.State == LocalModelState.Ready ? TimeSpan.FromMinutes(10) : TimeSpan.FromSeconds(20))) return c.Check;
            checking = _checking ??= Task.Run(PlanAsync, CancellationToken.None);
        }
        try { return await checking.WaitAsync(wait, ct); }
        catch (TimeoutException) { return null; }
    }

    private async Task<StrataCheck> PlanAsync()
    {
        StrataCheck check;
        try
        {
            if (_up == true && await ServerAsync(CancellationToken.None) == Server.Ours) check = new StrataCheck(LocalModelState.Ready, null);
            else
            {
                using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(90));
                check = ReadPlan((await _terminal.RunAsync(LaunchArgs("--plan"), limit.Token)).Output);
            }
        }
        catch (Exception e) when (e is OperationCanceledException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            check = new StrataCheck(LocalModelState.ModelMissing, "Strata non risponde: riprova tra poco");
        }
        lock (_lock)
        {
            _checked = (check, Time.GetUtcNow());
            _checking = null;
        }
        return check;
    }

    private static StrataCheck ReadPlan(string output)
    {
        var o = Json(output);
        if (o?["ok"] is not JsonValue ok || !ok.TryGetValue<bool>(out var yes) || !yes)
            return new StrataCheck(LocalModelState.ModelMissing, Problem(o) ?? "Strata non risponde come previsto: aggiornala");
        // Unknown size: refuse rather than start a download of tens of GB nobody asked for.
        var gb = o["plan"]?["download"]?["gb"] is JsonValue v && v.TryGetValue<double>(out var n) ? n : double.MaxValue;
        return gb <= SmallDownloadGb ? new StrataCheck(LocalModelState.Ready, null)
            : new StrataCheck(LocalModelState.ModelMissing, $"Strata c'è, ma non trova {Label} sul PC: scaricalo dall'app di Strata");
    }

    /// <summary>Strata prints one JSON object; anything before it is ignored.</summary>
    private static JsonObject? Json(string output)
    {
        foreach (var line in Enumerable.Reverse(output.Split('\n')))
        {
            if (!line.TrimStart().StartsWith('{')) continue;
            try { return JsonNode.Parse(line) as JsonObject; } catch (JsonException) { }
        }
        return null;
    }

    /// <summary>Strata's own words about a problem, short and without folder names.</summary>
    private static string? Problem(JsonNode? o)
    {
        var text = (o?["error"] as JsonObject)?["message"]?.ToString();
        if (string.IsNullOrWhiteSpace(text)) return null;
        text = Paths().Replace(text, "…").ReplaceLineEndings(" ").Trim();
        return "Strata: " + (text.Length > 200 ? text[..200] + "…" : text);
    }

    [GeneratedRegex(@"[A-Za-z]:\\.*?(?=[""'<>|)]|\.?\s|$)")]
    private static partial Regex Paths();

    // ---- The server --------------------------------------------------------------------------------------------
    private async Task<Server> ServerAsync(CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            using var resp = await _http.GetAsync(Url("/health"), timeout.Token);
            var o = JsonNode.Parse(await resp.Content.ReadAsStringAsync(timeout.Token)) as JsonObject;
            _seesPictures = o?["images"] is JsonValue i && i.TryGetValue<bool>(out var sees) && sees;
            return o?["service"]?.ToString() == "strata" && o["family"]?.ToString() is null or "" or ServedFamily ? Server.Ours : Server.Other;
        }
        catch (HttpRequestException e) when (e.InnerException is SocketException or null) { return Server.Down; }
        catch (HttpRequestException) { return Server.Silent; }
        catch (JsonException) { return Server.Other; }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return Server.Silent; }
    }

    /// <summary>Starts Aurora's Strata server if it is not running. Nothing about the document is sent before it is recognised.</summary>
    private async Task EnsureUpAsync(CancellationToken ct)
    {
        Task<(int ExitCode, string Output)>? launch;
        lock (_lock)
        {
            if (_launch is { IsCompleted: true }) _launch = null; // finished while nobody was waiting: look at the server itself
            launch = _launch;
        }
        if (launch is null)
        {
            var now = await ServerAsync(ct);
            if (now == Server.Ours) { _up = true; return; }
            if (now == Server.Other) throw new InvalidOperationException($"La porta {_settings().StrataPort} è usata da un altro programma");
            if (now == Server.Silent) throw new InvalidOperationException("Strata è occupata e non risponde: riprova tra poco");
            var check = await CheckAsync(TimeSpan.FromMinutes(2), ct);
            if (check?.State != LocalModelState.Ready) throw new InvalidOperationException(check?.Detail ?? "Strata non è pronta su questo PC");
            lock (_lock) launch = _launch ??= Task.Run(() => _terminal.RunAsync(LaunchArgs("--yes"), CancellationToken.None), CancellationToken.None);
        }
        (int ExitCode, string Output) done;
        // Given up (the user closed the page): the launch goes on, and the next question finds it.
        try { done = await launch.WaitAsync(ct); }
        catch (System.ComponentModel.Win32Exception) { lock (_lock) _launch = null; throw new InvalidOperationException("Strata non si avvia"); }
        lock (_lock)
        {
            if (_launch == launch) _launch = null;
            _up = true;
        }
        if (await ServerAsync(ct) == Server.Ours) return;
        lock (_lock) _checked = null;
        throw new InvalidOperationException(Problem(Json(done.Output)) ?? "Strata non è riuscita a caricare il modello");
    }

    /// <summary>
    /// Frees the memory now, before another model is loaded: Strata ends the engine and says when it is gone. When it
    /// cannot (still starting, or it does not answer) the other model must wait: two together do not fit this PC.
    /// </summary>
    public async Task UnloadAsync(TimeSpan wait, CancellationToken ct)
    {
        lock (_lock)
        {
            if (_launch is { IsCompleted: false }) throw new ModelBusyException();
            if (_launch is not null) _up = true;
            _launch = null;
        }
        if (_up == false || _up is null && !_terminal.Installed) return;
        switch (await ServerAsync(ct))
        {
            case Server.Down: case Server.Other: _up = false; return;
            case Server.Silent: throw new ModelBusyException();
        }
        _up = true;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(wait + TimeSpan.FromSeconds(10));
        try
        {
            using var resp = await PostAsync($"/unload?wait={Math.Max(2, (int)wait.TotalSeconds)}", new JsonObject(), timeout.Token);
            if (!resp.IsSuccessStatusCode) throw new ModelBusyException();
        }
        catch (HttpRequestException) { throw new ModelBusyException(); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new ModelBusyException(); }
    }

    private Task<HttpResponseMessage> PostAsync(string path, JsonObject body, CancellationToken ct) =>
        _http.PostAsync(Url(path), new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"), ct);

    /// <summary>
    /// Restarts the two minutes before the model leaves memory, with the smallest possible request. Does nothing when
    /// Aurora's server is not running: it never starts it or loads anything by itself.
    /// </summary>
    public async Task KeepWarmAsync(CancellationToken ct)
    {
        if (_up != true || await ServerAsync(ct) != Server.Ours) return;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromMinutes(1));
        var body = new JsonObject
        {
            ["stream"] = false, ["max_tokens"] = 1, ["reasoning_effort"] = "off",
            ["messages"] = new JsonArray(new JsonObject { ["role"] = "user", ["content"] = "ok" }),
        };
        using var resp = await PostAsync("/v1/chat/completions", body, timeout.Token);
    }

    /// <summary>One answer; Strata loads the model first when it had unloaded it.</summary>
    public async Task<string> ChatAsync(string system, string user, byte[]? jpeg, bool json, CancellationToken ct, int maxTokens = 3000, TimeSpan? wait = null)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(wait ?? AnswerWait);
        await EnsureUpAsync(timeout.Token);
        if (jpeg is not null && !_seesPictures) throw new InvalidOperationException("Strata è partita senza il lettore di immagini: aggiornala dalla sua app");
        var body = new JsonObject
        {
            ["stream"] = false,
            ["temperature"] = 0.2,
            ["max_tokens"] = maxTokens,
            // Straight to the answer: thinking first would take minutes on this PC and is thrown away anyway.
            ["reasoning_effort"] = "off",
            ["messages"] = new JsonArray(
                new JsonObject { ["role"] = "system", ["content"] = system + (json ? "\nRispondi solo con un oggetto JSON valido." : "") },
                new JsonObject { ["role"] = "user", ["content"] = jpeg is null ? user : new JsonArray(
                    new JsonObject { ["type"] = "image_url", ["image_url"] = new JsonObject { ["url"] = "data:image/jpeg;base64," + Convert.ToBase64String(jpeg) } },
                    new JsonObject { ["type"] = "text", ["text"] = user }) }),
        };
        for (var attempt = 1; ; attempt++)
        {
            using var resp = await PostAsync("/v1/chat/completions", body, timeout.Token);
            var text = await resp.Content.ReadAsStringAsync(timeout.Token);
            if (resp.IsSuccessStatusCode) return JsonNode.Parse(text)?["choices"]?[0]?["message"]?["content"]?.ToString() ?? "";
            // 503: the engine is still starting, or the graphics card is taken for a moment.
            if (resp.StatusCode != HttpStatusCode.ServiceUnavailable || attempt >= 4)
            {
                JsonNode? o = null;
                try { o = JsonNode.Parse(text); } catch (JsonException) { }
                throw new InvalidOperationException(Problem(o) ?? $"Strata: errore {(int)resp.StatusCode}");
            }
            await Task.Delay(Poll * (attempt * 4), timeout.Token);
        }
    }
}
