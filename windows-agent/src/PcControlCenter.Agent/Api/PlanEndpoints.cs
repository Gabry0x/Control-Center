using System.Globalization;
using PcControlCenter.Core.Planning;

namespace PcControlCenter.Agent.Api;

/// <summary>
/// Piani (Aurora OS): the plans, the session going on and the proposal waiting for "Vai". The app's buttons are the
/// user's own hand, so they work with no AI; what changes several things or touches the PC is still proposed first.
/// </summary>
public static class PlanEndpoints
{
    public sealed record ProposalRequest(string? Id);
    public sealed record ChangeRequest(string? Action, string? Block, int? Minutes, string? Date);
    public sealed record StartRequest(string? Block, string? Project = null, int? Minutes = null);

    public static void Map(RouteGroupBuilder secured)
    {
        secured.MapGet("/plans", (PlanningService planning, CancellationToken ct) => Run(async () => Results.Ok(await planning.StateAsync(ct))));

        secured.MapPost("/plans/confirm", (ProposalRequest body, PlanningService planning, CancellationToken ct) =>
            Run(async () => Reply(await planning.ConfirmAsync(body.Id, ct))));

        secured.MapPost("/plans/cancel", (PlanningService planning) => Run(() =>
        {
            planning.Cancel();
            return Task.FromResult(Results.Ok(new { say = "Annullato: non tocco niente.", ok = true }));
        }));

        secured.MapPost("/plans/change", (ChangeRequest body, PlanningService planning, CancellationToken ct) => Run(async () =>
        {
            DateTime? date = DateTime.TryParse(body.Date, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
            return Reply(await planning.ChangeAsync(new PlanChange(body.Action ?? "", body.Block, body.Minutes, date), ct));
        }));

        secured.MapPost("/plans/start", (StartRequest body, PlanningService planning, CancellationToken ct) =>
            Run(async () => Reply(await planning.ProposeStartAsync(body.Project ?? body.Block, ct: ct, minutes: body.Minutes))));

        secured.MapPost("/plans/stop", (PlanningService planning) => Run(() => Task.FromResult(Reply(planning.ProposeStop()))));
        secured.MapPost("/plans/restore", (PlanningService planning) => Run(() => Task.FromResult(Reply(planning.ProposeRestore()))));
    }

    private static IResult Reply(PlanReply r) => Results.Ok(new { say = r.Say, ok = r.Ok, proposal = r.Staged ? r.Data : null });

    private static async Task<IResult> Run(Func<Task<IResult>> work)
    {
        try { return await work(); }
        catch (ArgumentException e) { return Results.BadRequest(new { error = e.Message }); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Results.Json(new { error = "Non riesco a usare la cartella della memoria (è raggiungibile?)" }, statusCode: 503);
        }
    }
}
