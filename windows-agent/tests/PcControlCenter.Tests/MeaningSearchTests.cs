using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using PcControlCenter.Core.Documents;
using PcControlCenter.Core.FileSearch;
using PcControlCenter.Core.Jarvis;

namespace PcControlCenter.Tests;

/// <summary>
/// An embedder for tests: each dimension is a "concept" (energy, house, workshop, car insurance) and a text points
/// towards the concepts of its words, so different words with the same meaning end up close. No model, no network.
/// </summary>
public sealed class ConceptEmbedder : ITextEmbedder
{
    private static readonly string[][] Concepts =
    {
        new[] { "luce", "energia", "elettrica", "corrente", "bolletta", "kwh" },
        new[] { "affitto", "canone", "conduttore", "locazione", "inquilino" },
        new[] { "saldatore", "laboratorio", "attrezzi", "stagno" },
        new[] { "assicurazione", "polizza", "rca", "scadenza", "scade" },
    };

    public string Model { get; set; } = "concepts";
    public bool Ready { get; set; } = true;
    public bool Fail { get; set; }
    public int Calls { get; private set; }
    public List<string> Seen { get; } = new();

    public Task<bool> ReadyAsync(CancellationToken ct) => Task.FromResult(Ready);

    public Task<float[][]> EmbedAsync(IReadOnlyList<string> texts, bool query, CancellationToken ct)
    {
        if (Fail) throw new HttpRequestException("test: model down");
        Calls++;
        Seen.AddRange(texts);
        return Task.FromResult(texts.Select(Vector).ToArray());
    }

    private static float[] Vector(string text)
    {
        var words = PcControlCenter.Core.Text.TextMatch.Norm(text).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var v = new float[Concepts.Length + 1];
        foreach (var w in words)
        {
            var hit = false;
            for (var i = 0; i < Concepts.Length; i++)
                if (Concepts[i].Any(c => w.StartsWith(c, StringComparison.Ordinal))) { v[i] += 1; hit = true; }
            if (!hit) v[^1] += 0.05f;
        }
        return OllamaTextModel.Normalize(v);
    }
}

/// <summary>Phase 9: search by meaning (EmbeddingGemma on the PC) in file search and Memoria. Only invented files and notes.</summary>
public class MeaningSearchTests
{
    private static (TestHost Host, FileSearchService S, SearchFolder Docs, ConceptEmbedder E) Setup()
    {
        var host = new TestHost();
        var s = host.FileSearch!;
        var root = Directory.CreateTempSubdirectory("pcc-meaning-").FullName;
        var docs = Directory.CreateDirectory(Path.Combine(root, "Documenti")).FullName;
        File.WriteAllText(Path.Combine(docs, "Enel_dicembre.txt"), "Fornitura energia elettrica, 210 kWh, totale 64,20 euro.");
        File.WriteAllText(Path.Combine(docs, "Contratto.txt"), "Il conduttore paga il canone mensile entro il giorno cinque.");
        File.WriteAllText(Path.Combine(docs, "lista.txt"), "Comprare stagno per il saldatore del laboratorio.");
        var folder = s.Folders.Add(docs);
        s.Scan(folder);
        var e = new ConceptEmbedder();
        s.Embedder = e;
        s.EmbedPause = TimeSpan.Zero;
        return (host, s, folder, e);
    }

    [Fact]
    public async Task Files_are_found_by_meaning_when_the_words_differ()
    {
        var (_, s, _, e) = Setup();
        Assert.Empty(s.Index.Search("corrente"));               // no file has the word
        Assert.Equal(3, await s.EmbedPendingAsync(default));
        var hits = await s.SearchAsync("quanto ho speso di corrente", null, null, 5, default);
        Assert.Equal("Enel_dicembre.txt", hits[0].File.Name);
        Assert.True(hits[0].BySense);
        Assert.DoesNotContain(hits, h => h.File.Name == "lista.txt"); // unrelated files stay out (similarity threshold)
        // The model reads the file as EmbeddingGemma expects it, and the query with its search prompt is only sent by Ollama.
        Assert.All(e.Seen.Where(t => t.StartsWith("title:")), t => Assert.Contains(" | text: ", t));
    }

    [Fact]
    public async Task Words_and_meaning_are_merged_and_a_file_in_both_keeps_its_snippet()
    {
        var (_, s, _, _) = Setup();
        await s.EmbedPendingAsync(default);
        var hits = await s.SearchAsync("canone affitto", null, null, 5, default);
        var top = hits[0];
        Assert.Equal("Contratto.txt", top.File.Name);
        Assert.False(top.BySense);
        Assert.NotNull(top.Snippet);
    }

