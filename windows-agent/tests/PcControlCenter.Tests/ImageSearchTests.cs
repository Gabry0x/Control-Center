using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using PcControlCenter.Core.Documents;
using PcControlCenter.Core.FileSearch;
using SkiaSharp;
using Xunit;

namespace PcControlCenter.Tests;

/// <summary>
/// A fake multimodal embedder: a picture's vector comes from its colour (blue = sea, orange = sunset, green = woods),
/// words from the same concepts. Only invented pictures, drawn in the test.
/// </summary>
public sealed class ColourEmbedder : ITextEmbedder
{
    private static readonly string[][] Concepts =
    {
        new[] { "mare", "spiaggia", "onde", "blu" },
        new[] { "tramonto", "sera", "arancione" },
        new[] { "bosco", "alberi", "montagna", "verde" },
    };

    public string Model { get; set; } = "embeddinggemma-2:740m";
    public bool Images { get; set; } = true;
    public bool Busy { get; set; }
    public List<EmbedInput> Media { get; } = new();

    public Task<bool> ReadyAsync(CancellationToken ct) => Task.FromResult(true);

    public Task<float[][]> EmbedAsync(IReadOnlyList<string> texts, bool query, CancellationToken ct) =>
        Task.FromResult(texts.Select(Words).ToArray());

    public Task<float[][]> EmbedMediaAsync(IReadOnlyList<EmbedInput> items, CancellationToken ct)
    {
        Media.AddRange(items);
        return Task.FromResult(items.Select(i => i.Image is { } img ? Colour(img) : Words(i.Text)).ToArray());
    }

    private static float[] Words(string text)
    {
        var v = new float[Concepts.Length + 1];
        foreach (var w in PcControlCenter.Core.Text.TextMatch.Norm(text).Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var hit = false;
            for (var i = 0; i < Concepts.Length; i++)
                if (Concepts[i].Any(c => w.StartsWith(c, StringComparison.Ordinal))) { v[i] += 1; hit = true; }
            if (!hit) v[^1] += 0.05f;
        }
        return OllamaTextModel.Normalize(v);
    }

    private static float[] Colour(byte[] jpeg)
    {
        using var bmp = SKBitmap.Decode(jpeg);
        var c = bmp.GetPixel(bmp.Width / 2, bmp.Height / 2);
        var v = new float[Concepts.Length + 1];
        if (c.Blue > 150 && c.Red < 100) v[0] = 1;
        else if (c.Red > 150 && c.Green > 60 && c.Blue < 100) v[1] = 1;
        else if (c.Green > 100 && c.Red < 100) v[2] = 1;
        v[^1] = 0.1f;
        return OllamaTextModel.Normalize(v);
    }
}

public class ImageSearchTests
{
    internal static void Picture(string path, SKColor colour, int w = 1600, int h = 1200)
    {
        using var bmp = new SKBitmap(w, h);
        using (var canvas = new SKCanvas(bmp)) canvas.Clear(colour);
        using var image = SKImage.FromBitmap(bmp);
        using var data = image.Encode(path.EndsWith(".png") ? SKEncodedImageFormat.Png : SKEncodedImageFormat.Jpeg, 90);
        File.WriteAllBytes(path, data.ToArray());
    }

    private static (FileSearchService S, SearchFolder Folder, ColourEmbedder E) Setup()
    {
        var host = new TestHost();
        var s = host.FileSearch!;
        var dir = Directory.CreateDirectory(Path.Combine(Directory.CreateTempSubdirectory("pcc-pictures-").FullName, "Immagini")).FullName;
        Picture(Path.Combine(dir, "IMG_0001.jpg"), new SKColor(20, 80, 220));      // sea
        Picture(Path.Combine(dir, "IMG_0002.jpg"), new SKColor(30, 90, 200));      // sea again
        Picture(Path.Combine(dir, "IMG_0003.png"), new SKColor(240, 120, 30));     // sunset
        Picture(Path.Combine(dir, "IMG_0004.jpg"), new SKColor(40, 150, 50));      // woods
        File.WriteAllText(Path.Combine(dir, "note.txt"), "Lista della spesa: pane e latte.");
        var folder = s.Folders.Add(dir);
        s.Scan(folder);
        s.SetOptions(s.Folders.Options with { ImagesByMeaning = true });
        var e = new ColourEmbedder();
        s.Embedder = e;
        s.EmbedPause = TimeSpan.Zero;
        return (s, folder, e);
    }

