using PcControlCenter.Core.Projects;

namespace PcControlCenter.Plugins.Projects;

/// <summary>
/// "Progetti": projects and tasks in Aurora's memory folder. Reading is free; every change made through an action is
/// sensitive (Aurora asks the user first, showing exactly what changes) and removing a task is critical. Task titles,
/// names and notes are private parameters: they never reach the audit log.
/// </summary>
public sealed class ProjectsPlugin(ProjectStore store) : BuiltinPlugin
{
    public const string PluginId = "com.pcc.projects";
    public ProjectStore Store => store;

    protected override string Id => PluginId;
    protected override string Name => "Progetti";
    protected override string Description => "Your projects and their tasks, deadlines and priorities, saved in Aurora's memory folder. Aurora proposes, you confirm.";
    protected override string Icon => "checklist";
    protected override string[] RequestedPermissions => new[] { P.ProjectsRead, P.ProjectsWrite };
    protected override string[] Platforms => new[] { "windows", "linux", "macos" };

    private static readonly ParameterSpec ProjectParam = Builtin.Str("project", "Project name (or id)", maxLength: 120);
    private static readonly ParameterSpec TaskParam = Builtin.Str("task", "Task title words (or id)", maxLength: 200) with { Private = true };
    private static readonly ParameterSpec Due = Builtin.Str("due", "Due date YYYY-MM-DD", required: false, maxLength: 10);
    private static readonly ParameterSpec Priority = new() { Name = "priority", Kind = ParameterKind.Enum, EnumValues = new[] { ProjectStore.High, ProjectStore.Medium, ProjectStore.Low } };

