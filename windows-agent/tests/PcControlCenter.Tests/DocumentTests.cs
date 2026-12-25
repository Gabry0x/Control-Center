using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using PcControlCenter.Core.Actions;
using PcControlCenter.Core.Documents;
using PcControlCenter.Core.FileSearch;
using PcControlCenter.Core.Jarvis;
using static PcControlCenter.Tests.J;

namespace PcControlCenter.Tests;

/// <summary>Phase 6: documents — local model first, cloud only with a yes per request, private results. Invented texts only.</summary>
public class DocumentTests
{
    private const string Lease = "Contratto di locazione. Il conduttore paga un canone mensile di 650 euro entro il giorno 5. " +
                                 "Il contratto scade il 31 gennaio 2029. La disdetta va inviata con raccomandata entro il 31 luglio 2028.";

    /// <summary>A fake Ollama: /api/tags lists the models, /api/chat answers with <paramref name="answer"/>.</summary>
    private sealed class FakeOllama(string[] models, Func<JsonObject, string> answer) : HttpMessageHandler
    {
        public List<JsonObject> Chats { get; } = new();
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path == "/api/tags")
                return Json(new JsonObject { ["models"] = new JsonArray(models.Select(m => (JsonNode)new JsonObject { ["name"] = m }).ToArray()) });
            if (path == "/api/chat")
            {
                var body = JsonNode.Parse(await request.Content!.ReadAsStringAsync(ct))!.AsObject();
                Chats.Add(body);
                return Json(new JsonObject { ["message"] = new JsonObject { ["role"] = "assistant", ["content"] = answer(body) } });
            }
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }
        private static HttpResponseMessage Json(JsonObject o) => new(HttpStatusCode.OK) { Content = new StringContent(o.ToJsonString(), Encoding.UTF8, "application/json") };
    }

    private sealed class CloudLlm(string reply) : ILlmClient
    {
        public List<IReadOnlyList<JsonObject>> Calls { get; } = new();
        public Task<LlmReply> CompleteAsync(IReadOnlyList<JsonObject> messages, JsonArray tools, CancellationToken ct)
        {
            Calls.Add(messages);
            return Task.FromResult(new LlmReply(reply, Array.Empty<LlmToolCall>(), new JsonObject { ["role"] = "assistant", ["content"] = reply }, "cloud", null));
        }
    }

    private static (TestHost Host, long LeaseId, SearchFolder Docs) Setup(HttpMessageHandler? ollama = null, Func<(ILlmClient, string)?>? cloud = null)
    {
        var host = new TestHost(ollama: ollama, cloud: cloud);
        var root = Directory.CreateTempSubdirectory("pcc-docs-").FullName;
        var docs = Directory.CreateDirectory(Path.Combine(root, "Documenti")).FullName;
        File.WriteAllText(Path.Combine(docs, "Contratto affitto.txt"), Lease);
        var s = host.FileSearch!;
        var folder = s.Folders.Add(docs);
        s.Scan(folder);
        return (host, s.Index.Search("contratto affitto")[0].File.Id, folder);
    }

    private static string Summary(JsonObject _) => "• Canone di 650 € al mese\n• Scade il 31 gennaio 2029";

    [Fact]
    public async Task Summary_is_made_on_the_PC_and_marked_private()
    {
        var ollama = new FakeOllama(new[] { "gemma3:4b" }, Summary);
        var (host, id, _) = Setup(ollama);
        var r = await host.Run("documents.summarize", O(("id", id)), ActionSource.Ai);
        Assert.Equal(ActionStatus.Succeeded, r.Status); // local: no confirmation
        Assert.Equal("• Canone di 650 € al mese\n• Scade il 31 gennaio 2029", r.Data!["userOnly"]!.ToString());
        Assert.True(r.Data["local"]!.GetValue<bool>());
        var chat = Assert.Single(ollama.Chats);
        Assert.Equal("gemma3:4b", chat["model"]!.ToString());
        Assert.Equal(OllamaTextModel.ContextTokens, chat["options"]!["num_ctx"]!.GetValue<int>());
        Assert.Equal(OllamaTextModel.KeepAlive, chat["keep_alive"]!.ToString()); // unloaded soon after: the PC stays light
        Assert.Contains("canone mensile", chat["messages"]![1]!["content"]!.ToString());
    }

    [Fact]
    public async Task Without_the_local_model_the_document_stays_on_the_PC_and_Aurora_must_ask()
    {
        var cloud = new CloudLlm("riassunto dal cloud");
        var (host, id, _) = Setup(new FakeOllama(new[] { "llama3:8b" }, Summary), () => (cloud, "Google Gemini"));
        var r = await host.Run("documents.summarize", O(("id", id)), ActionSource.Ai);
        Assert.Equal(ActionStatus.Failed, r.Status);
        Assert.Contains("Google Gemini", r.Message);
        Assert.Contains("cloud=true", r.Message);
        Assert.Empty(cloud.Calls);
    }

    [Fact]
    public async Task Sending_to_the_cloud_needs_a_yes_naming_document_and_service_each_time()
    {
        var cloud = new CloudLlm("• riassunto dal cloud");
        var (host, id, _) = Setup(null, () => (cloud, "Google Gemini"));
        var ask = await host.Run("documents.summarize", O(("id", id), ("cloud", true)), ActionSource.Ai);
        Assert.Equal(ActionStatus.ConfirmationRequired, ask.Status);
        Assert.Contains("«Contratto affitto.txt» a Google Gemini", ask.Message);
        Assert.Empty(cloud.Calls);
        var done = await host.Run("documents.summarize", O(("id", id), ("cloud", true)), ActionSource.Ai, ask.ConfirmationToken);
        Assert.Equal(ActionStatus.Succeeded, done.Status);
        Assert.Single(cloud.Calls);
        var again = await host.Run("documents.summarize", O(("id", id), ("cloud", true)), ActionSource.User);
        Assert.Equal(ActionStatus.ConfirmationRequired, again.Status); // the yes was for that request only
    }

    [Fact]
    public async Task Extraction_keeps_only_real_dates_and_is_tolerant_to_the_model_output()
    {
        var ollama = new FakeOllama(new[] { "gemma3:4b" }, _ => """
            ```json
            {"campi":[{"nome":"Canone","valore":"650 € al mese"}],"scadenze":[{"cosa":"Scadenza contratto","data":"2029-01-31"},{"cosa":"Disdetta","data":"entro luglio"}]}
            ```
            """);
        var (host, id, _) = Setup(ollama);
        var r = await host.Run("documents.extract", O(("id", id)));
        Assert.Equal(ActionStatus.Succeeded, r.Status);
        var p = r.Data!["private"]!;
        Assert.Equal("Canone", p["fields"]![0]!["label"]!.ToString());
        var date = Assert.Single(p["dates"]!.AsArray());
        Assert.Equal("2029-01-31", date!["date"]!.ToString());
    }

    [Fact]
    public async Task Aurora_gives_private_results_to_the_user_but_not_to_the_online_model()
    {
        var ollama = new FakeOllama(new[] { "gemma3:4b" }, Summary);
        var (host, id, _) = Setup(ollama);
        var turns = new List<IReadOnlyList<JsonObject>>();
        var llm = new Scripted(turns, id);
        var aurora = new JarvisAssistant(host.Engine, llm, new JarvisMemory(), new AutoConfirm(true), () => "PC");
        var reply = await aurora.AskAsync("riassumimi il contratto d'affitto");
        Assert.Contains("Canone di 650 € al mese", reply); // the user gets it word for word
        var second = turns[1].Select(m => m.ToJsonString()).Aggregate((a, b) => a + b);
        Assert.DoesNotContain("650", second); // the online model never sees it
        Assert.Contains("keptPrivate", second);
    }

    private sealed class Scripted(List<IReadOnlyList<JsonObject>> turns, long id) : ILlmClient
    {
        public Task<LlmReply> CompleteAsync(IReadOnlyList<JsonObject> messages, JsonArray tools, CancellationToken ct)
        {
            turns.Add(messages.Select(m => m.DeepClone().AsObject()).ToList());
            if (turns.Count == 1)
            {
                var call = new LlmToolCall("c1", "summarize_document", new JsonObject { ["id"] = id }.ToJsonString());
                return Task.FromResult(new LlmReply(null, new[] { call }, new JsonObject { ["role"] = "assistant" }, "m", null));
            }
            return Task.FromResult(new LlmReply("Vuoi che salvi le scadenze?", Array.Empty<LlmToolCall>(), new JsonObject { ["role"] = "assistant", ["content"] = "Vuoi che salvi le scadenze?" }, "m", null));
        }
    }

    [Fact]
    public async Task Created_documents_are_valid_never_overwrite_and_their_text_is_not_logged()
    {
        var (host, _, docs) = Setup();
        var text = "Gentile sig. Rossi,\ncon la presente comunico la disdetta del contratto.\n\nDistinti saluti — 650 €";
        foreach (var format in new[] { "word", "pdf", "markdown" })
        {
            var ask = await host.Run("documents.create", O(("title", "Lettera di disdetta"), ("text", text), ("to", "Documenti/Casa"), ("format", format)), ActionSource.Ai);
            Assert.Equal(ActionStatus.ConfirmationRequired, ask.Status);
            Assert.Contains("in Documenti › Casa", ask.Message);
            var r = await host.Run("documents.create", O(("title", "Lettera di disdetta"), ("text", text), ("to", "Documenti/Casa"), ("format", format)), ActionSource.Ai, ask.ConfirmationToken);
            Assert.Equal(ActionStatus.Succeeded, r.Status);
        }
        var casa = Path.Combine(docs.Path, "Casa");
        Assert.Contains("comunico la disdetta", PcControlCenter.Core.FileSearch.TextExtractor.Extract(Path.Combine(casa, "Lettera di disdetta.docx")));
        Assert.Contains("comunico la disdetta", PcControlCenter.Core.FileSearch.TextExtractor.Extract(Path.Combine(casa, "Lettera di disdetta.pdf")));
        Assert.StartsWith("# Lettera di disdetta", File.ReadAllText(Path.Combine(casa, "Lettera di disdetta.md")));

        var dup = await host.Run("documents.create", O(("title", "Lettera di disdetta"), ("text", text), ("to", "Documenti/Casa"), ("format", "word")));
        Assert.Equal(ActionStatus.Succeeded, dup.Status);
        Assert.True(File.Exists(Path.Combine(casa, "Lettera di disdetta (2).docx")));

        var audit = System.Text.Json.JsonSerializer.Serialize(host.Audit.Recent(1000));
        Assert.DoesNotContain("comunico", audit);
        Assert.Contains("caratteri, non registrati", audit);
        Assert.NotEmpty(host.FileSearch!.Index.Search("lettera disdetta"));
    }

    [Fact]
    public async Task A_draft_from_the_local_model_can_be_saved()
    {
        var ollama = new FakeOllama(new[] { "gemma3:4b" }, _ => "Lettera di disdetta\n\nGentile sig. Rossi,\ncomunico la disdetta.");
        var (host, id, docs) = Setup(ollama);
        var d = await host.Run("documents.draft", O(("request", "scrivi la disdetta del contratto"), ("source_id", id)));
        Assert.Equal(ActionStatus.Succeeded, d.Status);
        Assert.Equal("Lettera di disdetta", d.Data!["private"]!["title"]!.ToString());
        var ask = await host.Run("documents.save_draft", O(("to", "Documenti"), ("format", "pdf")), ActionSource.Ai);
        Assert.Contains("«Lettera di disdetta.pdf»", ask.Message);
        var saved = await host.Run("documents.save_draft", O(("to", "Documenti"), ("format", "pdf")), ActionSource.Ai, ask.ConfirmationToken);
        Assert.Equal(ActionStatus.Succeeded, saved.Status);
        Assert.True(File.Exists(Path.Combine(docs.Path, "Lettera di disdetta.pdf")));
    }

    [Fact]
    public void Only_a_local_Ollama_address_is_accepted()
    {
        var store = new DocumentSettingsStore(Path.Combine(Directory.CreateTempSubdirectory().FullName, "s.json"));
        Assert.Throws<ArgumentException>(() => store.Save(new DocumentSettings { OllamaUrl = "https://ollama.example.com" }));
        Assert.Equal("http://localhost:11434", store.Save(new DocumentSettings { OllamaUrl = "http://localhost:11434/" }).OllamaUrl);
        Assert.Equal("gemma3:4b", new DocumentSettings().LocalModel);
    }

    [Fact]
    public void Long_documents_are_split_and_the_model_output_is_cleaned()
    {
        var text = string.Join(" ", Enumerable.Repeat("Frase di prova del documento.", 1500));
        var chunks = DocumentService.Chunks(text);
        Assert.True(chunks.Count > 1);
        Assert.All(chunks, c => Assert.True(c.Length <= DocumentService.ChunkChars));
        Assert.Equal(text, string.Concat(chunks));
        Assert.Equal("ok", DocumentService.Clean("<think>ragiono</think>\n```\nok\n```"));
        Assert.Empty(DocumentService.ParseExtraction("non è json").Fields);
    }

    [Theory]
    [InlineData("riassumimi il contratto d'affitto", "summarize_document")]
    [InlineData("quali sono le scadenze della bolletta?", "extract_document_data")]
    [InlineData("nel contratto cosa dice sulla disdetta?", "ask_document")]
    [InlineData("scrivimi una lettera di disdetta", "draft_document")]
    [InlineData("salvala come pdf in documenti", "save_document_draft")]
    public void Aurora_is_offered_the_document_tools_from_plain_words(string request, string tool)
    {
        var host = new TestHost();
        var all = PcControlCenter.Core.Ai.ToolCatalog.Build(host.Engine.GetDescriptors());
        Assert.Contains(ToolSelector.Select(all, request, Array.Empty<string>()), t => t.Name == tool);
    }
}

