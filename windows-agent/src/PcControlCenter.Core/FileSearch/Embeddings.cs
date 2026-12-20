using PcControlCenter.Core.Documents;

namespace PcControlCenter.Core.FileSearch;

/// <summary>One thing to embed: text, or a picture with words about it (name, place) when the model reads pictures.</summary>
public sealed record EmbedInput(string Text, byte[]? Image = null);

/// <summary>Turns texts (and, with a multimodal model, pictures) into vectors for search by meaning, on this PC. Vectors come back normalised.</summary>
public interface ITextEmbedder
{
    /// <summary>Changes when the model changes (vectors of different models cannot be compared).</summary>
    string Model { get; }
    /// <summary>The current model also reads pictures (EmbeddingGemma 2 740M): photos are found by what they show.</summary>
    bool Images => false;
    /// <summary>The documents model is working or was just used: work in the background waits, so the two models are never loaded together.</summary>
    bool Busy => false;
    Task<bool> ReadyAsync(CancellationToken ct);
    /// <param name="query">True for what the user typed, false for the files or notes being indexed.</param>
    Task<float[][]> EmbedAsync(IReadOnlyList<string> texts, bool query, CancellationToken ct);
    /// <summary>Files being indexed, pictures included (only when <see cref="Images"/>).</summary>
    Task<float[][]> EmbedMediaAsync(IReadOnlyList<EmbedInput> items, CancellationToken ct) =>
        EmbedAsync(items.Select(i => i.Text).ToList(), query: false, ct);
}

/// <summary>
/// EmbeddingGemma through the local Ollama, with the prompts the model expects. The text-only model (270M) is used
/// unless the user turned on «Cerca nelle immagini per significato» and the multimodal one (740M) is installed: then
/// that one does everything (texts and pictures), so only one embedding model is ever needed.
/// </summary>
public sealed class OllamaEmbedder(OllamaTextModel ollama, TimeProvider? time = null, Func<bool>? imagesWanted = null) : ITextEmbedder
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly Func<bool> _imagesWanted = imagesWanted ?? (() => false);
    private (string Text, string Image, bool TextReady, bool ImageReady, DateTimeOffset At)? _ready;

    /// <summary>The user wants pictures and the multimodal model is installed (as last seen).</summary>
    public bool Images => _imagesWanted() && _ready is { ImageReady: true } r && r.Image == ollama.ImageEmbeddingModel;

    public string Model => Images ? ollama.ImageEmbeddingModel : ollama.EmbeddingModel;

    public bool Busy => ollama.DocumentsBusy;

    /// <summary>Asks Ollama at most once a minute (searches call this every time).</summary>
    public async Task<bool> ReadyAsync(CancellationToken ct)
    {
        var now = _time.GetUtcNow();
        string text = ollama.EmbeddingModel, image = ollama.ImageEmbeddingModel;
        if (_ready is not { } r || r.Text != text || r.Image != image || now - r.At >= TimeSpan.FromMinutes(1))
        {
            var s = await ollama.StatusAsync(ct);
            var up = s.State != LocalModelState.NotInstalled;
            _ready = r = (text, image, up && s.Installed.Any(n => OllamaTextModel.Same(n, text)), up && s.Installed.Any(n => OllamaTextModel.Same(n, image)), now);
        }
        return Images ? r.ImageReady : r.TextReady;
    }

    /// <summary>Forget the cached answer (after a download finished).</summary>
    public void Refresh() => _ready = null;

    public Task<float[][]> EmbedAsync(IReadOnlyList<string> texts, bool query, CancellationToken ct) =>
        ollama.EmbedAsync(Model, texts.Select(t => new EmbedInput(query ? Query(t) : t)).ToList(), background: !query, ct);

    public Task<float[][]> EmbedMediaAsync(IReadOnlyList<EmbedInput> items, CancellationToken ct)
    {
        var images = Images;
        return ollama.EmbedAsync(Model, items.Select(i => images ? i : i with { Image = null }).ToList(), background: true, ct);
    }

    /// <summary>What the user typed, as EmbeddingGemma wants a search query.</summary>
    public static string Query(string text) => "task: search result | query: " + text;

    /// <summary>The text of a document as EmbeddingGemma wants it: "title: … | text: …".</summary>
    public static string Document(string title, string text) => $"title: {title} | text: {text}";
}

public static class Vectors
{
    public static byte[] ToBytes(float[] v)
    {
        var b = new byte[v.Length * 4];
        Buffer.BlockCopy(v, 0, b, 0, b.Length);
        return b;
    }

    public static float[] FromBytes(byte[] b)
    {
        var v = new float[b.Length / 4];
        Buffer.BlockCopy(b, 0, v, 0, v.Length * 4);
        return v;
    }

    /// <summary>Cosine of two normalised vectors (0 when the sizes differ).</summary>
    public static float Dot(float[] a, float[] b)
    {
        if (a.Length != b.Length) return 0;
        float s = 0;
        for (var i = 0; i < a.Length; i++) s += a[i] * b[i];
        return s;
    }
}
