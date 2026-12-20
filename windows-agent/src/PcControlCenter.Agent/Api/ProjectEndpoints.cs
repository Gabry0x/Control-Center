using PcControlCenter.Core.Projects;

namespace PcControlCenter.Agent.Api;

/// <summary>
/// Progetti (Aurora OS): the user's projects and tasks, changed directly by the user from the app. These calls are not
/// actions, so names and task titles never reach the audit log. Aurora changes projects only through actions that ask first.
/// </summary>
public static class ProjectEndpoints
{
    public sealed record ProjectRequest(string? Name, string? Description, string? Status, string? Deadline, string? Color, List<string>? Notes);
    public sealed record TaskRequest(string? Title, string? Due, string? Priority, string? Note, string? Source, bool? Done);
    public sealed record TasksRequest(List<TaskRequest>? Tasks);

    public static void Map(RouteGroupBuilder secured)
    {
        secured.MapGet("/projects", (ProjectStore store) => Run(() => Results.Ok(State(store))));

        secured.MapPost("/projects", (ProjectRequest body, ProjectStore store) => Run(() =>
        {
            var p = store.Create(body.Name ?? "", body.Description, body.Deadline, body.Color);
            if (body.Notes is { Count: > 0 }) p = store.Update(p.Id, notes: body.Notes);
            return Results.Ok(p);
        }));

        secured.MapPut("/projects/{id}", (string id, ProjectRequest body, ProjectStore store) =>
            Run(() => Results.Ok(store.Update(id, body.Name, body.Description, body.Status, body.Deadline, body.Color, body.Notes))));

        secured.MapDelete("/projects/{id}", (string id, ProjectStore store) =>
            Run(() => store.Delete(id) ? Results.Ok(new { deleted = true }) : Results.NotFound(new { error = "Il progetto non c'è più" })));

        // One or more tasks (the ones the user chose from a document's proposal come all together).
        secured.MapPost("/projects/{id}/tasks", (string id, TasksRequest body, ProjectStore store) => Run(() =>
        {
            if (body.Tasks is not { Count: > 0 } tasks) return Results.BadRequest(new { error = "Nessuna attività" });
            if (tasks.Count > 50) return Results.BadRequest(new { error = "Troppe attività insieme" });
            foreach (var t in tasks) store.AddTask(id, t.Title ?? "", t.Due, t.Priority, t.Note, t.Source);
            return Results.Ok(store.Get(id));
        }));

        secured.MapPut("/projects/{id}/tasks/{taskId}", (string id, string taskId, TaskRequest body, ProjectStore store) => Run(() =>
        {
            store.UpdateTask(id, taskId, body.Title, body.Due, body.Priority, body.Note, body.Done);
            return Results.Ok(store.Get(id));
        }));

        secured.MapDelete("/projects/{id}/tasks/{taskId}", (string id, string taskId, ProjectStore store) =>
            Run(() => store.DeleteTask(id, taskId) ? Results.Ok(store.Get(id)) : Results.NotFound(new { error = "L'attività non c'è più" })));
    }

    private static IResult Run(Func<IResult> work)
    {
        try { return work(); }
        catch (ArgumentException e) { return Results.BadRequest(new { error = e.Message }); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Results.Json(new { error = "Non riesco a usare la cartella della memoria (è raggiungibile?)" }, statusCode: 503);
        }
    }

    public static object State(ProjectStore store) => new
    {
        projects = store.All(),
        agenda = store.Agenda(7).Select(a => new
        {
            projectId = a.Project.Id, project = a.Project.Name, color = a.Project.Color, taskId = a.Task.Id, title = a.Task.Title,
            due = a.Task.Due, daysLeft = a.DaysLeft, priority = a.Task.Priority,
        }),
    };
}
