using PcControlCenter.Core.Documents;

namespace PcControlCenter.Plugins.Documents;

/// <summary>
/// "Documenti": summary, key data and deadlines, questions and new documents, for files found by the file search.
/// Analysis runs on the local model (Ollama or Strata). An online model is used only with <c>cloud=true</c>, which makes the call
/// critical: the user confirms each time, with the document and the service named. Results are marked private: the app
/// shows them, Aurora gives them to the user word for word, and they are not passed to the online model of the chat.
/// </summary>
public sealed class DocumentsPlugin(DocumentService docs, OllamaTextModel local, Func<(PcControlCenter.Core.Jarvis.ILlmClient Client, string Name)?> cloud) : BuiltinPlugin
{
    public const string PluginId = "com.pcc.documents";
    public DocumentService Service => docs;
    public OllamaTextModel Local => local;
    /// <summary>Local model settings (REST: /documents/model).</summary>
    public DocumentSettingsStore? Settings { get; init; }
    internal Func<(PcControlCenter.Core.Jarvis.ILlmClient Client, string Name)?> CloudModel => cloud;
    /// <summary>Aurora's memory (notes in the memory folder), for "save the summary in Memoria"; null = not available.</summary>
    public Func<PcControlCenter.Core.Jarvis.AuroraNotes?> Memory { get; init; } = () => null;
    /// <summary>Projects, for adding the tasks found in a document; null = not available.</summary>
    public PcControlCenter.Core.Projects.ProjectStore? Projects { get; init; }
    /// <summary>Last tasks proposed from each document (in memory only), to add them once the user agrees.</summary>
    private readonly Dictionary<long, (string Doc, IReadOnlyList<ProposedTask> Tasks)> _proposals = new();
    private readonly object _draftLock = new();
    private (string Title, string Text)? _lastDraft;
    /// <summary>Last summary / key data of each document (in memory only, a few), to save them in Memoria on request.</summary>
    private readonly Dictionary<long, (string Doc, string Place, string What, string Text)> _lastResults = new();

    /// <summary>The local model may have to be loaded first and reads a long document piece by piece: minutes, not seconds.</summary>
    private static readonly TimeSpan ModelTimeout = TimeSpan.FromMinutes(15);

    protected override string Id => PluginId;
    protected override string Name => "Documenti";
    protected override string Description => "Summaries, key data, deadlines and questions about your documents, and new letters or reports: on the PC with a local model; online only with your yes each time.";
    protected override string Icon => "description";
    protected override string[] RequestedPermissions => new[] { P.FilesRead, P.DocumentsCreate, P.AiCloudDocuments, P.KnowledgeWrite, P.ProjectsWrite };
    protected override string[] Platforms => new[] { "windows", "linux", "macos" };

    private static readonly ParameterSpec DocId = new() { Name = "id", Kind = ParameterKind.Integer, Required = true, Min = 1, Description = "id of a file returned by search_files" };
    private static readonly ParameterSpec Cloud = new()
    {
        Name = "cloud", Kind = ParameterKind.Boolean,
        Description = "true ONLY after the user agreed to send this document to the online AI (the PC asks confirmation again); default: the local model on the PC",
    };
    private static readonly ParameterSpec Format = new() { Name = "format", Kind = ParameterKind.Enum, EnumValues = new[] { "word", "pdf", "markdown" }, Description = "default word" };
    private static readonly ParameterSpec To = Builtin.Str("to", "Authorised folder, then subfolders, e.g. 'Documenti/Casa'", maxLength: 300);

