using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using PcControlCenter.Core.Actions;
using PcControlCenter.Core.Ai;
using PcControlCenter.Core.Jarvis;

namespace PcControlCenter.Core.Commands;

/// <summary>
/// Universal command center: turns what the user types or says into a plan of structured actions, shows it, and runs
/// it through the Action Engine. Nothing here executes anything by itself.
/// <list type="number">
/// <item><b>Plan</b>: fixed local rules first (<see cref="CommandRouter"/>, works without AI); otherwise Aurora's model
/// is asked for tool calls, which are collected and NOT executed. Every step is checked by the engine (type,
/// parameters, AI policy, module permissions, risk) and its problems are shown.</item>
/// <item><b>Run</b>: one step runs as itself; several run as one <c>action.sequence</c> (the whole command is confirmed
/// once when any step needs it; a failing step does not stop the others). A failed step with a fallback (app not
/// installed → web site) tries it. The result is what the engine returned, step by step.</item>
/// </list>
/// The model can only choose among registered actions: no shell, no code, no free command line.
/// </summary>
public sealed class CommandCenter
{
    public static readonly TimeSpan PlanLifetime = TimeSpan.FromMinutes(10);
    public const int MaxPlans = 50;

    private readonly ActionEngine _engine;
    private readonly Func<ILlmClient?> _llm;
    private readonly TimeProvider _time;
    private readonly ConcurrentDictionary<string, CommandPlan> _plans = new();
    private readonly List<Func<string, int, IEnumerable<CommandSuggestion>>> _suggestions = new();

    public CommandHistory History { get; }
    /// <summary>Time limit for the AI interpretation.</summary>
    public TimeSpan AiTimeout { get; init; } = TimeSpan.FromSeconds(25);

    public CommandCenter(ActionEngine engine, Func<ILlmClient?> llm, CommandHistory history, TimeProvider? time = null)
    {
        _engine = engine;
        _llm = llm;
        History = history;
        _time = time ?? TimeProvider.System;
        AddSuggestions(HistorySuggestions);
    }

    // ---- Plan --------------------------------------------------------------------------------

    public async Task<CommandPlan> PlanAsync(string text, CancellationToken ct = default)
    {
        text = (text ?? "").Trim();
        if (text.Length == 0) return Store(new CommandPlan { Id = NewId(), Text = text, Note = "Scrivi un comando", CreatedAt = _time.GetUtcNow() });
        if (text.Length > 500) return Store(new CommandPlan { Id = NewId(), Text = text[..500], Note = "Il comando è troppo lungo (massimo 500 caratteri)", CreatedAt = _time.GetUtcNow() });

        var local = CommandRouter.Route(text);
        if (local is not null && ToActions(local) is { } localActions)
            return Store(Build(text, PlanOrigin.Local, localActions, null));

        var llm = _llm();
        if (llm is null)
            return Store(new CommandPlan { Id = NewId(), Text = text, Note = "Comando non riconosciuto e AI non configurata: funzionano solo i comandi diretti (es. \"apri Discord\", \"volume al 30%\").", CreatedAt = _time.GetUtcNow() });
        try
        {
            var (actions, reply) = await AskModelAsync(llm, text, ct).ConfigureAwait(false);
            if (actions.Count == 0)
                return Store(new CommandPlan { Id = NewId(), Text = text, Origin = PlanOrigin.Ai, Note = string.IsNullOrWhiteSpace(reply) ? "Aurora non ha trovato azioni per questo comando." : reply.Trim(), CreatedAt = _time.GetUtcNow() });
            return Store(Build(text, PlanOrigin.Ai, actions, null));
        }
        catch (Exception e) when (e is LlmException or HttpRequestException or TaskCanceledException or JsonException)
        {
            if (ct.IsCancellationRequested) throw;
            var why = e is LlmException le ? le.UserMessage ?? le.Message : e is TaskCanceledException ? "tempo scaduto" : e.Message;
            return Store(new CommandPlan { Id = NewId(), Text = text, Note = $"AI non disponibile ({why}): funzionano solo i comandi diretti.", CreatedAt = _time.GetUtcNow() });
        }
    }

