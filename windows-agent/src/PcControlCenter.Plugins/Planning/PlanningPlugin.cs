using PcControlCenter.Core.FileSearch;
using PcControlCenter.Core.Jarvis;
using System.Globalization;
using PcControlCenter.Core.Planning;
using PcControlCenter.Plugins.Google;

namespace PcControlCenter.Plugins.Planning;

/// <summary>
/// "Piani": study and work planning with Aurora. These tools only propose what changes several things or touches the PC
/// (see <see cref="PlanningService"/>): the user's "vai" runs it. Titles are private: they never reach the audit log.
/// </summary>
public sealed class PlanningPlugin(PlanningService planning) : BuiltinPlugin
{
    public const string PluginId = "com.pcc.planning";
    public PlanningService Service => planning;

    protected override string Id => PluginId;
    protected override string Name => "Piani";
    protected override string Description => "Plans study and work: timed blocks in the free time of your calendar, the PC prepared for each one, changes by talking. Aurora proposes, you say go.";
    protected override string Icon => "event_note";
    protected override string[] RequestedPermissions => new[] { P.ProjectsRead, P.ProjectsWrite };
    protected override string[] Platforms => new[] { "windows", "linux", "macos" };

    private static ParameterSpec Text(string name, string description, bool required = false, int max = 200) =>
        Builtin.Str(name, description, required, max) with { Private = true };

    private static ParameterSpec Items(string name, string description) => new() { Name = name, Kind = ParameterKind.StringList, Description = description, Private = true };
    private static ParameterSpec Minutes(string name, string description) => new() { Name = name, Kind = ParameterKind.Integer, Min = 5, Max = 6000, Description = description };

