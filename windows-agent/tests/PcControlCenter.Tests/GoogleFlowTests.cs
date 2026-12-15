using System.Text.Json.Nodes;
using PcControlCenter.Core.Jarvis;
using PcControlCenter.Plugins.Google;
using static PcControlCenter.Tests.J;

namespace PcControlCenter.Tests;

/// <summary>Gmail and Calendar together: the day, preparing a meeting, an email's proposal becoming an event.</summary>
public class GoogleFlowTests
{
    public GoogleFlowTests() => GoogleApi.Backoff = _ => TimeSpan.Zero;

    private static readonly DateTimeOffset At = new(2026, 12, 15, 8, 30, 0, TimeSpan.FromHours(1));

    private sealed record World(JarvisAssistant Jarvis, ScriptedLlm Llm, TestHost Host, FakeGoogle Api, PendingActions Pending);

    private static World Make(Action<FakeGoogle> setup)
    {
        var api = new FakeGoogle();
        setup(api);
        var time = FakeGoogle.Clock();
        var pending = new PendingActions(time);
        var host = new TestHost(google: shell => FakeGoogle.Account(api, shell), time: time, pending: pending);
        var llm = new ScriptedLlm();
        var jarvis = new JarvisAssistant(host.Engine, llm, new JarvisMemory(), new AutoConfirm(true), () => "TestPC", time)
        {
            Contexts = new IAssistantContext[] { host.GoogleContext! }, Pending = pending,
        };
        return new World(jarvis, llm, host, api, pending);
    }

    [Fact]
    public async Task The_day_brings_appointments_free_time_and_emails_waiting_for_a_reply()
    {
        var w = Make(a => a
            .AddEvent("e1", "Riunione", "2026-12-15T10:00:00+01:00", "2026-12-15T11:00:00+01:00")
            .AddEvent("e2", "Appuntamento università", "2026-12-15T15:00:00+01:00", "2026-12-15T16:00:00+01:00")
            .AddEvent("e3", "Domani", "2026-12-16T10:00:00+01:00", "2026-12-16T11:00:00+01:00")
            .AddMessage("m1", "t1", "Ufficio tirocini <tirocini@uni.it>", "Tirocinio", "Ci può inviare il documento firmato entro venerdì?", At)
            .AddMessage("m2", "t2", "Shop <noreply@shop.it>", "Il tuo ordine", "Spedito.", At.AddMinutes(-5))
            .AddMessage("m3", "t3", "Anna <anna@x.it>", "Foto", "Ecco le foto di ieri", At.AddMinutes(-10)));
        var res = await w.Host.Run("google.day_overview", new JsonObject(), ActionSource.Ai);

        Assert.True(res.IsSuccess, res.Message);
        Assert.Equal(new[] { "e1", "e2" }, res.Data!["events"]!.AsArray().Select(e => e!["id"]!.ToString()));
        Assert.Equal(3, res.Data!["unread"]!.AsArray().Count);
        Assert.Equal(new[] { "m1" }, res.Data!["needsReply"]!.AsArray().Select(e => e!.ToString()));   // a person asking something, to the user
        Assert.Contains("09:00-10:00", res.Data!["free"]!.AsArray().Select(f => f!.ToString()));        // from now (9:00) on
        Assert.Contains("2 appointment(s), 3 unread email(s) of which 1", res.Message);
        Assert.Equal(2, w.Host.GoogleContext!.ListedEvents.Count);                                    // "quella più importante" / "la riunione" work next
    }

    [Fact]
    public async Task The_spoken_morning_conversation_uses_one_call_then_follow_ups()
    {
        var w = Make(a => a
            .AddEvent("e1", "Riunione", "2026-12-15T10:00:00+01:00", "2026-12-15T11:00:00+01:00")
            .AddMessage("m1", "t1", "Ufficio tirocini <tirocini@uni.it>", "Tirocinio", "Ci invii il documento firmato?", At));
        w.Llm.Call(("google_day_overview", "{}")).Say("Buongiorno! Oggi alle 10 hai una riunione. Hai un'email nuova che richiede una risposta.");
        var first = await w.Jarvis.AskAsync("Aurora, cosa ho oggi?");
        Assert.StartsWith("Buongiorno", first);
        Assert.Contains("google_day_overview", w.Llm.LastTools!.Select(t => t!["function"]!["name"]!.ToString()));

        w.Llm.Call(("gmail_read_email", """{"n":1}""")).Say("È un'email sul tirocinio: ti chiedono il documento firmato.");
        await w.Jarvis.AskAsync("Leggimi quella più importante.");
        Assert.Equal("m1", w.Host.GoogleContext!.CurrentMail!.Id);
        Assert.Contains("gmail_compose", w.Llm.LastTools!.Select(t => t!["function"]!["name"]!.ToString()));  // replying is possible next
    }