    protected override IEnumerable<IActionHandler> Build()
    {
        yield return new AnalysisHandler(this, new ActionTypeDescriptor
        {
            Type = "documents.summarize", Timeout = ModelTimeout, Title = "Summarize document", Category = "documents", ReadOnly = true,
            Description = "Summarizes a document found with search_files. The summary is shown to the user directly and kept private from you. " +
                          "Also describes a photo or screenshot found with search_files, reading its text.",
            RequiredPermissions = new[] { P.FilesRead }, AiToolName = "summarize_document", Parameters = new[] { DocId, Cloud },
        }, async (doc, model, _, ct) =>
        {
            var summary = await docs.SummarizeAsync(doc, model, ct);
            return (summary, new JsonObject { ["summary"] = summary });
        }, "Riassunto");

        yield return new AnalysisHandler(this, new ActionTypeDescriptor
        {
            Type = "documents.extract", Timeout = ModelTimeout, Title = "Key data and deadlines", Category = "documents", ReadOnly = true,
            Description = "Finds the key data (people, amounts, numbers) and the dates and deadlines in a document found with search_files. Shown to the user directly, private from you.",
            RequiredPermissions = new[] { P.FilesRead }, AiToolName = "extract_document_data", Parameters = new[] { DocId, Cloud },
        }, async (doc, model, _, ct) =>
        {
            var x = await docs.ExtractAsync(doc, model, ct);
            var lines = x.Fields.Select(f => $"{f.Label}: {f.Value}").Concat(x.Dates.Select(d => $"{d.What}: {d.Date}")).ToList();
            var text = lines.Count == 0 ? "Non ho trovato dati o scadenze chiari." : "Da controllare:\n" + string.Join("\n", lines);
            return (text, new JsonObject
            {
                ["fields"] = new JsonArray(x.Fields.Select(f => (JsonNode)new JsonObject { ["label"] = f.Label, ["value"] = f.Value }).ToArray()),
                ["dates"] = new JsonArray(x.Dates.Select(d => (JsonNode)new JsonObject { ["what"] = d.What, ["date"] = d.Date }).ToArray()),
            });
        }, "Dati e scadenze");

        yield return new AnalysisHandler(this, new ActionTypeDescriptor
        {
            Type = "documents.ask", Timeout = ModelTimeout, Title = "Ask a document", Category = "documents", ReadOnly = true,
            Description = "Answers a question about a document, photo or screenshot found with search_files, using only its content. The answer is shown to the user directly, private from you.",
            RequiredPermissions = new[] { P.FilesRead }, AiToolName = "ask_document",
            Parameters = new[] { DocId, Builtin.Str("question", "The user's question", maxLength: 500) with { Private = true }, Cloud },
        }, async (doc, model, ctx, ct) =>
        {
            var answer = await docs.AskAsync(doc, ctx.RequireString("question"), model, ct);
            return (answer, new JsonObject { ["answer"] = answer });
        }, "Risposta");

        yield return new AnalysisHandler(this, new ActionTypeDescriptor
        {
            Type = "documents.propose_tasks", Timeout = ModelTimeout, Title = "Tasks from a document", Category = "documents", ReadOnly = true,
            Description = "Finds the things the user has to do in a document (with dates) and shows them to the user as a proposal; nothing is added. " +
                          "If the user wants them, call add_proposed_tasks.",
            RequiredPermissions = new[] { P.FilesRead }, AiToolName = "propose_tasks_from_document", Parameters = new[] { DocId, Cloud },
        }, async (doc, model, _, ct) =>
        {
            var tasks = await docs.ProposeTasksAsync(doc, model, ct);
            lock (_draftLock)
            {
                if (_proposals.Count >= 10 && !_proposals.ContainsKey(doc.Id)) _proposals.Remove(_proposals.Keys.First());
                _proposals[doc.Id] = (doc.Name, tasks);
            }
            var text = tasks.Count == 0 ? "Non ho trovato cose da fare in questo documento."
                : "Attività che ho trovato (non le ho ancora aggiunte):\n" + string.Join("\n", tasks.Select((t, i) => $"{i + 1}. {t.Title}" + (t.Due is { } d ? $" (entro il {d})" : "")));
            return (text, new JsonObject { ["tasks"] = new JsonArray(tasks.Select(t => (JsonNode)new JsonObject { ["title"] = t.Title, ["due"] = t.Due }).ToArray()) });
        }, "Attività");

        yield return new DelegateActionHandler(new ActionTypeDescriptor
        {
            Type = "documents.summarize_notes", Timeout = ModelTimeout, Title = "Summarize notes on the PC", Category = "documents", ReadOnly = true,
            Description = "Reads the user's memory notes (Memoria) with the model on the PC and shows the user a summary, or the answer to a question; you never see the notes. " +
                          "Use it when the user wants it private, local, offline or not sent online.",
            RequiredPermissions = new[] { P.KnowledgeWrite }, AiToolName = "summarize_notes_privately",
            Parameters = new[]
            {
                Builtin.Str("query", "title of a note, or the subject to look for", maxLength: 200) with { Private = true },
                Builtin.Str("question", "a question to answer from the notes, instead of a summary", required: false, maxLength: 500) with { Private = true },
            },
        }, async (ctx, ct) =>
        {
            if (Memory() is not { } notes) return ActionResult.Fail("La memoria di Aurora non è attiva su questo PC");
            if (!await local.IsReadyAsync(ct)) return ActionResult.Fail($"Il modello locale non è pronto ({local.Name}): si sceglie in Aurora OS → Documenti. Nessuna nota è stata letta");
            var query = ctx.RequireString("query");
            var found = notes.Find(query) is { } exact ? new[] { exact } : notes.Search(query, 10).Select(h => h.Note).ToArray();
            if (found.Length == 0) return ActionResult.Ok("Nessuna nota trovata", new JsonObject { ["notes"] = 0 });
            var text = string.Join("\n\n", found.Select(n => $"--- Nota «{n.Title}» ({n.Updated:dd/MM/yyyy})\n{n.Text}"));
            var doc = new DocumentText(0, found.Length == 1 ? found[0].Title : $"{found.Length} note", "Memoria", text, 1);
            try
            {
                var answer = ctx.GetString("question") is { Length: > 0 } q ? await docs.AskAsync(doc, q, local, ct) : await docs.SummarizeAsync(doc, local, ct);
                return ActionResult.Ok($"{found.Length} note lette sul PC ({local.Name})", new JsonObject { ["notes"] = found.Length, ["model"] = local.Name, ["local"] = true, ["userOnly"] = answer });
            }
            catch (Exception e) when (e is HttpRequestException or InvalidOperationException or TaskCanceledException) { return ActionResult.Fail(local.Explain(e)); }
        });

        yield return new AddProposedHandler(this);

        yield return new DraftHandler(this);
        yield return new RememberHandler(this);

        yield return new SaveHandler(this, new ActionTypeDescriptor
        {
            Type = "documents.save_draft", Title = "Save the draft", Category = "documents", Risk = RiskLevel.Sensitive,
            Description = "Saves the last draft written with draft_document as a Word, PDF or Markdown file in an authorised folder.",
            RequiredPermissions = new[] { P.DocumentsCreate }, AiToolName = "save_document_draft",
            Parameters = new[] { To, Format, Builtin.Str("title", "File name (default: the draft's title)", required: false, maxLength: 120) },
        }, draft: true);

        yield return new SaveHandler(this, new ActionTypeDescriptor
        {
            Type = "documents.create", Title = "Create document", Category = "documents", Risk = RiskLevel.Sensitive,
            Description = "Creates a new Word, PDF or Markdown document with the given title and text in an authorised folder. Never overwrites.",
            RequiredPermissions = new[] { P.DocumentsCreate }, AiToolName = "create_document",
            Parameters = new[] { Builtin.Str("title", "Title, also the file name", maxLength: 120), Builtin.Str("text", "The text; blank lines separate paragraphs", maxLength: 40_000) with { Private = true }, To, Format },
        }, draft: false);

        yield return new DelegateActionHandler(new ActionTypeDescriptor
        {
            Type = "documents.local_model", Title = "Local model status", Category = "documents", ReadOnly = true,
            Description = "Says whether the local model for documents (on the PC) is installed and ready.",
            RequiredPermissions = new[] { P.FilesRead }, AiToolName = "local_model_status",
        }, async (_, ct) =>
        {
            var s = await local.DocumentsStatusAsync(TimeSpan.FromSeconds(15), ct);
            var msg = s.State switch
            {
                LocalModelState.Ready => $"Il modello locale {local.Name} è pronto: i documenti si analizzano lì",
                LocalModelState.Checking => "Sto ancora controllando Strata: richiedimelo tra qualche secondo",
                _ when s.Detail is { } detail => detail,
                _ when local.UsesStrata => "Strata Terminal non è installato sul PC: le istruzioni sono in Aurora OS → Documenti",
                LocalModelState.ModelMissing => $"Ollama c'è, ma manca il modello {s.Model}: scaricalo da Aurora OS → Documenti",
                _ => "Ollama non è installato o non è avviato sul PC",
            };
            return ActionResult.Ok(msg, new JsonObject { ["state"] = s.State.ToString().ToLowerInvariant(), ["model"] = s.Model });
        });
    }

