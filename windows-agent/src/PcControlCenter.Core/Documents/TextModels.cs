using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using PcControlCenter.Core.Jarvis;
using PcControlCenter.Core.Storage;

namespace PcControlCenter.Core.Documents;

/// <summary>A model that reads a document's text and writes an answer. Local (Ollama) or, with consent, a cloud one.</summary>
public interface ITextModel
{
    /// <summary>Shown to the user ("Gemma 3 4B sul PC", "Gemini").</summary>
    string Name { get; }
    bool IsLocal { get; }
    /// <summary>Characters of a document it can read in one go, next to the instructions and the answer.</summary>
    int ReadChars => DocumentService.ChunkChars;
    Task<string> ChatAsync(string system, string user, bool json, CancellationToken ct);
    /// <summary>It can look at a picture.</summary>
    bool SeesPictures => false;
    /// <summary>A question about a picture (JPEG).</summary>
    Task<string> LookAsync(string system, string user, byte[] jpeg, bool json, CancellationToken ct) => throw new NotSupportedException("This model does not read pictures");
}

public sealed record DocumentSettings
{
    public const string DefaultModel = "gemma3:4b";
    public const string DefaultUrl = "http://127.0.0.1:11434";
    /// <summary>Ollama on this PC; only loopback addresses are accepted, so documents never leave the PC this way.</summary>
    public string OllamaUrl { get; init; } = DefaultUrl;
    /// <summary>Small on purpose: about 3.3 GB, fits a 6 GB graphics card.</summary>
    public string LocalModel { get; init; } = DefaultModel;
    /// <summary>Port of Aurora's own Strata server (this PC only), used when <see cref="LocalModel"/> is <see cref="StrataEngine.Model"/>.</summary>
    public int StrataPort { get; init; } = 18433;
    public const string DefaultEmbeddingModel = "embeddinggemma-2:270m";
    /// <summary>For search by meaning (files, Memoria): EmbeddingGemma 2, text-only variant (about 0.35 GB), loaded only while it works.</summary>
    public string EmbeddingModel { get; init; } = DefaultEmbeddingModel;
    public const string DefaultImageEmbeddingModel = "embeddinggemma-2:740m";
    /// <summary>
    /// EmbeddingGemma 2 multimodal (about 1.3 GB): used instead of <see cref="EmbeddingModel"/> for texts and pictures once
    /// the user turns on search in pictures and downloads it. Never loaded together with <see cref="LocalModel"/>.
    /// </summary>
    public string ImageEmbeddingModel { get; init; } = DefaultImageEmbeddingModel;
}

/// <summary><c>documents/settings.json</c>.</summary>
public sealed class DocumentSettingsStore
{
    private readonly VersionedJsonFile _file;
    private readonly object _lock = new();
    private DocumentSettings _current;

    public DocumentSettingsStore(string path)
    {
        _file = new VersionedJsonFile(path, currentVersion: 1);
        _current = _file.Load<DocumentSettings>() ?? new DocumentSettings();
    }

    public DocumentSettings Current { get { lock (_lock) return _current; } }

    private static bool ValidName(string? n) => !string.IsNullOrWhiteSpace(n) && n.Length <= 80 && !n.Any(c => char.IsWhiteSpace(c) || c is '"' or '\\');