    protected override IEnumerable<IActionHandler> Build()
    {
        yield return new DelegateActionHandler(new ActionTypeDescriptor
        {
            Type = "planning.plan", Title = "Plan the work", Category = "planning", AiToolName = "make_plan", RequiredPermissions = new[] { P.ProjectsWrite },
            Description = "Plans something the user must do: timed blocks before the deadline in the calendar's free time, or a session starting now " +
                          "(available_minutes). Decide yourself the steps, their minutes, the apps, files and useful searches: do not ask unless the " +
                          "deadline is really unclear. Only proposes: read the result aloud and ask to go ahead.",
            Parameters = new[]
            {
                Text("title", "What it is, short (project name)", required: true, max: 80),
                Items("steps", "Steps in order, each 'title|minutes' (your estimate)"),
                Text("deadline", "YYYY-MM-DD or YYYY-MM-DDTHH:MM", max: 20),
                Minutes("available_minutes", "Only for a session starting now, e.g. 120"),
                new ParameterSpec { Name = "user_estimates", Kind = ParameterKind.Boolean, Description = "true if the user said the durations" },
                Items("materials", "Files or things needed, by name"),
                Items("apps", "Apps needed, e.g. word, excel, vscode"),
                Items("searches", "Up to 3 web searches to open when starting"),
            },
        }, async (ctx, ct) =>
        {
            var steps = ctx.GetStringList("steps").Select(s =>
            {
                var cut = s.LastIndexOf('|');
                return cut > 0 && int.TryParse(s[(cut + 1)..].Trim(), out var m) ? (s[..cut].Trim(), m) : (s.Trim(), 0);
            }).ToList();
            DateTime? deadline = null;
            if (ctx.GetString("deadline") is { Length: > 0 } d)
            {
                if (!DateTime.TryParse(d, CultureInfo.InvariantCulture, DateTimeStyles.None, out var at)) return ActionResult.Fail("Deadline not understood: use YYYY-MM-DD");
                deadline = at.TimeOfDay == TimeSpan.Zero ? at.AddHours(23).AddMinutes(59) : at;
            }
            return Result(await planning.ProposeAsync(new PlanRequest(ctx.RequireString("title"), steps, deadline, ctx.GetInt("available_minutes"),
                ctx.GetStringList("materials"), ctx.GetStringList("apps"), ctx.GetBool("user_estimates"), ctx.GetStringList("searches")), ct));
        });

        yield return new DelegateActionHandler(new ActionTypeDescriptor
        {
            Type = "planning.change", Title = "Change the plan", Category = "planning", AiToolName = "change_plan", RequiredPermissions = new[] { P.ProjectsWrite },
            Description = "Changes the plan when the user says so: done (finished a block), more_time/less_time (minutes), retime (start/end times or minutes, " +
                          "also of a proposal not yet confirmed), pause (minutes), resume, postpone (date), add (block = what, minutes), remove, replan, drop (whole plan). " +
                          "Also saves habits: always_keep apps, day_start, day_end, sundays, work_minutes and break_minutes (0 = no breaks), lunch_start/lunch_end.",
            Parameters = new[]
            {
                new ParameterSpec { Name = "action", Kind = ParameterKind.Enum, EnumValues = new[] { "done", "more_time", "less_time", "retime", "pause", "resume", "postpone", "add", "remove", "replan", "drop", "preferences" }, Required = true },
                Text("block", "Words of the block or plan; empty = the current one"),
                Minutes("minutes", "Extra or real minutes"),
                Text("date", "For postpone/retime: YYYY-MM-DD or YYYY-MM-DDTHH:MM", max: 20),
                Text("start", "For retime: HH:MM", max: 5), Text("end", "For retime: HH:MM", max: 5),
                new ParameterSpec { Name = "work_minutes", Kind = ParameterKind.Integer, Min = 10, Max = 240 },
                new ParameterSpec { Name = "break_minutes", Kind = ParameterKind.Integer, Min = 0, Max = 60 },
                Text("lunch_start", "HH:MM or none", max: 5), Text("lunch_end", "HH:MM or none", max: 5),
                Items("always_keep", "Apps never to close"),
                Text("day_start", "HH:MM", max: 5), Text("day_end", "HH:MM", max: 5),
                new ParameterSpec { Name = "sundays", Kind = ParameterKind.Boolean },
            },
        }, async (ctx, ct) =>
        {
            var action = ctx.RequireString("action");
            if (action == "preferences")
                return Result(planning.Preferences(ctx.GetStringList("always_keep"), ctx.GetString("day_start"), ctx.GetString("day_end"),
                    ctx.Parameters["sundays"] is null ? null : ctx.GetBool("sundays"), ctx.GetInt("work_minutes"), ctx.GetInt("break_minutes"),
                    ctx.GetString("lunch_start"), ctx.GetString("lunch_end")));
            DateTime? date = DateTime.TryParse(ctx.GetString("date"), CultureInfo.InvariantCulture, DateTimeStyles.None, out var at) ? at : null;
            return Result(await planning.ChangeAsync(new PlanChange(action, ctx.GetString("block"), ctx.GetInt("minutes"), date, Clock(ctx.GetString("start")), Clock(ctx.GetString("end"))), ct));
        });

        yield return new DelegateActionHandler(new ActionTypeDescriptor
        {
            Type = "planning.next", Title = "What now", Category = "planning", ReadOnly = true, AiToolName = "plan_status", RequiredPermissions = new[] { P.ProjectsRead },
            Description = "What to work on now, what is late and which deadlines are at risk (priorities).",
        }, async (_, ct) => Result(await planning.NextAsync(ct)));

        yield return new DelegateActionHandler(new ActionTypeDescriptor
        {
            Type = "planning.session", Title = "Start or stop working", Category = "planning", AiToolName = "work_session", RequiredPermissions = new[] { P.ProjectsWrite },
            Description = "start: prepares the PC for a block or a project by name, also to switch from another (opens what is needed, closes the rest; minutes = how long). stop: the user wants to stop (note = where they got to). " +
                          "restore: reopens what was closed. Always only proposes; to change the list call it again with keep/close/apps.",
            Parameters = new[]
            {
                new ParameterSpec { Name = "action", Kind = ParameterKind.Enum, EnumValues = new[] { "start", "stop", "restore" }, Required = true },
                Text("block", "Words of the block or project; empty = the current one"),
                Minutes("minutes", "For start: how long, if the user said it"),
                Items("keep", "Apps to leave open"), Items("close", "Apps to close too"), Items("apps", "Apps to open too"),
                Text("note", "For stop: where the user got to", max: 300),
            },
        }, async (ctx, ct) => Result(ctx.RequireString("action") switch
        {
            "stop" => planning.ProposeStop(ctx.GetString("note")),
            "restore" => planning.ProposeRestore(),
            _ => await planning.ProposeStartAsync(ctx.GetString("block"), ctx.GetStringList("keep"), ctx.GetStringList("close"), ctx.GetStringList("apps"), ct, ctx.GetInt("minutes")),
        }));
    }

    private static TimeSpan? Clock(string? text) =>
        TimeSpan.TryParse(text, CultureInfo.InvariantCulture, out var t) && t >= TimeSpan.Zero && t < TimeSpan.FromHours(24) ? t : null;

    private static ActionResult Result(PlanReply r)
    {
        if (!r.Ok) return ActionResult.Fail(r.Say);
        if (!r.Staged) return ActionResult.Ok(r.Say, r.Data);
        var data = r.Data ?? new JsonObject();
        data["awaiting_confirmation"] = true;
        return ActionResult.Ok($"NOT DONE YET: proposed and waiting for the user's yes. Say this briefly and ask: \"{r.Say}\". The system does it only when the user answers yes (\"vai\").", data);
    }
}

/// <summary>The plan's blocks in the user's Google Calendar (their own private events: no invitations).</summary>
public sealed class GooglePlanCalendar(GoogleApi api, TimeProvider time) : IPlanCalendar
{
    private string Events => api.Account.ApiBase + "/calendar/v3/calendars/primary/events";
    private TimeZoneInfo Tz => time.LocalTimeZone;

