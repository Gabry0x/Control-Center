using PcControlCenter.Core.Ai;
using PcControlCenter.Core.Jarvis;
using PcControlCenter.Core.Planning;
using PcControlCenter.Core.Projects;
using static PcControlCenter.Tests.J;

namespace PcControlCenter.Tests;

/// <summary>Study and work plans: timed blocks, changes by talking, and the PC prepared only after "vai". Invented data only.</summary>
public class PlanningTests
{
    private readonly string _dir = Directory.CreateTempSubdirectory("pcc-piani-").FullName;

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = new(2027, 1, 11, 9, 0, 0, TimeSpan.Zero); // a Monday
        public override DateTimeOffset GetUtcNow() => Now;
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    private sealed class FakeCalendar : IPlanCalendar
    {
        public List<(DateTime Start, DateTime End, string? Id)> Others { get; } = new();
        public Dictionary<string, (string Title, DateTime Start, DateTime End)> Events { get; } = new();
        private int _next;
        public bool Connected => true;
        public Task<IReadOnlyList<(DateTime Start, DateTime End, string? Id)>> BusyAsync(DateTime from, DateTime to, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<(DateTime, DateTime, string?)>>(Others.Concat(Events.Select(e => (e.Value.Start, e.Value.End, (string?)e.Key))).ToList());
        public Task<string?> CreateAsync(string title, DateTime start, DateTime end, string description, CancellationToken ct)
        {
            var id = "ev" + ++_next;
            Events[id] = (title, start, end);
            return Task.FromResult<string?>(id);
        }
        public Task MoveAsync(string id, string title, DateTime start, DateTime end, CancellationToken ct) { Events[id] = (title, start, end); return Task.CompletedTask; }
        public Task DeleteAsync(string id, CancellationToken ct) { Events.Remove(id); return Task.CompletedTask; }
    }

    private sealed class FakeTimers : IPlanTimers
    {
        public Dictionary<string, (string Text, DateTime At, bool Timer)> Set_ { get; } = new();
        private int _next;
        public string? Set(string text, DateTime at, bool timer) { var id = "t" + ++_next; Set_[id] = (text, at, timer); return id; }
        public void Cancel(string id) => Set_.Remove(id);
    }

    private sealed record Setup(PlanningService Planning, PendingActions Pending, FakeCalendar Calendar, FakeTimers Timers, FakeWindows Windows, List<string> Ran, Clock Clock, ProjectStore Projects);

    private Setup Make()
    {
        var clock = new Clock();
        var projects = new ProjectStore(() => _dir, clock);
        var pending = new PendingActions(clock);
        var calendar = new FakeCalendar();
        var timers = new FakeTimers();
        var windows = new FakeWindows();
        var ran = new List<string>();
        var planning = new PlanningService(new PlanStore(() => _dir, clock), projects, pending, clock)
        {
            Calendar = calendar, Timers = timers, Windows = windows, Settle = TimeSpan.Zero,
            Run = (a, _) => { ran.Add(a.Type + " " + a.Parameters.ToJsonString()); return Task.FromResult(ActionResult.Ok("fatto")); },
            FindMaterial = (name, _) => Task.FromResult(name == "appunti" ? new PlanMaterial { Name = "Appunti.pdf", Found = true, FileId = 7 } : new PlanMaterial { Name = name }),
        };
        return new Setup(planning, pending, calendar, timers, windows, ran, clock, projects);
    }

    private static PlanRequest Week(params (string, int)[] items) => new("Relazione di prova", items, new DateTime(2027, 1, 15, 18, 0, 0), UserEstimates: true,
        Materials: new[] { "appunti" }, Apps: new[] { "word" });

    [Fact]
    public async Task A_plan_is_proposed_first_and_written_only_after_the_yes()
    {
        var s = Make();
        s.Calendar.Others.Add((new DateTime(2027, 1, 11, 9, 0, 0), new DateTime(2027, 1, 11, 12, 0, 0), "lezione"));
        var r = await s.Planning.ProposeAsync(Week(("Indice", 60), ("Capitolo 1", 180)), default);
        Assert.True(r.Staged);
        Assert.Empty(s.Calendar.Events);
        Assert.NotNull(s.Planning.TakeCard());
        Assert.Null(s.Planning.TakeCard());

        var ok = await s.Planning.ConfirmAsync(null, default);
        Assert.True(ok.Ok);
        Assert.Null(s.Pending.Current); // answered with the button: nothing left waiting for a "sì"
        var blocks = s.Planning.Store.Read(d => d.Plans.Single().Blocks.ToList());
        Assert.Equal(240, blocks.Sum(b => b.Minutes));
        Assert.All(blocks, b => Assert.True(b.Start >= new DateTime(2027, 1, 11, 12, 0, 0) && b.End <= new DateTime(2027, 1, 15, 18, 0, 0)));
        Assert.Equal(blocks.Count, s.Calendar.Events.Count);
        Assert.Equal(blocks.Count, s.Timers.Set_.Count);
        Assert.NotNull(s.Projects.Find("Relazione di prova"));
    }

    [Fact]
    public async Task Cancel_leaves_everything_as_it_was()
    {
        var s = Make();
        var r = await s.Planning.ProposeAsync(Week(("Indice", 60)), default);
        s.Planning.Cancel();
        Assert.Null(s.Pending.Current);
        Assert.False((await s.Planning.ConfirmAsync(r.Data!["id"]!.ToString(), default)).Ok);
        Assert.Empty(s.Planning.Store.Read(d => d.Plans));
        Assert.Empty(s.Calendar.Events);
    }

    [Fact]
    public async Task The_PC_is_prepared_only_after_the_yes_and_put_back_when_asked()
    {
        var s = Make();
        await s.Planning.ProposeAsync(Week(("Indice", 60)), default);
        await s.Planning.ConfirmAsync(null, default);
        s.Windows.Add("discord", "Discord");
        s.Windows.Add("chrome", "Ricerca");

        var ask = await s.Planning.ProposeStartAsync(null);
        Assert.True(ask.Staged);
        Assert.Contains("discord", ask.Say);
        Assert.Empty(s.Windows.Applied);
        Assert.Empty(s.Ran);

        var done = await s.Planning.ConfirmAsync(null, default);
        Assert.True(done.Ok);
        Assert.Equal(WindowCommand.Close, Assert.Single(s.Windows.Applied).Command);
        Assert.Contains(s.Ran, x => x.StartsWith("application.launch") && x.Contains("word"));
        Assert.Contains(s.Ran, x => x.StartsWith("files.open_found"));
        // The fake window does not close: like an app asking to save, it is reported and left alone.
        Assert.Contains("non lo forzo", done.Say);
        Assert.Contains(s.Timers.Set_.Values, t => t.Timer);
    }

    [Fact]
    public async Task Done_early_more_time_and_postpone_by_talking()
    {
        var s = Make();
        await s.Planning.ProposeAsync(Week(("Indice", 60), ("Capitolo 1", 60)), default);
        await s.Planning.ConfirmAsync(null, default);
        var first = s.Planning.Store.Read(d => d.Plans.Single().Blocks[0]);
        s.Clock.Now = new DateTimeOffset(first.Start.AddMinutes(20), TimeSpan.Zero);

        var done = await PlanPhrases.HandleAsync(s.Planning, "ho finito", default);
        Assert.NotNull(done);
        Assert.Contains("Spuntato «Indice»", done!.Say);
        Assert.True(first.Done);

        var second = s.Planning.Store.Read(d => d.Plans.Single().Blocks.Single(b => !b.Done));
        var moved = await s.Planning.ChangeAsync(new PlanChange("postpone", second.Title), default);
        if (moved.Staged) await s.Planning.ConfirmAsync(null, default);
        Assert.True(s.Planning.Store.Read(d => d.Plans.Single().Blocks.Single(b => !b.Done)).Start.Date > s.Clock.Now.Date);

        var again = s.Planning.Store.Read(d => d.Plans.Single().Blocks.Single(b => !b.Done));
        s.Clock.Now = new DateTimeOffset(again.Start.AddMinutes(5), TimeSpan.Zero);
        var more = await PlanPhrases.HandleAsync(s.Planning, "mi serve più tempo", default);
        Assert.NotNull(more);
        if (more!.Staged) await s.Planning.ConfirmAsync(null, default);
        Assert.Equal(90, s.Planning.Store.Read(d => d.Plans.Single().Blocks.Where(b => !b.Done).Sum(b => b.Minutes)));
    }

    [Theory]
    [InlineData("ho fatto la spesa")]
    [InlineData("che ora è")]
    [InlineData("iniziamo a parlare di calcio")]
    public async Task Other_sentences_are_left_to_the_AI(string text)
    {
        var s = Make();
        await s.Planning.ProposeAsync(Week(("Indice", 60)), default);
        await s.Planning.ConfirmAsync(null, default);
        Assert.Null(await PlanPhrases.HandleAsync(s.Planning, text, default));
    }

    [Fact]
    public async Task A_plan_that_no_longer_fits_is_pointed_out()
    {
        var s = Make();
        await s.Planning.ProposeAsync(Week(("Capitolo 1", 240)), default);
        await s.Planning.ConfirmAsync(null, default);
        Assert.Empty(await s.Planning.WarningsAsync(default));
        s.Clock.Now = new DateTimeOffset(2027, 1, 15, 17, 0, 0, TimeSpan.Zero);
        Assert.Contains("Relazione di prova", Assert.Single(await s.Planning.WarningsAsync(default)));
    }

    [Fact]
    public void Real_times_correct_Aurora_estimates_and_apps_to_keep_stay_open()
    {
        var prefs = new PlanPreferences();
        for (var i = 0; i < 4; i++) prefs.Samples.Add(new WorkSample(60, 90, 15, false));
        Assert.Equal(1.5, Routine.Factor(prefs));
        Assert.Contains(15, Routine.BestHours(prefs));

        var windows = new[] { new WindowInfo(1, 1, "spotify", "Musica", false, false), new WindowInfo(2, 2, "steam", "Steam", false, false), new WindowInfo(3, 3, "explorer", "", false, false) };
        var env = WorkEnvironment.Decide(windows, new[] { "word" }, Array.Empty<PlanMaterial>(), new[] { "spotify" }, Array.Empty<string>(), Array.Empty<string>());
        Assert.Equal("steam", Assert.Single(env.Close).Name);
        Assert.Equal("word", Assert.Single(env.Open).Name);
        Assert.Equal("spotify", Assert.Single(env.Keep).Name);
    }

    [Theory]
    [InlineData("vai", ConfirmationAnswer.Yes)]
    [InlineData("annulla tutto", ConfirmationAnswer.No)]
    [InlineData("lascia aperto discord", ConfirmationAnswer.Other)]
    [InlineData("tieni anche spotify", ConfirmationAnswer.Other)]
    [InlineData("lascia stare", ConfirmationAnswer.No)]
    public void A_change_is_not_a_no(string text, ConfirmationAnswer expected) => Assert.Equal(expected, PendingActions.Classify(text));

    [Fact]
    public async Task Aurora_answers_vai_and_cosa_faccio_adesso_without_the_online_model()
    {
        var s = Make();
        var host = new TestHost(planning: s.Planning, projects: s.Projects, pending: s.Pending, time: s.Clock);
        var made = await host.Run("planning.plan", O(("title", "Relazione di prova"), ("steps", new JsonArray("Indice|60")), ("deadline", "2027-01-15")), ActionSource.Ai);
        Assert.Equal(ActionStatus.Succeeded, made.Status);
        Assert.Contains("NOT DONE YET", made.Message);
        Assert.Empty(s.Calendar.Events);

        var jarvis = new JarvisAssistant(host.Engine, new UnreachableLlm(), new JarvisMemory(), new AutoConfirm(false), () => "PC", s.Clock) { Pending = s.Pending, Planning = s.Planning };
        await jarvis.AskAsync("vai");
        Assert.NotEmpty(s.Calendar.Events);

        var next = await jarvis.AskAsync("cosa faccio adesso?");
        Assert.Contains("Indice", next);
    }

    [Theory]
    [InlineData("devo consegnare la relazione venerdì, organizzami la settimana", "make_plan")]
    [InlineData("ho due ore e sono disperso", "make_plan")]
    [InlineData("iniziamo", "work_session")]
    public void Aurora_is_offered_the_planning_tools(string request, string tool)
    {
        var offered = ToolSelector.Select(ToolCatalog.Build(new TestHost().Engine.GetDescriptors()), request, Array.Empty<string>());
        Assert.Contains(offered, t => t.Name == tool);
    }

    private sealed class UnreachableLlm : ILlmClient
    {
        public Task<LlmReply> CompleteAsync(IReadOnlyList<JsonObject> messages, JsonArray tools, CancellationToken ct) => throw new LlmException("no AI in this test");
    }

    private async Task<Setup> Committed()
    {
        var s = Make();
        await s.Planning.ProposeAsync(Week(("Indice", 60), ("Capitolo", 60)), default);
        await s.Planning.ConfirmAsync(null, default);
        return s;
    }

    private static PlanBlock First(Setup s) => s.Planning.Store.Read(d => d.Plans.Single().Blocks.OrderBy(b => b.Start).First());

    [Theory]
    [InlineData("No guarda, facciamo dalle 11 alle 12 meno un quarto", 11, 0, 45)]
    [InlineData("dalle undici e mezza alle 13", 11, 30, 90)]
    [InlineData("facciamo alle 15", 15, 0, 60)]
    [InlineData("facciamo l'indice dalle 16 alle 16 e 40", 16, 0, 40)]
    public async Task Times_said_aloud_change_the_block(string said, int hour, int minute, int minutes)
    {
        var s = await Committed();
        Assert.Equal(PcControlCenter.Core.Jarvis.ConfirmationAnswer.Other, PendingActions.Classify(said));
        var r = await PlanPhrases.HandleAsync(s.Planning, said, default);
        Assert.NotNull(r);
        if (r!.Staged) await s.Planning.ConfirmAsync(null, default);
        var block = s.Planning.Store.Read(d => d.Plans.Single().Blocks.Single(b => b.Title == "Indice"));
        Assert.Equal(new TimeSpan(hour, minute, 0), block.Start.TimeOfDay);
        Assert.Equal(minutes, block.Minutes);
        Assert.Equal(block.End, s.Calendar.Events[block.EventId!].End);
    }

    [Fact]
    public async Task Times_can_change_before_the_yes_and_other_sentences_are_left_alone()
    {
        var s = Make();
        await s.Planning.ProposeAsync(Week(("Indice", 60), ("Capitolo", 60)), default);
        var r = await PlanPhrases.HandleAsync(s.Planning, "no, dalle 11 alle 12 meno un quarto", default);
        Assert.True(r!.Staged);
        Assert.Contains("11:00", r.Say);
        Assert.Contains("11:45", r.Say);
        await s.Planning.ConfirmAsync(null, default);
        Assert.Equal(45, First(s).Minutes);
        foreach (var other in new[] { "ricordami alle 18 di chiamare", "facciamo la spesa alle 18", "accendi la luce alle 11", "che ore sono" })
            Assert.Null(await PlanPhrases.HandleAsync(s.Planning, other, default));
    }

    [Fact]
    public async Task A_long_session_has_breaks_and_a_pause_stops_the_clock()
    {
        var s = await Committed();
        s.Clock.Now = new DateTimeOffset(First(s).Start, TimeSpan.Zero);
        var proposal = await s.Planning.ProposeStartAsync(null, minutes: 120);
        Assert.Contains("una pausa", proposal.Say);
        await s.Planning.ConfirmAsync(null, default);
        var start = s.Clock.Now.DateTime;
        Assert.Contains(s.Timers.Set_.Values, t => t.Timer && t.At == start.AddMinutes(50) && t.Text.StartsWith("Pausa di"));
        Assert.Contains(s.Timers.Set_.Values, t => t.Timer && t.At == start.AddMinutes(120) && t.Text.StartsWith("Tempo finito"));

        s.Clock.Now = s.Clock.Now.AddMinutes(20);
        Assert.NotNull(await PlanPhrases.HandleAsync(s.Planning, "faccio una pausa", default));
        Assert.DoesNotContain(s.Timers.Set_.Values, t => t.Text.StartsWith("Tempo finito"));
        s.Clock.Now = s.Clock.Now.AddMinutes(15);
        var state = await s.Planning.StateAsync(default);
        Assert.True((bool)state["session"]!["paused"]!);
        Assert.Equal(100 * 60, (int)state["session"]!["secondsLeft"]!);

        var back = await PlanPhrases.HandleAsync(s.Planning, "riprendo", default);
        if (back!.Staged) await s.Planning.ConfirmAsync(null, default);
        Assert.Contains(s.Timers.Set_.Values, t => t.At == start.AddMinutes(135) && t.Text.StartsWith("Tempo finito"));
    }

    [Fact]
    public async Task Switching_project_keeps_what_was_left_and_a_project_without_a_plan_can_start()
    {
        var s = await Committed();
        var other = s.Projects.Create("Fisica");
        s.Projects.AddTask(other.Id, "Esercizi");
        s.Clock.Now = new DateTimeOffset(First(s).Start, TimeSpan.Zero);
        await s.Planning.ProposeStartAsync(null);
        await s.Planning.ConfirmAsync(null, default);
        s.Clock.Now = s.Clock.Now.AddMinutes(20);

        var r = await PlanPhrases.HandleAsync(s.Planning, "ok, adesso facciamo Fisica, prepara tu", default);
        Assert.True(r!.Staged);
        Assert.Contains("Esercizi", r.Say);
        Assert.Contains("Lascio «Indice»", r.Say);
        var ok = await s.Planning.ConfirmAsync(null, default);
        Assert.Contains("lo riprendi", ok.Say);
        var (session, plans) = s.Planning.Store.Read(d => (d.Session!, d.Plans.ToList()));
        Assert.Equal("Fisica", plans.Single(p => p.Id == session.PlanId).Title);
        var left = plans.Single(p => p.Title != "Fisica").Blocks.Single(b => b.Title == "Indice");
        Assert.Equal(40, left.Minutes);
        Assert.True(left.Start >= s.Clock.Now.DateTime.AddMinutes(60));
    }

    [Fact]
    public async Task Steps_are_project_tasks_and_a_tick_or_a_deleted_project_shows_in_the_plan()
    {
        var s = await Committed();
        var project = s.Projects.Find("Relazione di prova")!;
        Assert.Equal(new[] { "Indice", "Capitolo" }, project.Tasks.Select(t => t.Title));
        s.Projects.UpdateTask(project.Id, project.Tasks[0].Id, done: true);
        await s.Planning.StateAsync(default);
        Assert.True(First(s).Done);
        s.Projects.Delete(project.Id);
        await s.Planning.StateAsync(default);
        Assert.Empty(s.Planning.Store.Read(d => d.Plans.ToList()));
    }
}