    public DocumentSettings Save(DocumentSettings s)
    {
        if (!Uri.TryCreate(s.OllamaUrl, UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https") || !u.IsLoopback)
            throw new ArgumentException("Ollama must run on this PC (http://127.0.0.1:11434 or http://localhost:…)");
        if (string.IsNullOrWhiteSpace(s.LocalModel) || s.LocalModel.Length > 80 || s.LocalModel.Any(c => char.IsWhiteSpace(c) || c is '"' or '\\'))
            throw new ArgumentException("Invalid model name");
        if (StrataEngine.Is(s.LocalModel.Trim()) && s.LocalModel.Trim() != StrataEngine.Model)
            throw new ArgumentException("Unknown Strata model");
        if (s.StrataPort is < 1024 or > 65535)
            throw new ArgumentException("Invalid Strata port");
        if (!ValidName(s.EmbeddingModel) || !ValidName(s.ImageEmbeddingModel))
            throw new ArgumentException("Invalid embedding model name");
        s = s with { OllamaUrl = s.OllamaUrl.TrimEnd('/'), LocalModel = s.LocalModel.Trim(), EmbeddingModel = s.EmbeddingModel.Trim(), ImageEmbeddingModel = s.ImageEmbeddingModel.Trim() };
        lock (_lock)
        {
            _file.Save(s);
            _current = s;
        }
        return s;
    }
}

public enum LocalModelState { NotInstalled, ModelMissing, Ready, /** <summary>Strata is still being asked.</summary> */ Checking }

public sealed record LocalModelStatus(LocalModelState State, string Model, IReadOnlyList<string> Installed, string? Pulling, int? PullPercent, string? PullError, string? Detail = null);

/// <summary>
/// The local model for documents and the embedding models. Documents go to Ollama or, when the user picks Qwen4, to
/// <see cref="Strata"/>; embeddings always to Ollama. Ollama on this PC through its own API (<c>/api/chat</c>, so the context size can be set). The model is kept loaded
/// only for a short while after use (<see cref="KeepAlive"/>), so it does not hold memory while the PC is used normally.
/// </summary>
public sealed partial class OllamaTextModel : ITextModel
{
    public const int ContextTokens = 8192;
    public static readonly string KeepAlive = "2m";
    private readonly Func<DocumentSettings> _settings;
    private readonly HttpClient _http;
    private readonly object _pullLock = new();
    private (string Model, int? Percent, string? Error)? _pull;

    public OllamaTextModel(Func<DocumentSettings> settings, HttpMessageHandler? handler = null)
    {
        _settings = settings;
        _http = handler is null ? new HttpClient { Timeout = Timeout.InfiniteTimeSpan } : new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
    }

    public string Name => $"{(UsesStrata ? StrataEngine.Label : _settings().LocalModel)} sul PC";
    public bool IsLocal => true;

    /// <summary>Strata, for the big model; null = not available here.</summary>
    public StrataEngine? Strata { get; init; }
    /// <summary>Qwen4 has four times the context of the models in Ollama: longer documents, and fewer pieces.</summary>
    public int ReadChars => UsesStrata ? StrataEngine.ReadChars : DocumentService.ChunkChars;
    /// <summary>The user picked the model that runs in Strata for the documents.</summary>
    public bool UsesStrata => StrataEngine.Is(_settings().LocalModel);

    private string Url(string path) => _settings().OllamaUrl.TrimEnd('/') + path;

    /// <summary>State of the documents model, in Strata or in Ollama (<see cref="StatusAsync"/> is always about Ollama).</summary>
    public async Task<LocalModelStatus> DocumentsStatusAsync(TimeSpan wait, CancellationToken ct)
    {
        if (!UsesStrata) return await StatusAsync(ct);
        var check = Strata is null ? new StrataCheck(LocalModelState.NotInstalled, null) : await Strata.CheckAsync(wait, ct);
        return new LocalModelStatus(check?.State ?? LocalModelState.Checking, _settings().LocalModel, Array.Empty<string>(), null, null, null, check?.Detail);
    }

    public async Task<LocalModelStatus> StatusAsync(CancellationToken ct)
    {
        var model = _settings().LocalModel;
        (string Model, int? Percent, string? Error)? pull;
        lock (_pullLock) pull = _pull;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(3));
            var tags = await _http.GetFromJsonAsync<JsonObject>(Url("/api/tags"), timeout.Token);
            var installed = (tags?["models"] as JsonArray ?? new JsonArray()).Select(m => m?["name"]?.ToString() ?? "").Where(n => n.Length > 0).ToList();
            var ready = installed.Any(n => Same(n, model));
            return new LocalModelStatus(ready ? LocalModelState.Ready : LocalModelState.ModelMissing, model, installed, pull?.Model, pull?.Percent, pull?.Error);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            return new LocalModelStatus(LocalModelState.NotInstalled, model, Array.Empty<string>(), pull?.Model, pull?.Percent, pull?.Error);
        }
    }

    /// <summary>"gemma3:4b" is installed as "gemma3:4b"; a name without tag means ":latest".</summary>
    public static bool Same(string installed, string wanted) =>
        string.Equals(installed, wanted, StringComparison.OrdinalIgnoreCase) || (!wanted.Contains(':') && string.Equals(installed, wanted + ":latest", StringComparison.OrdinalIgnoreCase));

    public async Task<bool> IsReadyAsync(CancellationToken ct) => (await DocumentsStatusAsync(TimeSpan.FromMinutes(2), ct)).State == LocalModelState.Ready;