    [Fact]
    public async Task Without_the_model_or_with_the_option_off_it_is_search_by_words()
    {
        var (_, s, _, e) = Setup();
        e.Ready = false;
        Assert.Equal(0, await s.EmbedPendingAsync(default));
        Assert.Empty(await s.SearchAsync("corrente", null, null, 5, default));

        e.Ready = true;
        await s.EmbedPendingAsync(default);
        Assert.Equal(3, s.Index.VectorCount(e.Model));
        s.SetOptions(s.Folders.Options with { SearchByMeaning = false });
        Assert.Equal(0, s.Index.VectorCount(e.Model));          // turning it off deletes the vectors
        Assert.Equal(0, await s.EmbedPendingAsync(default));
        Assert.Empty(await s.SearchAsync("corrente", null, null, 5, default));
    }

    [Fact]
    public async Task A_model_that_fails_leaves_the_search_by_words_working()
    {
        var (_, s, _, e) = Setup();
        await s.EmbedPendingAsync(default);
        e.Fail = true;
        var hits = await s.SearchAsync("saldatore", null, null, 5, default);
        Assert.Equal("lista.txt", Assert.Single(hits).File.Name);
    }

    [Fact]
    public async Task Changed_files_get_a_new_vector_and_removed_ones_lose_it()
    {
        var (_, s, folder, e) = Setup();
        await s.EmbedPendingAsync(default);
        Assert.Empty(s.Index.NeedingVectors(e.Model, 10));
        var path = Path.Combine(folder.Path, "lista.txt");
        File.WriteAllText(path, "Rinnovare la polizza RCA della macchina.");
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(5));
        s.Scan(folder);
        Assert.Single(s.Index.NeedingVectors(e.Model, 10));
        await s.EmbedPendingAsync(default);
        var hits = await s.SearchAsync("assicurazione auto", null, null, 5, default);
        Assert.Equal("lista.txt", hits[0].File.Name);

        // Another model: every vector is made again (vectors of different models cannot be compared).
        e.Model = "other";
        Assert.Equal(3, s.Index.NeedingVectors(e.Model, 10).Count);

