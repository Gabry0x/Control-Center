using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;

namespace PcControlCenter.Core.Documents;

/// <summary>The documents model is working: indexing in the background waits and tries again later.</summary>
public sealed class ModelBusyException() : InvalidOperationException("Il modello dei documenti è in uso: la ricerca per significato aspetta.");

/// <summary>
/// One model at a time. A PC with 6 GB of video memory cannot hold the documents model (Gemma 3 4B in Ollama, or
/// Qwen4 35B in Strata) and EmbeddingGemma (search by meaning) together, so every call to either goes through <see cref="OnlyAsync"/>: one call at a time, and
/// before it starts any other of Aurora's models that Ollama still has in memory is unloaded (and the call waits until
/// it is gone). Models that Aurora does not use are not touched. Indexing in the background gives way to documents:
/// while one is being read, and for <see cref="KeepAliveSpan"/> after (the user often asks a second question), it does
/// not load the embedding model.
/// </summary>
public sealed partial class OllamaTextModel
{
    public static readonly TimeSpan KeepAliveSpan = TimeSpan.FromMinutes(2);
    private readonly SemaphoreSlim _one = new(1, 1);
    private int _chatsActive;
    private long _lastChatTicks;
    /// <summary>Last documents model used in Ollama: it may still be loaded just after the user picked another.</summary>
    private volatile string? _lastChatModel;

    public TimeProvider Time { get; init; } = TimeProvider.System;
    /// <summary>How long a call waits for Ollama to free the memory of the other model.</summary>
    public TimeSpan UnloadWait { get; init; } = TimeSpan.FromSeconds(20);
    public TimeSpan UnloadPoll { get; init; } = TimeSpan.FromMilliseconds(250);
    /// <summary>Run before a model that answers is loaded (the circuit simulator leaves memory first).</summary>
    public Func<CancellationToken, Task>? BeforeChat { get; set; }

    /// <summary>Takes every model of this client out of memory now, before another heavy program starts.</summary>
    public async Task FreeAsync(CancellationToken ct)
    {
        using var turn = await OnlyAsync("", chat: false, background: false, ct);
    }

    /// <summary>
    /// Like <see cref="FreeAsync"/>, but keeps the turn until disposed: the other heavy program works alone, and whatever
    /// wants a model meanwhile waits in line instead of stopping it.
    /// </summary>
    public Task<IDisposable> HoldAsync(CancellationToken ct) => OnlyAsync("", chat: false, background: false, ct);

    /// <summary>The documents model is reading a document, or did a moment ago and is still loaded.</summary>
    public bool DocumentsBusy => Volatile.Read(ref _chatsActive) > 0 ||
                                 Time.GetUtcNow().UtcTicks - Interlocked.Read(ref _lastChatTicks) < KeepAliveSpan.Ticks;

    private IReadOnlyList<string> OwnModels()
    {
        var s = _settings();
        return new[] { s.LocalModel, _lastChatModel, s.EmbeddingModel, s.ImageEmbeddingModel }.OfType<string>()
            .Where(m => !StrataEngine.Is(m)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Waits for the turn of <paramref name="model"/> and frees memory from the others; dispose to end the turn.</summary>
    private async Task<IDisposable> OnlyAsync(string model, bool chat, bool background, CancellationToken ct)
    {
        if (chat) Interlocked.Increment(ref _chatsActive);
        try
        {
            if (background && DocumentsBusy) throw new ModelBusyException();
            await _one.WaitAsync(ct);
            try
            {
                if (background && DocumentsBusy) throw new ModelBusyException();
                if (chat && BeforeChat is not null) await BeforeChat(ct);
                if (Strata is not null && !StrataEngine.Is(model)) await Strata.UnloadAsync(UnloadWait, ct);
                await UnloadOthersAsync(model, ct);
                if (chat && !StrataEngine.Is(model)) _lastChatModel = model;
                return new Turn(this, chat);
            }
            catch
            {
                _one.Release();
                throw;
            }
        }
        catch
        {
            if (chat) Interlocked.Decrement(ref _chatsActive);
            throw;
        }
    }

    private sealed class Turn(OllamaTextModel owner, bool chat) : IDisposable
    {
        private int _done;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _done, 1) == 1) return;
            if (chat)
            {
                Interlocked.Exchange(ref owner._lastChatTicks, owner.Time.GetUtcNow().UtcTicks);
                Interlocked.Decrement(ref owner._chatsActive);
            }
            owner._one.Release();
        }
    }

    /// <summary>Models Ollama has in memory now (<c>/api/ps</c>); null when it cannot tell.</summary>
    public async Task<IReadOnlyList<string>?> LoadedAsync(CancellationToken ct)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(3));
            var ps = await _http.GetFromJsonAsync<JsonObject>(Url("/api/ps"), timeout.Token);
            return (ps?["models"] as JsonArray ?? new JsonArray()).Select(m => m?["name"]?.ToString() ?? m?["model"]?.ToString() ?? "").Where(n => n.Length > 0).ToList();
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException && !ct.IsCancellationRequested)
        {
            return null;
        }
    }

    private async Task UnloadOthersAsync(string model, CancellationToken ct)
    {
        var others = OwnModels().Where(m => !Same(m, model) && !Same(model, m)).ToList();
        var loaded = await LoadedAsync(ct);
        // Cannot see what is loaded: ask Ollama to unload all the others (harmless when they are not loaded).
        var targets = loaded is null ? others : others.Where(o => loaded.Any(l => Same(l, o))).ToList();
        if (targets.Count == 0) return;
        foreach (var m in targets) await UnloadAsync(m, ct);
        if (loaded is null) return;
        var until = Time.GetUtcNow() + UnloadWait;
        while (Time.GetUtcNow() < until)
        {
            var now = await LoadedAsync(ct);
            if (now is null || !targets.Any(t => now.Any(l => Same(l, t)))) return;
            await Task.Delay(UnloadPoll, ct);
        }
    }

    /// <summary>Tells Ollama to free a model now (<c>keep_alive: 0</c>); embedding-only models are unloaded through /api/embed.</summary>
    private async Task UnloadAsync(string model, CancellationToken ct)
    {
        foreach (var (path, body) in new[]
                 {
                     ("/api/generate", new JsonObject { ["model"] = model, ["keep_alive"] = 0 }),
                     ("/api/embed", new JsonObject { ["model"] = model, ["input"] = new JsonArray(), ["keep_alive"] = 0 }),
                 })
        {
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(10));
                using var resp = await _http.PostAsync(Url(path), new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"), timeout.Token);
                if (resp.IsSuccessStatusCode) return;
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested) { }
        }
    }
}