    /// <summary>True when Ollama answers and has the model for search by meaning.</summary>
    public async Task<bool> HasEmbeddingModelAsync(CancellationToken ct)
    {
        var s = await StatusAsync(ct);
        return s.State != LocalModelState.NotInstalled && s.Installed.Any(n => Same(n, _settings().EmbeddingModel));
    }

    public string EmbeddingModel => _settings().EmbeddingModel;

    public string ImageEmbeddingModel => _settings().ImageEmbeddingModel;

    /// <summary>
    /// Vectors for search by meaning (<c>/api/embed</c>), on this PC. Texts are cut to <see cref="MaxEmbedChars"/>; a
    /// picture goes as base64 JPEG next to its words (multimodal model only). The model stays loaded only
    /// <see cref="KeepAlive"/> after use, and never together with the documents model (see <see cref="OnlyAsync"/>).
    /// Vectors are returned normalised (length 1).
    /// </summary>
    /// <param name="background">Indexing: gives way (throws <see cref="ModelBusyException"/>) while documents are being read.</param>
    public async Task<float[][]> EmbedAsync(string model, IReadOnlyList<FileSearch.EmbedInput> items, bool background, CancellationToken ct)
    {
        var input = new JsonArray(items.Select(i =>
        {
            var text = i.Text.Length > MaxEmbedChars ? i.Text[..MaxEmbedChars] : i.Text;
            return i.Image is { } img
                ? (JsonNode)new JsonObject { ["text"] = text, ["image"] = Convert.ToBase64String(img) }
                : JsonValue.Create(text)!;
        }).ToArray());
        var body = new JsonObject { ["model"] = model, ["keep_alive"] = KeepAlive, ["truncate"] = true, ["input"] = input };
        using var turn = await OnlyAsync(model, chat: false, background, ct);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromMinutes(2));
        using var resp = await _http.PostAsync(Url("/api/embed"), new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"), timeout.Token);
        var text = await resp.Content.ReadAsStringAsync(timeout.Token);
        if (!resp.IsSuccessStatusCode) throw new InvalidOperationException($"Ollama: {(int)resp.StatusCode} {Short(text)}");
        var list = JsonNode.Parse(text)?["embeddings"] as JsonArray ?? throw new InvalidOperationException("Ollama: no embeddings");
        if (list.Count != items.Count) throw new InvalidOperationException("Ollama: wrong number of embeddings");
        return list.Select(v => Normalize((v as JsonArray ?? new JsonArray()).Select(x => x!.GetValue<float>()).ToArray())).ToArray();
    }

    public const int MaxEmbedChars = 2000;

    public static float[] Normalize(float[] v)
    {
        double n = 0;
        foreach (var x in v) n += x * x;
        if (n <= 0) return v;
        var k = (float)(1 / Math.Sqrt(n));
        for (var i = 0; i < v.Length; i++) v[i] *= k;
        return v;
    }

