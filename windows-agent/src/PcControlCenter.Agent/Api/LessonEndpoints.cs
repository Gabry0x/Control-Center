using Microsoft.AspNetCore.Mvc;
using PcControlCenter.Core.Documents;
using PcControlCenter.Core.FileSearch;
using PcControlCenter.Core.Lessons;
using PcControlCenter.Plugins.Lessons;

namespace PcControlCenter.Agent.Api;

/// <summary>"Lezioni" for the app: list, make, read, ask a doubt, answer the quiz, keep the model warm, delete.</summary>
public static class LessonEndpoints
{
    public sealed record NewLesson(string? Topic, int? Cards, bool? Classmate, long? FileId, bool Cloud = false, string? Image = null, string? File = null, string? Name = null);

    /// <summary>A file sent by the app to be explained.</summary>
    public const int MaxUploadBytes = 8 * 1024 * 1024;
    public sealed record Doubt(int Card, string? Question, bool Cloud = false);
    public sealed record QuizAnswer(int Question, int Choice);
    public sealed record QuizAnswers(List<QuizAnswer>? Answers);

    public static void Map(RouteGroupBuilder secured)
    {
        secured.MapGet("/lessons", (LessonsPlugin lessons) => Run(() => Results.Ok(new
        {
            items = lessons.Service.All().Select(l => new { l.Id, l.Title, l.State, l.Error, l.Model, l.Done, l.Total, l.Private, l.Created, cards = l.Cards.Count, questions = l.Quiz.Count, l.Score }),
            due = lessons.Service.Store.Due(),
        })));
        secured.MapGet("/lessons/{id}", (string id, LessonsPlugin lessons) => Run(() =>
            lessons.Service.Store.Get(id) is { } l ? Results.Ok(lessons.Service.Settle(l)) : Gone()));
        secured.MapPost("/lessons", (NewLesson body, LessonsPlugin lessons) => Run(() =>
        {
            byte[]? picture = null;
            DocumentText? doc = null;
            if (body.Image is { Length: > 0 } image) picture = Decode(image);
            else if (body.File is { Length: > 0 } file) doc = FromUpload(body.Name ?? "file.txt", Decode(file));
            else if (body.FileId is { } id)
            {
                // A file of the PC: a photo is looked at, a document is read.
                picture = lessons.Documents.ReadPicture(id)?.Picture;
                if (picture is null) doc = lessons.Documents.Read(id) ?? throw new ArgumentException("Non riesco a leggere quel file");
            }
            var topic = string.IsNullOrWhiteSpace(body.Topic) ? doc?.Name ?? "" : body.Topic;
            var l = lessons.Service.Start(new LessonRequest(topic, body.Cards ?? LessonService.DefaultCards, body.Classmate ?? true, doc, body.Cloud) { Picture = picture });
            return Results.Ok(new { l.Id });
        })).WithMetadata(new RequestSizeLimitAttribute(MaxUploadBytes * 4 / 3 + 64 * 1024));
        secured.MapGet("/lessons/{id}/picture", (string id, LessonsPlugin lessons) => Run(() =>
            lessons.Service.Store.Picture(id) is { } jpeg ? Results.Ok(new { jpeg = Convert.ToBase64String(jpeg) }) : Gone()));
        secured.MapPost("/lessons/{id}/ask", async (string id, Doubt body, LessonsPlugin lessons, CancellationToken ct) =>
        {
            try { return Results.Ok(new { slide = await lessons.Service.AskAsync(id, body.Card, body.Question ?? "", body.Cloud, ct) }); }
            catch (ArgumentException e) { return Results.BadRequest(new { error = e.Message }); }
            catch (InvalidOperationException e) { return Results.Json(new { error = e.Message }, statusCode: 503); }
            catch (Exception e) when (e is HttpRequestException or OperationCanceledException or PcControlCenter.Core.Jarvis.LlmException)
            {
                return Results.Json(new { error = "Il modello non ha risposto" }, statusCode: 503);
            }
        });
        secured.MapPost("/lessons/{id}/quiz", (string id, QuizAnswers body, LessonsPlugin lessons) => Run(() =>
            Results.Ok(new { right = lessons.Service.Store.Answer(id, (body.Answers ?? new()).Select(a => (a.Question, a.Choice)).ToList()) })));
        secured.MapPost("/lessons/warm", async (LessonsPlugin lessons, CancellationToken ct) =>
        {
            try { await lessons.Service.KeepWarmAsync(ct); }
            catch (Exception e) when (e is HttpRequestException or OperationCanceledException or InvalidOperationException) { }
            return Results.Ok(new { ok = true });
        });
        secured.MapDelete("/lessons/{id}", (string id, LessonsPlugin lessons) => Run(() => lessons.Service.Store.Delete(id) ? Results.Ok(new { deleted = true }) : Gone()));
    }

    private static byte[] Decode(string base64)
    {
        if (base64.Length > MaxUploadBytes * 4L / 3 + 4) throw new ArgumentException("Il file è troppo grande (massimo 8 MB)");
        try { return Convert.FromBase64String(base64); }
        catch (FormatException) { throw new ArgumentException("File non valido"); }
    }

    /// <summary>The text of an uploaded document: written to a temporary file only long enough to read it.</summary>
    public static DocumentText FromUpload(string name, byte[] bytes)
    {
        var extension = Path.GetExtension(name).ToLowerInvariant();
        if (!TextExtractor.CanRead(extension)) throw new ArgumentException("Posso spiegare foto, PDF, Word, PowerPoint, Excel e file di testo");
        var temp = Path.Combine(Path.GetTempPath(), "pcc-lesson-" + Guid.NewGuid().ToString("N") + extension);
        try
        {
            System.IO.File.WriteAllBytes(temp, bytes);
            var text = TextExtractor.Extract(temp, DocumentService.MaxDocumentChars);
            if (string.IsNullOrWhiteSpace(text)) throw new ArgumentException("In quel file non trovo testo: se è una scansione, mandami la foto della pagina");
            var shown = Path.GetFileName(name.Replace('\\', '/'));
            return new DocumentText(0, shown.Length > 120 ? shown[^120..] : shown, "dal telefono", text, Math.Max(1, text.Length / 2200));
        }
        finally
        {
            try { System.IO.File.Delete(temp); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    private static IResult Gone() => Results.NotFound(new { error = "Quella lezione non c'è più" });

    private static IResult Run(Func<IResult> work)
    {
        try { return work(); }
        catch (ArgumentException e) { return Results.BadRequest(new { error = e.Message }); }
        catch (InvalidOperationException e) { return Results.Json(new { error = e.Message }, statusCode: 503); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Results.Json(new { error = "Non riesco a leggere le lezioni" }, statusCode: 503);
        }
    }
}