    /// <summary>The model for this request: local when ready; the online one only when asked (and then the engine has asked the user).</summary>
    private async Task<(ITextModel? Model, string? Problem)> PickAsync(bool wantCloud, DocumentText doc, CancellationToken ct)
    {
        if (doc.Picture is not null)
            return wantCloud ? (null, "Le foto le guardo solo sul PC: non le mando online")
                : !await local.IsReadyAsync(ct) ? (null, $"Il modello locale non è pronto ({local.Name}): si sceglie in Aurora OS → Documenti")
                : !local.SeesPictures ? (null, $"{local.Name} non legge le immagini: scegli Qwen4 35B Compact o Gemma 3 4B in Aurora OS → Documenti")
                : (local, null);
        if (wantCloud)
            return cloud() is { } c ? (new CloudTextModel(c.Client, c.Name), null) : (null, "Il servizio AI online non è configurato");
        if (await local.IsReadyAsync(ct)) return (local, null);
        var service = cloud()?.Name ?? "il servizio AI online";
        return (null, $"Il modello locale non è pronto ({local.Name}). Il documento resta sul PC. Se l'utente vuole, posso mandare il testo di «{doc.Name}» " +
                      $"(circa {doc.Pages} pagine) a {service}: chiediglielo, e se dice sì richiama lo strumento con cloud=true (il PC gli chiederà conferma).");
    }