    protected override IEnumerable<IActionHandler> Build()
    {
        yield return DelegateActionHandler.Sync(new ActionTypeDescriptor
        {
            Type = "projects.list", Title = "List projects", Category = "projects", ReadOnly = true,
            Description = "Lists the user's projects with open tasks and the next deadline.",
            RequiredPermissions = new[] { P.ProjectsRead }, AiToolName = "list_projects",
        }, _ =>
        {
            var all = store.All();
            var data = new JsonArray(all.Select(p => (JsonNode)new JsonObject
            {
                ["name"] = p.Name, ["status"] = p.Status, ["deadline"] = p.Deadline,
                ["open"] = p.Tasks.Count(t => !t.Done), ["done"] = p.Tasks.Count(t => t.Done),
                ["nextDue"] = p.Tasks.Where(t => !t.Done && t.Due is not null).Select(t => t.Due).Min(),
            }).ToArray());
            return ActionResult.Ok(all.Count == 0 ? "Nessun progetto ancora" : $"{all.Count} progetti", new JsonObject { ["projects"] = data });
        });

        yield return DelegateActionHandler.Sync(new ActionTypeDescriptor
        {
            Type = "projects.show", Title = "Show project", Category = "projects", ReadOnly = true,
            Description = "Shows one project: open tasks (due date, priority) and the last done ones.",
            RequiredPermissions = new[] { P.ProjectsRead }, AiToolName = "show_project", Parameters = new[] { ProjectParam },
        }, ctx =>
        {
            if (store.Find(ctx.RequireString("project")) is not { } p) return NotFound(ctx.RequireString("project"));
            return ActionResult.Ok($"«{p.Name}»: {p.Tasks.Count(t => !t.Done)} da fare, {p.Tasks.Count(t => t.Done)} fatte", Describe(p));
        });

        yield return DelegateActionHandler.Sync(new ActionTypeDescriptor
        {
            Type = "projects.agenda", Title = "What's due", Category = "projects", ReadOnly = true,
            Description = "Tasks of active projects that are late or due in the next days (default 7).",
            RequiredPermissions = new[] { P.ProjectsRead }, AiToolName = "project_agenda",
            Parameters = new[] { new ParameterSpec { Name = "days", Kind = ParameterKind.Integer, Min = 0, Max = 60, Default = 7 } },
        }, ctx =>
        {
            var items = store.Agenda(ctx.GetInt("days") ?? 7);
            var data = new JsonArray(items.Select(a => (JsonNode)new JsonObject
            {
                ["project"] = a.Project.Name, ["task"] = a.Task.Title, ["due"] = a.Task.Due, ["when"] = ProjectStore.When(a.DaysLeft), ["priority"] = a.Task.Priority,
            }).ToArray());
            var late = items.Count(a => a.DaysLeft < 0);
            return ActionResult.Ok(items.Count == 0 ? "Niente in scadenza" : $"{items.Count} attività in scadenza" + (late > 0 ? $", {late} in ritardo" : ""), new JsonObject { ["tasks"] = data });
        });

        yield return new Change(new ActionTypeDescriptor
        {
            Type = "projects.create", Title = "Create project", Category = "projects", Risk = RiskLevel.Sensitive,
            Description = "Creates a project (the user is asked first).",
            RequiredPermissions = new[] { P.ProjectsWrite }, AiToolName = "create_project",
            Parameters = new[]
            {
                Builtin.Str("name", "Project name", maxLength: 80),
                Builtin.Str("description", "Short description", required: false, maxLength: 1000) with { Private = true },
                Builtin.Str("deadline", "Final deadline YYYY-MM-DD", required: false, maxLength: 10),
            },
        }, a => $"Creare il progetto «{S(a, "name")}»" + (S(a, "deadline") is { Length: > 0 } d ? $" con consegna il {Italian(d)}" : "") + "?",
        _ => Array.Empty<string>(),
        ctx =>
        {
            var p = store.Create(ctx.RequireString("name"), ctx.GetString("description"), ctx.GetString("deadline"));
            return ActionResult.Ok($"Creato il progetto «{p.Name}»", new JsonObject { ["id"] = p.Id, ["name"] = p.Name });
        });

        yield return new Change(new ActionTypeDescriptor
        {
            Type = "projects.add_task", Title = "Add task", Category = "projects", Risk = RiskLevel.Sensitive,
            Description = "Adds a task to a project (the user is asked first, with title, due date and priority).",
            RequiredPermissions = new[] { P.ProjectsWrite }, AiToolName = "add_project_task",
            Parameters = new[] { ProjectParam, Builtin.Str("title", "Task title", maxLength: 200) with { Private = true }, Due, Priority },
        }, a => store.Find(S(a, "project")) is { } p
            ? $"Aggiungere a «{p.Name}»: «{S(a, "title")}»" + Details(S(a, "due"), S(a, "priority")) + "?"
            : null,
        a => store.Find(S(a, "project")) is null ? new[] { NoProject(S(a, "project")) } : Array.Empty<string>(),
        ctx =>
        {
            var p = store.Find(ctx.RequireString("project"))!;
            var t = store.AddTask(p.Id, ctx.RequireString("title"), ctx.GetString("due"), ctx.GetString("priority"), byAurora: ctx.Source == ActionSource.Ai);
            return ActionResult.Ok($"Aggiunta a «{p.Name}»" + (t.Due is { } d ? $", entro il {Italian(d)}" : ""), new JsonObject { ["id"] = t.Id });
        });

        yield return new Change(new ActionTypeDescriptor
        {
            Type = "projects.complete_task", Title = "Complete task", Category = "projects", Risk = RiskLevel.Sensitive,
            Description = "Marks a task as done (or not done again with done=false).",
            RequiredPermissions = new[] { P.ProjectsWrite }, AiToolName = "complete_project_task",
            Parameters = new[] { ProjectParam, TaskParam, new ParameterSpec { Name = "done", Kind = ParameterKind.Boolean, Default = true } },
        }, a => Target(a) is { } x ? (Done(a) ? $"Segnare come fatta «{x.Task.Title}» in «{x.Project.Name}»?" : $"Riaprire «{x.Task.Title}» in «{x.Project.Name}»?") : null,
        TargetErrors,
        ctx =>
        {
            var (p, t) = Target(ctx.Action)!.Value;
            store.UpdateTask(p.Id, t.Id, done: Done(ctx.Action));
            var open = store.Get(p.Id)!.Tasks.Count(x => !x.Done);
            return ActionResult.Ok(Done(ctx.Action) ? $"Fatta! In «{p.Name}» ne restano {open}" : "Riaperta");
        });

        yield return new Change(new ActionTypeDescriptor
        {
            Type = "projects.change_task", Title = "Change task", Category = "projects", Risk = RiskLevel.Sensitive,
            Description = "Changes a task's title, due date (no_due=true removes it) or priority. The user sees old and new values and confirms.",
            RequiredPermissions = new[] { P.ProjectsWrite }, AiToolName = "change_project_task",
            Parameters = new[]
            {
                ProjectParam, TaskParam, Builtin.Str("title", "New title", required: false, maxLength: 200) with { Private = true }, Due, Priority,
                new ParameterSpec { Name = "no_due", Kind = ParameterKind.Boolean },
            },
        }, a =>
        {
            if (Target(a) is not { } x) return null;
            var changes = new List<string>();
            if (S(a, "title") is { Length: > 0 } title) changes.Add($"titolo «{x.Task.Title}» → «{title}»");
            if (Bool(a, "no_due")) changes.Add($"scadenza {Italian(x.Task.Due) ?? "nessuna"} → nessuna");
            else if (S(a, "due") is { Length: > 0 } due) changes.Add($"scadenza {Italian(x.Task.Due) ?? "nessuna"} → {Italian(due)}");
            if (S(a, "priority") is { Length: > 0 } pr) changes.Add($"priorità {x.Task.Priority} → {ProjectStore.NormalizePriority(pr)}");
            return $"Cambiare «{x.Task.Title}» ({x.Project.Name}): " + (changes.Count == 0 ? "niente" : string.Join("; ", changes)) + "?";
        },
        a =>
        {
            var errors = TargetErrors(a).ToList();
            if (errors.Count == 0 && S(a, "title") is not { Length: > 0 } && S(a, "due") is not { Length: > 0 } && S(a, "priority") is not { Length: > 0 } && !Bool(a, "no_due"))
                errors.Add("Nothing to change: give title, due, no_due or priority");
            return errors;
        },
        ctx =>
        {
            var (p, t) = Target(ctx.Action)!.Value;
            var due = ctx.GetBool("no_due") ? "" : ctx.GetString("due") is { Length: > 0 } d ? d : null;
            var changed = store.UpdateTask(p.Id, t.Id, title: ctx.GetString("title") is { Length: > 0 } nt ? nt : null, due: due,
                priority: ctx.GetString("priority") is { Length: > 0 } pr ? pr : null);
            return ActionResult.Ok("Attività aggiornata" + Details(changed.Due ?? "", changed.Priority));
        });

        yield return new Change(new ActionTypeDescriptor
        {
            Type = "projects.remove_task", Title = "Remove task", Category = "projects", Risk = RiskLevel.Critical,
            Description = "Deletes a task from a project (always confirmed by the user).",
            RequiredPermissions = new[] { P.ProjectsWrite }, AiToolName = "remove_project_task",
            Parameters = new[] { ProjectParam, TaskParam },
        }, a => Target(a) is { } x ? $"Cancellare l'attività «{x.Task.Title}» da «{x.Project.Name}»?" : null,
        TargetErrors,
        ctx =>
        {
            var (p, t) = Target(ctx.Action)!.Value;
            store.DeleteTask(p.Id, t.Id);
            return ActionResult.Ok($"Cancellata da «{p.Name}»");
        });

        yield return new Change(new ActionTypeDescriptor
        {
            Type = "projects.set_status", Title = "Pause or finish project", Category = "projects", Risk = RiskLevel.Sensitive,
            Description = "Sets a project active, paused or finished.",
            RequiredPermissions = new[] { P.ProjectsWrite }, AiToolName = "set_project_status",
            Parameters = new[] { ProjectParam, new ParameterSpec { Name = "status", Kind = ParameterKind.Enum, Required = true, EnumValues = new[] { ProjectStore.Active, ProjectStore.Paused, ProjectStore.Finished } } },
        }, a => store.Find(S(a, "project")) is { } p ? $"Mettere «{p.Name}» come «{ProjectStore.NormalizeStatus(S(a, "status"))}»?" : null,
        a => store.Find(S(a, "project")) is null ? new[] { NoProject(S(a, "project")) } : Array.Empty<string>(),
        ctx =>
        {
            var p = store.Find(ctx.RequireString("project"))!;
            store.Update(p.Id, status: ctx.RequireString("status"));
            return ActionResult.Ok($"«{p.Name}» ora è {ProjectStore.NormalizeStatus(ctx.RequireString("status"))}");
        });
    }

