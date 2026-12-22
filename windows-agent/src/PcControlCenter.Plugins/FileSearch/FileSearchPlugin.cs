using System.Globalization;
using PcControlCenter.Core.FileSearch;
using PcControlCenter.Core.Security;
using PcControlCenter.Core.Text;
using PcControlCenter.Plugins.Files;

namespace PcControlCenter.Plugins.FileSearch;

/// <summary>
/// "Ricerca file": finds files by name, place and text in the folders the user authorised (never the whole disk),
/// opens them, and, only when the user turned changes on, renames, moves, copies or recycles them, each time after a
/// confirmation. Actions take the index id of a found file, so no disk path goes through the AI or into the audit log.
/// The AI gets names and places only, never the text read from documents.
/// </summary>
public sealed class FileSearchPlugin(FileSearchService service, IShellOpener shell) : BuiltinPlugin
{
    public const string PluginId = "com.pcc.filesearch";
    public FileSearchService Service => service;

    protected override string Id => PluginId;
    protected override string Name => "Ricerca file";
    protected override string Description => "Finds files by name and content in the folders you authorise; opens them; renames, moves, copies or recycles them only if you turn changes on, always with confirmation.";
    protected override string Icon => "manage_search";
    protected override string[] RequestedPermissions => new[] { P.FilesIndex, P.FilesRead, P.FilesOpen, P.FilesWrite };
    protected override string[] Platforms => new[] { "windows", "linux", "macos" };

    private static readonly ParameterSpec FileId = new() { Name = "id", Kind = ParameterKind.Integer, Required = true, Min = 1, Description = "id of a file returned by search_files" };
    private static readonly ParameterSpec Place = Builtin.Str("to", "Destination: authorised folder name, then subfolders, e.g. 'Documenti/Casa/2026'", maxLength: 300);

