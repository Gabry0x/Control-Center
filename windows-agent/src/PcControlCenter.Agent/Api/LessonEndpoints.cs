using PcControlCenter.Core.Lessons;
using PcControlCenter.Plugins.Lessons;

namespace PcControlCenter.Agent.Api;

/// <summary>"Lezioni" for the app: list, make, read, ask a doubt, answer the quiz, keep the model warm, delete.</summary>
public static class LessonEndpoints
{
    public sealed record NewLesson(string? Topic, int? Cards, bool? Classmate, long? FileId, bool Cloud = false, string? Image = null, bool Circuit = false);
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
            // A circuit to explain: a photo sent by the app, or a picture already on the PC.
            byte[]? picture = null;
            if (body.Image is { Length: > 0 } image)
            {
                try { picture = Convert.FromBase64String(image); }
                catch (FormatException) { return Results.BadRequest(new { error = "Foto non valida" }); }
            }
            else if (body.Circuit && body.FileId is { } photo)
                picture = lessons.Documents.ReadPicture(photo)?.Picture ?? throw new ArgumentException("Quel file non è una foto che posso leggere");
            var doc = picture is null && body.FileId is { } file ? lessons.Documents.Read(file) : null;
            if (picture is null && body.FileId is not null && doc is null) return Results.BadRequest(new { error = "Non riesco a leggere quel file" });
            var topic = string.IsNullOrWhiteSpace(body.Topic) ? doc?.Name ?? "" : body.Topic;
            var l = lessons.Service.Start(new LessonRequest(topic, body.Cards ?? LessonService.DefaultCards, body.Classmate ?? true, doc, body.Cloud) { CircuitPicture = picture });
            return Results.Ok(new { l.Id });
        }));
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