    [Fact]
    public void Pictures_are_made_small_and_upright_in_memory_only()
    {
        var dir = Directory.CreateTempSubdirectory("pcc-prep-").FullName;
        var big = Path.Combine(dir, "panorama.jpg");
        Picture(big, SKColors.SkyBlue, 4000, 1000);
        var before = Directory.GetFiles(dir).Length;
        using (var model = SKBitmap.Decode(ImagePrep.ForModel(big)!))
        {
            Assert.Equal(ImagePrep.ModelSide, model.Width);
            Assert.Equal(256, model.Height);
        }
        using (var thumb = SKBitmap.Decode(ImagePrep.Thumbnail(big)!)) Assert.Equal(ImagePrep.ThumbSide, thumb.Width);
        Assert.Equal(before, Directory.GetFiles(dir).Length);   // nothing written next to the photos

        var broken = Path.Combine(dir, "rotta.jpg");
        File.WriteAllBytes(broken, Encoding.UTF8.GetBytes("non è una foto"));
        Assert.Null(ImagePrep.ForModel(broken));
        Assert.Null(ImagePrep.ForModel(Path.Combine(dir, "manca.jpg")));
        Assert.False(ImagePrep.IsReadable(".heic"));
    }

    [Fact]
    public async Task Photos_are_found_by_what_they_show()
    {
        var (s, _, e) = Setup();
        Assert.Empty(s.Index.Search("mare"));                        // no name says it
        await s.EmbedPendingAsync(default);
        Assert.Equal(4, e.Media.Count(m => m.Image is not null));      // each picture was looked at
        Assert.All(e.Media.Where(m => m.Image is not null), m => Assert.True(m.Image!.Length < 200_000));
        Assert.Equal(4, s.Index.PictureVectorCount(e.Model));
        var hits = await s.SearchAsync("foto del mare", "immagini", null, 5, default);
        Assert.Equal(new[] { "IMG_0001.jpg", "IMG_0002.jpg" }, hits.Take(2).Select(h => h.File.Name).OrderBy(n => n));
        Assert.DoesNotContain(hits, h => h.File.Name == "IMG_0004.jpg");
        Assert.Equal("IMG_0003.png", (await s.SearchAsync("tramonto", null, null, 5, default))[0].File.Name);
    }

    [Fact]
    public async Task Similar_photos_come_from_the_stored_vectors()
    {
        var (s, _, e) = Setup();
        await s.EmbedPendingAsync(default);
        var sea = s.Index.Search("IMG_0001")[0].File.Id;
        var calls = e.Media.Count;
        var similar = s.Similar(sea, "immagini", 5);
        Assert.Equal("IMG_0002.jpg", similar[0].File.Name);
        Assert.DoesNotContain(similar, h => h.File.Id == sea);
        Assert.Equal(calls, e.Media.Count);                             // no model call
    }

    [Fact]
    public async Task Pictures_wait_while_a_document_is_being_read()
    {
        var (s, _, e) = Setup();
        e.Busy = true;
        await Assert.ThrowsAsync<ModelBusyException>(() => s.EmbedPendingAsync(default));
        Assert.Empty(e.Media);
        e.Busy = false;
        Assert.Equal(5, await s.EmbedPendingAsync(default));
    }

    [Fact]
    public async Task With_pictures_off_only_names_are_embedded_and_turning_it_on_looks_again()
    {
        var (s, _, e) = Setup();
        s.SetOptions(s.Folders.Options with { ImagesByMeaning = false });
        await s.EmbedPendingAsync(default);
        Assert.DoesNotContain(e.Media, m => m.Image is not null);
        Assert.Equal(0, s.Index.PictureVectorCount(e.Model));
        s.SetOptions(s.Folders.Options with { ImagesByMeaning = true });
        Assert.Equal(4, s.Index.NeedingVectors(e.Model, 50, pictures: true).Count(w => w.Picture));
        await s.EmbedPendingAsync(default);
        Assert.Equal(4, s.Index.PictureVectorCount(e.Model));
    }

