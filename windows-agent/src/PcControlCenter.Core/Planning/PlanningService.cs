using System.Globalization;
using System.Text.Json.Nodes;
using PcControlCenter.Core.Actions;
using PcControlCenter.Core.Jarvis;
using PcControlCenter.Core.Platform;
using PcControlCenter.Core.Projects;

namespace PcControlCenter.Core.Planning;

/// <summary>
/// Study and work planning: turns "devo fare questo entro venerdì" into timed blocks in the free time of the calendar,
/// prepares the PC for a block, follows it and replans when things change. Aurora decides and proposes; anything that
/// changes several things, or touches the PC, waits for one "vai" (by voice, in the chat or with the app's button).
/// </summary>
public sealed class PlanningService(PlanStore store, ProjectStore projects, PendingActions pending, TimeProvider? time = null)
{
    private static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly object _lock = new();
    private Proposal? _proposal;
    private JsonObject? _card;
    private string? _pendingId;

    public IPlanCalendar? Calendar { get; set; }
    public IPlanTimers? Timers { get; set; }
    public IWindowService? Windows { get; set; }
    /// <summary>The open windows, when they are not on this computer (Aurora on the server asks the PC); null = <see cref="Windows"/>.</summary>
    public Func<CancellationToken, Task<IReadOnlyList<WindowInfo>>>? ListWindows { get; set; }
    /// <summary>Asks one app to close, when it is not on this computer; null = through <see cref="Windows"/>.</summary>
    public Func<string, CancellationToken, Task>? CloseRemote { get; set; }
    /// <summary>Runs an action of the PC the user has just approved.</summary>
    public Func<ActionDefinition, CancellationToken, Task<ActionResult>>? Run { get; set; }
    /// <summary>Looks for a material among the user's files and notes.</summary>
    public Func<string, CancellationToken, Task<PlanMaterial>>? FindMaterial { get; set; }
    /// <summary>Files about the work (PDFs, documents), looked for when none was named.</summary>
    public Func<string, CancellationToken, Task<IReadOnlyList<PlanMaterial>>>? FindFiles { get; set; }
    /// <summary>How long to wait after closing or opening apps before looking at the windows again.</summary>
    public TimeSpan Settle { get; set; } = TimeSpan.FromSeconds(3);

    public PlanStore Store => store;
    public ProjectStore Projects => projects;
    public DateTime Tomorrow => Now.Date.AddDays(1);
    public bool HasPlanProposal => CurrentProposal?.Kind is "plan" or "start";
    private DateTime Now => _time.GetLocalNow().DateTime;

    private sealed record Proposal(string Id, string Kind, JsonObject Card, Func<CancellationToken, Task<PlanReply>> Apply, DateTimeOffset Expires, WorkPlan? Plan = null, string? Block = null);

    // ================================================================ proposals

    private PlanReply Stage(string kind, string say, string ask, JsonObject card, Func<CancellationToken, Task<PlanReply>> apply, WorkPlan? plan = null, string? block = null)
    {
        var id = Scheduler.NewId();
        card["id"] = id;
        card["kind"] = kind;
        card["say"] = say;
        lock (_lock)
        {
            _proposal = new Proposal(id, kind, card, apply, _time.GetUtcNow() + pending.Lifetime, plan, block);
            _card = (JsonObject)card.DeepClone();
        }
        _pendingId = pending.Stage("piano", $"{say} {ask}", async ct =>
        {
            var r = await ConfirmAsync(id, ct);
            return r.Ok ? ActionResult.Ok(r.Say) : ActionResult.Fail(r.Say);
        }, "Va bene, annullo tutto: non tocco niente.").Id;
        return new PlanReply($"{say} {ask}", Staged: true, Data: (JsonObject)card.DeepClone());
    }

    /// <summary>The proposal made in this turn, to show under Aurora's answer (given once).</summary>
    public JsonObject? TakeCard() { lock (_lock) { var c = _card; _card = null; return c; } }

    public bool HasProposal => CurrentProposal is not null;

    private Proposal? CurrentProposal { get { lock (_lock) return _proposal is { } p && p.Expires > _time.GetUtcNow() ? p : null; } }

    public async Task<PlanReply> ConfirmAsync(string? id, CancellationToken ct)
    {
        Proposal? p;
        lock (_lock)
        {
            p = _proposal;
            if (p is null || p.Expires <= _time.GetUtcNow() || id is not null && p.Id != id)
                return PlanReply.Fail("La proposta è scaduta: chiedimela di nuovo");
            _proposal = null;
            _card = null;
        }
        if (_pendingId is { } waiting) pending.Cancel(waiting); // answered with the app's button
        await _gate.WaitAsync(ct);
        try { return await p.Apply(ct); }
        finally { _gate.Release(); }
    }

    public void Cancel()
    {
        lock (_lock)
        {
            if (_proposal is null) return;
            _proposal = null;
            _card = null;
        }
        if (_pendingId is { } waiting) pending.Cancel(waiting);
    }

    // ================================================================ new plan

    public async Task<PlanReply> ProposeAsync(PlanRequest req, CancellationToken ct)
    {
        var title = (req.Title ?? "").Trim();
        if (title.Length == 0) return PlanReply.Fail("Che cosa devi fare?");
        if (title.Length > 80) title = title[..80];
        var prefs = store.Read(d => d.Preferences);
        var session = req.AvailableMinutes is > 0;
        var project = projects.Find(title);
        var items = req.Items.Where(i => i.Title.Trim().Length > 0).Take(20).Select(i => new WorkItem(i.Title.Trim(), i.Minutes)).ToList();
        // Nothing listed: the open tasks of the project, or the whole thing as one piece of work.
        if (items.Count == 0 && project is not null)
            items = project.Tasks.Where(t => !t.Done).OrderBy(t => t.Due ?? "9999").Take(12).Select(t => new WorkItem(t.Title, 0, t.Id)).ToList();
        if (items.Count == 0) items.Add(new WorkItem(title, session ? req.AvailableMinutes!.Value : 120));
        // Aurora's own estimates are corrected with how long work really took; the user's numbers are kept.
        var factor = req.UserEstimates ? 1 : Routine.Factor(prefs);
        items = items.Select(i => i with
        {
            Minutes = (int)Math.Round((i.Minutes > 0 ? i.Minutes : 60) * factor / 5.0) * 5,
            TaskId = i.TaskId ?? (project is null ? null : ProjectStore.FindTask(project, i.Title)?.Id),
        }).ToList();

        var now = Now;
        var deadline = req.Deadline ?? (project?.Deadline is { } pd ? DateOnly.ParseExact(pd, "yyyy-MM-dd", CultureInfo.InvariantCulture).ToDateTime(new TimeOnly(23, 59)) : now.Date.AddDays(7).AddHours(23).AddMinutes(59));
        if (!session && deadline <= now) return PlanReply.Fail($"La scadenza ({Day(deadline)}) è già passata: entro quando ti serve?");

        List<PlanBlock> blocks;
        List<WorkItem> left;
        string? calendarProblem = null;
        if (session)
        {
            (blocks, left) = Scheduler.Session(items, now, req.AvailableMinutes!.Value);
            deadline = req.Deadline ?? blocks.LastOrDefault()?.End ?? now.AddMinutes(req.AvailableMinutes!.Value);
        }
        else
        {
            (var busy, calendarProblem) = await BusyAsync(now, deadline, Array.Empty<string?>(), ct);
            (blocks, left) = Scheduler.Plan(items, now, deadline, busy, DayRules.From(prefs));
        }
        if (blocks.Count == 0) return PlanReply.Fail($"Prima di {Day(deadline)} non trovo un buco libero nel calendario. Sposto la scadenza o allargo gli orari?");

        var materials = new List<PlanMaterial>();
        foreach (var name in (req.Materials ?? Array.Empty<string>()).Select(m => m.Trim()).Where(m => m.Length > 0).Distinct().Take(10))
            materials.Add(FindMaterial is null ? new PlanMaterial { Name = name } : await FindMaterial(name, ct));

        if (FindFiles is not null && materials.All(m => m.FileId is null))
            materials.AddRange((await FindFiles(title, ct)).Where(f => materials.All(m => !m.Name.Equals(f.Name, StringComparison.OrdinalIgnoreCase))));

        var plan = new WorkPlan
        {
            Searches = (req.Searches ?? Array.Empty<string>()).Select(q => q.Trim()).Where(q => q.Length is > 0 and <= 120).Distinct().Take(3).ToList(),
            Id = Scheduler.NewId(), Title = title, ProjectId = project?.Id, Deadline = deadline, Blocks = blocks, Materials = materials, Created = now,
            Apps = (req.Apps ?? Array.Empty<string>()).Select(a => a.Trim()).Where(a => a.Length is > 0 and <= 60).Distinct(StringComparer.OrdinalIgnoreCase).Take(8).ToList(),
            LeftOut = left.Select(l => l.Title).Distinct().ToList(),
        };

        var total = blocks.Sum(b => b.Minutes);
        var say = session
            ? $"Ho un piano per {Duration(req.AvailableMinutes!.Value)}: " + string.Join(", ", blocks.Select(b => $"{Duration(b.Minutes)} per {b.Title}")) + "."
            : $"Per «{title}» propongo {Duration(total)} in {blocks.Count} {(blocks.Count == 1 ? "blocco" : "blocchi")}: " +
              string.Join(", ", blocks.Take(6).Select(b => $"{DayShort(b.Start)} dalle {b.Start:HH:mm} {b.Title}")) + (blocks.Count > 6 ? " e altro" : "") + ".";
        if (plan.LeftOut.Count > 0) say += session ? $" Lascio fuori: {string.Join(", ", plan.LeftOut)}." : $" Non ci stanno: {string.Join(", ", plan.LeftOut)}.";
        var missing = materials.Where(m => !m.Found).Select(m => m.Name).ToList();
        if (missing.Count > 0) say += $" Non trovo: {string.Join(", ", missing)}.";
        if (calendarProblem is not null) say += " " + calendarProblem;

        var card = new JsonObject
        {
            ["title"] = title, ["subtitle"] = session ? $"Sessione di {Duration(req.AvailableMinutes!.Value)}" : $"{Duration(total)} · consegna {Day(deadline)}",
            ["rows"] = Rows(blocks), ["materials"] = Materials(materials), ["leftOut"] = new JsonArray(plan.LeftOut.Select(x => (JsonNode)x).ToArray()),
            ["confirm"] = session || Calendar?.Connected != true ? "Vai" : "Vai: scrivi nel calendario",
        };
        var ask = session ? "Parto con questo piano?" : Calendar?.Connected == true ? "Lo scrivo nel calendario?" : "Lo tengo così?";
        return Stage("plan", say, ask, card, c => CommitAsync(plan, c), plan);
    }

