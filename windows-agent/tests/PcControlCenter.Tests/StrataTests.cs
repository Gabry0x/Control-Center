using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using PcControlCenter.Core.Actions;
using PcControlCenter.Core.Documents;
using PcControlCenter.Core.FileSearch;
using PcControlCenter.Core.Jarvis;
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
        public bool Sees { get; set; } = true;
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
                    return Json(new JsonObject { ["status"] = "ok", ["service"] = Service, ["family"] = "qwen4-35b-a3b", ["images"] = Sees, ["loaded"] = card.Has("qwen") });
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
        Assert.Contains("--family qwen4-35b-a3b --model Compact --context 32k --kv int8 --vision cpu --access local --port 18433", args);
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

    // ---- Emails, notes and pictures, on the PC only ----

    private static string Everything(ScriptedLlm llm) => string.Join("\n", llm.Calls.SelectMany(c => c).Select(m => System.Text.RegularExpressions.Regex.Unescape(m.ToJsonString().Replace("\\\"", "'"))));
    private static List<string> Offered(JsonArray? tools) => tools!.Select(t => t!["function"]!["name"]!.ToString()).ToList();

    private static (JarvisAssistant Jarvis, ScriptedLlm Llm, FakeStrata Strata, TestHost Host) Aurora()
    {
        PcControlCenter.Plugins.Google.GoogleApi.Backoff = _ => TimeSpan.Zero;
        var google = new FakeGoogle();
        var at = new DateTimeOffset(2026, 12, 15, 8, 30, 0, TimeSpan.FromHours(1));
        google.AddMessage("m1", "t1", "Clinica Prova <info@clinica.example>", "Referto riservato", "Il referto e pronto da ritirare.", at)
              .AddMessage("m2", "t2", "Banca Prova <info@banca.example>", "Estratto conto", "Il saldo segreto ammonta a zero.", at.AddHours(-1));
        var time = FakeGoogle.Clock();
        var folder = Directory.CreateTempSubdirectory("pcc-notes-").FullName;
        var notes = new AuroraNotes(() => folder);
        notes.Save("Diario segreto", "Note del diario: la password del gioco e pippo.");
        var strata = new FakeStrata(new Card());
        var host = new TestHost(google: shell => FakeGoogle.Account(google, shell), time: time, strata: strata, strataHttp: strata, memory: notes);
        host.Documents!.Settings!.Save(new DocumentSettings { LocalModel = StrataEngine.Model });
        var llm = new ScriptedLlm();
        var jarvis = new JarvisAssistant(host.Engine, llm, new JarvisMemory(), new AutoConfirm(true), () => "PC", time)
        {
            Contexts = new IAssistantContext[] { host.GoogleContext! }, Notes = notes,
        };
        return (jarvis, llm, strata, host);
    }

    [Fact]
    public async Task Private_emails_are_read_by_Qwen_and_never_reach_the_online_model()
    {
        var (jarvis, llm, strata, _) = Aurora();
        // The online model even tries the usual tools: they are not there.
        llm.Call(("gmail_search_emails", """{"query":"is:unread"}""")).Call(("summarize_emails_privately", """{"query":"is:unread"}""")).Say("Vuoi altro?");
        var answer = await jarvis.AskAsync("riassumimi le email non lette senza mandarle online");
        Assert.Contains("Canone di 650", answer);                                 // Qwen's answer, shown to the user
        var asked = strata.Chats.Single()["messages"]![1]!["content"]!.ToString();
        Assert.Contains("referto e pronto", asked);
        Assert.Contains("Banca Prova", asked);
        var online = Everything(llm);
        foreach (var secret in new[] { "Referto", "referto", "Clinica", "Banca Prova", "saldo", "Canone di 650", "pippo" }) Assert.DoesNotContain(secret, online);
        Assert.DoesNotContain(Offered(llm.LastTools), t => t.StartsWith("gmail_", StringComparison.Ordinal) || t is "search_notes" or "list_notes");

        // Nor afterwards, through the context of recent emails.
        llm.Say("Ciao!");
        await jarvis.AskAsync("che tempo fa sulla luna");
        Assert.DoesNotContain("Clinica", Everything(llm));
    }

    [Fact]
    public async Task Private_notes_are_read_by_Qwen_and_never_reach_the_online_model()
    {
        var (jarvis, llm, strata, _) = Aurora();
        llm.Call(("summarize_notes_privately", """{"query":"diario"}""")).Say("Fatto.");
        var answer = await jarvis.AskAsync("riassumi in privato la nota del diario");
        Assert.Contains("Canone di 650", answer);
        Assert.Contains("pippo", strata.Chats.Single()["messages"]![1]!["content"]!.ToString());
        Assert.DoesNotContain("pippo", Everything(llm));
    }

    [Fact]
    public async Task One_email_or_a_question_works_too_and_a_missing_model_reads_nothing()
    {
        var (_, _, strata, host) = Aurora();
        var r = await host.Run("gmail.summarize_private", new JsonObject { ["id"] = "m2", ["question"] = "Quanto ammonta il saldo?" }, ActionSource.Ai);
        Assert.True(r.IsSuccess, r.Message);
        Assert.Equal(1, (int)r.Data!["emails"]!);
        Assert.Contains("Quanto ammonta il saldo?", strata.Chats.Single()["messages"]![1]!["content"]!.ToString());
        strata.Installed = false;
        r = await host.Run("gmail.summarize_private", new JsonObject(), ActionSource.Ai);
        Assert.False(r.IsSuccess);
        Assert.Contains("Nessuna email", r.Message);
    }

    [Theory]
    [InlineData("riassumimi le email senza mandarle online", true)]
    [InlineData("riassumi in privato i miei appunti sulla tesi", true)]
    [InlineData("con Qwen, cosa dicono le mail di oggi", true)]
    [InlineData("riassumi la nota del diario, resti sul pc", true)]
    [InlineData("riassumimi le email di oggi", false)]
    [InlineData("ho un appuntamento privato domani", false)]
    [InlineData("cerca online un regalo", false)]
    public void Private_requests_are_recognised(string text, bool expected) => Assert.Equal(expected, ToolSelector.IsPrivateRequest(text));

    [Fact]
    public async Task A_picture_is_described_on_the_PC_and_never_online()
    {
        var card = new Card();
        var strata = new FakeStrata(card);
        var host = new TestHost(ollama: new CardOllama(card), strata: strata, strataHttp: strata, cloud: () => (new ScriptedLlm(), "Gemini"));
        host.Documents!.Settings!.Save(new DocumentSettings { LocalModel = StrataEngine.Model });
        var dir = Directory.CreateDirectory(Path.Combine(Directory.CreateTempSubdirectory("pcc-foto-").FullName, "Immagini")).FullName;
        ImageSearchTests.Picture(Path.Combine(dir, "Screenshot.png"), SkiaSharp.SKColors.SkyBlue, 1920, 1080);
        host.FileSearch!.Scan(host.FileSearch.Folders.Add(dir));
        var id = host.FileSearch.Index.Search("screenshot")[0].File.Id;

        var r = await host.Run("documents.summarize", new JsonObject { ["id"] = id });
        Assert.True(r.IsSuccess, r.Message);
        var part = strata.Chats[0]["messages"]![1]!["content"]![0]!;
        var url = part["image_url"]!["url"]!.ToString();
        Assert.StartsWith("data:image/jpeg;base64,", url);
        using (var seen = SkiaSharp.SKBitmap.Decode(Convert.FromBase64String(url[(url.IndexOf(',') + 1)..]))) Assert.Equal(DocumentService.PictureSide, seen.Width);
        r = await host.Run("documents.ask", new JsonObject { ["id"] = id, ["question"] = "Che colore è?" });
        Assert.Contains("Che colore è?", strata.Chats[1]["messages"]![1]!["content"]![1]!["text"]!.ToString());

        var cloud = new JsonObject { ["id"] = id, ["cloud"] = true };
        r = await host.Run("documents.summarize", cloud.DeepClone().AsObject());
        r = await host.Run("documents.summarize", cloud, token: r.ConfirmationToken);
        Assert.False(r.IsSuccess);
        Assert.Contains("solo sul PC", r.Message);

        host.Documents.Settings.Save(new DocumentSettings { LocalModel = "gemma3:4b" });
        Assert.True(host.Documents.Local.SeesPictures);
        Assert.True((await host.Run("documents.summarize", new JsonObject { ["id"] = id })).IsSuccess);
        host.Documents.Settings.Save(new DocumentSettings { LocalModel = "gemma3:1b" });
        Assert.False(host.Documents.Local.SeesPictures);
    }

    [Fact]
    public async Task Without_its_picture_reader_Strata_is_not_asked_to_guess()
    {
        var (model, strata, _, _) = Setup();
        strata.Sees = false;
        await Assert.ThrowsAsync<InvalidOperationException>(() => model.LookAsync("s", "u", new byte[] { 1 }, json: false, default));
        Assert.Empty(strata.Chats);
    }

    [Theory]
    [InlineData("descrivimi la foto del mare", "summarize_document")]
    [InlineData("cosa c'è scritto nello screenshot di ieri", "ask_document")]
    [InlineData("riassumi le mie note sulla tesi", "summarize_notes_privately")]
    [InlineData("riassumi le email di Marco", "summarize_emails_privately")]
    public void Aurora_is_offered_the_tools_from_plain_words(string request, string tool) =>
        Assert.Contains(ToolSelector.Select(PcControlCenter.Core.Ai.ToolCatalog.Build(new TestHost().Engine.GetDescriptors()), request, Array.Empty<string>()), t => t.Name == tool);

    private sealed class Reader(int read) : ITextModel
    {
        public List<string> Asked { get; } = new();
        public string Name => "prova";
        public bool IsLocal => true;
        public int ReadChars => read;
        public Task<string> ChatAsync(string system, string user, bool json, CancellationToken ct) { Asked.Add(user); return Task.FromResult("• ok"); }
    }

    [Fact]
    public async Task Qwen_reads_a_long_document_to_the_end_in_a_few_big_pieces()
    {
        var text = string.Concat(Enumerable.Repeat("Frase di prova del documento.\n", 12_000)) + "La penale finale è di 99 euro.";
        var doc = new DocumentText(1, "Dispensa.pdf", "Documenti", text, 170);
        var docs = new DocumentService(null!);
        var (gemma, qwen) = (new Reader(DocumentService.ChunkChars), new Reader(StrataEngine.ReadChars));
        await docs.SummarizeAsync(doc, gemma, default);
        await docs.SummarizeAsync(doc, qwen, default);
        Assert.DoesNotContain(gemma.Asked, a => a.Contains("penale finale"));   // stops after 12 small pieces
        Assert.Contains(qwen.Asked, a => a.Contains("penale finale"));
        Assert.True(qwen.Asked.Count < gemma.Asked.Count);

        qwen.Asked.Clear();
        await docs.AskAsync(doc, "Quanto vale la penale finale?", qwen, default);
        Assert.Contains("99 euro", qwen.Asked[0]);
        Assert.True(qwen.Asked[0].Length < StrataEngine.ReadChars + 1000);       // still fits the context

        var file = Path.Combine(Directory.CreateTempSubdirectory("pcc-long-").FullName, "lungo.txt");
        File.WriteAllText(file, text);
        Assert.EndsWith("99 euro.", TextExtractor.Extract(file, DocumentService.MaxDocumentChars));
        Assert.True(TextExtractor.Extract(file)!.Length <= TextExtractor.MaxChars); // the search index keeps its limit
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