    private List<(ActionDefinition Action, List<ActionDefinition> Fallbacks)>? ToActions(IReadOnlyList<LocalStep> steps)
    {
        var byTool = ToolTypes();
        var result = new List<(ActionDefinition, List<ActionDefinition>)>();
        foreach (var s in steps)
        {
            if (!byTool.TryGetValue(s.Tool, out var type)) return null; // a tool this PC does not have: let the AI try
            var fallbacks = (s.Fallbacks ?? Array.Empty<LocalStep>())
                .Where(f => byTool.ContainsKey(f.Tool))
                .Select(f => new ActionDefinition { Type = byTool[f.Tool], Parameters = (JsonObject)f.Args.DeepClone() }).ToList();
            result.Add((new ActionDefinition { Type = type, Parameters = (JsonObject)s.Args.DeepClone() }, fallbacks));
        }
        return result;
    }

    private Dictionary<string, string> ToolTypes() =>
        _engine.GetDescriptors().Where(d => d.AiToolName is not null).GroupBy(d => d.AiToolName!).ToDictionary(g => g.Key, g => g.First().Type, StringComparer.Ordinal);

    private CommandPlan Build(string text, PlanOrigin origin, IReadOnlyList<(ActionDefinition Action, List<ActionDefinition> Fallbacks)> actions, string? note)
    {
        var source = origin == PlanOrigin.Ai ? ActionSource.Ai : ActionSource.User;
        var steps = actions.Select(a =>
        {
            var check = _engine.Check(a.Action, source);
            var d = check.Descriptor;
            return new PlannedAction
            {
                Action = check.Action with { Id = string.IsNullOrEmpty(check.Action.Id) ? "c_" + Guid.NewGuid().ToString("N")[..8] : check.Action.Id },
                Title = Describe(d?.Title ?? a.Action.Type, check.Action),
                Category = d?.Category ?? "",
                Risk = check.Risk,
                ReadOnly = d?.ReadOnly ?? false,
                Problem = check.Errors.Count > 0 ? string.Join("; ", check.Errors) : check.Denied,
                Fallbacks = a.Fallbacks,
            };
        }).ToList();
        var risk = steps.Count == 0 ? RiskLevel.Safe : steps.Max(s => s.Risk);
        return new CommandPlan
        {
            Id = NewId(), Text = text, Origin = origin, Steps = steps, Risk = risk, Note = note, CreatedAt = _time.GetUtcNow(),
            NeedsConfirmation = steps.Count > 0 && steps.Any(s => _engine.Check(s.Action, source).NeedsConfirmation),
        };
    }

    /// <summary>"Launch application: Discord" — the title and the main parameter values, never whole paths.</summary>
    public static string Describe(string title, ActionDefinition a)
    {
        var values = a.Parameters.Where(kv => kv.Value is JsonValue).Select(kv => (kv.Key, Value: kv.Value!.ToString()))
            .Where(x => x.Value.Length > 0)
            .Select(x => x.Key is "path" or "folder" or "file" ? Path.GetFileName(x.Value.TrimEnd('\\', '/')) : x.Value)
            .Take(3).ToList();
        return values.Count == 0 ? title : $"{title}: {string.Join(", ", values)}";
    }

    private async Task<(List<(ActionDefinition, List<ActionDefinition>)> Actions, string? Reply)> AskModelAsync(ILlmClient llm, string text, CancellationToken ct)
    {
        // Only actions the AI may use on this PC are offered (policy, blocked types, disabled modules).
        var all = ToolCatalog.Build(_engine.GetDescriptors().Where(d => _engine.Denied(d, ActionSource.Ai) is null));
        var selected = ToolSelector.Select(all, text, Array.Empty<string>());
        var tools = new JsonArray();
        foreach (var t in selected)
            tools.Add(new JsonObject { ["type"] = "function", ["function"] = new JsonObject { ["name"] = t.Name, ["description"] = t.Description, ["parameters"] = t.InputSchema.DeepClone() } });
        tools = ToolBudget.Fit(tools);
        var messages = new List<JsonObject>
        {
            new() { ["role"] = "system", ["content"] =
                "You turn one command for the user's Windows PC (usually in Italian) into calls of the given tools. " +
                "Call every tool needed, in order, in this single reply; do not ask questions and do not chat. " +
                "Use only the tools listed; never invent paths, names or values the user did not give. " +
                "If no tool fits, reply with one short sentence in Italian explaining what is missing." },
            new() { ["role"] = "user", ["content"] = text },
        };
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(AiTimeout);
        var reply = await llm.CompleteAsync(messages, tools, timeout.Token).ConfigureAwait(false);
        var byName = selected.ToDictionary(t => t.Name, t => t.ActionType, StringComparer.Ordinal);
        var actions = new List<(ActionDefinition, List<ActionDefinition>)>();
        foreach (var call in reply.ToolCalls)
        {
            if (!byName.TryGetValue(call.Name, out var type)) continue; // not a tool we offered: ignored, never executed
            var args = string.IsNullOrWhiteSpace(call.Arguments) ? new JsonObject() : JsonNode.Parse(call.Arguments) as JsonObject ?? new JsonObject();
            actions.Add((new ActionDefinition { Type = type, Parameters = args }, new List<ActionDefinition>()));
        }
        return (actions, reply.Content);
    }

