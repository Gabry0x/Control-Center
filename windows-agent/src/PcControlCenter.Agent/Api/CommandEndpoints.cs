using PcControlCenter.Core.Commands;

namespace PcControlCenter.Agent.Api;

public sealed record CommandPlanRequest(string? Text);
public sealed record CommandRunRequest(string? PlanId, string? ConfirmationToken);

/// <summary>
/// Universal command center: <c>/commands/plan</c> shows what a command will do (nothing runs), <c>/commands/run</c>
/// runs a shown plan through the Action Engine (confirmation like any action), plus history and suggestions.
/// The command text is not written to the diagnostics log; the history stays on this PC and is deletable via /storage.
/// </summary>
public static class CommandEndpoints
{
    public static void Map(RouteGroupBuilder secured)
    {
        secured.MapPost("/commands/plan", async (CommandPlanRequest input, CommandCenter center, CancellationToken ct) =>
            Results.Ok(await center.PlanAsync(input.Text ?? "", ct)));

        secured.MapPost("/commands/run", async (CommandRunRequest input, CommandCenter center, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(input.PlanId)) return Results.BadRequest(new { error = "planId is required" });
            return Results.Ok(await center.RunAsync(input.PlanId, input.ConfirmationToken, ct));
        });

        secured.MapGet("/commands/history", (int? limit, CommandCenter center) => Results.Ok(center.History.Recent(limit ?? 50)));
        secured.MapGet("/commands/suggest", (string? q, int? max, CommandCenter center) => Results.Ok(center.Suggest(q ?? "", Math.Clamp(max ?? 12, 1, 30))));
    }
}
