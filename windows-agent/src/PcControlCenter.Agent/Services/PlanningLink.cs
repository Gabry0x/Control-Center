using System.Text.Json.Nodes;
using PcControlCenter.Core.Actions;
using PcControlCenter.Core.Planning;
using PcControlCenter.Core.Platform;

namespace PcControlCenter.Agent.Services;

/// <summary>
/// Gives the planning service the hands of the PC: actions run as the user's own (they are only run after "vai").
/// On the server the windows, files and apps belong to the main PC, so they are asked through the same actions.
/// </summary>
public static class PlanningLink
{
    public static void Connect(PlanningService planning, ActionEngine engine, bool onServer)
    {
        planning.Run = (action, ct) => RunAsync(engine, action, ct);
        if (!onServer) return;
        planning.ListWindows = async ct =>
        {
            var r = await RunAsync(engine, new ActionDefinition { Type = "window.list" }, ct);
            return r.IsSuccess && r.Data is JsonArray list
                ? list.Select(w => new WindowInfo(0, 0, w?["app"]?.ToString() ?? "", w?["title"]?.ToString() ?? "", false, false)).Where(w => w.ProcessName.Length > 0).ToList()
                : new List<WindowInfo>();
        };
        planning.CloseRemote = (process, ct) =>
            RunAsync(engine, new ActionDefinition { Type = "window.manage", Parameters = new JsonObject { ["application"] = process, ["command"] = "close" } }, ct);
        planning.FindFiles = async (words, ct) => (await FilesAsync(engine, words, ct))
            .Where(f => f.Name.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) || f.Name.EndsWith(".docx", StringComparison.OrdinalIgnoreCase)).Take(3).ToList();
        planning.FindMaterial = async (name, ct) => (await FilesAsync(engine, name, ct)).FirstOrDefault() ?? new PlanMaterial { Name = name };
    }

    private static async Task<List<PlanMaterial>> FilesAsync(ActionEngine engine, string words, CancellationToken ct)
    {
        var r = await RunAsync(engine, new ActionDefinition { Type = "files.search", Parameters = new JsonObject { ["query"] = words.Length > 200 ? words[..200] : words } }, ct);
        if (!r.IsSuccess || r.Data is not JsonArray list) return new();
        return list.Where(f => f?["id"] is not null && f["name"] is not null)
            .Select(f => new PlanMaterial { Name = f!["name"]!.ToString(), Found = true, FileId = long.TryParse(f["id"]!.ToString(), out var id) ? id : null, Where = "nei tuoi file" }).ToList();
    }

    private static async Task<ActionResult> RunAsync(ActionEngine engine, ActionDefinition wanted, CancellationToken ct)
    {
        var action = new ActionDefinition { Id = "plan_" + Guid.NewGuid().ToString("N")[..8], Type = wanted.Type, Name = wanted.Type, Parameters = wanted.Parameters };
        var result = await engine.ExecuteAsync(new ActionRequest { Action = action, Source = ActionSource.User }, ct);
        if (result.Status == ActionStatus.ConfirmationRequired)
            result = await engine.ExecuteAsync(new ActionRequest { Action = action, Source = ActionSource.User, ConfirmationToken = result.ConfirmationToken }, ct);
        return result;
    }
}
