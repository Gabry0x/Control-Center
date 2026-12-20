using PcControlCenter.Core.Documents;
using System.Globalization;
using PcControlCenter.Core.FileSearch;

namespace PcControlCenter.Agent.Api;

/// <summary>
/// File search for the app: authorised folders (add, remove, index state), switches, search with the matching text
/// (shown only to the paired app, never to the AI) and a folder picker. Opening and changing files are the actions
/// <c>files.*</c>, with permissions, confirmation and audit like every action.
/// </summary>
public static class FileSearchEndpoints
{
    public sealed record AddFolderRequest(string Path, string? Name);

    public static void Map(RouteGroupBuilder secured)
    {
        secured.MapGet("/files/folders", (FileSearchService s) => Results.Ok(Folders(s)));

        secured.MapPost("/files/folders", (AddFolderRequest body, FileSearchService s) =>
        {
            try { s.Folders.Add(body.Path, body.Name); return Results.Ok(Folders(s)); }
            catch (ArgumentException ex) { return Results.BadRequest(new { error = ex.Message }); }
        });

        secured.MapDelete("/files/folders/{id}", (string id, FileSearchService s) =>
            s.Folders.Remove(id) ? Results.Ok(Folders(s)) : Results.NotFound(new { error = "No such folder" }));

        secured.MapPut("/files/options", (FileSearchOptions body, FileSearchService s) =>
        {
            s.SetOptions(body);
            s.Request(null);
            return Results.Ok(Folders(s));
        });

        secured.MapPost("/files/reindex", (FileSearchService s) =>
        {
            s.Request(null);
            return Results.Ok(Folders(s));
        });

        secured.MapGet("/files/search", async (string? q, string? kind, int? days, int? max, FileSearchService s, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(q)) return Results.Ok(Array.Empty<object>());
            var folders = s.Folders.Folders.ToDictionary(f => f.Id);
            var since = days is > 0 ? DateTimeOffset.UtcNow.AddDays(-days.Value) : (DateTimeOffset?)null;
            var hits = await s.SearchAsync(q, string.IsNullOrWhiteSpace(kind) ? null : kind, since, Math.Clamp(max ?? 30, 1, 50), ct);
            return Results.Ok(hits.Where(h => folders.ContainsKey(h.File.FolderId)).Select(h => new
            {
                id = h.File.Id, name = h.File.Name, place = FileSearchService.Place(folders[h.File.FolderId], h.File),
                extension = h.File.Extension, size = h.File.Size, modified = h.File.Modified,
                foundIn = h.BySense ? "meaning" : h.InName && h.InText ? "name+text" : h.InText ? "text" : "name", snippet = h.Snippet,
                picture = ImagePrep.IsReadable(h.File.Extension),
            }));
        });

        // Files that look like / mean the same as one file (stored vectors only: no model is loaded).
        secured.MapGet("/files/{id:long}/similar", (long id, string? kind, int? max, FileSearchService s) =>
        {
            if (s.Resolve(id) is null) return Results.NotFound(new { error = "File not found" });
            var folders = s.Folders.Folders.ToDictionary(f => f.Id);
            return Results.Ok(s.Similar(id, string.IsNullOrWhiteSpace(kind) ? null : kind, Math.Clamp(max ?? 24, 1, 50))
                .Where(h => folders.ContainsKey(h.File.FolderId)).Select(h => new
                {
                    id = h.File.Id, name = h.File.Name, place = FileSearchService.Place(folders[h.File.FolderId], h.File),
                    extension = h.File.Extension, size = h.File.Size, modified = h.File.Modified, foundIn = "meaning", snippet = (string?)null,
                    picture = ImagePrep.IsReadable(h.File.Extension),
                }));
        });

        // A small preview of a found picture for the paired app: made in memory, never stored, only files of authorised folders.
        // As JSON with base64, like the application icons (the app's HTTP client reads text).
        secured.MapGet("/files/{id:long}/thumbnail", async (long id, FileSearchService s, HttpContext http, CancellationToken ct) =>
        {
            if (s.Resolve(id) is not { } r || !ImagePrep.IsReadable(r.File.Extension)) return Results.NotFound(new { error = "No preview" });
            var jpeg = await Task.Run(() => ImagePrep.Thumbnail(r.FullPath), ct);
            if (jpeg is null) return Results.NotFound(new { error = "No preview" });
            http.Response.Headers.CacheControl = "private, no-store";
            return Results.Ok(new { jpeg = Convert.ToBase64String(jpeg) });
        });

        // Search by meaning (EmbeddingGemma on this PC): on/off, model present, how many files can be found by meaning.
        secured.MapGet("/files/meaning", async (FileSearchService s, PcControlCenter.Plugins.Documents.DocumentsPlugin docs, CancellationToken ct) =>
            Results.Ok(await Meaning(s, docs, ct)));