    private async Task<PlanReply> CommitAsync(WorkPlan plan, CancellationToken ct)
    {
        var project = plan.ProjectId is { } pid ? projects.Get(pid) : projects.Find(plan.Title);
        try
        {
            project ??= projects.Create(plan.Title, deadline: plan.Deadline.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            plan.ProjectId = project.Id;
        }
        catch (ArgumentException) { /* too many projects or a clashing name: the plan lives by itself */ }
        if (project is not null) LinkTasks(project.Id, plan.Blocks);

        var problem = false;
        foreach (var block in plan.Blocks)
            problem |= !await ScheduleAsync(plan, block, ct);
        store.Change(d =>
        {
            d.Plans.RemoveAll(p => !p.Finished && ProjectStore.Fold(p.Title) == ProjectStore.Fold(plan.Title) && Drop(p));
            d.Plans.Add(plan);
        });
        var first = plan.Blocks[0];
        var say = Calendar?.Connected == true && !problem ? $"Piano nel calendario: si comincia {When(first.Start)} con «{first.Title}»"
            : $"Piano salvato: si comincia {When(first.Start)} con «{first.Title}»";
        if (problem) say += ". Il calendario non ha risposto per qualche blocco: ti avviso io con i promemoria";
        return new PlanReply(say);
    }

    private static string BaseTitle(string title) => System.Text.RegularExpressions.Regex.Replace(title, @"\s*(?:\(\d+/\d+\)|\(seguito\))", "").Trim();

    /// <summary>Every step of a plan is a task of its project, so the two are one thing.</summary>
    private void LinkTasks(string projectId, IEnumerable<PlanBlock> blocks)
    {
        foreach (var block in blocks.Where(b => b.TaskId is null))
        {
            if (projects.Get(projectId) is not { } project) return;
            var title = BaseTitle(block.Title);
            try { block.TaskId = (ProjectStore.FindTask(project, title) ?? projects.AddTask(projectId, title, byAurora: true)).Id; }
            catch (ArgumentException) { /* too many tasks: the block lives by itself */ }
        }
    }

    /// <summary>Tasks ticked, or projects deleted, in the Progetti page show in the plans too.</summary>
    private void Sync()
    {
        if (!File.Exists(projects.PathOnDisk)) return;
        var linked = store.Read(d => d.Plans.Where(p => p.ProjectId is not null && !p.Finished).ToList());
        foreach (var plan in linked)
        {
            if (projects.Get(plan.ProjectId!) is not { } project)
            {
                foreach (var b in plan.Blocks) EndSessionOn(b.Id);
                store.Change(d => { Drop(plan); d.Plans.RemoveAll(p => p.Id == plan.Id); });
                continue;
            }
            var ticked = plan.Blocks.Where(b => !b.Done && b.TaskId is not null && project.Tasks.Any(t => t.Id == b.TaskId && t.Done)).ToList();
            if (ticked.Count == 0) continue;
            foreach (var b in ticked)
            {
                EndSessionOn(b.Id);
                if (b.ReminderId is { } r) Timers?.Cancel(r);
            }
            store.Change(_ => { foreach (var b in ticked) { b.Done = true; b.DoneAt = Now; b.ReminderId = null; } });
        }
    }

    /// <summary>A plan replaced by a new one: its future events and reminders go.</summary>
    private bool Drop(WorkPlan plan)
    {
        var events = plan.Blocks.Where(b => !b.Done && b.EventId is not null).Select(b => b.EventId!).ToList();
        foreach (var b in plan.Blocks.Where(b => b.ReminderId is not null)) Timers?.Cancel(b.ReminderId!);
        if (Calendar is { Connected: true } calendar)
            _ = Task.Run(async () => { foreach (var id in events) try { await calendar.DeleteAsync(id, CancellationToken.None); } catch (Exception) { /* the event stays */ } });
        return true;
    }

    private static string EventTitle(WorkPlan plan, PlanBlock b) => (b.Done ? "✓ " : "") + (b.Title == plan.Title ? b.Title : $"{b.Title} · {plan.Title}");

    /// <summary>Calendar event and reminder of a block (created or moved); false = the calendar did not answer.</summary>
    private async Task<bool> ScheduleAsync(WorkPlan plan, PlanBlock block, CancellationToken ct)
    {
        if (block.ReminderId is { } old) { Timers?.Cancel(old); block.ReminderId = null; }
        if (!block.Done && block.Start > Now)
            block.ReminderId = Timers?.Set($"È ora di «{block.Title}». Di' «iniziamo» e preparo il PC", block.Start, timer: false);
        if (Calendar is not { Connected: true } calendar) return true;
        try
        {
            if (block.EventId is null) block.EventId = await calendar.CreateAsync(EventTitle(plan, block), block.Start, block.End, "Piano di Aurora: " + plan.Title, ct);
            else await calendar.MoveAsync(block.EventId, EventTitle(plan, block), block.Start, block.End, ct);
            return true;
        }
        catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested) { return false; }
    }

