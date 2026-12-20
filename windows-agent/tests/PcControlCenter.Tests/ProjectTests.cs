using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using PcControlCenter.Core.Actions;
using PcControlCenter.Core.Jarvis;
using PcControlCenter.Core.Projects;
using static PcControlCenter.Tests.J;

namespace PcControlCenter.Tests;

/// <summary>Phase 8: Progetti — projects and tasks in the memory folder; Aurora changes them only after asking. Invented data only.</summary>
public class ProjectTests
{
    private readonly string _dir = Directory.CreateTempSubdirectory("pcc-progetti-").FullName;

    private sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    private ProjectStore Store() => new(() => _dir, new Clock(new DateTimeOffset(2027, 1, 10, 9, 0, 0, TimeSpan.Zero)));

    [Fact]
    public void Projects_live_in_the_memory_folder_and_survive_a_restart()
    {
        var s = Store();
        var p = s.Create("Tesi di laurea", deadline: "2027-03-15");
        s.AddTask(p.Id, "Rileggere il capitolo 3", "2027-01-15", "alta");
        Assert.True(File.Exists(Path.Combine(_dir, "progetti", "progetti.json")));
        var again = Store().Find("tesi")!;
        Assert.Equal("2027-03-15", again.Deadline);
        Assert.Equal(ProjectStore.High, again.Tasks.Single().Priority);
        Assert.Throws<ArgumentException>(() => s.Create("tesi di LAUREA"));
        Assert.Throws<ArgumentException>(() => s.AddTask(p.Id, "x", "15/01/2027"));
        Assert.Empty(PcControlCenter.Core.Jarvis.AuroraMemoryStore.Files(_dir)); // not mistaken for memory notes
    }

    [Fact]
    public void Agenda_shows_late_and_soon_tasks_of_active_projects()
    {
        var s = Store();
        var tesi = s.Create("Tesi");
        var serra = s.Create("Serra");
        s.AddTask(tesi.Id, "Mandare bozza", "2027-01-09");
        s.AddTask(tesi.Id, "Chiamare relatore");
        var done = s.AddTask(tesi.Id, "Indice", "2027-01-08");
        s.UpdateTask(tesi.Id, done.Id, done: true);
        s.AddTask(serra.Id, "Ordinare sensore", "2027-01-10");
        s.AddTask(serra.Id, "Lontano", "2027-03-01");
        var paused = s.Create("Trasloco");
        s.AddTask(paused.Id, "Scatoloni", "2027-01-11");
        s.Update(paused.Id, status: "in pausa");

        var agenda = s.Agenda(7);
        Assert.Equal(new[] { "Mandare bozza", "Ordinare sensore" }, agenda.Select(a => a.Task.Title));
        Assert.Equal("ieri", ProjectStore.When(agenda[0].DaysLeft));
        Assert.Equal("oggi", ProjectStore.When(agenda[1].DaysLeft));
    }

    private TestHost Host(ProjectStore store) => new(projects: store);

    [Fact]
    public async Task Aurora_adds_and_changes_tasks_only_after_asking_with_the_details()
    {
        var store = Store();
        var host = Host(store);
        var p = store.Create("Tesi di laurea");

        var ask = await host.Run("projects.add_task", O(("project", "tesi"), ("title", "Rileggere il capitolo 3"), ("due", "2027-01-15"), ("priority", "alta")), ActionSource.Ai);
        Assert.Equal(ActionStatus.ConfirmationRequired, ask.Status);
        Assert.Contains("«Tesi di laurea»: «Rileggere il capitolo 3», entro il 15 gennaio 2027, priorità alta", ask.Message);
        Assert.Empty(store.Get(p.Id)!.Tasks);
        Assert.Equal(ActionStatus.Succeeded, (await host.Run("projects.add_task", O(("project", "tesi"), ("title", "Rileggere il capitolo 3"), ("due", "2027-01-15"), ("priority", "alta")), ActionSource.Ai, ask.ConfirmationToken)).Status);
        var task = store.Get(p.Id)!.Tasks.Single();
        Assert.True(task.ByAurora);

        var change = await host.Run("projects.change_task", O(("project", "tesi"), ("task", "capitolo 3"), ("due", "2027-01-20")), ActionSource.Ai);
        Assert.Equal(ActionStatus.ConfirmationRequired, change.Status);
        Assert.Contains("scadenza 15 gennaio 2027 → 20 gennaio 2027", change.Message);
        Assert.Equal("2027-01-15", store.Get(p.Id)!.Tasks.Single().Due); // nothing changed without the yes

        var remove = await host.Run("projects.remove_task", O(("project", "tesi"), ("task", "capitolo 3")));
        Assert.Equal(ActionStatus.ConfirmationRequired, remove.Status); // critical: even from the app

        // Titles never reach the audit log (not even inside the confirmation text).
        var log = string.Join("\n", host.Audit.Recent(1000).Select(e => e.Message + " " + e.Parameters?.ToJsonString()));
        Assert.DoesNotContain("capitolo", log);
    }