    [Fact]
    public async Task A_new_model_drops_the_old_vectors()
    {
        var (s, _, e) = Setup();
        await s.EmbedPendingAsync(default);
        e.Model = "embeddinggemma-2:270m";
        e.Images = false;
        await s.EmbedPendingAsync(default);
        Assert.Equal(0, s.Index.VectorCount("embeddinggemma-2:740m"));
        Assert.Equal(5, s.Index.VectorCount("embeddinggemma-2:270m"));
    }

    // ---- One model at a time ----------------------------------------------------------------------------------
    /// <summary>A fake Ollama that keeps track of what is in memory and fails the test if Gemma and EmbeddingGemma ever share it.</summary>
    private sealed class MemoryOllama(params string[] installed) : HttpMessageHandler
    {
        private readonly object _lock = new();
        public HashSet<string> Loaded { get; } = new();
        public bool BothLoaded { get; private set; }
        public List<JsonObject> Embeds { get; } = new();
        public List<string> Unloaded { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path == "/api/tags")
                return Json(new JsonObject { ["models"] = new JsonArray(installed.Select(m => (JsonNode)new JsonObject { ["name"] = m }).ToArray()) });
            if (path == "/api/ps")
                lock (_lock) return Json(new JsonObject { ["models"] = new JsonArray(Loaded.Select(m => (JsonNode)new JsonObject { ["name"] = m }).ToArray()) });
            var body = JsonNode.Parse(await request.Content!.ReadAsStringAsync(ct))!.AsObject();
            var model = body["model"]!.ToString();
            if (body["keep_alive"] is JsonValue k && k.ToString() == "0")
            {
                lock (_lock) { Loaded.Remove(model); Unloaded.Add(model); }
                return Json(new JsonObject { ["done_reason"] = "unload" });
            }
            lock (_lock)
            {
                Loaded.Add(model);
                if (Loaded.Count > 1) BothLoaded = true;
            }
            await Task.Delay(15, ct);
            if (path == "/api/chat") return Json(new JsonObject { ["message"] = new JsonObject { ["role"] = "assistant", ["content"] = "ok" } });
            lock (_lock) Embeds.Add(body);
            var n = (body["input"] as JsonArray)!.Count;
            return Json(new JsonObject { ["embeddings"] = new JsonArray(Enumerable.Range(0, n).Select(_ => (JsonNode)new JsonArray(0.6f, 0.8f)).ToArray()) });
        }

        private static HttpResponseMessage Json(JsonObject o) => new(HttpStatusCode.OK) { Content = new StringContent(o.ToJsonString(), Encoding.UTF8, "application/json") };
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 20, 10, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    [Fact]
    public async Task Gemma_and_EmbeddingGemma_are_never_in_memory_together()
    {
        var fake = new MemoryOllama("gemma3:4b", "embeddinggemma-2:740m");
        var ollama = new OllamaTextModel(() => new DocumentSettings(), fake) { UnloadPoll = TimeSpan.FromMilliseconds(1) };
        var embedder = new OllamaEmbedder(ollama, imagesWanted: () => true);
        Assert.True(await embedder.ReadyAsync(default));
        Assert.Equal("embeddinggemma-2:740m", embedder.Model);
        var work = new List<Task>();
        for (var i = 0; i < 6; i++)
        {
            work.Add(ollama.ChatAsync("sistema", "riassumi", json: false, default));
            work.Add(embedder.EmbedAsync(new[] { "foto del mare" }, query: true, default));
        }
        await Task.WhenAll(work);
        Assert.False(fake.BothLoaded);
        Assert.Contains("gemma3:4b", fake.Unloaded);
        Assert.Contains("embeddinggemma-2:740m", fake.Unloaded);
    }