    private string NoAnswer(ITextModel model, Exception e) =>
        !model.IsLocal ? "Il servizio AI online non ha risposto"
        : local.Explain(e);

    internal static bool WantsCloud(ActionDefinition a) => a.Parameters["cloud"] is JsonValue v && v.TryGetValue<bool>(out var b) && b;
    internal static long DocIdOf(ActionDefinition a) => a.Parameters["id"] is JsonValue v ? (long)Math.Round(ParameterValidator.ToDouble(v)) : 0;

    internal string CloudConsent(ActionDefinition a, string what)
    {
        var doc = docs.Files.Resolve(DocIdOf(a));
        var service = cloud()?.Name ?? "il servizio AI online";
        return doc is null
            ? $"Mandare il documento a {service}?"
            : $"{what}: mandare il testo di «{doc.Value.File.Name}» a {service}? Vale solo per questa richiesta; senza il tuo sì il documento resta sul PC.";
    }

    /// <summary>Private result: <c>userOnly</c> (text for the user, word for word) and <c>private</c> (structured, for the app).</summary>
    private static ActionResult Private(string message, DocumentText doc, ITextModel model, string userText, JsonObject data) => ActionResult.Ok(message, new JsonObject
    {
        ["document"] = doc.Name, ["place"] = doc.Place, ["model"] = model.Name, ["local"] = model.IsLocal,
        ["userOnly"] = userText, ["private"] = data,
    });

    private sealed class AnalysisHandler(DocumentsPlugin plugin, ActionTypeDescriptor descriptor,
        Func<DocumentText, ITextModel, ActionExecutionContext, CancellationToken, Task<(string Text, JsonObject Data)>> run, string what) : IActionHandler
    {
        public ActionTypeDescriptor Descriptor => descriptor;
        public RiskLevel EvaluateRisk(ActionDefinition action, IActionDispatcher dispatcher) => WantsCloud(action) ? RiskLevel.Critical : RiskLevel.Safe;
        public string? DescribeConfirmation(ActionDefinition action) => WantsCloud(action) ? plugin.CloudConsent(action, what) : null;

        public async Task<ActionResult> ExecuteAsync(ActionExecutionContext context, CancellationToken ct)
        {
            var id = DocIdOf(context.Action);
            if ((plugin.Service.Read(id) ?? plugin.Service.ReadPicture(id)) is not { } doc)
                return ActionResult.Fail("Non riesco a leggere quel file (sparito, non autorizzato, protetto o di un tipo che non leggo): rifai la ricerca");
            var (model, problem) = await plugin.PickAsync(WantsCloud(context.Action), doc, ct);
            if (model is null) return ActionResult.Fail(problem!);
            try
            {
                var (text, data) = await run(doc, model, context, ct);
                if (what is not ("Risposta" or "Attività")) plugin.KeepResult(doc, what, text);
                return Private($"{what} di «{doc.Name}» pronto ({model.Name}).", doc, model, text, data);
            }
            catch (Exception e) when (e is HttpRequestException or InvalidOperationException or TaskCanceledException or PcControlCenter.Core.Jarvis.LlmException)
            {
                return ActionResult.Fail(plugin.NoAnswer(model, e));
            }
        }
    }

