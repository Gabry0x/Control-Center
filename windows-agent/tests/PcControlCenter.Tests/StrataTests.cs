using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using PcControlCenter.Core.Actions;
using PcControlCenter.Core.Documents;
using PcControlCenter.Core.FileSearch;
using Xunit;

namespace PcControlCenter.Tests;

/// <summary>Documents with Qwen4 35B Compact in Strata: started on demand, freed after use, never next to EmbeddingGemma.</summary>
public class StrataTests
{
    private const string Embedding = "embeddinggemma-2:270m";

    /// <summary>One graphics card shared by a fake Strata and a fake Ollama; notices when two models are in it at once.</summary>
    private sealed class Card
    {
        private readonly object _lock = new();
        private readonly HashSet<string> _loaded = new();
        public bool Shared { get; private set; }
        public void Load(string m) { lock (_lock) { _loaded.Add(m); Shared |= _loaded.Count > 1; } }
        public void Unload(string m) { lock (_lock) _loaded.Remove(m); }
        public bool Has(string m) { lock (_lock) return _loaded.Contains(m); }
        public string[] All { get { lock (_lock) return _loaded.ToArray(); } }
    }

    private static HttpResponseMessage Json(JsonNode o, HttpStatusCode code = HttpStatusCode.OK) =>
        new(code) { Content = new StringContent(o.ToJsonString(), Encoding.UTF8, "application/json") };

    private sealed class FakeStrata(Card card) : HttpMessageHandler, IStrataTerminal
    {
        public bool Installed { get; set; } = true;
        public double DownloadGb { get; set; }
        public string? LaunchError { get; set; }
        public bool Up { get; set; }
        public bool Busy { get; set; }
        public string Service { get; set; } = "strata";
        public int StartingReplies { get; set; }
        public TaskCompletionSource? HoldLaunch { get; set; }
        public TaskCompletionSource? HoldPlan { get; set; }
        public List<IReadOnlyList<string>> Commands { get; } = new();
        public List<JsonObject> Chats { get; } = new();
        public List<string> Hosts { get; } = new();
        public int Unloads { get; private set; }
        public IEnumerable<IReadOnlyList<string>> Launches => Commands.Where(c => !c.Contains("--plan"));

        public async Task<(int ExitCode, string Output)> RunAsync(IReadOnlyList<string> args, CancellationToken ct)
        {
            lock (Commands) Commands.Add(args);
            if (args.Contains("--plan"))
            {
                if (HoldPlan is { } p) await p.Task;
                return (0, new JsonObject { ["ok"] = true, ["plan"] = new JsonObject { ["download"] = new JsonObject { ["gb"] = DownloadGb } } }.ToJsonString() + "\n");
            }
            if (LaunchError is { } e) return (5, new JsonObject { ["ok"] = false, ["error"] = new JsonObject { ["code"] = 5, ["message"] = e } }.ToJsonString());
            if (HoldLaunch is { } h) await h.Task;
            Up = true;
            card.Load("qwen");
            return (0, "{\"ok\": true}");
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            lock (Hosts) Hosts.Add(request.RequestUri!.Authority);
            if (!Up) throw new HttpRequestException("refused");
            switch (request.RequestUri!.AbsolutePath)
            {
                case "/health":
                    return Json(new JsonObject { ["status"] = "ok", ["service"] = Service, ["family"] = "qwen4-35b-a3b", ["loaded"] = card.Has("qwen") });
                case "/unload":
                    Assert.Equal("application/json", request.Content!.Headers.ContentType!.MediaType);
                    if (Busy) return Json(new JsonObject { ["status"] = "busy" }, HttpStatusCode.Conflict);
                    card.Unload("qwen");
                    Unloads++;
                    return Json(new JsonObject { ["status"] = "unloaded" });
                case "/v1/chat/completions":
                    var body = JsonNode.Parse(await request.Content!.ReadAsStringAsync(ct))!.AsObject();
                    if (StartingReplies-- > 0) return Json(new JsonObject { ["error"] = new JsonObject { ["message"] = "starting" } }, HttpStatusCode.ServiceUnavailable);
                    card.Load("qwen");
                    lock (Chats) Chats.Add(body);
                    await Task.Delay(10, ct);
                    return Json(new JsonObject { ["choices"] = new JsonArray(new JsonObject { ["message"] = new JsonObject { ["content"] = "• Canone di 650 €" } }) });
                default: return new HttpResponseMessage(HttpStatusCode.NotFound);
            }
        }
    }