    [Fact]
    public async Task Indexing_gives_way_to_documents_for_two_minutes()
    {
        var clock = new Clock();
        var fake = new MemoryOllama("gemma3:4b", "embeddinggemma-2:740m");
        var ollama = new OllamaTextModel(() => new DocumentSettings(), fake) { Time = clock, UnloadPoll = TimeSpan.FromMilliseconds(1) };
        var embedder = new OllamaEmbedder(ollama, clock, () => true);
        await embedder.ReadyAsync(default);
        await ollama.ChatAsync("sistema", "riassumi", json: false, default);
        Assert.True(embedder.Busy);
        await Assert.ThrowsAsync<ModelBusyException>(() => embedder.EmbedMediaAsync(new[] { new EmbedInput("x") }, default));
        Assert.Contains("gemma3:4b", fake.Loaded);                       // the document model was not pushed out
        // What the user asks is not held back (the documents model is unloaded first).
        await embedder.EmbedAsync(new[] { "mare" }, query: true, default);
        Assert.DoesNotContain("gemma3:4b", fake.Loaded);
        clock.Now += OllamaTextModel.KeepAliveSpan + TimeSpan.FromSeconds(1);
        Assert.False(embedder.Busy);
        await embedder.EmbedMediaAsync(new[] { new EmbedInput("x") }, default);
    }

    [Fact]
    public async Task Pictures_go_to_Ollama_next_to_their_words_and_only_with_the_multimodal_model()
    {
        var fake = new MemoryOllama("embeddinggemma-2:270m", "embeddinggemma-2:740m");
        var ollama = new OllamaTextModel(() => new DocumentSettings(), fake) { UnloadPoll = TimeSpan.FromMilliseconds(1) };
        var wanted = false;
        var embedder = new OllamaEmbedder(ollama, imagesWanted: () => wanted);
        await embedder.ReadyAsync(default);
        var jpeg = new byte[] { 0xFF, 0xD8, 0xFF, 0xD9 };
        await embedder.EmbedMediaAsync(new[] { new EmbedInput("title: IMG_1 | text: Immagini", jpeg) }, default);
        Assert.Equal("embeddinggemma-2:270m", fake.Embeds[^1]["model"]!.ToString());
        Assert.IsAssignableFrom<JsonValue>(fake.Embeds[^1]["input"]![0]);   // text-only model: words only

        wanted = true;
        Assert.Equal("embeddinggemma-2:740m", embedder.Model);
        await embedder.EmbedMediaAsync(new[] { new EmbedInput("title: IMG_1 | text: Immagini", jpeg) }, default);
        var item = fake.Embeds[^1]["input"]![0]!.AsObject();
        Assert.Equal("embeddinggemma-2:740m", fake.Embeds[^1]["model"]!.ToString());
        Assert.Equal("title: IMG_1 | text: Immagini", item["text"]!.ToString());
        Assert.Equal(Convert.ToBase64String(jpeg), item["image"]!.ToString());
        Assert.Equal("2m", fake.Embeds[^1]["keep_alive"]!.ToString());
    }

    [Fact]
    public async Task Without_the_740M_installed_the_text_model_keeps_working()
    {
        var fake = new MemoryOllama("embeddinggemma-2:270m");
        var ollama = new OllamaTextModel(() => new DocumentSettings(), fake);
        var embedder = new OllamaEmbedder(ollama, imagesWanted: () => true);
        Assert.True(await embedder.ReadyAsync(default));
        Assert.False(embedder.Images);
        Assert.Equal("embeddinggemma-2:270m", embedder.Model);
    }

    [Theory]
    [InlineData("Aurora, trovami le foto del mare", "search_files")]
    [InlineData("cercami lo screenshot con l'errore rosso", "search_files")]
    [InlineData("trovami altre foto simili a questa", "find_similar_files")]
    public void Aurora_is_offered_the_picture_tools_from_plain_words(string request, string tool)
    {
        var host = new TestHost();
        var all = PcControlCenter.Core.Ai.ToolCatalog.Build(host.Engine.GetDescriptors());
        Assert.Contains(PcControlCenter.Core.Jarvis.ToolSelector.Select(all, request, Array.Empty<string>()), t => t.Name == tool);
    }
}