/// <summary>Files sent by the app. Invented names and texts only.</summary>
public class DocumentUploadTests
{
    private static (TestHost Host, DocumentService Docs, string Root) Setup()
    {
        var host = new TestHost();
        var root = Path.Combine(Directory.CreateTempSubdirectory("pcc-up-").FullName, "Documenti");
        Directory.CreateDirectory(root);
        host.FileSearch!.Folders.Add(root);
        var log = new UploadLog(Path.Combine(Directory.CreateTempSubdirectory("pcc-uplog-").FullName, "uploads.json"));
        return (host, new DocumentService(host.FileSearch!) { Uploads = log }, root);
    }

    private static byte[] Text(string s) => Encoding.UTF8.GetBytes(s);

    [Fact]
    public void Upload_SavesIndexesAndNeverOverwrites()
    {
        var (_, docs, root) = Setup();
        var first = docs.Upload("Bolletta di prova.txt", Text("Totale 10 euro"), "Documenti/Dal telefono");
        var second = docs.Upload("Bolletta di prova.txt", Text("Totale 20 euro"), "Documenti/Dal telefono");

        Assert.Equal("Bolletta di prova (2).txt", second.Name);
        Assert.Equal("Documenti › Dal telefono", first.Place);
        Assert.Equal("Totale 10 euro", File.ReadAllText(Path.Combine(root, "Dal telefono", "Bolletta di prova.txt")));
        Assert.Contains("10 euro", docs.Read(first.Id)!.Text);
        Assert.Equal(new[] { second.Id, first.Id }, docs.RecentUploads().Select(u => u.Id));
    }