    private sealed class CardOllama(Card card) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.AbsolutePath;
            JsonArray Names(IEnumerable<string> n) => new(n.Select(m => (JsonNode)new JsonObject { ["name"] = m }).ToArray());
            if (path == "/api/tags") return Json(new JsonObject { ["models"] = Names(new[] { Embedding, "gemma3:4b" }) });
            if (path == "/api/ps") return Json(new JsonObject { ["models"] = Names(card.All.Where(m => m != "qwen")) });
            var body = JsonNode.Parse(await request.Content!.ReadAsStringAsync(ct))!.AsObject();
            var model = body["model"]!.ToString();
            Assert.False(StrataEngine.Is(model), "Strata's model must never be asked to Ollama");
            if (body["keep_alive"]?.ToString() == "0") { card.Unload(model); return Json(new JsonObject()); }
            card.Load(model);
            await Task.Delay(10, ct);
            if (path == "/api/chat") return Json(new JsonObject { ["message"] = new JsonObject { ["content"] = "ok" } });
            return Json(new JsonObject { ["embeddings"] = new JsonArray(new JsonArray(0.6f, 0.8f)) });
        }
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 21, 23, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static (OllamaTextModel Model, FakeStrata Strata, Card Card, Clock Clock) Setup(Func<DocumentSettings>? settings = null)
    {
        var card = new Card();
        var strata = new FakeStrata(card);
        var clock = new Clock();
        settings ??= () => new DocumentSettings { LocalModel = StrataEngine.Model };
        var model = new OllamaTextModel(settings, new CardOllama(card))
        {
            Time = clock, UnloadPoll = TimeSpan.FromMilliseconds(1), UnloadWait = TimeSpan.FromSeconds(2),
            Strata = new StrataEngine(settings, strata, strata) { Time = clock, Poll = TimeSpan.FromMilliseconds(1) },
        };
        return (model, strata, card, clock);
    }

    [Fact]
    public async Task The_first_question_starts_Strata_and_the_next_ones_find_it()
    {
        var (model, strata, _, _) = Setup();
        Assert.True(await model.IsReadyAsync(default));
        Assert.Empty(strata.Launches);                                   // asking whether it is there loads nothing
        Assert.Equal("Qwen4 35B Compact sul PC", model.Name);
        Assert.Equal("• Canone di 650 €", await model.ChatAsync("sistema", "riassumi", json: false, default));
        await model.ChatAsync("sistema", "dati", json: true, default);
        var args = string.Join(' ', Assert.Single(strata.Launches));
        Assert.Contains("--family qwen4-35b-a3b --model Compact --context 32k --kv int8 --vision off --access local --port 18433", args);
        Assert.Contains("--set idle-unload=120", args);                  // Strata frees the memory by itself
        Assert.Contains("--yes", args);
        Assert.All(strata.Hosts, h => Assert.Equal("127.0.0.1:18433", h));
        Assert.Equal("off", strata.Chats[0]["reasoning_effort"]!.ToString());
        Assert.Contains("JSON", strata.Chats[1]["messages"]![0]!["content"]!.ToString());
    }

    [Fact]
    public async Task Qwen_and_EmbeddingGemma_are_never_in_memory_together()
    {
        var (model, strata, card, clock) = Setup();
        var embedder = new OllamaEmbedder(model, clock);
        Assert.True(await embedder.ReadyAsync(default));                 // search by meaning stays with Ollama
        var work = new List<Task>();
        for (var i = 0; i < 6; i++)
        {
            work.Add(model.ChatAsync("sistema", "riassumi", json: false, default));
            work.Add(embedder.EmbedAsync(new[] { "bolletta" }, query: true, default));
        }
        await Task.WhenAll(work);
        Assert.False(card.Shared);
        Assert.True(strata.Unloads > 0);

        await model.ChatAsync("sistema", "riassumi", json: false, default);
        await Assert.ThrowsAsync<ModelBusyException>(() => embedder.EmbedAsync(new[] { "x" }, query: false, default)); // indexing waits 2 minutes
        clock.Now += OllamaTextModel.KeepAliveSpan + TimeSpan.FromSeconds(1);
        await embedder.EmbedAsync(new[] { "x" }, query: false, default);
        Assert.False(card.Shared);
    }

    [Fact]
    public async Task When_Strata_cannot_free_the_memory_the_other_model_is_not_loaded()
    {
        var (model, strata, card, clock) = Setup();
        await model.ChatAsync("sistema", "riassumi", json: false, default);
        strata.Busy = true;
        var embedder = new OllamaEmbedder(model, clock);
        await Assert.ThrowsAsync<ModelBusyException>(() => embedder.EmbedAsync(new[] { "bolletta" }, query: true, default));
        Assert.False(card.Has(Embedding));
    }

    [Fact]
    public async Task A_question_given_up_while_Strata_starts_does_not_let_another_model_in()
    {
        var (model, strata, card, clock) = Setup();
        strata.HoldLaunch = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => model.ChatAsync("sistema", "riassumi", json: false, cts.Token));
        var embedder = new OllamaEmbedder(model, clock);
        await Assert.ThrowsAsync<ModelBusyException>(() => embedder.EmbedAsync(new[] { "bolletta" }, query: true, default));
        strata.HoldLaunch.SetResult();
        Assert.Equal("• Canone di 650 €", await model.ChatAsync("sistema", "riassumi", json: false, default));
        Assert.Single(strata.Launches);                                  // the start already going was used
        await embedder.EmbedAsync(new[] { "bolletta" }, query: true, default);
        Assert.False(card.Shared);
    }

    [Fact]
    public async Task Changing_model_frees_the_one_used_before()
    {
        var current = new DocumentSettings { LocalModel = StrataEngine.Model };
        var (model, _, card, _) = Setup(() => current);
        await model.ChatAsync("sistema", "riassumi", json: false, default);
        current = current with { LocalModel = "gemma3:4b" };
        await model.ChatAsync("sistema", "riassumi", json: false, default);
        Assert.Equal(new[] { "gemma3:4b" }, card.All);
        current = current with { LocalModel = StrataEngine.Model };
        await model.ChatAsync("sistema", "riassumi", json: false, default);
        Assert.Equal(new[] { "qwen" }, card.All);
        Assert.False(card.Shared);
    }

    [Fact]
    public async Task Aurora_never_starts_a_big_download()
    {
        var (model, strata, _, clock) = Setup();
        strata.DownloadGb = 24.5;
        var s = await model.DocumentsStatusAsync(TimeSpan.FromSeconds(5), default);
        Assert.Equal(LocalModelState.ModelMissing, s.State);
        Assert.Contains("app di Strata", s.Detail);
        await Assert.ThrowsAsync<InvalidOperationException>(() => model.ChatAsync("sistema", "riassumi", json: false, default));
        Assert.Empty(strata.Launches);
        Assert.False(model.StartPull());

        strata.DownloadGb = 0;                                           // downloaded in the meantime: noticed soon
        clock.Now += TimeSpan.FromSeconds(30);
        Assert.True(await model.IsReadyAsync(default));
        strata.Installed = false;
        Assert.Equal(LocalModelState.NotInstalled, (await model.DocumentsStatusAsync(TimeSpan.Zero, default)).State);
    }

    [Fact]
    public async Task A_slow_check_does_not_hold_the_page()
    {
        var (model, strata, _, _) = Setup();
        strata.HoldPlan = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Assert.Equal(LocalModelState.Checking, (await model.DocumentsStatusAsync(TimeSpan.FromMilliseconds(20), default)).State);
        strata.HoldPlan.SetResult();
        Assert.Equal(LocalModelState.Ready, (await model.DocumentsStatusAsync(TimeSpan.FromSeconds(5), default)).State);
        Assert.Single(strata.Commands);
    }

    [Fact]
    public async Task Another_program_on_the_port_never_receives_the_document()
    {
        var (model, strata, _, _) = Setup();
        strata.Up = true;
        strata.Service = "other";
        var e = await Assert.ThrowsAsync<InvalidOperationException>(() => model.ChatAsync("sistema", "segreto", json: false, default));
        Assert.Contains("18433", e.Message);
        Assert.Empty(strata.Chats);
    }

    [Fact]
    public async Task Problems_are_told_in_Stratas_words_without_folder_names()
    {
        var (model, strata, _, _) = Setup();
        strata.LaunchError = @"Not enough memory, see C:\Users\prova\AppData\strata.log for more.";
        var e = await Assert.ThrowsAsync<InvalidOperationException>(() => model.ChatAsync("sistema", "riassumi", json: false, default));
        Assert.Contains("Not enough memory", e.Message);
        Assert.DoesNotContain("prova", e.Message);
        strata.LaunchError = null;                                       // and the next question tries again
        strata.StartingReplies = 2;
        Assert.Equal("• Canone di 650 €", await model.ChatAsync("sistema", "riassumi", json: false, default));
    }

    [Fact]
    public async Task A_document_is_summarised_by_Qwen_and_may_take_minutes()
    {
        var card = new Card();
        var strata = new FakeStrata(card);
        var host = new TestHost(ollama: new CardOllama(card), strata: strata, strataHttp: strata);
        host.Documents!.Settings!.Save(new DocumentSettings { LocalModel = StrataEngine.Model });
        var docs = Directory.CreateDirectory(Path.Combine(Directory.CreateTempSubdirectory("pcc-strata-").FullName, "Documenti")).FullName;
        File.WriteAllText(Path.Combine(docs, "Contratto affitto.txt"), "Contratto di locazione. Canone 650 euro al mese.");
        host.FileSearch!.Scan(host.FileSearch.Folders.Add(docs));
        var id = host.FileSearch.Index.Search("contratto affitto")[0].File.Id;
        host.Engine.DefaultTimeout = TimeSpan.Zero;                      // documents have their own, longer limit
        var r = await host.Run("documents.summarize", new JsonObject { ["id"] = id });
        Assert.True(r.IsSuccess, r.Message);
        Assert.Equal("Qwen4 35B Compact sul PC", r.Data!["model"]!.ToString());
        Assert.True((bool)r.Data["local"]!);
        Assert.Contains("650", r.Data["userOnly"]!.ToString());
        Assert.True(host.Engine.FindDescriptor("documents.summarize")!.Timeout > TimeSpan.FromMinutes(5));
    }

    [Fact]
    public void Only_the_known_Strata_model_and_a_sane_port_are_saved()
    {
        var store = new DocumentSettingsStore(Path.Combine(Directory.CreateTempSubdirectory("pcc-set-").FullName, "settings.json"));
        Assert.Equal(StrataEngine.Model, store.Save(new DocumentSettings { LocalModel = StrataEngine.Model }).LocalModel);
        Assert.Throws<ArgumentException>(() => store.Save(new DocumentSettings { LocalModel = "strata:altro" }));
        Assert.Throws<ArgumentException>(() => store.Save(new DocumentSettings { StrataPort = 80 }));
    }
}