    protected override IEnumerable<IActionHandler> Build()
    {
        yield return new DelegateActionHandler(new ActionTypeDescriptor
        {
            Type = "files.search", Title = "Search files", Category = "files", ReadOnly = true,
            Description = "Searches the user's files by name, folder, text content and meaning, ONLY in the folders the user authorised. " +
                          "When search in pictures is on, photos are also found by what they show: describe it in query and set kind 'immagini' " +
                          "(e.g. 'mare al tramonto', 'scontrino della farmacia'). " +
                          "Returns id, name, place and date of each file; use the id with open_found_file and the other *_found_file tools.",
            RequiredPermissions = new[] { P.FilesIndex }, AiToolName = "search_files",
            Parameters = new[]
            {
                Builtin.Str("query", "Words of the name or content, e.g. 'bolletta luce dicembre'", maxLength: 200),
                new ParameterSpec { Name = "kind", Kind = ParameterKind.Enum, EnumValues = FileKinds.Names, Description = "Only this kind of file" },
                new ParameterSpec { Name = "days", Kind = ParameterKind.Integer, Min = 1, Max = 3650, Description = "Only files changed in the last N days" },
                new ParameterSpec { Name = "max", Kind = ParameterKind.Integer, Min = 1, Max = 20, Description = "How many results (default 8)" },
            },
        }, (ctx, ct) => SearchAsync(ctx.RequireString("query"), ctx.GetString("kind"), ctx.GetInt("days"), ctx.GetInt("max") ?? 8, ct));

        yield return DelegateActionHandler.Sync(new ActionTypeDescriptor
        {
            Type = "files.similar", Title = "Find similar files", Category = "files", ReadOnly = true,
            Description = "Finds files that look like or mean the same as a file found with search_files (e.g. other photos of the same " +
                          "place). Works only with search by meaning; photos are compared by what they show when search in pictures is on.",
            RequiredPermissions = new[] { P.FilesIndex }, AiToolName = "find_similar_files",
            Parameters = new[]
            {
                FileId,
                new ParameterSpec { Name = "kind", Kind = ParameterKind.Enum, EnumValues = FileKinds.Names, Description = "Only this kind of file" },
                new ParameterSpec { Name = "max", Kind = ParameterKind.Integer, Min = 1, Max = 20, Description = "How many results (default 8)" },
            },
        }, ctx =>
        {
            var id = ctx.GetInt("id")!.Value;
            if (service.Resolve(id) is null) return ActionResult.Fail(GoneMessage);
            var hits = service.Similar(id, ctx.GetString("kind"), ctx.GetInt("max") ?? 8);
            if (hits.Count == 0 && !service.Folders.Options.SearchByMeaning)
                return ActionResult.Fail("Per trovare file simili serve la ricerca per significato: attivala in Aurora OS → File → Cartelle autorizzate");
            return Found(hits, "simile");
        });

        yield return DelegateActionHandler.Sync(new ActionTypeDescriptor
        {
            Type = "files.open_found", Title = "Open found file", Category = "files",
            Description = "Opens a file found with search_files with its default app. Programs and scripts are not opened.",
            RequiredPermissions = new[] { P.FilesOpen }, AiToolName = "open_found_file", Parameters = new[] { FileId },
        }, ctx =>
        {
            if (service.Resolve(ctx.GetInt("id")!.Value) is not { } r) return ActionResult.Fail(GoneMessage);
            if (FilesPlugin.BlockedExtensions.Contains(Path.GetExtension(r.FullPath))) return ActionResult.Denied("I programmi e gli script non si aprono come documenti");
            shell.Open(r.FullPath);
            return ActionResult.Ok($"Aperto «{r.File.Name}»");
        });

        yield return DelegateActionHandler.Sync(new ActionTypeDescriptor
        {
            Type = "files.show_found", Title = "Show found file in its folder", Category = "files",
            Description = "Opens the folder that contains a file found with search_files.",
            RequiredPermissions = new[] { P.FilesOpen }, AiToolName = "show_found_file_in_folder", Parameters = new[] { FileId },
        }, ctx =>
        {
            if (service.Resolve(ctx.GetInt("id")!.Value) is not { } r) return ActionResult.Fail(GoneMessage);
            shell.Open(Path.GetDirectoryName(r.FullPath)!);
            return ActionResult.Ok($"Aperta la cartella {FileSearchService.Place(r.Folder, r.File)}");
        });

        yield return new ChangeHandler(service, new ActionTypeDescriptor
        {
            Type = "files.rename", Title = "Rename file", Category = "files", Risk = RiskLevel.Critical,
            Description = "Renames a file found with search_files (same folder). Needs file changes turned on by the user; always asks confirmation.",
            RequiredPermissions = new[] { P.FilesWrite }, AiToolName = "rename_found_file",
            Parameters = new[] { FileId, Builtin.Str("name", "New file name; the extension is kept if omitted", maxLength: 200) },
        }, (s, a) => s.Rename(FileIdOf(a), Str(a, "name")),
            (r, a) => $"Rinominare «{r.File.Name}» ({FileSearchService.Place(r.Folder, r.File)}) in «{Str(a, "name").Trim()}»?");

        yield return new ChangeHandler(service, new ActionTypeDescriptor
        {
            Type = "files.move", Title = "Move file", Category = "files", Risk = RiskLevel.Critical,
            Description = "Moves a file found with search_files to another place inside the authorised folders. Needs file changes turned on; always asks confirmation.",
            RequiredPermissions = new[] { P.FilesWrite }, AiToolName = "move_found_file", Parameters = new[] { FileId, Place },
        }, (s, a) => s.Move(FileIdOf(a), Str(a, "to")),
            (r, a) => $"Spostare «{r.File.Name}» da {FileSearchService.Place(r.Folder, r.File)} a {Pretty(Str(a, "to"))}?");

        yield return new ChangeHandler(service, new ActionTypeDescriptor
        {
            Type = "files.copy", Title = "Copy file", Category = "files", Risk = RiskLevel.Critical,
            Description = "Copies a file found with search_files to another place inside the authorised folders. Needs file changes turned on; always asks confirmation.",
            RequiredPermissions = new[] { P.FilesWrite }, AiToolName = "copy_found_file", Parameters = new[] { FileId, Place },
        }, (s, a) => s.Copy(FileIdOf(a), Str(a, "to")),
            (r, a) => $"Copiare «{r.File.Name}» da {FileSearchService.Place(r.Folder, r.File)} a {Pretty(Str(a, "to"))}?");

        yield return new ChangeHandler(service, new ActionTypeDescriptor
        {
            Type = "files.recycle", Title = "Send file to Recycle Bin", Category = "files", Risk = RiskLevel.Critical,
            Description = "Sends a file found with search_files to the Windows Recycle Bin (recoverable). Needs file changes turned on; always asks confirmation.",
            RequiredPermissions = new[] { P.FilesWrite }, AiToolName = "recycle_found_file", Parameters = new[] { FileId },
        }, (s, a) => s.Recycle(FileIdOf(a)),
            (r, _) => $"Mettere nel Cestino «{r.File.Name}» ({FileSearchService.Place(r.Folder, r.File)})?");

        yield return new ChangeHandler(service, new ActionTypeDescriptor
        {
            Type = "files.undo", Title = "Undo last file change", Category = "files", Risk = RiskLevel.Critical,
            Description = "Undoes the last rename, move or copy made by these tools (since the agent started). Always asks confirmation.",
            RequiredPermissions = new[] { P.FilesWrite }, AiToolName = "undo_last_file_change",
        }, (s, _) => s.UndoLast(), null, needsFile: false);

        yield return DelegateActionHandler.Sync(new ActionTypeDescriptor
        {
            Type = "files.search_folders", Title = "Authorised folders", Category = "files", ReadOnly = true,
            Description = "Lists the folders the user authorised for file search, with how many files each has and whether file changes are on.",
            RequiredPermissions = new[] { P.FilesIndex }, AiToolName = "list_search_folders",
        }, _ =>
        {
            var folders = service.Folders.Folders;
            var options = service.Folders.Options;
            return ActionResult.Ok(folders.Count == 0 ? "Nessuna cartella autorizzata" : $"{folders.Count} cartelle autorizzate" + (options.AllowChanges ? "; modifiche ai file accese" : "; modifiche ai file spente"),
                new JsonObject
                {
                    ["folders"] = new JsonArray(folders.Select(f =>
                    {
                        var st = service.Status(f.Id);
                        return (JsonNode)new JsonObject { ["name"] = f.Name, ["files"] = st.Files, ["state"] = st.State.ToString().ToLowerInvariant() };
                    }).ToArray()),
                    ["readsContents"] = options.ReadContents, ["changesAllowed"] = options.AllowChanges,
                });
        });

        yield return new AuthorizeHandler(service);

        yield return new DelegateActionHandler(new ActionTypeDescriptor
        {
            Type = "files.forget_folder", Title = "Stop searching a folder", Category = "files", Risk = RiskLevel.Sensitive,
            Description = "Removes a folder from the authorised ones and deletes its part of the index. The files themselves are not touched.",
            RequiredPermissions = new[] { P.FilesIndex }, AiToolName = "remove_search_folder",
            Parameters = new[] { Builtin.Str("folder", "Name of the authorised folder", maxLength: 80) },
        }, (ctx, _) =>
        {
            var f = service.Folders.Find(ctx.RequireString("folder"));
            if (f is null) return Task.FromResult(ActionResult.Fail("Non è tra le cartelle autorizzate"));
            service.Folders.Remove(f.Id);
            return Task.FromResult(ActionResult.Ok($"«{f.Name}» non è più tra le cartelle della ricerca; i file non sono stati toccati"));
        });
    }