    [Fact]
    public void Upload_KeepsInsideAuthorisedFolderAndOnlyKnownTypes()
    {
        var (_, docs, root) = Setup();
        var saved = docs.Upload("../../fuori.txt", Text("x"), "Documenti");
        Assert.Equal("fuori.txt", saved.Name);
        Assert.True(File.Exists(Path.Combine(root, "fuori.txt")));
        Assert.Throws<ArgumentException>(() => docs.Upload("a.txt", Text("x"), "Documenti/.."));
        Assert.Throws<ArgumentException>(() => docs.Upload("a.txt", Text("x"), "Altro"));
        Assert.Throws<ArgumentException>(() => docs.Upload("a.txt", Text("x"), "Documenti/.nascosta"));
        Assert.Throws<ArgumentException>(() => docs.Upload("a.txt", Text("x"), "Documenti/node_modules"));
        Assert.Throws<ArgumentException>(() => docs.Upload("programma.exe", Text("x"), "Documenti"));
        Assert.Throws<ArgumentException>(() => docs.Upload("vuoto.txt", Array.Empty<byte>(), "Documenti"));
        Assert.Throws<ArgumentException>(() => docs.Upload("grande.txt", new byte[DocumentService.MaxUploadBytes + 1], "Documenti"));
    }

    [Fact]
    public void Upload_DoesNotFollowALinkOutOfTheFolder()
    {
        var (_, docs, root) = Setup();
        var outside = Directory.CreateTempSubdirectory("pcc-out-").FullName;
        try { Directory.CreateSymbolicLink(Path.Combine(root, "link"), outside); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return; } // Windows without the right to make links
        Assert.Throws<ArgumentException>(() => docs.Upload("a.txt", Text("x"), "Documenti/link/sotto"));
        Assert.Empty(Directory.EnumerateFileSystemEntries(outside));
    }

    [Fact]
    public void RecentUploads_SkipsDeletedFiles()
    {
        var (_, docs, root) = Setup();
        docs.Upload("nota.txt", Text("x"), "Documenti");
        File.Delete(Path.Combine(root, "nota.txt"));
        Assert.Empty(docs.RecentUploads());
    }
}