        // Downloads EmbeddingGemma into the local Ollama: text-only EmbeddingGemma 2 (about 0.35 GB) or, with
        // ?which=images, the multimodal 740M (about 1.3 GB) for search in pictures; progress in GET /files/meaning.
        secured.MapPost("/files/meaning/pull", async (string? which, FileSearchService s, PcControlCenter.Plugins.Documents.DocumentsPlugin docs, CancellationToken ct) =>
        {
            docs.Local.StartPull(which == "images" ? docs.Local.ImageEmbeddingModel : docs.Local.EmbeddingModel);
            return Results.Ok(await Meaning(s, docs, ct));
        });

        secured.MapGet("/files/browse", (string? path) =>
        {
            if (string.IsNullOrWhiteSpace(path)) return Results.Ok(new { path = (string?)null, parent = (string?)null, refusal = (string?)null, dirs = Roots() });
            if (!System.IO.Path.IsPathFullyQualified(path) || !Directory.Exists(path)) return Results.NotFound(new { error = "Folder not found" });
            var full = SearchFolderStore.Normalize(path);
            var options = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint };
            var dirs = new DirectoryInfo(full).EnumerateDirectories("*", options).Where(d => !d.Name.StartsWith('.'))
                .OrderBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase).Take(500).Select(d => new { name = d.Name, path = d.FullName }).ToList();
            var parent = Directory.GetParent(full)?.FullName;
            return Results.Ok(new { path = full, parent, refusal = SearchFolderStore.Refusal(full), dirs });
        });
    }

    private static async Task<object> Meaning(FileSearchService s, PcControlCenter.Plugins.Documents.DocumentsPlugin docs, CancellationToken ct)
    {
        var o = await docs.Local.StatusAsync(ct);
        string text = docs.Local.EmbeddingModel, image = docs.Local.ImageEmbeddingModel;
        if (s.Embedder is PcControlCenter.Core.FileSearch.OllamaEmbedder oe && (o.Pulling == text || o.Pulling == image) && o.PullPercent == 100) oe.Refresh();
        var m = await s.MeaningStatusAsync(ct);
        if (m.Enabled && m.ModelReady && (m.WithVector < m.Files || m.PicturesOn && m.PicturesSeen < m.Pictures)) s.WakeEmbedder();
        var mine = o.Pulling == text;
        var mineImages = o.Pulling == image;
        return new
        {
            enabled = m.Enabled, modelReady = m.ModelReady, model = m.Model, withVector = m.WithVector, files = m.Files,
            ollama = o.State != LocalModelState.NotInstalled,
            pullPercent = mine ? o.PullPercent : null, pullError = mine ? o.PullError : null,
            // Search in pictures (EmbeddingGemma 2 740M): switch, model, progress, waiting while a document is read.
            images = new
            {
                enabled = m.PicturesWanted, model = image, modelReady = o.Installed.Any(n => OllamaTextModel.Same(n, image)), active = m.PicturesOn,
                pictures = m.Pictures, seen = m.PicturesSeen, waitingForDocuments = m.WaitingForDocuments,
                pullPercent = mineImages ? o.PullPercent : null, pullError = mineImages ? o.PullError : null,
            },
        };
    }

    private static object Folders(FileSearchService s) => new
    {
        folders = s.Folders.Folders.Select(f =>
        {
            var st = s.Status(f.Id);
            return new
            {
                f.Id, f.Name, f.Path, f.AddedAt, state = st.State.ToString().ToLowerInvariant(), files = st.Files, processed = st.Processed,
                lastIndexed = st.LastIndexed, problem = st.Problem,
            };
        }),
        options = s.Folders.Options,
        indexBytes = s.SizeBytes(),
    };

    /// <summary>Where the picker starts: the user's usual folders, then the drives (a whole drive cannot be authorised).</summary>
    private static IEnumerable<object> Roots()
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var known = new (string Name, string Path)[]
        {
            ("Documenti", Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)),
            ("Desktop", Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)),
            ("Download", profile.Length > 0 ? System.IO.Path.Combine(profile, "Downloads") : ""),
            ("Immagini", Environment.GetFolderPath(Environment.SpecialFolder.MyPictures)),
            ("Musica", Environment.GetFolderPath(Environment.SpecialFolder.MyMusic)),
            ("Video", Environment.GetFolderPath(Environment.SpecialFolder.MyVideos)),
            ("Cartella utente", profile),
        };
        foreach (var (name, path) in known)
            if (path.Length > 0 && Directory.Exists(path)) yield return new { name, path };
        foreach (var d in DriveInfo.GetDrives().Where(d => d.IsReady && d.DriveType is DriveType.Fixed or DriveType.Removable))
            yield return new { name = string.Create(CultureInfo.InvariantCulture, $"Disco {d.Name.TrimEnd('\\', '/')}"), path = d.RootDirectory.FullName };
    }
}