    private sealed class DraftHandler(DocumentsPlugin plugin) : IActionHandler
    {
        public ActionTypeDescriptor Descriptor { get; } = new()
        {
            Type = "documents.draft", Timeout = ModelTimeout, Title = "Draft a document", Category = "documents", ReadOnly = true,
            Description = "Writes a draft of a letter, report or similar from the user's request, optionally based on a document found with search_files " +
                          "(source_id). The draft is shown to the user directly; save it with save_document_draft.",
            RequiredPermissions = new[] { P.FilesRead }, AiToolName = "draft_document",
            Parameters = new[]
            {
                Builtin.Str("request", "What to write, in the user's words", maxLength: 1000) with { Private = true },
                new ParameterSpec { Name = "source_id", Kind = ParameterKind.Integer, Min = 1, Description = "Optional: id of a document to base it on" },
                Cloud,
            },
        };

        public RiskLevel EvaluateRisk(ActionDefinition action, IActionDispatcher dispatcher) => WantsCloud(action) && action.Parameters["source_id"] is not null ? RiskLevel.Critical : RiskLevel.Safe;

        public string? DescribeConfirmation(ActionDefinition action)
        {
            if (!WantsCloud(action) || action.Parameters["source_id"] is null) return null;
            var copy = new ActionDefinition { Type = action.Type, Parameters = new JsonObject { ["id"] = action.Parameters["source_id"]!.DeepClone() } };
            return plugin.CloudConsent(copy, "Bozza");
        }

        public async Task<ActionResult> ExecuteAsync(ActionExecutionContext context, CancellationToken ct)
        {
            var request = context.RequireString("request");
            DocumentText? source = null;
            if (context.GetInt("source_id") is { } sid && (source = plugin.Service.Read(sid)) is null)
                return ActionResult.Fail("Non riesco a leggere il documento di riferimento: rifai la ricerca");
            ITextModel? model;
            if (WantsCloud(context.Action)) model = plugin.CloudModel() is { } c ? new CloudTextModel(c.Client, c.Name) : null;
            else model = await plugin.Local.IsReadyAsync(ct) ? plugin.Local : null;
            if (model is null)
                return ActionResult.Fail(source is null
                    ? "Sul PC non c'è il modello locale: scrivi tu il testo e salvalo con create_document"
                    : $"Sul PC non c'è il modello locale. Chiedi all'utente se posso mandare il testo di «{source.Name}» a {plugin.CloudModel()?.Name ?? "il servizio AI online"}; se sì, richiama con cloud=true.");
            try
            {
                var (title, text) = await plugin.Service.DraftAsync(request, source, model, ct);
                lock (plugin._draftLock) plugin._lastDraft = (title, text);
                return ActionResult.Ok($"Bozza «{title}» pronta ({model.Name}).", new JsonObject
                {
                    ["model"] = model.Name, ["local"] = model.IsLocal, ["userOnly"] = $"{title}\n\n{text}",
                    ["private"] = new JsonObject { ["title"] = title, ["text"] = text },
                });
            }
            catch (Exception e) when (e is HttpRequestException or InvalidOperationException or TaskCanceledException or PcControlCenter.Core.Jarvis.LlmException)
            {
                return ActionResult.Fail(plugin.NoAnswer(model, e));
            }
        }
    }

    private void KeepResult(DocumentText doc, string what, string text)
    {
        lock (_draftLock)
        {
            if (_lastResults.Count >= 10 && !_lastResults.ContainsKey(doc.Id)) _lastResults.Remove(_lastResults.Keys.First());
            _lastResults[doc.Id] = (doc.Name, doc.Place, what, text);
        }
    }

    private (string Doc, string Place, string What, string Text)? LastResult(long id)
    {
        lock (_draftLock) return _lastResults.TryGetValue(id, out var r) ? r : null;
    }

    /// <summary>Default title of a document's note: "Contratto affitto (riassunto)".</summary>
    internal static string NoteTitle(string doc, string what) => $"{Path.GetFileNameWithoutExtension(doc)} ({what.ToLowerInvariant()})";