    [Fact]
    public async Task Unknown_projects_or_tasks_are_refused_before_asking()
    {
        var store = Store();
        var host = Host(store);
        store.Create("Serra");
        var r = await host.Run("projects.complete_task", O(("project", "tesi"), ("task", "x")), ActionSource.Ai);
        Assert.Equal(ActionStatus.Invalid, r.Status);
        Assert.Contains("Serra", r.Message);
        var list = await host.Run("projects.list", null, ActionSource.Ai);
        Assert.Equal(ActionStatus.Succeeded, list.Status);
    }

    private sealed class FakeOllama : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.Content is not null) await request.Content.ReadAsStringAsync(ct);
            var o = request.RequestUri!.AbsolutePath == "/api/tags"
                ? new JsonObject { ["models"] = new JsonArray(new JsonObject { ["name"] = "gemma3:4b" }) }
                : new JsonObject { ["message"] = new JsonObject { ["role"] = "assistant", ["content"] =
                    "```json\n{\"attivita\":[{\"titolo\":\"Compilare la domanda\",\"entro\":\"2027-01-31\"},{\"titolo\":\"Caricare il CV\",\"entro\":\"31/01\"},{\"titolo\":\"ok\"}]}\n```" } };
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(o.ToJsonString(), Encoding.UTF8, "application/json") };
        }
    }

    [Fact]
    public async Task Tasks_from_a_document_are_only_proposed_until_the_user_agrees()
    {
        var store = Store();
        var host = new TestHost(ollama: new FakeOllama(), projects: store);
        var docs = Directory.CreateDirectory(Path.Combine(Directory.CreateTempSubdirectory("pcc-bando-").FullName, "Documenti")).FullName;
        File.WriteAllText(Path.Combine(docs, "Bando tirocinio.txt"), "Bando di prova: compilare la domanda entro il 31 gennaio 2027, caricare il CV.");
        var folder = host.FileSearch!.Folders.Add(docs);
        host.FileSearch.Scan(folder);
        var id = host.FileSearch.Index.Search("bando")[0].File.Id;

        var proposal = await host.Run("documents.propose_tasks", O(("id", id)), ActionSource.Ai);
        Assert.Equal(ActionStatus.Succeeded, proposal.Status);
        var tasks = proposal.Data!["private"]!["tasks"]!.AsArray();
        Assert.Equal(2, tasks.Count); // "ok" is too short to be a task
        Assert.Null(tasks[1]!["due"]); // "31/01" is not a real date
        Assert.Empty(store.All());

        var ask = await host.Run("documents.add_proposed_tasks", O(("id", id), ("project", "Tirocinio"), ("new_project", true)), ActionSource.Ai);
        Assert.Equal(ActionStatus.ConfirmationRequired, ask.Status);
        Assert.Contains("2 attività trovate in «Bando tirocinio.txt» nel nuovo progetto «Tirocinio»", ask.Message);
        Assert.Empty(store.All());
        var ok = await host.Run("documents.add_proposed_tasks", O(("id", id), ("project", "Tirocinio"), ("new_project", true)), ActionSource.Ai, ask.ConfirmationToken);
        Assert.Equal(ActionStatus.Succeeded, ok.Status);
        var p = store.Find("Tirocinio")!;
        Assert.Equal(new[] { "Compilare la domanda", "Caricare il CV" }, p.Tasks.Select(t => t.Title));
        Assert.All(p.Tasks, t => Assert.Equal("documento «Bando tirocinio.txt»", t.Source));
    }

    [Theory]
    [InlineData("aggiungi alla tesi rileggere il capitolo 3 entro venerdì", "add_project_task")]
    [InlineData("cosa devo fare questa settimana?", "project_agenda")]
    [InlineData("segna come fatta la bozza del capitolo 2", "complete_project_task")]
    [InlineData("crea le attività dal bando del tirocinio", "propose_tasks_from_document")]
    public void Aurora_is_offered_the_project_tools_from_plain_words(string request, string tool)
    {
        var host = new TestHost();
        var all = PcControlCenter.Core.Ai.ToolCatalog.Build(host.Engine.GetDescriptors());
        Assert.Contains(ToolSelector.Select(all, request, Array.Empty<string>()), t => t.Name == tool);
    }
}