    private CommandPlan Store(CommandPlan plan)
    {
        var now = _time.GetUtcNow();
        foreach (var kv in _plans.Where(kv => now - kv.Value.CreatedAt > PlanLifetime).ToList()) _plans.TryRemove(kv.Key, out _);
        if (_plans.Count >= MaxPlans)
            foreach (var old in _plans.Values.OrderBy(p => p.CreatedAt).Take(_plans.Count - MaxPlans + 1).ToList()) _plans.TryRemove(old.Id, out _);
        _plans[plan.Id] = plan;
        return plan;
    }

    public CommandPlan? FindPlan(string id) =>
        _plans.TryGetValue(id, out var p) && _time.GetUtcNow() - p.CreatedAt <= PlanLifetime ? p : null;

    private static string NewId() => Guid.NewGuid().ToString("N")[..12];

    // ---- Run ---------------------------------------------------------------------------------

    public async Task<CommandRun> RunAsync(string planId, string? confirmationToken = null, CancellationToken ct = default)
    {
        var plan = FindPlan(planId);
        var started = _time.GetUtcNow();
        if (plan is null)
            return new CommandRun { PlanId = planId, Text = "", Status = CommandRunStatus.Invalid, Message = "Il comando è scaduto: scrivilo di nuovo", StartedAt = started };
        if (!plan.CanRun)
        {
            var problems = plan.Steps.Where(s => s.Problem is not null).Select(s => $"{s.Title}: {s.Problem}").ToList();
            return new CommandRun { PlanId = plan.Id, Text = plan.Text, Origin = plan.Origin, Status = CommandRunStatus.Invalid, StartedAt = started,
                Message = problems.Count > 0 ? string.Join("; ", problems) : plan.Note ?? "Nessuna azione da eseguire" };
        }

        var source = plan.Origin == PlanOrigin.Ai ? ActionSource.Ai : ActionSource.User;
        var sw = Stopwatch.StartNew();
        // Several read-only steps run one by one (a sequence is not read-only, so AI "analyze only" mode would refuse it);
        // otherwise one action: the step itself, or a sequence confirmed once as a whole.
        ActionResult result;
        IReadOnlyList<ActionResult> stepResults;
        if (plan.Steps.Count > 1 && plan.Steps.All(s => s.ReadOnly))
        {
            var list = new List<ActionResult>();
            foreach (var s in plan.Steps)
                list.Add(await _engine.ExecuteAsync(new ActionRequest { Action = s.Action, Source = source, CorrelationId = plan.Id }, ct).ConfigureAwait(false));
            stepResults = list;
            result = new ActionResult { Status = list.All(r => r.IsSuccess) ? ActionStatus.Succeeded : ActionStatus.Failed, Steps = list };
        }
        else
        {
            var action = plan.Steps.Count == 1 ? plan.Steps[0].Action : new ActionDefinition
            {
                Id = "cmd_" + plan.Id, Type = SequenceActionHandler.TypeName, Name = plan.Text.Length > 60 ? plan.Text[..60] : plan.Text,
                Parameters = new JsonObject
                {
                    ["steps"] = JsonSerializer.SerializeToNode(plan.Steps.Select(s => s.Action).ToList(), JsonOptions.Default),
                    ["stopOnError"] = false,
                },
            };
            result = await _engine.ExecuteAsync(new ActionRequest { Action = action, Source = source, ConfirmationToken = confirmationToken, CorrelationId = plan.Id }, ct).ConfigureAwait(false);
            if (result.Status == ActionStatus.ConfirmationRequired)
                return new CommandRun { PlanId = plan.Id, Text = plan.Text, Origin = plan.Origin, Status = CommandRunStatus.ConfirmationRequired, Message = result.Message,
                    ConfirmationToken = result.ConfirmationToken, Risk = result.Risk, StartedAt = started, DurationMs = sw.ElapsedMilliseconds };
            stepResults = plan.Steps.Count == 1 ? new[] { result } : result.Steps ?? Array.Empty<ActionResult>();
        }

        var outcomes = new List<StepOutcome>();
        for (var i = 0; i < plan.Steps.Count; i++)
        {
            var step = plan.Steps[i];
            var r = i < stepResults.Count ? stepResults[i] : null;
            if (r is null) { outcomes.Add(new StepOutcome(step.Title, step.Action.Type, ActionStatus.Failed, "Non eseguito")); continue; }
            var outcome = new StepOutcome(step.Title, step.Action.Type, r.Status, r.Message, r.Data);
            if (!r.IsSuccess && r.Status == ActionStatus.Failed)
                foreach (var fb in step.Fallbacks)
                {
                    var f = await _engine.ExecuteAsync(new ActionRequest { Action = fb, Source = source, CorrelationId = plan.Id }, ct).ConfigureAwait(false);
                    if (!f.IsSuccess) continue;
                    outcome = new StepOutcome(step.Title, fb.Type, f.Status, $"{r.Message} → {f.Message}", f.Data, UsedFallback: true);
                    break;
                }
            outcomes.Add(outcome);
        }

        var ok = outcomes.Count(o => o.Status == ActionStatus.Succeeded);
        var status = result.Status switch
        {
            ActionStatus.Denied when ok == 0 => CommandRunStatus.Denied,
            ActionStatus.Invalid => CommandRunStatus.Invalid,
            _ => ok == outcomes.Count ? CommandRunStatus.Succeeded : ok == 0 ? CommandRunStatus.Failed : CommandRunStatus.Partial,
        };
        var message = status switch
        {
            CommandRunStatus.Succeeded when outcomes.Count == 1 => outcomes[0].Message,
            CommandRunStatus.Succeeded => $"{ok} azioni completate",
            CommandRunStatus.Partial => $"{ok} di {outcomes.Count} azioni completate",
            _ => outcomes.Count == 1 ? outcomes[0].Message : result.Message is { Length: > 0 } m ? m : "Nessuna azione completata",
        };
        var run = new CommandRun
        {
            PlanId = plan.Id, Text = plan.Text, Origin = plan.Origin, Status = status, Message = message, Steps = outcomes, Risk = plan.Risk,
            StartedAt = started, DurationMs = sw.ElapsedMilliseconds,
        };
        History.Add(run);
        _plans.TryRemove(plan.Id, out _);
        return run;
    }