    /// <summary>
    /// Saves the last summary (or key data) of a document as a note in Aurora's memory, with the document as its source.
    /// Sensitive: the memory folder may be synchronised with Google Drive, so Aurora asks first.
    /// </summary>
    private sealed class RememberHandler(DocumentsPlugin plugin) : IActionHandler
    {
        public ActionTypeDescriptor Descriptor { get; } = new()
        {
            Type = "documents.remember", Title = "Save to Memoria", Category = "documents", Risk = RiskLevel.Sensitive,
            Description = "Saves the last summary (or key data) made of a document as a note in the user's memory (Memoria), with the document as source. " +
                          "Call it after summarize_document or extract_document_data when the user asks to keep it.",
            RequiredPermissions = new[] { P.KnowledgeWrite }, AiToolName = "save_document_to_memory",
            Parameters = new[]
            {
                DocId,
                Builtin.Str("title", "Note title (default: document name + what it is)", required: false, maxLength: 100),
                new ParameterSpec { Name = "area", Kind = ParameterKind.Enum, EnumValues = new[] { "personale", "universita", "progetti", "preferenze", "routine", "generale" } },
            },
        };

        public string? DescribeConfirmation(ActionDefinition action)
        {
            var last = plugin.LastResult(DocIdOf(action));
            if (last is null) return null;
            var title = action.Parameters["title"]?.ToString() is { Length: > 0 } t ? t : NoteTitle(last.Value.Doc, last.Value.What);
            return $"Salvare in Memoria la nota «{title}» ({last.Value.What.ToLowerInvariant()} di «{last.Value.Doc}»)? Va nella cartella della memoria di Aurora (su Drive, se è lì).";
        }

        public Task<ActionResult> ExecuteAsync(ActionExecutionContext context, CancellationToken ct)
        {
            var notes = plugin.Memory();
            if (notes is null) return Task.FromResult(ActionResult.Fail("La memoria di Aurora non è attiva su questo PC"));
            if (plugin.LastResult(DocIdOf(context.Action)) is not { } last)
                return Task.FromResult(ActionResult.Fail("Non ho un riassunto recente di quel documento: prima fallo (summarize_document), poi salvalo"));
            var title = context.GetString("title") is { Length: > 0 } t ? t.Trim() : NoteTitle(last.Doc, last.What);
            var unique = title;
            for (var i = 2; notes.Find(unique) is not null && i < 100; i++) unique = $"{title} {i}";
            var area = context.GetString("area") is { Length: > 0 } a ? a : PcControlCenter.Core.Jarvis.AuroraNotes.GuessArea(last.Doc + " " + last.Text);
            try
            {
                var note = notes.Save(unique, last.Text, area, source: $"documento «{last.Doc}» ({last.Place})");
                return Task.FromResult(ActionResult.Ok($"Salvato in Memoria: «{note.Title}»", new JsonObject { ["note"] = notes.IdOf(note), ["title"] = note.Title, ["area"] = note.Area }));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
            {
                return Task.FromResult(ActionResult.Fail("Non riesco a scrivere nella cartella della memoria"));
            }
        }
    }

    /// <summary>
    /// Adds the tasks proposed from a document to a project (all, or the numbers the user chose). Sensitive: Aurora asks
    /// first; the confirmation names the document, the project and how many tasks (the user saw the list just before).
    /// </summary>
    private sealed class AddProposedHandler(DocumentsPlugin plugin) : IActionHandler
    {
        public ActionTypeDescriptor Descriptor { get; } = new()
        {
            Type = "documents.add_proposed_tasks", Title = "Add proposed tasks", Category = "documents", Risk = RiskLevel.Sensitive,
            Description = "Adds the tasks proposed with propose_tasks_from_document to a project (new_project=true creates it). " +
                          "which: the numbers the user chose (default all).",
            RequiredPermissions = new[] { P.ProjectsWrite }, AiToolName = "add_proposed_tasks",
            Parameters = new[]
            {
                DocId, Builtin.Str("project", "Project name", maxLength: 80),
                new ParameterSpec { Name = "new_project", Kind = ParameterKind.Boolean },
                new ParameterSpec { Name = "which", Kind = ParameterKind.StringList, Description = "numbers of the proposed tasks, e.g. [\"1\",\"3\"]" },
            },
        };

        private (string Doc, List<ProposedTask> Tasks)? Chosen(ActionDefinition a)
        {
            (string Doc, IReadOnlyList<ProposedTask> Tasks) p;
            lock (plugin._draftLock) { if (!plugin._proposals.TryGetValue(DocIdOf(a), out p)) return null; }
            var which = a.Parameters["which"] is JsonArray arr ? arr.Select(n => int.TryParse(n?.ToString(), out var i) ? i : 0).Where(i => i >= 1 && i <= p.Tasks.Count).Distinct().ToList() : new List<int>();
            return (p.Doc, which.Count == 0 ? p.Tasks.ToList() : which.Select(i => p.Tasks[i - 1]).ToList());
        }