    private async Task<(List<Busy> Busy, string? Problem)> BusyAsync(DateTime from, DateTime to, IReadOnlyCollection<string?> ignore, CancellationToken ct)
    {
        var busy = new List<Busy>();
        // Other plans' blocks are busy too (they may not be in a calendar).
        busy.AddRange(store.Read(d => d.Plans.SelectMany(p => p.Blocks).Where(b => !b.Done && b.End > from && !ignore.Contains(b.EventId) && !ignore.Contains(b.Id))
            .Select(b => new Busy(b.Start, b.End.AddMinutes(Scheduler.Break))).ToList()));
        if (Calendar is not { Connected: true } calendar) return (busy, "Google non è collegato: non vedo i tuoi impegni.");
        try
        {
            busy.AddRange((await calendar.BusyAsync(from, to > from.AddDays(92) ? from.AddDays(92) : to, ct)).Where(e => e.Id is null || !ignore.Contains(e.Id)).Select(e => new Busy(e.Start, e.End)));
            return (busy, null);
        }
        catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested) { return (busy, "Il calendario non risponde: non ho potuto controllare i tuoi impegni."); }
    }

    // ================================================================ finding blocks

    /// <summary>The block named by these words (title of the block or of its plan); empty = the current or next one.</summary>
    public (WorkPlan Plan, PlanBlock Block)? Find(string? words)
    {
        var all = store.Read(d => d.Plans.SelectMany(p => p.Blocks.Select(b => (Plan: p, Block: b))).ToList());
        var open = all.Where(x => !x.Block.Done).OrderBy(x => x.Block.Start).ToList();
        var folded = ProjectStore.Fold(words ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => w.Length >= 4 && !Stop.Contains(w)).ToList();
        if (folded.Count == 0) return Current() ?? (open.Count > 0 ? open[0] : null);
        bool Has(string text) { var t = ProjectStore.Fold(text); return folded.All(w => t.Contains(w, StringComparison.Ordinal)); }
        var byId = all.FirstOrDefault(x => x.Block.Id == words);
        if (byId.Block is not null) return byId;
        var hits = open.Where(x => Has(x.Block.Title)).ToList();
        if (hits.Count == 0) hits = open.Where(x => Has(x.Plan.Title + " " + x.Block.Title)).ToList();
        return hits.Count > 0 ? hits[0] : null;
    }

    private static readonly HashSet<string> Stop = new() { "blocco", "questo", "questa", "task", "cosa", "lavoro", "prima", "quello", "quella", "attivita" };

    /// <summary>The block being worked on, or the one whose time it is now.</summary>
    public (WorkPlan Plan, PlanBlock Block)? Current() => store.Read(d =>
    {
        var all = d.Plans.SelectMany(p => p.Blocks.Where(b => !b.Done).Select(b => (Plan: p, Block: b))).ToList();
        var now = Now;
        var hit = all.FirstOrDefault(x => d.Session is { } s && s.BlockId == x.Block.Id);
        if (hit.Block is null) hit = all.Where(x => x.Block.Start.AddMinutes(-10) <= now && now < x.Block.End).OrderBy(x => x.Block.Start).FirstOrDefault();
        return hit.Block is null ? ((WorkPlan, PlanBlock)?)null : hit;
    });

    // ================================================================ changes

    public async Task<PlanReply> ChangeAsync(PlanChange change, CancellationToken ct)
    {
        if (change.Action == "retime" && CurrentProposal is { Kind: "plan", Plan: { } proposed }) return RetimeProposal(proposed, change);
        if (change.Action == "retime" && CurrentProposal is { Kind: "start", Block: { } starting })
            return await ProposeStartAsync(starting, minutes: change.Minutes, from: change.From, to: change.To, ct: ct);
        await _gate.WaitAsync(ct);
        try
        {
            return change.Action switch
            {
                "done" => await DoneAsync(change, ct),
                "more_time" => await MoreTimeAsync(change, ct),
                "less_time" => await LessTimeAsync(change, ct),
                "retime" => await RetimeAsync(change, ct),
                "pause" => Pause(change.Minutes),
                "resume" => await ResumeAsync(ct),
                "postpone" => await PostponeAsync(change, ct),
                "add" => await AddAsync(change, ct),
                "remove" => await RemoveAsync(change, ct),
                "replan" => await ReplanAsync(ct),
                "drop" => DropPlan(change),
                _ => PlanReply.Fail("Non so fare questa modifica"),
            };
        }
        finally { _gate.Release(); }
    }

    private static PlanReply NoBlock(string? words) => PlanReply.Fail(string.IsNullOrWhiteSpace(words) ? "Non ci sono blocchi in programma" : $"Nel piano non trovo «{words}»");

    private async Task<PlanReply> DoneAsync(PlanChange change, CancellationToken ct)
    {
        if (Find(change.Block) is not { } found) return NoBlock(change.Block);
        var (plan, block) = found;
        var now = Now;
        var session = store.Read(d => d.Session is { } s && s.BlockId == block.Id ? s : null);
        var actual = change.Minutes ?? (session is null ? (int?)null : Math.Max(1, Worked(session, now)));
        var early = now < block.End && now > block.Start ? (int)(block.End - now).TotalMinutes : 0;
        var planned = block.Minutes;
        store.Change(d =>
        {
            block.Done = true;
            block.DoneAt = now;
            if (actual is > 0 and < 24 * 60) d.Preferences.Samples.Add(new WorkSample(planned, actual.Value, (session?.Started ?? block.Start).Hour, false));
            if (d.Session is { } s && s.BlockId == block.Id) { CancelTimers(s); s.BlockId = ""; }
        });
        if (early > 0) block.Minutes = Math.Max(5, planned - early); // the rest of the time is free again
        await ScheduleAsync(plan, block, ct);
        store.Change(_ => { });
        if (block.TaskId is { } task && plan.ProjectId is { } pid && plan.Blocks.Where(b => b.TaskId == task).All(b => b.Done))
            try { projects.UpdateTask(pid, task, done: true); } catch (ArgumentException) { /* the task is gone */ }

        var say = $"Spuntato «{block.Title}»";
        var next = plan.Blocks.Where(b => !b.Done).OrderBy(b => b.Start).FirstOrDefault();
        if (next is null) say += $". Hai finito tutto il piano «{plan.Title}», bravo";
        else if (early >= 10) say += $". Hai {Duration(early)} liberi: vai avanti con «{next.Title}» o ti fermi?";
        else say += $". Il prossimo è «{next.Title}», {When(next.Start)}";
        if (actual is { } a && a > planned * 1.2) say += $". Ci hai messo {Duration(a)} invece di {Duration(planned)}: ne tengo conto";
        return new PlanReply(say);
    }

    private async Task<PlanReply> MoreTimeAsync(PlanChange change, CancellationToken ct)
    {
        if (Find(change.Block) is not { } found) return NoBlock(change.Block);
        var (plan, block) = found;
        var extra = Math.Clamp(change.Minutes ?? 30, 5, 600);
        var now = Now;
        var blocks = plan.Blocks.Select(b => b.Copy()).ToList();
        var mine = blocks.First(b => b.Id == block.Id);
        var running = store.Read(d => d.Session?.BlockId == block.Id) || mine.Start <= now && now < mine.End.AddMinutes(30);
        if (running) mine.Minutes += extra;
        else blocks.Add(new PlanBlock { Id = Scheduler.NewId(), Title = mine.Title + " (seguito)", TaskId = mine.TaskId, Start = mine.End.AddMinutes(Scheduler.Break), Minutes = extra });
        var changed = await RearrangeAsync(plan, blocks, running ? mine.Id : null, ct);
        var say = $"Aggiungo {Duration(extra)} a «{block.Title}»";
        return await ApplyOrAskAsync(plan, changed, say, ct, running ? () => Extend(block.Id, extra) : null);
    }

    private async Task<PlanReply> LessTimeAsync(PlanChange change, CancellationToken ct)
    {
        if (Find(change.Block) is not { } found) return NoBlock(change.Block);
        var (plan, block) = found;
        var less = Math.Min(Math.Clamp(change.Minutes ?? 15, 5, 600), block.Minutes - 5);
        if (less <= 0) return PlanReply.Fail($"«{block.Title}» è già di {Duration(block.Minutes)}");
        var blocks = plan.Blocks.Select(b => b.Copy()).ToList();
        blocks.First(b => b.Id == block.Id).Minutes -= less;
        var changed = await RearrangeAsync(plan, blocks, block.Id, ct);
        return await ApplyOrAskAsync(plan, changed, $"«{block.Title}» ora dura {Duration(block.Minutes - less)}", ct, () => Extend(block.Id, -less));
    }

    /// <summary>"Facciamo dalle 11 alle 12 meno un quarto": the user's own times for a block.</summary>
    private async Task<PlanReply> RetimeAsync(PlanChange change, CancellationToken ct)
    {
        if (Find(change.Block) is not { } found) return NoBlock(change.Block);
        var (plan, block) = found;
        var now = Now;
        var running = store.Read(d => d.Session?.BlockId == block.Id);
        var day = change.Date?.Date ?? (running || block.Start.Date >= now.Date ? block.Start.Date : now.Date);
        var (start, minutes) = NewTimes(block, day, change);
        if (minutes is < 5 or > 720) return PlanReply.Fail("Quell'orario non torna: dimmi da che ora a che ora");
        var blocks = plan.Blocks.Select(b => b.Copy()).ToList();
        var mine = blocks.First(b => b.Id == block.Id);
        (mine.Start, mine.Minutes) = (start, minutes);
        var changed = await RearrangeAsync(plan, blocks, mine.Id, ct);
        var say = $"Va bene: «{block.Title}» {DayName(start)} dalle {start:HH:mm} alle {mine.End:HH:mm}";
        return await ApplyOrAskAsync(plan, changed, say, ct, running ? () => SetEnd(block.Id, mine.End) : null);
    }

    private static (DateTime Start, int Minutes) NewTimes(PlanBlock block, DateTime day, PlanChange change)
    {
        var start = day + (change.From ?? block.Start.TimeOfDay);
        var minutes = change.To is { } to ? (int)(day + to - start).TotalMinutes : change.Minutes ?? block.Minutes;
        return (start, minutes);
    }

    /// <summary>New times said before the yes: the proposal changes and is asked again.</summary>
    private PlanReply RetimeProposal(WorkPlan plan, PlanChange change)
    {
        var words = ProjectStore.Fold(change.Block ?? "");
        var block = words.Length == 0 ? plan.Blocks.FirstOrDefault()
            : plan.Blocks.FirstOrDefault(b => ProjectStore.Fold(b.Title).Contains(words, StringComparison.Ordinal))
              ?? (ProjectStore.Fold(plan.Title).Contains(words, StringComparison.Ordinal) ? plan.Blocks.FirstOrDefault() : null);
        if (block is null) return NoBlock(change.Block);
        var (start, minutes) = NewTimes(block, change.Date?.Date ?? block.Start.Date, change);
        if (minutes is < 5 or > 720) return PlanReply.Fail("Quell'orario non torna: dimmi da che ora a che ora");
        (block.Start, block.Minutes) = (start, minutes);
        // The blocks it now covers move after it.
        var end = block.End;
        foreach (var other in plan.Blocks.Where(b => b != block && b.End > start).OrderBy(b => b.Start).ToList())
        {
            if (other.Start >= end.AddMinutes(Scheduler.Break)) continue;
            other.Start = end.AddMinutes(Scheduler.Break);
            end = other.End;
        }
        plan.Blocks = plan.Blocks.OrderBy(b => b.Start).ToList();
        var card = (JsonObject)CurrentProposal!.Card.DeepClone();
        card["rows"] = Rows(plan.Blocks);
        return Stage("plan", $"Va bene: «{block.Title}» {DayName(start)} dalle {start:HH:mm} alle {block.End:HH:mm}.", "Vado?", card, c => CommitAsync(plan, c), plan);
    }

    private async Task<PlanReply> PostponeAsync(PlanChange change, CancellationToken ct)
    {
        if (Find(change.Block) is not { } found) return NoBlock(change.Block);
        var (plan, block) = found;
        var now = Now;
        var to = change.Date ?? now.Date.AddDays(1);
        if (to.TimeOfDay == TimeSpan.Zero) to = to.Date + DayRules.From(store.Read(d => d.Preferences)).Start;
        if (to <= now) to = now;
        var blocks = plan.Blocks.Select(b => b.Copy()).ToList();
        var mine = blocks.First(b => b.Id == block.Id);
        var rules = DayRules.From(store.Read(d => d.Preferences)) with { Sundays = true };
        var ignore = plan.Blocks.SelectMany(b => new[] { b.Id, b.EventId }).Where(x => x is not null).ToList();
        var (busy, _) = await BusyAsync(to, to.AddDays(14), ignore, ct);
        busy.AddRange(blocks.Where(b => !b.Done && b.Id != mine.Id).Select(b => new Busy(b.Start, b.End.AddMinutes(Scheduler.Break))));
        // Same hour of the day when it is free, else the first free time from then.
        var wanted = change.Date is { TimeOfDay: var t } && t != TimeSpan.Zero ? to : to.Date + mine.Start.TimeOfDay;
        if (wanted > now && !busy.Any(b => b.Start < wanted.AddMinutes(mine.Minutes) && b.End > wanted)) mine.Start = wanted;
        else
        {
            var (placed, _) = Scheduler.Plan(new[] { new WorkItem(mine.Title, Math.Min(mine.Minutes, Scheduler.MaxBlock)) }, to, to.AddDays(14), busy, rules);
            if (placed.Count == 0) return PlanReply.Fail("Non trovo un buco libero nei prossimi giorni");
            mine.Start = placed[0].Start;
        }
        store.Change(d => d.Preferences.Samples.Add(new WorkSample(block.Minutes, 0, block.Start.Hour, true)));
        var changed = await RearrangeAsync(plan, blocks, mine.Id, ct);
        return await ApplyOrAskAsync(plan, changed, $"Sposto «{block.Title}» a {When(mine.Start)}", ct, () => EndSessionOn(block.Id));
    }

    private async Task<PlanReply> AddAsync(PlanChange change, CancellationToken ct)
    {
        var title = change.Block?.Trim();
        if (string.IsNullOrEmpty(title)) return PlanReply.Fail("Cosa aggiungo?");
        var plan = Current()?.Plan ?? store.Read(d => d.Plans.Where(p => !p.Finished).OrderByDescending(p => p.Created).FirstOrDefault());
        if (plan is null) return PlanReply.Fail("Non c'è un piano aperto: dimmi cosa devi fare ed entro quando");
        var blocks = plan.Blocks.Select(b => b.Copy()).ToList();
        foreach (var part in Scheduler.Split(new[] { new WorkItem(title.Length > 80 ? title[..80] : title, change.Minutes ?? 60) }))
            blocks.Add(new PlanBlock { Id = Scheduler.NewId(), Title = part.Title, Minutes = part.Minutes, Start = DateTime.MinValue });
        if (plan.ProjectId is { } pid) LinkTasks(pid, blocks);
        var changed = await RearrangeAsync(plan, blocks, null, ct);
        return await ApplyOrAskAsync(plan, changed, $"Aggiungo «{title}» a «{plan.Title}»", ct, ask: true);
    }

    private async Task<PlanReply> RemoveAsync(PlanChange change, CancellationToken ct)
    {
        if (Find(change.Block) is not { } found) return NoBlock(change.Block);
        var (plan, block) = found;
        EndSessionOn(block.Id);
        if (block.ReminderId is { } r) Timers?.Cancel(r);
        if (block.EventId is { } ev && Calendar is { Connected: true } calendar)
            try { await calendar.DeleteAsync(ev, ct); } catch (Exception e) when (e is not OperationCanceledException) { /* the event stays */ }
        store.Change(d => { plan.Blocks.Remove(block); if (plan.Blocks.Count == 0) d.Plans.Remove(plan); });
        return new PlanReply($"Tolto «{block.Title}» dal piano");
    }

    private async Task<PlanReply> ReplanAsync(CancellationToken ct)
    {
        var plans = store.Read(d => d.Plans.Where(p => !p.Finished).OrderBy(p => p.Deadline).ToList());
        if (plans.Count == 0) return PlanReply.Fail("Non ci sono piani aperti");
        foreach (var plan in plans)
        {
            var changed = await RearrangeAsync(plan, plan.Blocks.Select(b => b.Copy()).ToList(), null, ct);
            if (changed.Changed.Count > 0 || changed.LeftOut.Count > 0) return await ApplyOrAskAsync(plan, changed, $"Riorganizzo «{plan.Title}»", ct, ask: true);
        }
        return new PlanReply("Il piano è già a posto: non c'è niente da spostare");
    }

    private PlanReply DropPlan(PlanChange change)
    {
        var plan = Find(change.Block)?.Plan;
        if (plan is null) return NoBlock(change.Block);
        return Stage("drop", $"Cancello tutto il piano «{plan.Title}», anche dal calendario.", "Vado?", new JsonObject { ["title"] = plan.Title, ["rows"] = new JsonArray(), ["confirm"] = "Vai: cancella" }, _ =>
        {
            foreach (var b in plan.Blocks) EndSessionOn(b.Id);
            store.Change(d => { Drop(plan); d.Plans.Remove(plan); });
            return Task.FromResult(new PlanReply($"Piano «{plan.Title}» cancellato"));
        });
    }

    private sealed record Rearranged(List<PlanBlock> Blocks, List<(PlanBlock New, PlanBlock? Old)> Changed, List<string> LeftOut);

    /// <summary>
    /// Keeps the blocks that still fit and finds a new time for those that are in the past, after the deadline or on top
    /// of something else. <paramref name="keep"/> stays where it is.
    /// </summary>
    private async Task<Rearranged> RearrangeAsync(WorkPlan plan, List<PlanBlock> blocks, string? keep, CancellationToken ct)
    {
        var now = Now;
        var ignore = plan.Blocks.SelectMany(b => new[] { b.Id, b.EventId }).Where(x => x is not null).ToList();
        var deadline = plan.Deadline > now.AddHours(1) ? plan.Deadline : now.Date.AddDays(3);
        var (busy, _) = await BusyAsync(now, deadline.AddDays(7), ignore, ct);
        var moving = new List<PlanBlock>();
        foreach (var b in blocks.Where(b => !b.Done).OrderBy(b => b.Id == keep ? 0 : 1).ThenBy(b => b.Start == DateTime.MinValue ? DateTime.MaxValue : b.Start))
        {
            var clash = busy.Any(x => x.Start < b.End && x.End > b.Start);
            if (b.Id != keep && (b.Start == DateTime.MinValue || b.End <= now || b.End > deadline || clash)) moving.Add(b);
            else busy.Add(new Busy(b.Start, b.End.AddMinutes(Scheduler.Break)));
        }
        var left = new List<string>();
        var rules = DayRules.From(store.Read(d => d.Preferences));
        foreach (var b in moving)
        {
            var (placed, _) = Scheduler.Plan(new[] { new WorkItem(b.Title, Math.Min(b.Minutes, Scheduler.MaxBlock)) }, now, deadline, busy, rules with { Sundays = true });
            if (placed.Count == 0)
            {
                left.Add(b.Title);
                // Kept in the plan, after the deadline, so it is not forgotten.
                (placed, _) = Scheduler.Plan(new[] { new WorkItem(b.Title, Math.Min(b.Minutes, Scheduler.MaxBlock)) }, deadline, deadline.AddDays(7), busy, rules with { Sundays = true });
                if (placed.Count == 0) continue;
            }
            b.Start = placed[0].Start;
            busy.Add(new Busy(b.Start, b.End.AddMinutes(Scheduler.Break)));
        }
        blocks.RemoveAll(b => b.Start == DateTime.MinValue);
        var changed = blocks.Select(b => (New: b, Old: plan.Blocks.FirstOrDefault(o => o.Id == b.Id)))
            .Where(x => x.Old is null || x.Old.Start != x.New.Start || x.Old.Minutes != x.New.Minutes).OrderBy(x => x.New.Start).ToList();
        return new Rearranged(blocks, changed, left);
    }

    /// <summary>One block changed: done at once. Several, or <paramref name="ask"/>: shown and applied after "vai".</summary>
    private async Task<PlanReply> ApplyOrAskAsync(WorkPlan plan, Rearranged r, string say, CancellationToken ct, Action? after = null, bool ask = false)
    {
        var risk = r.LeftOut.Count > 0 ? $" Attenzione: prima di {Day(plan.Deadline)} non ci sta {string.Join(", ", r.LeftOut)}." : "";
        async Task<PlanReply> Apply(CancellationToken c)
        {
            var problem = false;
            var ids = r.Changed.Select(x => x.New.Id).ToHashSet();
            foreach (var block in r.Blocks.Where(b => ids.Contains(b.Id))) problem |= !await ScheduleAsync(plan, block, c);
            store.Change(d =>
            {
                var at = d.Plans.FindIndex(p => p.Id == plan.Id);
                if (at >= 0) d.Plans[at].Blocks = r.Blocks.OrderBy(b => b.Start).ToList();
            });
            after?.Invoke();
            return new PlanReply(say + risk + (problem ? " Il calendario non ha risposto: aggiornalo a mano o riprova." : ""));
        }
        if (!ask && r.Changed.Count <= 1) return await Apply(ct);
        var card = new JsonObject
        {
            ["title"] = plan.Title, ["subtitle"] = "Nuovo piano", ["rows"] = new JsonArray(r.Changed.Select(x => (JsonNode)Row(x.New, x.Old)).ToArray()),
            ["confirm"] = Calendar?.Connected == true ? "Vai: aggiorna il calendario" : "Vai",
        };
        var list = string.Join(", ", r.Changed.Take(5).Select(x => $"{x.New.Title} {When(x.New.Start)}"));
        return Stage("change", $"{say}. Cambiano: {list}.{risk}", "Vado?", card, Apply);
    }

    // ================================================================ the PC

    private async Task<IReadOnlyList<WindowInfo>> OpenWindowsAsync(CancellationToken ct)
    {
        if (ListWindows is not null) return await ListWindows(ct);
        return Windows is { IsSupported: true } w ? w.List() : Array.Empty<WindowInfo>();
    }

    /// <param name="minutes">How long, when the user said it; <paramref name="from"/>/<paramref name="to"/>: or the times.</param>
    public async Task<PlanReply> ProposeStartAsync(string? words, IReadOnlyList<string>? keep = null, IReadOnlyList<string>? close = null, IReadOnlyList<string>? apps = null,
        CancellationToken ct = default, int? minutes = null, TimeSpan? from = null, TimeSpan? to = null)
    {
        Sync();
        WorkPlan plan;
        PlanBlock block;
        var created = false;
        if (Find(words) is { } found) (plan, block) = found;
        else if (!string.IsNullOrWhiteSpace(words) && projects.Find(words) is { } project)
        {
            var existing = store.Read(d => d.Plans.FirstOrDefault(p => !p.Finished && p.ProjectId == project.Id));
            if (existing is not null) (plan, block) = (existing, existing.Blocks.Where(b => !b.Done).OrderBy(b => b.Start).First());
            else
            {
                (plan, block) = await PlanForAsync(project, ct);
                created = true;
            }
        }
        else return NoBlock(words);

        var now = Now;
        if (to is { } end) minutes = (int)(now.Date + end - (from is { } f ? now.Date + f : now)).TotalMinutes;
        if (minutes is < 5 or > 720) return PlanReply.Fail("Quell'orario non torna: dimmi per quanto, o fino a che ora");
        var length = minutes ?? block.Minutes;
        var prefs = store.Read(d => d.Preferences);
        var env = WorkEnvironment.Decide(await OpenWindowsAsync(ct),
            plan.Apps.Concat(apps ?? Array.Empty<string>()).ToList(), plan.Materials, prefs.KeepOpen, keep ?? Array.Empty<string>(), close ?? Array.Empty<string>());
        var opening = env.Open.Select(a => a.Name).Concat(env.Files.Select(f => f.Name)).ToList();
        var say = $"Iniziamo «{block.Title}», {Duration(length)}, fino alle {now.AddMinutes(length):HH:mm}.";
        var breaks = Breaks.Inside(now, now.AddMinutes(length), prefs);
        if (breaks.Count > 0) say += $" Con {(breaks.Count == 1 ? "una pausa" : $"{breaks.Count} pause")} di {Duration(prefs.BreakMinutes)}, la prima alle {breaks[0].Start:HH:mm}.";
        if (Leaving(block.Id) is { } leaving) say += $" Lascio «{leaving.Block.Title}»: mancano circa {Duration(leaving.Left)}, li rimetto in calendario.";
        if (plan.Resume is { Length: > 0 } resume) say += $" Eri rimasto qui: {resume}.";
        if (opening.Count > 0) say += $" Apro {string.Join(", ", opening)}.";
        if (env.Close.Count > 0) say += $" Chiudo {string.Join(", ", env.Close.Select(a => a.Name))}.";
        if (opening.Count == 0 && env.Close.Count == 0) say += " Il PC è già a posto.";
        if (plan.Searches.Count > 0) say += $" Apro la ricerca di {string.Join(" e di ", plan.Searches)}.";
        var card = new JsonObject
        {
            ["title"] = block.Title, ["subtitle"] = $"Preparo il PC · {Duration(length)}", ["rows"] = new JsonArray(),
            ["open"] = Apps(env.Open.Concat(env.Files.Select(f => new EnvApp(f.Name, "file")))), ["close"] = Apps(env.Close), ["keep"] = Apps(env.Keep),
            ["confirm"] = "Vai",
        };
        return Stage("start", say, "Vado?", card, async c =>
        {
            if (created) store.Change(d => d.Plans.Add(plan));
            return await StartAsync(plan.Id, block.Id, env, minutes, c);
        }, block: block.Id);
    }

    /// <summary>A project with no time set yet: one block, starting now, on its most urgent task.</summary>
    private async Task<(WorkPlan, PlanBlock)> PlanForAsync(Project project, CancellationToken ct)
    {
        var task = project.Tasks.Where(t => !t.Done).OrderBy(t => t.Due ?? "9999").FirstOrDefault();
        var now = Now;
        var block = new PlanBlock { Id = Scheduler.NewId(), Title = task?.Title ?? project.Name, TaskId = task?.Id, Start = Scheduler.RoundUp(now, 5), Minutes = 60 };
        var deadline = project.Deadline is { } pd ? DateOnly.ParseExact(pd, "yyyy-MM-dd", CultureInfo.InvariantCulture).ToDateTime(new TimeOnly(23, 59)) : now.Date.AddDays(7);
        var materials = FindFiles is null ? new List<PlanMaterial>() : (await FindFiles(project.Name, ct)).ToList();
        var plan = new WorkPlan { Id = Scheduler.NewId(), Title = project.Name, ProjectId = project.Id, Deadline = deadline, Created = now, Blocks = new() { block }, Materials = materials };
        return (plan, block);
    }

    /// <summary>Minutes of real work in a session: without the breaks.</summary>
    private int Worked(WorkSession s, DateTime now)
    {
        var at = s.PausedAt ?? now;
        var planned = Breaks.Taken(Breaks.Inside(s.Started, s.EndsAt, store.Read(d => d.Preferences)), at);
        return Math.Max(0, (int)(at - s.Started).TotalMinutes - s.PausedMinutes - planned);
    }

    /// <summary>The unfinished block of another session, and the minutes it still needs.</summary>
    private (WorkPlan Plan, PlanBlock Block, int Left)? Leaving(string next)
    {
        var (session, plan) = store.Read(d => (d.Session, d.Plans.FirstOrDefault(p => p.Id == d.Session?.PlanId)));
        if (session is null || session.BlockId == next || plan?.Blocks.FirstOrDefault(b => b.Id == session.BlockId && !b.Done) is not { } block) return null;
        return (plan, block, Math.Max(15, (block.Minutes - Worked(session, Now) + 4) / 5 * 5));
    }

    private Task<ActionResult> RunAsync(string type, JsonObject args, CancellationToken ct) =>
        Run is null ? Task.FromResult(ActionResult.Fail("non disponibile")) : Run(new ActionDefinition { Type = type, Parameters = args }, ct);

    /// <summary>Asks the windows to close, like the X button: an app with unsaved work shows its question and stays.</summary>
    private async Task<bool> AskToCloseAsync(string process, CancellationToken ct)
    {
        var mine = (await OpenWindowsAsync(ct)).Where(x => x.ProcessName.Equals(process, StringComparison.OrdinalIgnoreCase)).ToList();
        if (mine.Count == 0) return false;
        if (CloseRemote is not null) await CloseRemote(process, ct);
        else if (Windows is { IsSupported: true } w)
            foreach (var window in mine) w.Apply(window.Handle, WindowCommand.Close);
        else return false;
        return true;
    }

    private async Task<PlanReply> StartAsync(string planId, string blockId, EnvironmentPlan env, int? minutes, CancellationToken ct)
    {
        var found = store.Read(d => d.Plans.FirstOrDefault(p => p.Id == planId) is { } p && p.Blocks.FirstOrDefault(b => b.Id == blockId) is { } b ? (p, b) : default);
        if (found.p is null) return PlanReply.Fail("Quel blocco non c'è più");
        var (plan, block) = found;
        var closed = new List<string>();
        foreach (var app in env.Close)
            if (await AskToCloseAsync(app.Name, ct)) closed.Add(app.Name);
        var opened = new List<string>();
        var failed = new List<string>();
        foreach (var app in env.Open)
        {
            var r = await RunAsync("application.launch", new JsonObject { ["application"] = app.Name }, ct);
            (r.IsSuccess ? opened : failed).Add(app.Name);
        }
        foreach (var file in env.Files)
            if (!(await RunAsync("files.open_found", new JsonObject { ["id"] = file.Id }, ct)).IsSuccess) failed.Add(file.Name);
        foreach (var query in plan.Searches)
            await RunAsync("web.search_browser", new JsonObject { ["query"] = query }, ct);
        if (closed.Count + opened.Count + env.Files.Count > 0) await Task.Delay(Settle, ct);
        // Two documents side by side.
        var editors = env.Files.Select(f => WorkEnvironment.AppByExtension.GetValueOrDefault(Path.GetExtension(f.Name))).Where(a => a is not null).Distinct().ToList();
        if (editors.Count == 2)
            for (var i = 0; i < 2; i++)
                await RunAsync("window.place", new JsonObject { ["application"] = WorkEnvironment.ProcessOf(editors[i]!), ["position"] = i == 0 ? "sinistra" : "destra" }, ct);
        var left = closed.Count > 0 ? await OpenWindowsAsync(ct) : Array.Empty<WindowInfo>();
        var still = closed.Where(p => left.Any(x => x.ProcessName.Equals(p, StringComparison.OrdinalIgnoreCase))).ToList();
        closed = closed.Except(still).ToList();

        var now = Now;
        var leaving = Leaving(block.Id);
        var length = minutes ?? block.Minutes;
        store.Change(d =>
        {
            if (d.Session is { } previous) CancelTimers(previous);
            if (block.ReminderId is { } r) { Timers?.Cancel(r); block.ReminderId = null; }
            // Started at another time than planned, or for another length: the block says so.
            if (minutes is not null || block.Start > now || (now - block.Start).TotalMinutes > 15) block.Start = now;
            block.Minutes = length;
            d.Session = new WorkSession
            {
                PlanId = plan.Id, BlockId = block.Id, Started = now, EndsAt = now.AddMinutes(length),
                Closed = (d.Session?.Closed ?? new()).Concat(closed).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                Opened = (d.Session?.Opened ?? new()).Concat(opened).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            };
        });
        SetTimers();
        await ScheduleAsync(plan, block, ct);
        store.Change(_ => { });
        var say = $"«{block.Title}» è partito, hai {Duration(length)}";
        if (leaving is { } l) say += $". «{l.Block.Title}» lo riprendi {When(await CarryOverAsync(l.Plan, l.Block, l.Left, block.End.AddMinutes(Scheduler.Break), ct))}";
        if (still.Count > 0) say += $". {string.Join(", ", still)} è ancora aperto, forse chiede di salvare: non lo forzo";
        if (failed.Count > 0) say += $". Non sono riuscita ad aprire {string.Join(", ", failed)}";
        return new PlanReply(say);
    }

    /// <summary>Puts what is left of an interrupted block back in the free time.</summary>
    private async Task<DateTime> CarryOverAsync(WorkPlan plan, PlanBlock block, int left, DateTime from, CancellationToken ct)
    {
        var blocks = plan.Blocks.Select(b => b.Copy()).ToList();
        var mine = blocks.First(b => b.Id == block.Id);
        mine.Minutes = Math.Min(left, Scheduler.MaxBlock);
        var ignore = plan.Blocks.SelectMany(b => new[] { b.Id, b.EventId }).Where(x => x is not null).ToList();
        var (busy, _) = await BusyAsync(from, from.AddDays(14), ignore, ct);
        busy.AddRange(blocks.Where(b => !b.Done && b.Id != mine.Id).Select(b => new Busy(b.Start, b.End.AddMinutes(Scheduler.Break))));
        busy.AddRange(store.Read(d => d.Plans.Where(p => p.Id != plan.Id && p.Id == d.Session?.PlanId).SelectMany(p => p.Blocks)
            .Where(b => b.Id == d.Session!.BlockId).Select(b => new Busy(b.Start, b.End.AddMinutes(Scheduler.Break))).ToList()));
        var (placed, _) = Scheduler.Plan(new[] { new WorkItem(mine.Title, mine.Minutes) }, from, from.AddDays(14), busy, DayRules.From(store.Read(d => d.Preferences)) with { Sundays = true });
        mine.Start = placed.Count > 0 ? placed[0].Start : from.Date.AddDays(1).AddHours(9);
        await ScheduleAsync(plan, mine, ct);
        store.Change(d =>
        {
            var p = d.Plans.FirstOrDefault(x => x.Id == plan.Id);
            if (p is not null) p.Blocks = blocks.OrderBy(b => b.Start).ToList();
        });
        return mine.Start;
    }

    // ================================================================ timers and breaks

    private void CancelTimers(WorkSession s)
    {
        if (s.TimerId is { } t) Timers?.Cancel(t);
        foreach (var id in s.BreakTimers) Timers?.Cancel(id);
        s.TimerId = null;
        s.BreakTimers.Clear();
    }

    /// <summary>The end of the session and its breaks, set again after every change.</summary>
    private void SetTimers() => store.Change(d =>
    {
        if (d.Session is not { } s) return;
        CancelTimers(s);
        var block = d.Plans.SelectMany(p => p.Blocks).FirstOrDefault(b => b.Id == s.BlockId);
        if (block is null || s.PausedAt is not null || s.EndsAt <= Now) return;
        foreach (var pause in Breaks.Inside(s.Started, s.EndsAt, d.Preferences))
        {
            if (pause.Start > Now && Timers?.Set($"Pausa di {Duration(d.Preferences.BreakMinutes)}: stacca un attimo", pause.Start, timer: true) is { } a) s.BreakTimers.Add(a);
            if (pause.End > Now && Timers?.Set($"Pausa finita, si riprende con «{block.Title}»", pause.End, timer: true) is { } b) s.BreakTimers.Add(b);
        }
        s.TimerId = Timers?.Set($"Tempo finito per «{block.Title}». Di' «fatto» o «mi serve più tempo»", s.EndsAt, timer: true);
    });

    private void Extend(string blockId, int minutes)
    {
        store.Change(d => { if (d.Session is { } s && s.BlockId == blockId) s.EndsAt = s.EndsAt.AddMinutes(minutes); });
        if (store.Read(d => d.Session?.BlockId == blockId)) SetTimers();
    }

    private void SetEnd(string blockId, DateTime end)
    {
        store.Change(d => { if (d.Session is { } s && s.BlockId == blockId) s.EndsAt = end; });
        SetTimers();
    }

    /// <summary>"Faccio una pausa": the countdown stops until "riprendo".</summary>
    private PlanReply Pause(int? minutes)
    {
        var session = store.Read(d => d.Session);
        if (session is null || session.BlockId.Length == 0) return PlanReply.Fail("Non c'è una sessione da mettere in pausa");
        if (session.PausedAt is not null) return new PlanReply("Sei già in pausa: di' «riprendo» quando vuoi");
        var now = Now;
        var length = minutes is { } m ? Math.Clamp(m, 1, 240) : (int?)null;
        store.Change(d =>
        {
            var s = d.Session!;
            CancelTimers(s);
            s.PausedAt = now;
            if (length is { } n) s.TimerId = Timers?.Set("Pausa finita: di' «riprendo» e il tempo riparte", now.AddMinutes(n), timer: true);
        });
        return new PlanReply(length is { } l ? $"Pausa di {Duration(l)}: ti chiamo alle {now.AddMinutes(l):HH:mm}" : "In pausa: il tempo è fermo. Di' «riprendo» quando vuoi");
    }

    private async Task<PlanReply> ResumeAsync(CancellationToken ct)
    {
        var (session, plan) = store.Read(d => (d.Session, d.Plans.FirstOrDefault(p => p.Id == d.Session?.PlanId)));
        if (session?.PausedAt is not { } since || plan?.Blocks.FirstOrDefault(b => b.Id == session.BlockId) is not { } block) return PlanReply.Fail("Non sei in pausa");
        var lost = Math.Max(0, (int)Math.Round((Now - since).TotalMinutes));
        store.Change(d =>
        {
            var s = d.Session!;
            s.PausedAt = null;
            s.PausedMinutes += lost;
            s.EndsAt = s.EndsAt.AddMinutes(lost);
        });
        SetTimers();
        var end = store.Read(d => d.Session!.EndsAt);
        var say = $"Si riprende: finisci alle {end:HH:mm}";
        if (lost == 0) return new PlanReply(say);
        // The block in the calendar ends later, and what it now covers moves.
        var blocks = plan.Blocks.Select(b => b.Copy()).ToList();
        blocks.First(b => b.Id == block.Id).Minutes += lost;
        var changed = await RearrangeAsync(plan, blocks, block.Id, ct);
        return await ApplyOrAskAsync(plan, changed, say, ct);
    }

    private void EndSessionOn(string blockId) => store.Change(d =>
    {
        if (d.Session is not { } s || s.BlockId != blockId) return;
        CancelTimers(s);
        (s.BlockId, s.PausedAt) = ("", null);
    });

    /// <summary>"Ora voglio smettere": saves where the user got to, puts the rest back in the calendar, puts the PC back.</summary>
    public PlanReply ProposeStop(string? note = null)
    {
        var session = store.Read(d => d.Session);
        var current = Current();
        if (session is null && current is null) return PlanReply.Fail("Non c'è nessuna sessione aperta");
        var now = Now;
        int left = 0;
        if (current is { } c && session?.BlockId == c.Block.Id) left = Math.Max(15, (c.Block.Minutes - Worked(session, now) + 4) / 5 * 5);
        var close = session?.Opened ?? new();
        var reopen = session?.Closed ?? new();
        var say = left > 0 ? $"Mi segno dove sei: per «{current!.Value.Block.Title}» mancano circa {Duration(left)}, li rimetto in calendario." : "Chiudo la sessione.";
        if (close.Count > 0) say += $" Chiudo {string.Join(", ", close)}.";
        if (reopen.Count > 0) say += $" Riapro {string.Join(", ", reopen)}.";
        var card = new JsonObject
        {
            ["title"] = "Fine sessione", ["subtitle"] = current?.Block.Title ?? "", ["rows"] = new JsonArray(),
            ["close"] = Apps(close.Select(a => new EnvApp(a, "aperta per il lavoro"))), ["open"] = Apps(reopen.Select(a => new EnvApp(a, "era aperta prima"))), ["confirm"] = "Vai",
        };
        return Stage("stop", say, "Vado?", card, async ct =>
        {
            var said = "Sessione chiusa";
            if (current is { } cur)
            {
                store.Change(d =>
                {
                    var p = d.Plans.FirstOrDefault(x => x.Id == cur.Plan.Id);
                    if (p is not null && !string.IsNullOrWhiteSpace(note)) p.Resume = note.Trim().Length > 300 ? note.Trim()[..300] : note.Trim();
                });
                if (left > 0) said += $", il resto di «{cur.Block.Title}» è {When(await CarryOverAsync(cur.Plan, cur.Block, left, Now.AddHours(1), ct))}";
            }
            foreach (var app in close) await AskToCloseAsync(WorkEnvironment.ProcessOf(app), ct);
            await ReopenAsync(reopen, ct);
            store.Change(d => { if (d.Session is { } s) CancelTimers(s); d.Session = null; });
            return new PlanReply(said);
        });
    }

    private async Task<List<string>> ReopenAsync(IReadOnlyList<string> apps, CancellationToken ct)
    {
        var failed = new List<string>();
        foreach (var app in apps)
            if (!(await RunAsync("application.launch", new JsonObject { ["application"] = app }, ct)).IsSuccess) failed.Add(app);
        return failed;
    }

    /// <summary>"Rimetti il PC come prima": reopens what was closed for the work.</summary>
    public PlanReply ProposeRestore()
    {
        var closed = store.Read(d => d.Session?.Closed.ToList() ?? new());
        if (closed.Count == 0) return PlanReply.Fail("Non ho chiuso niente da riaprire");
        var card = new JsonObject { ["title"] = "Rimetto il PC come prima", ["rows"] = new JsonArray(), ["open"] = Apps(closed.Select(a => new EnvApp(a, "era aperta prima"))), ["confirm"] = "Vai" };
        return Stage("restore", $"Riapro {string.Join(", ", closed)}.", "Vado?", card, async ct =>
        {
            var failed = await ReopenAsync(closed, ct);
            store.Change(d => { if (d.Session is { } s) s.Closed.Clear(); });
            return new PlanReply(failed.Count == 0 ? "PC rimesso come prima" : $"Non sono riuscita a riaprire {string.Join(", ", failed)}", failed.Count == 0);
        });
    }

    /// <summary>"Spotify lascialo sempre aperto", working hours, Sundays.</summary>
    public PlanReply Preferences(IReadOnlyList<string>? alwaysKeep = null, string? dayStart = null, string? dayEnd = null, bool? sundays = null,
        int? workMinutes = null, int? breakMinutes = null, string? lunchStart = null, string? lunchEnd = null)
    {
        store.Change(d =>
        {
            var p = d.Preferences;
            foreach (var app in alwaysKeep ?? Array.Empty<string>())
                if (app.Trim().Length is > 0 and <= 60 && !p.KeepOpen.Contains(app.Trim(), StringComparer.OrdinalIgnoreCase)) p.KeepOpen.Add(app.Trim());
            if (TimeSpan.TryParse(dayStart, CultureInfo.InvariantCulture, out _)) p.DayStart = dayStart!;
            if (TimeSpan.TryParse(dayEnd, CultureInfo.InvariantCulture, out _)) p.DayEnd = dayEnd!;
            if (sundays is { } s) p.Sundays = s;
            if (workMinutes is { } w) p.WorkMinutes = Math.Clamp(w, 10, 240);
            if (breakMinutes is { } b) p.BreakMinutes = Math.Clamp(b, 0, 60);
            // "none" (or anything that is not a time) takes the lunch break away.
            if (lunchStart is not null) p.LunchStart = TimeSpan.TryParse(lunchStart, CultureInfo.InvariantCulture, out _) ? lunchStart : "";
            if (lunchEnd is not null) p.LunchEnd = TimeSpan.TryParse(lunchEnd, CultureInfo.InvariantCulture, out _) ? lunchEnd : "";
        });
        SetTimers();
        return new PlanReply("Me lo ricordo per la prossima volta");
    }

    // ================================================================ priorities

    /// <summary>Plans that no longer fit in the free time before their deadline (the earliest deadline takes time first).</summary>
    public async Task<IReadOnlyList<string>> WarningsAsync(CancellationToken ct)
    {
        var now = Now;
        var plans = store.Read(d => d.Plans.Where(p => !p.Finished).OrderBy(p => p.Deadline).ToList());
        var warnings = new List<string>();
        if (plans.Count == 0) return warnings;
        var ignore = plans.SelectMany(p => p.Blocks).SelectMany(b => new[] { b.Id, b.EventId }).Where(x => x is not null).ToList();
        var horizon = plans.Max(p => p.Deadline);
        var (busy, _) = await BusyAsync(now, horizon < now ? now : horizon, ignore, ct);
        var rules = DayRules.From(store.Read(d => d.Preferences)) with { Sundays = true };
        var claimed = 0;
        foreach (var p in plans)
        {
            var missed = p.Blocks.Count(b => !b.Done && b.End < now);
            if (p.Deadline <= now) { warnings.Add($"«{p.Title}» è scaduto e mancano {Duration(p.Remaining)}"); continue; }
            var free = Scheduler.FreeMinutes(now, p.Deadline, busy, rules) - claimed;
            if (free < p.Remaining) warnings.Add($"«{p.Title}»: servono {Duration(p.Remaining)} e prima di {Day(p.Deadline)} ne hai {Duration(Math.Max(0, free))}");
            else if (missed > 0) warnings.Add($"«{p.Title}»: {missed} {(missed == 1 ? "blocco saltato" : "blocchi saltati")}, di' «riorganizza»");
            claimed += p.Remaining;
        }
        return warnings;
    }

    /// <summary>"Cosa faccio adesso?": the block of this moment, else what is late, else the most urgent.</summary>
    public async Task<PlanReply> NextAsync(CancellationToken ct)
    {
        Sync();
        var now = Now;
        var warnings = await WarningsAsync(ct);
        var tail = warnings.Count > 0 ? " Attenzione: " + string.Join("; ", warnings.Take(2)) + "." : "";
        if (Current() is { } c) return new PlanReply($"Adesso tocca a «{c.Block.Title}» di «{c.Plan.Title}», fino alle {c.Block.End:HH:mm}. Di' «iniziamo» e preparo il PC.{tail}");
        var open = store.Read(d => d.Plans.SelectMany(p => p.Blocks.Where(b => !b.Done).Select(b => (Plan: p, Block: b))).ToList());
        var late = open.Where(x => x.Block.End <= now).OrderBy(x => x.Plan.Deadline).FirstOrDefault();
        if (late.Block is not null) return new PlanReply($"Sei indietro con «{late.Block.Title}» di «{late.Plan.Title}», consegna {Day(late.Plan.Deadline)}: comincerei da lì.{tail}");
        var next = open.OrderBy(x => x.Block.Start).FirstOrDefault();
        if (next.Block is not null) return new PlanReply($"Il prossimo è «{next.Block.Title}» di «{next.Plan.Title}», {When(next.Block.Start)}. Se hai tempo puoi iniziarlo ora.{tail}");
        var agenda = projects.Agenda(14).FirstOrDefault();
        return new PlanReply(agenda is null ? "Non hai niente in programma" : $"Non hai un piano aperto. La cosa più urgente è «{agenda.Task.Title}» di «{agenda.Project.Name}», scadenza {ProjectStore.When(agenda.DaysLeft)}.{tail}");
    }

    /// <summary>Everything the app shows in the Piani page.</summary>
    public async Task<JsonObject> StateAsync(CancellationToken ct)
    {
        Sync();
        var now = Now;
        var (plans, session) = store.Read(d => (d.Plans.Where(p => !p.Finished).OrderBy(p => p.Deadline).ToList(), d.Session));
        var current = Current();
        var next = current ?? plans.SelectMany(p => p.Blocks.Where(b => !b.Done).Select(b => (p, b))).OrderBy(x => x.b.Start).Select(x => ((WorkPlan, PlanBlock)?)x).FirstOrDefault();
        var warnings = await WarningsAsync(ct);
        JsonObject? Focus((WorkPlan Plan, PlanBlock Block)? x) => x is { } v
            ? new JsonObject { ["blockId"] = v.Block.Id, ["title"] = v.Block.Title, ["plan"] = v.Plan.Title, ["when"] = $"{Cap(DayName(v.Block.Start))} {v.Block.Start:HH:mm} – {v.Block.End:HH:mm}", ["minutes"] = v.Block.Minutes, ["now"] = current is not null }
            : null;
        JsonObject? running = null;
        if (session is not null && plans.SelectMany(p => p.Blocks).FirstOrDefault(b => b.Id == session.BlockId && !b.Done) is { } block)
        {
            var at = session.PausedAt ?? now;
            var breaks = Breaks.Inside(session.Started, session.EndsAt, store.Read(d => d.Preferences));
            var onBreak = breaks.FirstOrDefault(b => b.Start <= at && at < b.End);
            var coming = breaks.FirstOrDefault(b => b.Start > at);
            running = new JsonObject
            {
                ["blockId"] = block.Id, ["title"] = block.Title, ["minutes"] = block.Minutes,
                ["secondsLeft"] = Math.Max(0, (int)(session.EndsAt - at).TotalSeconds),
                ["paused"] = session.PausedAt is not null, ["end"] = $"{session.EndsAt:HH:mm}",
                ["breakSecondsLeft"] = onBreak is null || session.PausedAt is not null ? 0 : (int)(onBreak.End - now).TotalSeconds,
                ["nextBreak"] = coming is null ? null : $"{coming.Start:HH:mm}",
            };
        }
        return new JsonObject
        {
            ["next"] = Focus(next), ["session"] = running, ["canRestore"] = session?.Closed.Count > 0,
            ["warnings"] = new JsonArray(warnings.Select(w => (JsonNode)w).ToArray()),
            ["proposal"] = CurrentProposal?.Card.DeepClone(),
            ["plans"] = new JsonArray(plans.Select(p => (JsonNode)new JsonObject
            {
                ["id"] = p.Id, ["projectId"] = p.ProjectId, ["title"] = p.Title, ["deadline"] = $"consegna {Day(p.Deadline)}",
                ["done"] = p.Blocks.Count(b => b.Done), ["total"] = p.Blocks.Count,
                ["rows"] = Rows(p.Blocks.OrderBy(b => b.Start)), ["materials"] = Materials(p.Materials), ["resume"] = p.Resume,
            }).ToArray()),
        };
    }

    /// <summary>What the online model needs to know while a session is open: the files of the work, by id.</summary>
    public string? SessionContext()
    {
        var (session, plan) = store.Read(d => (d.Session, d.Plans.FirstOrDefault(p => p.Id == d.Session?.PlanId)));
        if (session is null || plan is null) return null;
        var block = plan.Blocks.FirstOrDefault(b => b.Id == session.BlockId);
        var files = plan.Materials.Where(m => m.FileId is not null).Select(m => $"{m.Name} (id {m.FileId})").ToList();
        return $"\nSessione di lavoro in corso: «{block?.Title ?? plan.Title}» del piano «{plan.Title}»." +
               (files.Count > 0 ? $" File del lavoro: {string.Join(", ", files)}. Se non capisce un passaggio usa ask_document con quell'id (modello sul PC; cloud=true solo se lo chiede)." : "");
    }

    // ================================================================ words

    private static JsonArray Rows(IEnumerable<PlanBlock> blocks) => new(blocks.Select(b => (JsonNode)Row(b, null)).ToArray());

    private static JsonObject Row(PlanBlock b, PlanBlock? old)
    {
        var o = new JsonObject
        {
            ["blockId"] = b.Id, ["day"] = Cap(b.Start.ToString("ddd d", It)), ["time"] = $"{b.Start:HH:mm} – {b.End:HH:mm}", ["title"] = b.Title, ["done"] = b.Done, ["taskId"] = b.TaskId,
        };
        if (old is not null && (old.Start != b.Start || old.Minutes != b.Minutes))
            o["was"] = old.Start.Date == b.Start.Date ? $"era {old.Start:HH:mm} – {old.End:HH:mm}" : $"era {old.Start.ToString("ddd", It)} {old.Start:HH:mm}";
        return o;
    }

    private static JsonArray Materials(IEnumerable<PlanMaterial> materials) =>
        new(materials.Select(m => (JsonNode)new JsonObject { ["name"] = m.Name, ["found"] = m.Found, ["where"] = m.Where }).ToArray());

    private static JsonArray Apps(IEnumerable<EnvApp> apps) => new(apps.Select(a => (JsonNode)new JsonObject { ["name"] = a.Name, ["why"] = a.Why }).ToArray());

    public static string Duration(int minutes) => minutes < 60 ? $"{minutes} minuti"
        : minutes % 60 == 0 ? (minutes == 60 ? "un'ora" : $"{minutes / 60} ore")
        : (minutes / 60 == 1 ? "un'ora" : $"{minutes / 60} ore") + $" e {minutes % 60} minuti";

    private static string Cap(string s) => s.Length == 0 ? s : char.ToUpper(s[0], It) + s[1..];

    private string DayName(DateTime d) => (d.Date - Now.Date).Days switch { 0 => "oggi", 1 => "domani", -1 => "ieri", > 1 and < 7 => d.ToString("dddd", It), _ => d.ToString("dddd d MMMM", It) };
    private string DayShort(DateTime d) => DayName(d);
    private string Day(DateTime d) => DayName(d);
    private string When(DateTime d) => $"{DayName(d)} alle {d:HH:mm}";
}
