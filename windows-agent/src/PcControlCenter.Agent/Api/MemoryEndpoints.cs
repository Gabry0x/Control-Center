using PcControlCenter.Core.Jarvis;

namespace PcControlCenter.Agent.Api;

/// <summary>
/// Memoria (Aurora OS): Aurora's notes in the memory folder, browsed, searched, edited, linked and reviewed from the app.
/// Ids are paths inside the memory folder, never full paths. These calls are not actions, so note text never reaches
/// the audit log.
/// </summary>
public static class MemoryEndpoints
{
    public sealed record NoteRequest(string? Id, string? Title, string? Text, string? Area, string? Status, DateTime? Expires);

    public static void Map(RouteGroupBuilder secured)
    {
        secured.MapGet("/memory/notes", async (string? q, string? area, string? filter, JarvisAssistant jarvis, CancellationToken ct) =>
        {
            if (jarvis.Notes is not { } notes) return Results.NotFound(new { error = "La memoria di Aurora non è attiva" });
            var a = string.IsNullOrWhiteSpace(area) ? null : AuroraNotes.NormalizeArea(area);
            IEnumerable<(AuroraNote Note, string Excerpt)> list = filter == "review"
                ? notes.ToReview().Select(n => (n, Short(n.Text)))
                : !string.IsNullOrWhiteSpace(q)
                    ? (jarvis.NotesByMeaning is { } meaning
                        ? await meaning.SearchAsync(q.Trim(), 100, excerptChars: 220, area: a, ct: ct)
                        : notes.Search(q.Trim(), 100, excerptChars: 220, area: a)).Select(h => (h.Note, h.Excerpt))
                    : notes.All().Select(n => (n, Short(n.Text)));
            if (a is not null) list = list.Where(x => x.Note.Area == a);
            return Results.Ok(new
            {
                notes = list.Take(200).Select(x => Row(notes, x.Note, x.Excerpt)),
                status = Status(notes),
            });
        });

        secured.MapGet("/memory/graph", (JarvisAssistant jarvis) =>
        {
            if (jarvis.Notes is not { } notes) return Results.NotFound(new { error = "La memoria di Aurora non è attiva" });
            var (all, edges) = notes.Graph();
            return Results.Ok(new
            {
                nodes = all.Select(n => new { id = notes.IdOf(n), title = n.Title, area = n.Area, profile = AuroraNotes.IsProfile(n) }),
                edges = edges.Select(e => new[] { e.From, e.To }),
            });
        });

        secured.MapGet("/memory/note", (string id, JarvisAssistant jarvis) =>
        {
            if (jarvis.Notes is not { } notes) return Results.NotFound(new { error = "La memoria di Aurora non è attiva" });
            return notes.ById(id) is { } n ? Results.Ok(Full(notes, n)) : Results.NotFound(new { error = "La nota non c'è più" });
        });

        secured.MapPut("/memory/note", (NoteRequest body, JarvisAssistant jarvis) =>
        {
            if (jarvis.Notes is not { } notes) return Results.NotFound(new { error = "La memoria di Aurora non è attiva" });
            if (string.IsNullOrWhiteSpace(body.Title) || string.IsNullOrWhiteSpace(body.Text))
                return Results.BadRequest(new { error = "Servono un titolo e un testo" });
            try
            {
                var area = string.IsNullOrWhiteSpace(body.Area) ? null : body.Area;
                var status = string.IsNullOrWhiteSpace(body.Status) ? null : body.Status;
                return Results.Ok(Full(notes, notes.Edit(string.IsNullOrWhiteSpace(body.Id) ? null : body.Id, body.Title, body.Text, area, status, body.Expires)));
            }
            catch (ArgumentException e) { return Results.BadRequest(new { error = e.Message }); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return Results.Problem("Non riesco a scrivere nella cartella della memoria", statusCode: 503); }
        });

        secured.MapDelete("/memory/note", (string id, JarvisAssistant jarvis) =>
        {
            if (jarvis.Notes is not { } notes) return Results.NotFound(new { error = "La memoria di Aurora non è attiva" });
            return notes.DeleteById(id) ? Results.Ok(new { deleted = true, status = Status(notes) }) : Results.NotFound(new { error = "La nota non c'è più" });
        });

        secured.MapPost("/memory/note/confirm", (string id, JarvisAssistant jarvis) =>
        {
            if (jarvis.Notes is not { } notes) return Results.NotFound(new { error = "La memoria di Aurora non è attiva" });
            return notes.Confirm(id) is { } n ? Results.Ok(Full(notes, n)) : Results.NotFound(new { error = "La nota non c'è più" });
        });

        secured.MapPost("/memory/sync", (JarvisAssistant jarvis) =>
        {
            if (jarvis.Notes is not { } notes) return Results.NotFound(new { error = "La memoria di Aurora non è attiva" });
            notes.Sync();
            return Results.Ok(Status(notes));
        });
    }

    private static string Short(string text) => text.Length > 220 ? text[..220].TrimEnd() + "…" : text;

    private static object Row(AuroraNotes notes, AuroraNote n, string excerpt) => new
    {
        id = notes.IdOf(n), title = n.Title, area = n.Area, status = n.Status, expires = n.Expires?.ToString("yyyy-MM-dd"),
        learned = n.Learned, source = n.Source, updated = n.Updated, excerpt,
    };

    private static object Full(AuroraNotes notes, AuroraNote n)
    {
        var (links, back) = notes.Links(n);
        return new
        {
            id = notes.IdOf(n), title = n.Title, text = n.Text, area = n.Area, status = n.Status, expires = n.Expires?.ToString("yyyy-MM-dd"),
            learned = n.Learned, source = n.Source, updated = n.Updated,
            links = links.Select(l => new { id = notes.IdOf(l), title = l.Title }),
            backlinks = back.Select(l => new { id = notes.IdOf(l), title = l.Title }),
            missingLinks = AuroraNotes.LinkTitles(n.Text).Where(t => notes.Find(t) is null),
        };
    }

    /// <summary>State of the memory folder, without its path (the app shows it in Settings → Aurora → Memoria).</summary>
    private static object Status(AuroraNotes notes)
    {
        var s = notes.SyncStatus();
        var folder = s.Folder.Replace('\\', '/').ToLowerInvariant();
        return new
        {
            online = s.Online, count = s.Notes, pending = s.Pending, conflicts = s.Conflicts.Count, toReview = notes.ToReview().Count,
            synced = folder.Contains("google drive") || folder.Contains("googledrive") || folder.Contains("onedrive") || folder.Contains("/my drive") || folder.Contains("/il mio drive")
                ? (folder.Contains("onedrive") ? "OneDrive" : "Google Drive") : null,
            areas = new[] { AuroraNotes.General }.Concat(AuroraNotes.Areas),
        };
    }
}