    [Fact]
    public async Task Meeting_preparation_finds_the_event_participants_and_related_conversations()
    {
        var w = Make(a => a
            .AddEvent("e1", "Revisione progetto Atlas", "2026-12-16T10:00:00+01:00", "2026-12-16T11:00:00+01:00", ("marco@x.it", "Marco"))
            .AddMessage("m1", "t1", "Marco <marco@x.it>", "Atlas: slide per domani", "Porta i numeri di novembre.\n\nIl giorno lun Marco ha scritto:\n> vecchio", At.AddDays(-1))
            .AddMessage("m2", "t2", "Luca <luca@y.it>", "Atlas budget", "Il budget è approvato.", At.AddDays(-2), to: "Gabry <gabry@example.com>")
            .AddMessage("m3", "t3", "Shop <shop@z.it>", "Offerte", "Sconti", At));
        var res = await w.Host.Run("google.meeting_brief", O(("query", "Atlas")), ActionSource.Ai);   // "preparami alla riunione di domani"

        Assert.True(res.IsSuccess, res.Message);
        Assert.Equal("e1", res.Data!["id"]!.ToString());
        Assert.Equal("Marco", res.Data!["attendees"]![1]!["name"]!.ToString());
        var related = res.Data!["relatedEmails"]!.AsArray();
        Assert.Equal(new[] { "m1", "m2" }, related.Select(r => r!["id"]!.ToString()));   // by participant and by subject, newest first
        Assert.DoesNotContain("vecchio", related[0]!["text"]!.ToString());
        Assert.Equal("e1", w.Host.GoogleContext!.CurrentEvent!.Id);
    }

    [Fact]
    public async Task An_email_proposal_becomes_an_event_after_the_check_and_yes()
    {
        var w = Make(a => a.AddMessage("m1", "t1", "Innovatech HR <hr@innovatech.com>", "Colloquio", "Possiamo vederci giovedì 17 alle 15 in sede, via Roma 1?", At));
        w.Llm.Call(("gmail_read_email", """{"id":"m1"}"""))
             .Call(("calendar_propose_from_email", """{"summary":"Colloquio Innovatech","start":"2026-12-17T15:00","duration_minutes":60,"location":"via Roma 1"}"""))
             .Say("Innovatech propone un colloquio giovedì alle 15 in via Roma 1. Sei libero: vuoi che lo aggiunga al calendario?");
        await w.Jarvis.AskAsync("leggimi l'email di Innovatech");
        Assert.Empty(w.Api.EventWrites);
        Assert.NotNull(w.Pending.Current);

        var done = await w.Jarvis.AskAsync("sì, aggiungilo");
        Assert.Contains("aggiunto al calendario", done);
        var write = Assert.Single(w.Api.EventWrites);
        Assert.Equal("2026-12-17T15:00:00+01:00", write.Body!["start"]!["dateTime"]!.ToString());
        Assert.Equal("via Roma 1", write.Body!["location"]!.ToString());
        Assert.Contains("Colloquio", write.Body!["description"]!.ToString());
    }

    [Fact]
    public async Task A_conflicting_proposal_returns_alternatives_and_prepares_nothing()
    {
        var w = Make(a => a
            .AddEvent("e1", "Lezione", "2026-12-17T14:00:00+01:00", "2026-12-17T16:00:00+01:00")
            .AddMessage("m1", "t1", "HR <hr@innovatech.com>", "Colloquio", "Giovedì alle 15?", At));
        await w.Host.Run("gmail.read", O(("id", "m1")), ActionSource.Ai);
        var res = await w.Host.Run("google.propose_from_email", O(("summary", "Colloquio"), ("start", "2026-12-17T15:00")), ActionSource.Ai);

        Assert.True(res.IsSuccess, res.Message);
        Assert.Contains("Conflict", res.Message);
        Assert.Contains("Lezione", res.Message);
        Assert.Contains("16:00-20:00", res.Data!["freeThatDay"]!.AsArray().Select(f => f!.ToString()));
        Assert.Null(w.Pending.Current);
        Assert.Empty(w.Api.EventWrites);
    }

    [Fact]
    public async Task A_proposal_in_the_past_is_refused()
    {
        var w = Make(a => a.AddMessage("m1", "t1", "HR <hr@x.it>", "Colloquio", "ieri alle 15", At));
        var res = await w.Host.Run("google.propose_from_email", O(("id", "m1"), ("summary", "Colloquio"), ("start", "2026-12-14T15:00")), ActionSource.Ai);
        Assert.False(res.IsSuccess);
        Assert.Contains("past", res.Message);
    }

    [Theory]
    [InlineData("Prof <prof@uni.it>", "Gabry <gabry@example.com>", "Esame", "Mi conferma la sua presenza?", false, true)]
    [InlineData("Newsletter <news@shop.it>", "gabry@example.com", "Offerte", "Ci fai sapere?", false, false)]
    [InlineData("Prof <prof@uni.it>", "lista@uni.it", "Avviso", "Potete rispondere?", false, false)]
    [InlineData("Anna <anna@x.it>", "gabry@example.com", "Foto", "Ecco le foto", false, false)]
    [InlineData("Anna <anna@x.it>", "gabry@example.com", "Cena", "Vieni sabato?", true, false)]
    public void Needs_reply_is_a_careful_guess(string from, string to, string subject, string snippet, bool bulk, bool expected)
    {
        var m = new GmailMessage("x", "t", from, to, "", subject, null, snippet, new[] { "INBOX", "UNREAD" }, "", Array.Empty<GmailAttachment>(), null, null) { Bulk = bulk };
        Assert.Equal(expected, GoogleFlows.NeedsReply(m, "gabry@example.com"));
    }
}