    private const string GoneMessage = "Non trovo più il file (spostato, cancellato o cartella non più autorizzata): rifai la ricerca";

    private async Task<ActionResult> SearchAsync(string query, string? kind, int? days, int max, CancellationToken ct)
    {
        if (service.Folders.Folders.Count == 0)
            return ActionResult.Fail("Nessuna cartella autorizzata per la ricerca: aggiungine una in Aurora OS → File, oppure chiedimi di autorizzare Documenti");
        var since = days is { } d ? DateTimeOffset.UtcNow.AddDays(-d) : (DateTimeOffset?)null;
        var hits = await service.SearchAsync(query, kind, since, max, ct);
        return Found(hits, "trovato");
    }

    private ActionResult Found(IReadOnlyList<FileHit> hits, string verb)
    {
        var folders = service.Folders.Folders.ToDictionary(f => f.Id);
        var list = hits.Where(h => folders.ContainsKey(h.File.FolderId)).Select(h => (JsonNode)new JsonObject
        {
            ["id"] = h.File.Id, ["name"] = h.File.Name, ["place"] = FileSearchService.Place(folders[h.File.FolderId], h.File),
            ["modified"] = h.File.Modified.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), ["sizeKb"] = (h.File.Size + 1023) / 1024,
            ["foundIn"] = h.BySense ? "meaning" : h.InName && h.InText ? "name+text" : h.InText ? "text" : "name",
        }).ToArray();
        var indexing = service.Folders.Folders.Any(f => service.Status(f.Id).State is FolderIndexState.Waiting or FolderIndexState.Indexing);
        var plural = verb[..^1] + "i";
        var msg = list.Length switch { 0 => "Nessun file " + verb, 1 => "1 file " + verb, _ => $"{list.Length} file {plural}" } + (indexing ? " (indicizzazione ancora in corso)" : "");
        return ActionResult.Ok(msg, new JsonArray(list));
    }

    private static long FileIdOf(ActionDefinition a) => a.Parameters["id"] is JsonValue v ? (long)Math.Round(ParameterValidator.ToDouble(v)) : 0;
    private static string Str(ActionDefinition a, string name) => a.Parameters[name]?.ToString() ?? "";
    private static string Pretty(string place) => string.Join(" › ", place.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

    /// <summary>A file change: refused while changes are off, Critical (always confirmed), with a confirmation naming the file and where.</summary>
    private sealed class ChangeHandler(FileSearchService service, ActionTypeDescriptor descriptor, Func<FileSearchService, ActionDefinition, FileChange> run,
        Func<(IndexedFile File, SearchFolder Folder, string FullPath), ActionDefinition, string>? describe, bool needsFile = true) : IActionHandler
    {
        public ActionTypeDescriptor Descriptor => descriptor;

        public string? DescribeConfirmation(ActionDefinition action)
        {
            if (!needsFile) return "Annullare l'ultima modifica ai file?";
            return describe is not null && service.Resolve(FileIdOf(action)) is { } r ? describe(r, action) : null;
        }

        public Task<ActionResult> ExecuteAsync(ActionExecutionContext context, CancellationToken ct)
        {
            if (!service.Folders.Options.AllowChanges)
                return Task.FromResult(ActionResult.Denied("Le modifiche ai file sono spente: le puoi accendere in Aurora OS → File → Cartelle autorizzate"));
            try
            {
                var change = run(service, context.Action);
                var data = change.NewId is { } id ? new JsonObject { ["id"] = id } : null;
                if (!change.Ok) return Task.FromResult(ActionResult.Fail(change.Message));
                var done = ActionResult.Ok(change.Message, data);
                // Rename, move and copy are kept by the service; a file in the Recycle Bin is restored from Windows.
                if (descriptor.Type is "files.rename" or "files.move" or "files.copy") done = done.WithUndo(() =>
                {
                    var back = service.UndoLast();
                    return back.Ok ? ActionResult.Ok(back.Message) : ActionResult.Fail(back.Message);
                });
                return Task.FromResult(done);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return Task.FromResult(ActionResult.Fail(e is UnauthorizedAccessException ? "Windows non mi dà il permesso su quel file" : "Il file è in uso o non si può modificare adesso"));
            }
        }
    }

    /// <summary>Authorises a well-known folder (Documenti, Desktop, Download, Immagini, Musica, Video) or one inside the user folder. Critical.</summary>
    private sealed class AuthorizeHandler(FileSearchService service) : IActionHandler
    {
        public ActionTypeDescriptor Descriptor { get; } = new()
        {
            Type = "files.authorize_folder", Title = "Authorise a folder for search", Category = "files", Risk = RiskLevel.Critical,
            Description = "Adds a folder to the ones file search may read: Documenti, Desktop, Download, Immagini, Musica, Video, or a folder inside " +
                          "the user folder given relative to it (e.g. 'Progetti'). Always asks confirmation.",
            RequiredPermissions = new[] { P.FilesIndex }, AiToolName = "authorize_search_folder",
            Parameters = new[] { Builtin.Str("folder", "Documenti, Desktop, Download, Immagini, Musica, Video, or a folder inside the user folder", maxLength: 120) },
        };

        public string? DescribeConfirmation(ActionDefinition action) =>
            Known(action.Parameters["folder"]?.ToString() ?? "") is { } f ? $"Autorizzare la ricerca nella cartella «{f.Name}» e nelle sue sottocartelle? Il contenuto viene letto solo su questo PC." : null;

        public IEnumerable<string> Validate(ActionDefinition action) =>
            Known(action.Parameters["folder"]?.ToString() ?? "") is null ? new[] { "Folder not found: use Documenti, Desktop, Download, Immagini, Musica, Video or a folder inside the user folder" } : Array.Empty<string>();

        public Task<ActionResult> ExecuteAsync(ActionExecutionContext context, CancellationToken ct)
        {
            if (Known(context.RequireString("folder")) is not { } f) return Task.FromResult(ActionResult.Fail("Cartella non trovata"));
            try
            {
                var added = service.Folders.Add(f.Path, f.Name);
                return Task.FromResult(ActionResult.Ok($"«{added.Name}» autorizzata: la sto indicizzando sul PC"));
            }
            catch (ArgumentException e) { return Task.FromResult(ActionResult.Fail(e.Message)); }
        }

        internal static (string Name, string Path)? Known(string folder)
        {
            var key = TextMatch.Norm(folder);
            var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            (string, string)? special = key switch
            {
                "documenti" or "documents" or "i documenti" => ("Documenti", Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)),
                "desktop" or "scrivania" => ("Desktop", Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)),
                "download" or "downloads" or "scaricati" => ("Download", Path.Combine(profile, "Downloads")),
                "immagini" or "foto" or "pictures" => ("Immagini", Environment.GetFolderPath(Environment.SpecialFolder.MyPictures)),
                "musica" or "music" => ("Musica", Environment.GetFolderPath(Environment.SpecialFolder.MyMusic)),
                "video" or "videos" => ("Video", Environment.GetFolderPath(Environment.SpecialFolder.MyVideos)),
                _ => null,
            };
            if (special is { } s) return s.Item2.Length > 0 && Directory.Exists(s.Item2) ? s : null;
            if (profile.Length == 0 || Path.IsPathRooted(folder) || folder.Contains("..", StringComparison.Ordinal)) return null;
            var full = SearchFolderStore.Normalize(Path.Combine(profile, folder.Replace('/', Path.DirectorySeparatorChar)));
            return SearchFolderStore.IsInside(full, profile) && Directory.Exists(full) ? (Path.GetFileName(full), full) : null;
        }
    }
}