    /// <summary>A change: confirmation text, validation (project/task must exist) and the work; file errors become a message.</summary>
    private sealed class Change(ActionTypeDescriptor descriptor, Func<ActionDefinition, string?> describe, Func<ActionDefinition, IEnumerable<string>> validate,
        Func<ActionExecutionContext, ActionResult> run) : IActionHandler
    {
        public ActionTypeDescriptor Descriptor => descriptor;
        public string? DescribeConfirmation(ActionDefinition action) => describe(action);
        public IEnumerable<string> Validate(ActionDefinition action) => validate(action);
        public Task<ActionResult> ExecuteAsync(ActionExecutionContext context, CancellationToken ct)
        {
            try { return Task.FromResult(run(context)); }
            catch (ArgumentException e) { return Task.FromResult(ActionResult.Fail(e.Message)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return Task.FromResult(ActionResult.Fail("Non riesco a scrivere nella cartella della memoria (è raggiungibile?)")); }
        }
    }

    private (Project Project, ProjectTask Task)? Target(ActionDefinition a)
    {
        if (store.Find(S(a, "project")) is not { } p) return null;
        return ProjectStore.FindTask(p, S(a, "task")) is { } t ? (p, t) : null;
    }

    private IEnumerable<string> TargetErrors(ActionDefinition a)
    {
        if (store.Find(S(a, "project")) is not { } p) return new[] { NoProject(S(a, "project")) };
        return ProjectStore.FindTask(p, S(a, "task")) is null ? new[] { $"No single task of '{p.Name}' matches: call show_project and use the task id" } : Array.Empty<string>();
    }

    private string NoProject(string name)
    {
        var names = string.Join(", ", store.All().Select(p => p.Name).Take(15));
        return $"No single project matches '{name}'" + (names.Length > 0 ? $" (projects: {names})" : " (there are no projects)");
    }

    private static ActionResult NotFound(string name) => ActionResult.Fail($"Non trovo il progetto «{name}»");

    internal static JsonObject Describe(Project p) => new()
    {
        ["id"] = p.Id, ["name"] = p.Name, ["status"] = p.Status, ["deadline"] = p.Deadline, ["description"] = p.Description,
        ["open"] = new JsonArray(p.Tasks.Where(t => !t.Done).OrderBy(t => t.Due ?? "9999").Select(t => (JsonNode)new JsonObject
        {
            ["id"] = t.Id, ["title"] = t.Title, ["due"] = t.Due, ["priority"] = t.Priority,
        }).ToArray()),
        ["recentlyDone"] = new JsonArray(p.Tasks.Where(t => t.Done).OrderByDescending(t => t.DoneAt).Take(5).Select(t => (JsonNode)new JsonObject { ["title"] = t.Title }).ToArray()),
        ["notes"] = new JsonArray(p.Notes.Select(n => (JsonNode)JsonValue.Create(n)!).ToArray()),
    };

    private static string S(ActionDefinition a, string name) => a.Parameters[name] is JsonValue v && v.TryGetValue<string>(out var s) ? s.Trim() : "";
    private static bool Bool(ActionDefinition a, string name) => a.Parameters[name] is JsonValue v && v.TryGetValue<bool>(out var b) && b;
    private static bool Done(ActionDefinition a) => a.Parameters["done"] is not JsonValue v || !v.TryGetValue<bool>(out var b) || b;

    private static string Details(string due, string priority) =>
        (due.Length > 0 ? $", entro il {Italian(due)}" : "") + (priority.Length > 0 ? $", priorità {ProjectStore.NormalizePriority(priority)}" : "");

    /// <summary>"31 gennaio 2027" from "2027-01-31"; other text as it is.</summary>
    internal static string? Italian(string? iso)
    {
        if (iso is null) return null;
        return DateOnly.TryParseExact(iso, "yyyy-MM-dd", out var d) ? d.ToString("d MMMM yyyy", new System.Globalization.CultureInfo("it-IT")) : iso;
    }
}