        s.Folders.Remove(folder.Id);
        s.Index.RemoveFolder(folder.Id);
        Assert.Equal(0, s.Index.VectorCount("concepts"));
    }

    [Fact]
    public async Task Status_says_how_many_files_can_be_found_by_meaning()
    {
        var (_, s, _, e) = Setup();
        var before = await s.MeaningStatusAsync(default);
        Assert.True(before.Enabled && before.ModelReady);
        Assert.Equal((0, 3), (before.WithVector, before.Files));
        await s.EmbedPendingAsync(default);
        Assert.Equal(3, (await s.MeaningStatusAsync(default)).WithVector);
    }

    // ---- Memoria -------------------------------------------------------------------------------------------

    private static (AuroraNotes Notes, NoteMeaning Meaning, ConceptEmbedder E) Notes()
    {
        var dir = Directory.CreateTempSubdirectory("pcc-notes-").FullName;
        var notes = new AuroraNotes(() => dir);
        notes.Save("Polizza auto", "La RCA della Panda si rinnova a marzo, compagnia inventata Test Spa.", "personale");
        notes.Save("Laboratorio", "Serve stagno nuovo per il saldatore.", "progetti");
        notes.Save("Colazione", "Mi piace il cappuccino senza zucchero.", "preferenze");
        var e = new ConceptEmbedder();
        var meaning = new NoteMeaning(notes, e, Path.Combine(Directory.CreateTempSubdirectory("pcc-vec-").FullName, "vectors.db"));
        return (notes, meaning, e);
    }

    [Fact]
    public async Task Notes_are_found_by_meaning_and_vectors_stay_out_of_the_memory_folder()
    {
        var (notes, meaning, _) = Notes();
        Assert.Empty(notes.Search("quando scade l'assicurazione"));
        var hits = await meaning.SearchAsync("quando scade l'assicurazione");
        Assert.Equal("Polizza auto", hits[0].Note.Title);
        Assert.Equal(3, meaning.VectorCount());
        Assert.DoesNotContain(Directory.EnumerateFiles(notes.Folder, "*", SearchOption.AllDirectories), f => f.EndsWith(".db"));
    }

    [Fact]
    public async Task Edited_and_deleted_notes_update_their_vectors_and_clearing_rebuilds_them()
    {
        var (notes, meaning, e) = Notes();
        await meaning.EmbedPendingAsync(int.MaxValue, default);
        var calls = e.Calls;
        await meaning.EmbedPendingAsync(int.MaxValue, default);
        Assert.Equal(calls, e.Calls);                            // nothing changed: no work for the model

        notes.Save("Colazione", "Bolletta della luce da pagare.", "preferenze");
        Assert.Equal(0, await meaning.EmbedPendingAsync(int.MaxValue, default));
        Assert.Equal(calls + 1, e.Calls);
        Assert.Equal("Colazione", (await meaning.SearchAsync("corrente elettrica"))[0].Note.Title);

        notes.Delete("Laboratorio");
        await meaning.EmbedPendingAsync(int.MaxValue, default);
        Assert.Equal(2, meaning.VectorCount());

        meaning.Clear();
        Assert.Equal(0, meaning.VectorCount());
        Assert.Equal("Polizza auto", (await meaning.SearchAsync("rinnovo assicurazione"))[0].Note.Title);
    }

    [Fact]
    public async Task Notes_search_falls_back_to_words_without_the_model()
    {
        var (_, meaning, e) = Notes();
        e.Ready = false;
        Assert.Empty(await meaning.SearchAsync("quando scade l'assicurazione"));
        Assert.Equal("Laboratorio", (await meaning.SearchAsync("saldatore"))[0].Note.Title);
        Assert.Equal(0, meaning.VectorCount());
    }

    [Fact]
    public async Task Turning_meaning_off_deletes_the_note_vectors()
    {
        var (notes, _, e) = Notes();
        var on = true;
        var meaning = new NoteMeaning(notes, e, Path.Combine(Directory.CreateTempSubdirectory("pcc-vec-").FullName, "vectors.db")) { Enabled = () => on };
        await meaning.SearchAsync("assicurazione");
        Assert.Equal(3, meaning.VectorCount());
        on = false;
        Assert.Empty(await meaning.SearchAsync("quando scade l'assicurazione"));
        Assert.Equal(0, meaning.VectorCount());
    }

    // ---- Ollama ----------------------------------------------------------------------------------------------

    private sealed class EmbedOllama(string[] models) : HttpMessageHandler
    {
        public JsonObject? LastEmbed { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            string json;
            if (request.RequestUri!.AbsolutePath == "/api/tags")
                json = new JsonObject { ["models"] = new JsonArray(models.Select(m => (JsonNode)new JsonObject { ["name"] = m }).ToArray()) }.ToJsonString();
            else if (request.RequestUri.AbsolutePath == "/api/ps")
                json = """{"models":[]}""";
            else
            {
                LastEmbed = JsonNode.Parse(await request.Content!.ReadAsStringAsync(ct))!.AsObject();
                var n = LastEmbed["input"]!.AsArray().Count;
                json = new JsonObject { ["embeddings"] = new JsonArray(Enumerable.Range(0, n).Select(_ => (JsonNode)new JsonArray(3, 4)).ToArray()) }.ToJsonString();
            }
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        }
    }

    [Fact]
    public async Task EmbeddingGemma_runs_in_the_local_Ollama_with_its_prompts_and_unloads_soon()
    {
        var http = new EmbedOllama(new[] { "gemma3:4b", "embeddinggemma-2:270m" });
        var ollama = new OllamaTextModel(() => new DocumentSettings(), http);
        var embedder = new OllamaEmbedder(ollama);
        Assert.True(await embedder.ReadyAsync(default));
        Assert.Equal("embeddinggemma-2:270m", embedder.Model);

        var v = await embedder.EmbedAsync(new[] { "bolletta luce" }, query: true, default);
        Assert.Equal(new[] { 0.6f, 0.8f }, v[0].Take(2).Select(x => MathF.Round(x, 3)));
        Assert.Equal("embeddinggemma-2:270m", http.LastEmbed!["model"]!.ToString());
        Assert.Equal(OllamaTextModel.KeepAlive, http.LastEmbed["keep_alive"]!.ToString());
        Assert.Equal("task: search result | query: bolletta luce", http.LastEmbed["input"]![0]!.ToString());

        var missing = new OllamaEmbedder(new OllamaTextModel(() => new DocumentSettings(), new EmbedOllama(new[] { "gemma3:4b" })));
        Assert.False(await missing.ReadyAsync(default));
        var off = new OllamaEmbedder(new OllamaTextModel(() => new DocumentSettings(), new NoOllama()));
        Assert.False(await off.ReadyAsync(default));
    }
}