    public bool Connected => api.Account.IsConnected;

    public async Task<IReadOnlyList<(DateTime Start, DateTime End, string? Id)>> BusyAsync(DateTime from, DateTime to, CancellationToken ct)
    {
        var list = new List<(DateTime, DateTime, string?)>();
        string? page = null;
        for (var i = 0; i < 4; i++)
        {
            var url = $"{Events}?{GoogleApi.Query(("timeMin", GoogleTime.Rfc3339(Local(from))), ("timeMax", GoogleTime.Rfc3339(Local(to))), ("singleEvents", "true"),
                ("orderBy", "startTime"), ("maxResults", "250"), ("pageToken", page))}";
            var json = await api.GetAsync(url, ct);
            foreach (var item in json["items"] as JsonArray ?? new JsonArray())
            {
                var e = CalendarEvent.Parse(item!, Tz);
                if (e.Status != "cancelled" && e.BlocksTime) list.Add((e.Start.DateTime, e.End.DateTime, e.Id));
            }
            if ((page = json["nextPageToken"]?.ToString()) is null) break;
        }
        return list;
    }

    private DateTimeOffset Local(DateTime t) => GoogleTime.Local(t, Tz);

    private JsonObject Body(string title, DateTime start, DateTime end)
    {
        var zone = CalendarWriteTools.IanaId(Tz);
        return new JsonObject
        {
            ["summary"] = title,
            ["start"] = new JsonObject { ["dateTime"] = GoogleTime.Rfc3339(Local(start)), ["timeZone"] = zone },
            ["end"] = new JsonObject { ["dateTime"] = GoogleTime.Rfc3339(Local(end)), ["timeZone"] = zone },
        };
    }

    public async Task<string?> CreateAsync(string title, DateTime start, DateTime end, string description, CancellationToken ct)
    {
        var body = Body(title, start, end);
        body["description"] = description;
        return (await api.PostAsync($"{Events}?sendUpdates=none", body, ct))["id"]?.ToString();
    }

    public Task MoveAsync(string id, string title, DateTime start, DateTime end, CancellationToken ct) =>
        api.SendJsonAsync(HttpMethod.Patch, $"{Events}/{Uri.EscapeDataString(id)}?sendUpdates=none", Body(title, start, end), ct);

    public Task DeleteAsync(string id, CancellationToken ct) => api.SendJsonAsync(HttpMethod.Delete, $"{Events}/{Uri.EscapeDataString(id)}?sendUpdates=none", null, ct);
}

/// <summary>The reminders and timers of the plan, the same that ring on the PC and arrive on the phone.</summary>
public sealed class PlanReminders(Notifications.ReminderStore reminders, TimeProvider time) : IPlanTimers
{
    public string? Set(string text, DateTime at, bool timer)
    {
        try { return reminders.Add(text, GoogleTime.Local(at, time.LocalTimeZone), timer).Id; }
        catch (InvalidOperationException) { return null; } // too many reminders: the plan goes on without this one
    }

    public void Cancel(string id) => reminders.Remove(id);
}

/// <summary>The materials of a plan: files in the authorised folders (also by meaning, with EmbeddingGemma) and Aurora's notes.</summary>
public static class PlanMaterials
{
    public static async Task<IReadOnlyList<PlanMaterial>> FilesAsync(FileSearchService files, string words, CancellationToken ct)
    {
        try
        {
            var hits = await files.SearchAsync(words, null, null, 12, ct);
            // Documents first (the PDFs of the work), never pictures or programs.
            return hits.Where(h => Documents.Contains(h.File.Extension.TrimStart('.').ToLowerInvariant()))
                .OrderByDescending(h => h.File.Extension.TrimStart('.').Equals("pdf", StringComparison.OrdinalIgnoreCase))
                .Take(3).Select(Material).ToList();
        }
        catch (Exception e) when (e is not OperationCanceledException) { return Array.Empty<PlanMaterial>(); }
    }

    public static async Task<PlanMaterial> FindAsync(FileSearchService files, AuroraNotes? notes, string name, CancellationToken ct)
    {
        try
        {
            if ((await files.SearchAsync(name, null, null, 3, ct)).FirstOrDefault() is { } hit) return Material(hit);
            if (notes?.Search(name, 1, minScore: 1).Count > 0) return new PlanMaterial { Name = name, Found = true, Where = "in Memoria" };
        }
        catch (Exception e) when (e is not OperationCanceledException) { /* not found */ }
        return new PlanMaterial { Name = name };
    }

    private static readonly HashSet<string> Documents = new(StringComparer.Ordinal) { "pdf", "docx", "doc", "odt", "pptx", "ppt", "xlsx", "xls", "csv", "txt", "md" };

    private static PlanMaterial Material(FileHit h) => new() { Name = h.File.Name, Found = true, FileId = h.File.Id, Where = "nei tuoi file" };
}