    // ---- Suggestions -------------------------------------------------------------------------

    /// <summary>Adds a source of suggestions (apps, macros, settings pages, workspaces…): (typed text, max) → suggestions.</summary>
    public void AddSuggestions(Func<string, int, IEnumerable<CommandSuggestion>> source)
    {
        lock (_suggestions) _suggestions.Add(source);
    }

    /// <summary>Suggestions for what is being typed, grouped by category, at most <paramref name="max"/> in total.</summary>
    public IReadOnlyList<CommandSuggestion> Suggest(string text, int max = 12)
    {
        text = (text ?? "").Trim();
        List<Func<string, int, IEnumerable<CommandSuggestion>>> sources;
        lock (_suggestions) sources = _suggestions.ToList();
        var result = new List<CommandSuggestion>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var source in sources)
        {
            IEnumerable<CommandSuggestion> items;
            try { items = source(text, max).Take(4).ToList(); }
            catch (Exception e) when (e is IOException or InvalidOperationException or UnauthorizedAccessException) { continue; }
            foreach (var s in items)
                if (seen.Add(s.Command)) result.Add(s);
        }
        return result.Take(max).ToList();
    }

    private IEnumerable<CommandSuggestion> HistorySuggestions(string text, int max)
    {
        var n = IntentRouter.Norm(text);
        return History.Recent(Commands.CommandHistory.Capacity)
            .Where(r => r.Status is CommandRunStatus.Succeeded or CommandRunStatus.Partial)
            .Where(r => n.Length == 0 || IntentRouter.Norm(r.Text).Contains(n, StringComparison.Ordinal))
            .Select(r => new CommandSuggestion("recenti", r.Text, r.Text))
            .DistinctBy(s => s.Command, StringComparer.OrdinalIgnoreCase);
    }
}
