using PcControlCenter.Core.Documents;

namespace PcControlCenter.Core.FileSearch;

/// <summary>Turns texts into vectors for search by meaning, on this PC. Vectors come back normalised.</summary>
public interface ITextEmbedder
{
    /// <summary>Changes when the model changes (vectors of different models cannot be compared).</summary>
    string Model { get; }
    Task<bool> ReadyAsync(CancellationToken ct);
    /// <param name="query">True for what the user typed, false for the files or notes being indexed.</param>
    Task<float[][]> EmbedAsync(IReadOnlyList<string> texts, bool query, CancellationToken ct);
}

/// <summary>EmbeddingGemma (or the model chosen) through the local Ollama, with the prompts the model expects.</summary>
public sealed class OllamaEmbedder(OllamaTextModel ollama, TimeProvider? time = null) : ITextEmbedder
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private (string Model, bool Ready, DateTimeOffset At)? _ready;

    public string Model => ollama.EmbeddingModel;

    /// <summary>Asks Ollama at most once a minute (searches call this every time).</summary>
    public async Task<bool> ReadyAsync(CancellationToken ct)
    {
        var now = _time.GetUtcNow();
        if (_ready is { } r && r.Model == Model && now - r.At < TimeSpan.FromMinutes(1)) return r.Ready;
        var ready = await ollama.HasEmbeddingModelAsync(ct);
        _ready = (Model, ready, now);
        return ready;
    }

    /// <summary>Forget the cached answer (after a download finished).</summary>
    public void Refresh() => _ready = null;

    public Task<float[][]> EmbedAsync(IReadOnlyList<string> texts, bool query, CancellationToken ct) =>
        ollama.EmbedAsync(texts.Select(t => query ? "task: search result | query: " + t : t).ToList(), ct);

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
