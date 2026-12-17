using System.Text.Json.Nodes;
using PcControlCenter.Core.Jarvis;

namespace PcControlCenter.Tests;

/// <summary>Long jobs in the background: deep research with a report, status, stop, resume after a restart.</summary>
public class AuroraBackgroundTaskTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pcc-tasks-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private static JsonObject Pages(string q) => new()
    {
        ["query"] = q,
        ["pages"] = new JsonArray(
            new JsonObject { ["title"] = "Pagina su " + q, ["url"] = "https://example.com/" + Uri.EscapeDataString(q), ["site"] = "example.com", ["excerpt"] = "Fatti su " + q + ". " + new string('x', 2000) },
            new JsonObject { ["title"] = "Senza testo", ["url"] = "https://vuota.it" }),
    };

    private sealed class Llm(params string[] replies) : ILlmClient
    {
        private readonly Queue<string> _replies = new(replies);
        public List<string> Sent { get; } = new();
        public Func<Task>? Before { get; set; }
        public async Task<LlmReply> CompleteAsync(IReadOnlyList<JsonObject> messages, JsonArray tools, CancellationToken ct)
        {
            if (Before is not null) await Before();
            Sent.Add(messages.Last()["content"]!.ToString());
            return ScriptedLlm.Reply(_replies.Dequeue());
        }
    }

    private static async Task<BackgroundTask> WaitFor(BackgroundTaskManager m, string id, Func<BackgroundTask, bool> done)
    {
        for (var i = 0; i < 200; i++)
        {
            var t = m.Find(id)!;
            if (done(t)) return t;
            await Task.Delay(25);
        }
        throw new TimeoutException(m.Find(id)!.Progress);
    }

    [Fact]
    public async Task A_research_plans_reads_the_web_and_writes_a_report_with_two_ai_calls()
    {
        var llm = new Llm("```json\n[\"batterie al sodio costi\", \"batterie al sodio produttori\"]\n```",
            "# Batterie al sodio\nCostano meno [1] e le fanno in Cina [2].\nRIASSUNTO: Costano meno del litio. Le produce soprattutto la Cina.");
        var asked = new List<string>();
        var reports = Path.Combine(_dir, "drive");
        using var m = new BackgroundTaskManager(_dir, llm, (q, _) => { asked.Add(q); return Task.FromResult(new ToolOutcome("research_web", "succeeded", "ok", Pages(q))); }, () => reports);
        m.Start();
        var t = m.StartResearch("batterie al sodio");
        t = await WaitFor(m, t.Id, x => !x.Active);

        Assert.Equal(BackgroundTask.Done, t.Status);
        Assert.Equal(new[] { "batterie al sodio costi", "batterie al sodio produttori" }, asked);
        Assert.Equal(2, llm.Sent.Count);
        Assert.True(llm.Sent[1].Length < 3500, "only short passages go to the AI");
        Assert.Equal("Costano meno del litio. Le produce soprattutto la Cina.", t.Summary);
        Assert.StartsWith(Path.Combine(reports, BackgroundTaskManager.ReportsFolder), t.Report);
        var md = File.ReadAllText(t.Report!);
        Assert.Contains("## Fonti", md);
        Assert.Contains("1. Pagina su batterie al sodio costi — https://example.com/", md);
        Assert.DoesNotContain("RIASSUNTO", md);
        Assert.DoesNotContain("vuota.it", md);
    }

    [Fact]
    public async Task A_stopped_job_resumes_from_its_last_step_even_after_a_restart()
    {
        var gate = new TaskCompletionSource();
        var asked = new List<string>();
        var llm = new Llm("[\"uno\", \"due\", \"tre\"]");
        var m = new BackgroundTaskManager(_dir, llm, async (q, ct) =>
        {
            asked.Add(q);
            if (q == "due") await gate.Task.WaitAsync(ct);
            return new ToolOutcome("research_web", "succeeded", "ok", Pages(q));
        });
        m.Start();
        var t = m.StartResearch("qualcosa");
        await WaitFor(m, t.Id, x => asked.Contains("due"));
        Assert.True(m.Stop(t.Id));
        t = await WaitFor(m, t.Id, x => x.Status == BackgroundTask.Stopped);
        Assert.Single(t.Findings);
        m.Dispose();

        // A new agent (restart): the saved job is there, resumed from question 2, with no new plan.
        asked.Clear();
        var llm2 = new Llm("# Report\nTesto [1].\nRIASSUNTO: Fatto.");
        using var again = new BackgroundTaskManager(_dir, llm2, (q, _) => { asked.Add(q); return Task.FromResult(new ToolOutcome("research_web", "succeeded", "ok", Pages(q))); });
        again.Start();
        Assert.Equal(BackgroundTask.Stopped, again.Find(t.Id)!.Status);
        Assert.NotNull(again.Resume(null));
        var done = await WaitFor(again, t.Id, x => !x.Active);
        Assert.Equal(BackgroundTask.Done, done.Status);
        Assert.Equal(new[] { "due", "tre" }, asked);
        Assert.Single(llm2.Sent);   // only the report: the plan was saved
    }

    [Fact]
    public async Task A_job_running_when_the_agent_stopped_starts_again_by_itself()
    {
        var gate = new TaskCompletionSource();
        var m = new BackgroundTaskManager(_dir, new Llm("[\"uno\"]"), async (q, ct) => { await gate.Task.WaitAsync(ct); return new ToolOutcome("research_web", "succeeded", "ok", Pages(q)); });
        m.Start();
        var t = m.StartResearch("qualcosa");
        await WaitFor(m, t.Id, x => x.Plan.Count == 1);
        m.Dispose();   // agent closed mid-job

        using var again = new BackgroundTaskManager(_dir, new Llm("# R\nok\nRIASSUNTO: Fatto."), (q, _) => Task.FromResult(new ToolOutcome("research_web", "succeeded", "ok", Pages(q))));
        again.Start();
        Assert.Equal(BackgroundTask.Done, (await WaitFor(again, t.Id, x => !x.Active)).Status);
    }

    [Theory]
    [InlineData("fammi una ricerca approfondita sulle batterie al sodio", true)]
    [InlineData("a che punto è la ricerca?", true)]
    [InlineData("preparami un report sui monitor OLED", true)]
    [InlineData("alza il volume", false)]
    [InlineData("cerca il meteo di domani", false)]
    public void The_tool_is_offered_only_when_asked(string text, bool offered) =>
        Assert.Equal(offered, JarvisAssistant.AsksForBackgroundTask(text));

    [Fact]
    public async Task Aurora_starts_a_job_and_says_in_the_chat_when_it_is_done()
    {
        var llm = new ScriptedLlm()
            .Call(("background_task", """{"action":"start","goal":"monitor OLED per programmare"}"""))
            .Say("Ci lavoro, ti avviso quando il report è pronto.");
        var jobLlm = new Llm("[\"monitor OLED programmazione\"]", "# OLED\nVanno bene [1].\nRIASSUNTO: Sono ottimi, attenzione al burn-in.");
        var jarvis = new JarvisAssistant(new TestHost().Engine, llm, new JarvisMemory(), new AutoConfirm(true), () => "PC") { UseLocalIntents = false };
        jarvis.Tasks = new BackgroundTaskManager(_dir, jobLlm, (q, _) => Task.FromResult(new ToolOutcome("research_web", "succeeded", "ok", Pages(q))));
        var lines = new List<string>();
        jarvis.Event += e => { if (e.Type == "line") lines.Add(e.Data["text"]!.ToString()); };
        jarvis.Tasks.Start();

        var answer = await jarvis.AskAsync("fammi una ricerca approfondita sui monitor OLED per programmare");
        Assert.Contains("ti avviso", answer);
        Assert.Contains(llm.LastTools!, t => t!["function"]!["name"]!.ToString() == "background_task");
        var job = jarvis.Tasks.All().Single();
        await WaitFor(jarvis.Tasks, job.Id, x => x.Announced);
        Assert.Contains(lines, l => l.StartsWith("Ho finito la ricerca su «monitor OLED per programmare». Sono ottimi"));
        jarvis.Tasks.Dispose();
    }
}