    /// <summary>Downloads a model in the background (default: the documents model; progress in <see cref="StatusAsync"/>).</summary>
    public bool StartPull(string? which = null)
    {
        var model = which ?? _settings().LocalModel;
        if (StrataEngine.Is(model)) return false; // Strata downloads its own models, from its app
        lock (_pullLock)
        {
            if (_pull is { Error: null, Percent: not 100 }) return false;
            _pull = (model, 0, null);
        }
        _ = Task.Run(async () =>
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Post, Url("/api/pull")) { Content = JsonContent.Create(new { model, stream = true }) };
                using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead);
                resp.EnsureSuccessStatusCode();
                using var reader = new StreamReader(await resp.Content.ReadAsStreamAsync());
                while (await reader.ReadLineAsync() is { } line)
                {
                    if (line.Length == 0) continue;
                    var o = JsonNode.Parse(line)?.AsObject();
                    if (o?["error"] is { } err) throw new InvalidOperationException(err.ToString());
                    if (o?["total"] is JsonValue t && o["completed"] is JsonValue c && t.GetValue<long>() > 0)
                        lock (_pullLock) _pull = (model, (int)Math.Min(99, c.GetValue<long>() * 100 / t.GetValue<long>()), null);
                    if (o?["status"]?.ToString() == "success") lock (_pullLock) _pull = (model, 100, null);
                }
            }
            catch (Exception e)
            {
                lock (_pullLock) _pull = (model, null, e is HttpRequestException ? "Ollama non risponde: è installato e avviato?" : "Download non riuscito: " + e.Message);
            }
        });
        return true;
    }

    /// <summary>Qwen4 in Strata, and the Gemma 3 sizes that come with a picture reader.</summary>
    public bool SeesPictures => UsesStrata || _settings().LocalModel.ToLowerInvariant() is "gemma3" or "gemma3:latest" or "gemma3:4b" or "gemma3:12b" or "gemma3:27b";

    public Task<string> ChatAsync(string system, string user, bool json, CancellationToken ct) => AnswerAsync(system, user, null, json, ct);
    public Task<string> LookAsync(string system, string user, byte[] jpeg, bool json, CancellationToken ct) => AnswerAsync(system, user, jpeg, json, ct);

    /// <summary>Is Qwen4 (in Strata) on this PC? Whatever model is picked for the documents. Null detail when ready.</summary>
    public async Task<string?> QwenProblemAsync(CancellationToken ct)
    {
        if (Strata is null) return "Strata non è disponibile su questo PC";
        var check = await Strata.CheckAsync(TimeSpan.FromMinutes(2), ct);
        return check is { State: LocalModelState.Ready } ? null
            : check?.Detail ?? (check?.State == LocalModelState.NotInstalled ? "Strata non è installata su questo PC" : "Strata non risponde ancora: riprova tra poco");
    }

    /// <summary>One answer from Qwen4 (in Strata), for work that always uses it (the lessons), with room for a long answer.</summary>
    public async Task<string> QwenAsync(string system, string user, bool json, int maxTokens, TimeSpan wait, CancellationToken ct, byte[]? jpeg = null)
    {
        if (Strata is null) throw new InvalidOperationException("Strata non è disponibile su questo PC");
        using var alone = await OnlyAsync(StrataEngine.Model, chat: true, background: false, ct);
        return await Strata.ChatAsync(system, user, jpeg, json, ct, maxTokens, wait);
    }

    /// <summary>What to tell the user when the local model gave no answer.</summary>
    public string Explain(Exception e) =>
        e is TaskCanceledException ? "Il modello locale ci ha messo troppo. Un documento lungo conviene aprirlo da Aurora OS → Documenti, che aspetta di più"
        : !UsesStrata ? "Il modello locale non ha risposto: Ollama è avviato?"
        : e is InvalidOperationException ? e.Message : "Strata non ha risposto";

    private async Task<string> AnswerAsync(string system, string user, byte[]? jpeg, bool json, CancellationToken ct)
    {
        var model = _settings().LocalModel;
        if (StrataEngine.Is(model))
        {
            if (Strata is null) throw new InvalidOperationException("Strata non è disponibile su questo PC");
            using var alone = await OnlyAsync(model, chat: true, background: false, ct);
            return await Strata.ChatAsync(system, user, jpeg, json, ct);
        }
        var body = new JsonObject
        {
            ["model"] = model,
            ["stream"] = false,
            ["keep_alive"] = KeepAlive,
            ["messages"] = new JsonArray(new JsonObject { ["role"] = "system", ["content"] = system }, new JsonObject { ["role"] = "user", ["content"] = user }),
            ["options"] = new JsonObject { ["num_ctx"] = ContextTokens, ["temperature"] = 0.2 },
        };
        if (jpeg is not null) body["messages"]![1]!["images"] = new JsonArray(Convert.ToBase64String(jpeg));
        if (json) body["format"] = "json";
        using var turn = await OnlyAsync(model, chat: true, background: false, ct);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromMinutes(4));
        using var resp = await _http.PostAsync(Url("/api/chat"), new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"), timeout.Token);
        var text = await resp.Content.ReadAsStringAsync(timeout.Token);
        if (!resp.IsSuccessStatusCode) throw new InvalidOperationException($"Ollama: {(int)resp.StatusCode} {Short(text)}");
        return JsonNode.Parse(text)?["message"]?["content"]?.ToString() ?? "";
    }

    private static string Short(string s) => s.Length > 200 ? s[..200] : s;
}

/// <summary>Aurora's online model (Gemini, ChatGPT…), used for a document only after the user said yes for that request.</summary>
public sealed class CloudTextModel(ILlmClient client, string name) : ITextModel
{
    public string Name => name;
    public bool IsLocal => false;

    public async Task<string> ChatAsync(string system, string user, bool json, CancellationToken ct)
    {
        var messages = new List<JsonObject>
        {
            new() { ["role"] = "system", ["content"] = system + (json ? "\nRispondi solo con un oggetto JSON valido." : "") },
            new() { ["role"] = "user", ["content"] = user },
        };
        var reply = await client.CompleteAsync(messages, new JsonArray(), ct);
        return reply.Content ?? "";
    }
}