        public IEnumerable<string> Validate(ActionDefinition action)
        {
            if (plugin.Projects is null) yield return "Projects are not available";
            else if (Chosen(action) is not { Tasks.Count: > 0 }) yield return "No proposal for this document: call propose_tasks_from_document first";
            else if (!WantsNew(action) && plugin.Projects.Find(action.Parameters["project"]?.ToString() ?? "") is null)
                yield return "No project with that name: ask the user which project, or call again with new_project=true";
        }

        private static bool WantsNew(ActionDefinition a) => a.Parameters["new_project"] is JsonValue v && v.TryGetValue<bool>(out var b) && b;

        public string? DescribeConfirmation(ActionDefinition action)
        {
            if (Chosen(action) is not { } c) return null;
            var project = action.Parameters["project"]?.ToString() ?? "";
            var name = WantsNew(action) ? $"nel nuovo progetto «{project}»" : $"al progetto «{plugin.Projects?.Find(project)?.Name ?? project}»";
            return $"Aggiungere {c.Tasks.Count} attività trovate in «{c.Doc}» {name}? " + string.Join("; ", c.Tasks.Select(t => t.Title + (t.Due is { } d ? $" (entro il {d})" : "")));
        }

        public Task<ActionResult> ExecuteAsync(ActionExecutionContext context, CancellationToken ct)
        {
            var store = plugin.Projects!;
            var c = Chosen(context.Action)!.Value;
            try
            {
                var name = context.RequireString("project");
                var p = WantsNew(context.Action) ? store.Find(name) ?? store.Create(name) : store.Find(name)!;
                foreach (var t in c.Tasks)
                    store.AddTask(p.Id, t.Title, t.Due, source: $"documento «{c.Doc}»", byAurora: true);
                return Task.FromResult(ActionResult.Ok($"Aggiunte {c.Tasks.Count} attività a «{p.Name}»", new JsonObject { ["project"] = p.Name, ["added"] = c.Tasks.Count }));
            }
            catch (ArgumentException e) { return Task.FromResult(ActionResult.Fail(e.Message)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return Task.FromResult(ActionResult.Fail("Non riesco a scrivere nella cartella della memoria")); }
        }
    }

    private sealed class SaveHandler(DocumentsPlugin plugin, ActionTypeDescriptor descriptor, bool draft) : IActionHandler
    {
        public ActionTypeDescriptor Descriptor => descriptor;

        public string? DescribeConfirmation(ActionDefinition action)
        {
            var title = action.Parameters["title"]?.ToString();
            if (draft) lock (plugin._draftLock) title = string.IsNullOrWhiteSpace(title) ? plugin._lastDraft?.Title : title;
            var format = ParseFormat(action.Parameters["format"]?.ToString());
            var to = string.Join(" › ", (action.Parameters["to"]?.ToString() ?? "").Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
            return $"Creare «{DocumentService.SafeName(title ?? "Documento")}{DocumentWriters.Extension(format)}» in {to}?";
        }

        public Task<ActionResult> ExecuteAsync(ActionExecutionContext context, CancellationToken ct)
        {
            string title, text;
            if (draft)
            {
                (string Title, string Text)? last;
                lock (plugin._draftLock) last = plugin._lastDraft;
                if (last is null) return Task.FromResult(ActionResult.Fail("Non c'è nessuna bozza da salvare: prima scrivila con draft_document"));
                title = context.GetString("title") is { Length: > 0 } t ? t : last.Value.Title;
                text = last.Value.Text;
            }
            else
            {
                title = context.RequireString("title");
                text = context.RequireString("text");
            }
            try
            {
                var (name, place, id) = plugin.Service.Create(title, text, ParseFormat(context.GetString("format")), context.RequireString("to"));
                return Task.FromResult(ActionResult.Ok($"Creato «{name}» in {place}", new JsonObject { ["id"] = id, ["name"] = name, ["place"] = place }));
            }
            catch (ArgumentException e) { return Task.FromResult(ActionResult.Fail(e.Message)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return Task.FromResult(ActionResult.Fail("Non riesco a scrivere il file in quella cartella")); }
        }

        private static DocumentFormat ParseFormat(string? f) => f switch { "pdf" => DocumentFormat.Pdf, "markdown" or "md" => DocumentFormat.Markdown, _ => DocumentFormat.Word };
    }
}
