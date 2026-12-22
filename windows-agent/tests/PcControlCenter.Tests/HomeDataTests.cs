using System.Text.Json.Nodes;
using PcControlCenter.Core.Jarvis;
using PcControlCenter.Plugins.Google;

namespace PcControlCenter.Tests;

/// <summary>Data for the app's Home, the briefing screen and the note graph (all fake).</summary>
public sealed class HomeDataTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "aurora-graph-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }

    public HomeDataTests() => GoogleApi.Backoff = _ => TimeSpan.Zero;

    [Fact]
    public void The_briefing_cards_carry_what_Aurora_says()
    {
        var day = new Briefing.Day(
            new[] { ("10:00", "Riunione progetto", (string?)"Aula B3", (DateTime?)new DateTime(2026, 12, 17, 10, 0, 0)) },
            new[] { ("Mario Rossi", "Preventivo", true) }, Array.Empty<string>());
        var now = new DateTimeOffset(2026, 12, 17, 8, 0, 0, TimeSpan.FromHours(1));
        var o = Briefing.Cards(BriefingMode.Today, now, new WeatherReport("Firenze", 4.6, 3, 2, 9, 70, 61), day, new[] { "Bozza (Tesi), oggi" });

        Assert.Equal("today", o["mode"]!.ToString());
        Assert.Equal(5, o["weather"]!["now"]!.GetValue<int>());
        Assert.Equal("coperto", o["weather"]!["condition"]!.ToString());
        Assert.Equal("Riunione progetto", o["events"]![0]!["title"]!.ToString());
        Assert.True(o["mails"]![0]!["needsReply"]!.GetValue<bool>());
        Assert.Equal("Bozza (Tesi), oggi", o["tasks"]![0]!.ToString());

        var empty = Briefing.Cards(BriefingMode.Today, now, null, null);
        Assert.Null(empty["weather"]);
        Assert.Null(empty["events"]);
    }

    [Fact]
    public async Task The_widget_gets_read_emails_too_and_one_email_can_be_opened()
    {
        var api = new FakeGoogle();
        var time = FakeGoogle.Clock();
        var today = new DateTimeOffset(2026, 12, 15, 9, 0, 0, TimeSpan.FromHours(1));
        api.AddMessage("m1", "t1", "Mario Rossi <mario@example.com>", "Preventivo", "Testo di prova. Puoi confermare?", today.AddHours(-1))
           .AddMessage("m2", "t2", "Segreteria <segreteria@example.com>", "Iscrizione", "Confermi?", today.AddDays(-9), labels: new[] { "INBOX" });
        var overview = new GoogleOverview(FakeGoogle.Account(api, new FakeShell()), new FakeShell(), time);

        var mails = (JsonArray)(await overview.ReadAsync(default))["mails"]!;
        var read = mails.Single(m => m!["id"]!.ToString() == "m2")!;
        Assert.False(read["unread"]!.GetValue<bool>());
        Assert.False(read["needsReply"]!.GetValue<bool>());
        Assert.Equal("08:00", mails.Single(m => m!["id"]!.ToString() == "m1")!["date"]!.ToString());
        var list = api.Calls.First(c => c.Url.Contains("/messages?")).Url;
        Assert.Contains("maxResults=25", list);
        Assert.DoesNotContain("unread", list);

        var one = await overview.MailAsync("m1", default);
        Assert.Equal("Preventivo", one["subject"]!.ToString());
        Assert.Contains("Testo di prova.", one["body"]!.ToString());
        Assert.DoesNotContain(api.Calls, c => c.Method != "GET" && c.Url.Contains("gmail.test"));   // not marked as read

        var calls = api.Calls.Count;
        Assert.NotNull((await overview.MailAsync("../drafts", default))["error"]);
        Assert.Equal(calls, api.Calls.Count);
        var off = new GoogleOverview(FakeGoogle.Account(api, new FakeShell(), connected: false), new FakeShell(), time);
        Assert.NotNull((await off.MailAsync("m1", default))["error"]);
    }

    [Fact]
    public async Task The_overview_lists_events_and_unread_mail_without_touching_the_conversation()
    {
        var api = new FakeGoogle();
        var time = FakeGoogle.Clock();
        var today = new DateTimeOffset(2026, 12, 15, 9, 0, 0, TimeSpan.FromHours(1));
        api.AddMessage("m1", "t1", "Prof. Bianchi <bianchi@example.com>", "Esame spostato", "Puoi confermare?", today.AddHours(-1))
           .AddEvent("e1", "Lezione", "2026-12-15T11:00:00+01:00", "2026-12-15T12:00:00+01:00")
           .AddEvent("e2", "Vacanza", "2026-12-16", "2026-12-17");
        var overview = new GoogleOverview(FakeGoogle.Account(api, new FakeShell()), new FakeShell(), time);

        var data = await overview.ReadAsync(default);
        Assert.True(data["connected"]!.GetValue<bool>());
        Assert.Null(data["error"]);
        Assert.Equal("11:00", data["events"]![0]!["time"]!.ToString());
        Assert.Equal("2026-12-16", data["events"]![1]!["date"]!.ToString());
        Assert.Null(data["events"]![1]!["time"]);
        Assert.Equal("Prof. Bianchi", data["mails"]![0]!["from"]!.ToString());
        Assert.True(data["mails"]![0]!["needsReply"]!.GetValue<bool>());

        Assert.Equal("12:00", data["events"]![0]!["end"]!.ToString());
        Assert.Contains(api.Calls, c => c.Url.Contains("maxResults=40") && c.Url.Contains("timeMax=2027-01-15"));   // 30 days ahead

        var calls = api.Calls.Count;
        await overview.ReadAsync(default);                       // kept for a few minutes
        Assert.Equal(calls, api.Calls.Count);

        var off = new GoogleOverview(FakeGoogle.Account(api, new FakeShell(), connected: false), new FakeShell(), time);
        Assert.False((await off.ReadAsync(default))["connected"]!.GetValue<bool>());
    }

    [Fact]
    public void The_graph_has_every_note_and_each_link_once()
    {
        var notes = new AuroraNotes(() => _dir);
        notes.Save("Profilo", "Studente di prova.", area: "personale");
        notes.Save("Esame di Fisica", "Vedi [[Progetto Robot]].", area: "universita");
        notes.Save("Progetto Robot", "Serve per [[Esame di Fisica]].", area: "progetti");

        var (all, edges) = notes.Graph();
        Assert.Equal(3, all.Count);
        var exam = notes.IdOf(notes.Find("Esame di Fisica")!);
        var robot = notes.IdOf(notes.Find("Progetto Robot")!);
        Assert.Single(edges, e => (e.From == exam && e.To == robot) || (e.From == robot && e.To == exam));
        Assert.Equal(edges.Count, edges.Distinct().Count());
    }
}
