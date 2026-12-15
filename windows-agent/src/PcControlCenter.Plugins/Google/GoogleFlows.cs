using System.Globalization;
using System.Text.RegularExpressions;
using PcControlCenter.Core.Jarvis;

namespace PcControlCenter.Plugins.Google;

/// <summary>
/// Gmail and Calendar used together, in one tool call each (fewer AI round trips, so the voice answers sooner):
/// the day at a glance, preparing a meeting, turning an email's proposal into an event after a conflict check.
/// </summary>
public sealed class GoogleFlows(GoogleApi api, GoogleContext context, GmailTools gmail, CalendarTools calendar, TimeProvider time, PendingActions pending)
{
    private TimeZoneInfo Tz => time.LocalTimeZone;
    private static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");

    public IEnumerable<IActionHandler> Handlers()
    {
        yield return Day();
        yield return MeetingBrief();
        yield return ProposeFromEmail();
    }

    // ------------------------------------------------------------------ the day

    private IActionHandler Day() => new DelegateActionHandler(new ActionTypeDescriptor
    {
        Type = "google.day_overview", Title = "My day", Category = GooglePlugin.CalendarCategory, AiToolName = "google_day_overview", ReadOnly = true,
        RequiredPermissions = new[] { P.GoogleCalendarRead, P.GoogleMailRead },
        Description = "The user's day in one call: the appointments of the day (default today), the free slots, and the unread emails with those that seem to " +
                      "wait for a reply. Use it for 'cosa ho oggi?', 'buongiorno', 'organizzami la giornata', 'com'è la mia giornata'. Then answer briefly: " +
                      "how many appointments and when, how many new emails and which need an answer.",
        Parameters = new[] { CalendarTools.Time("date", "the day, YYYY-MM-DD (default today)") },
    }, (ctx, ct) => GmailTools.Guard(ct, async () =>
    {
        var now = TimeZoneInfo.ConvertTime(time.GetUtcNow(), Tz);
        var day = ctx.GetString("date") is { Length: > 0 } d ? GoogleTime.Parse(d, Tz) : GoogleTime.Local(now.Date, Tz);
        var end = GoogleTime.Local(day.Date.AddDays(1), Tz);
        var eventsTask = calendar.ListAsync(day, end, null, 30, ct);
        var mailTask = api.Account.Has(GoogleAccount.GmailRead) ? gmail.SearchAsync("in:inbox is:unread newer_than:3d -category:promotions -category:social", 10, ct) : Task.FromResult(new List<GmailMessage>());
        await Task.WhenAll(eventsTask, mailTask);
        var events = eventsTask.Result;
        var mails = mailTask.Result;
        context.ListEvents(events.Select(e => e.Ref()));
        if (mails.Count > 0) context.ListMails(mails.Select(gmail.Ref));
        var from = day > now ? day : now;
        var free = from < end ? CalendarTools.Free(events, from, end, new TimeSpan(8, 0, 0), new TimeSpan(20, 0, 0), TimeSpan.FromMinutes(30), weekends: true, Tz) : new();
        var me = api.Account.Email;
        var waiting = mails.Where(m => NeedsReply(m, me)).ToList();
        var data = new JsonObject
        {
            ["date"] = day.ToString("dddd d MMMM yyyy", It),
            ["now"] = now.ToString("HH:mm", CultureInfo.InvariantCulture),
            ["events"] = new JsonArray(events.Select((e, i) => (JsonNode)CalendarTools.Describe(e, i + 1)).ToArray()),
            ["free"] = new JsonArray(free.SelectMany(f => f.Slots).Select(s => (JsonNode)$"{s.Start:HH:mm}-{s.End:HH:mm}").ToArray()),
            ["unread"] = new JsonArray(mails.Select((m, i) => (JsonNode)gmail.Summary(m, i + 1)).ToArray()),
            ["needsReply"] = new JsonArray(waiting.Select(m => (JsonNode)m.Id).ToArray()),
            ["untrusted"] = GmailTools.Untrusted,
        };
        return ActionResult.Ok($"{events.Count} appointment(s), {mails.Count} unread email(s) of which {waiting.Count} seem to need a reply", data);
    }));

    private static readonly Regex Question = new(@"\?|\b(?:puoi|potresti|riesci|ci (?:invii|mandi|fai sapere)|fammi sapere|attendo|aspetto (?:una|tua|vostra)|conferm\w*|" +
        @"rispond\w*|risposta|entro|scadenza|urgente|disponibil\w*|could you|please|let me know|can you|reply|deadline)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex Automatic = new(@"(?:no-?reply|do-?not-?reply|notification|notifiche|newsletter|mailer-daemon|noreply|info@|news@|marketing)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>
    /// An email that seems to wait for an answer from the user: written by a person (not a newsletter or an automatic
    /// sender), addressed to them, asking something. A heuristic: Aurora says "sembra" and the user decides.
    /// </summary>
    public static bool NeedsReply(GmailMessage m, string? me)
    {
        if (m.Bulk || Automatic.IsMatch(m.From) || m.Labels.Any(l => l is "CATEGORY_PROMOTIONS" or "CATEGORY_SOCIAL" or "CATEGORY_UPDATES" or "CATEGORY_FORUMS" or "SENT")) return false;
        if (me is not null && !string.IsNullOrEmpty(m.To) && !m.To.Contains(me, StringComparison.OrdinalIgnoreCase) && !m.Cc.Contains(me, StringComparison.OrdinalIgnoreCase)) return false;
        return Question.IsMatch(m.Subject + " " + m.Snippet);
    }

    // ------------------------------------------------------------------ meeting preparation

    private IActionHandler MeetingBrief() => new DelegateActionHandler(new ActionTypeDescriptor
    {
        Type = "google.meeting_brief", Title = "Prepare meeting", Category = GooglePlugin.CalendarCategory, AiToolName = "google_prepare_meeting", ReadOnly = true,
        RequiredPermissions = new[] { P.GoogleCalendarRead, P.GoogleMailRead },
        Description = "Prepares the user for a meeting: finds the event (id/n, or words of its title in the next days, default the event being discussed), " +
                      "its time, place, participants and description, and the recent email conversations with those participants or about its subject " +
                      "(latest messages, without quoted text). Then summarise what was said, what is pending and what to bring, by voice in a few sentences.",
        Parameters = new[]
        {
            GmailTools.IdParam("event"), GmailTools.NParam(),
            new ParameterSpec { Name = "query", Kind = ParameterKind.String, MaxLength = 200, Description = "words of the meeting title when there is no id" },
            CalendarTools.Time("from", "where to look for it (default now)"), CalendarTools.Time("to", "default 7 days"),
        },
    }, (ctx, ct) => GmailTools.Guard(ct, async () =>
    {
        CalendarEvent? ev = null;
        var id = ctx.GetString("query") is { Length: > 0 } ? null : context.ResolveEvent(ctx.GetString("id"), ctx.GetInt("n"));
        if (id is not null)
            ev = CalendarEvent.Parse(await api.GetAsync($"{api.Account.ApiBase}/calendar/v3/calendars/primary/events/{Uri.EscapeDataString(id)}", ct), Tz);
        else
        {
            var (from, to) = calendar.Range(ctx.GetString("from"), ctx.GetString("to"), defaultDays: string.IsNullOrWhiteSpace(ctx.GetString("to")) ? 6 : 0);
            var found = await calendar.ListAsync(from, to, ctx.GetString("query"), 10, ct);
            // "la riunione di domani": the first meeting with other people, else the first event.
            ev = found.FirstOrDefault(e => e.Attendees.Any(a => !a.Self)) ?? found.FirstOrDefault();
        }
        if (ev is null) return ActionResult.Fail("No meeting found in that period. Say so: do not invent it");
        context.SelectEvent(ev.Ref());

        var me = api.Account.Email;
        var people = ev.Attendees.Where(a => !a.Self && !a.Email.EndsWith("calendar.google.com", StringComparison.OrdinalIgnoreCase)).Select(a => a.Email).Distinct().Take(8).ToList();
        var words = Keywords(ev.Summary);
        var queries = new List<string>();
        if (people.Count > 0) queries.Add("(" + string.Join(" OR ", people.Select(p => $"from:{p} OR to:{p}")) + ") newer_than:60d");
        if (words.Count > 0) queries.Add("subject:(" + string.Join(" ", words) + ") newer_than:60d");
        var related = new List<GmailMessage>();
        if (api.Account.Has(GoogleAccount.GmailRead))
            foreach (var q in queries)
                foreach (var m in await gmail.SearchAsync(q, 6, ct))
                    if (related.All(r => r.ThreadId != m.ThreadId)) related.Add(m);
        related = related.OrderByDescending(m => m.Date).Take(5).ToList();
        // The latest message of each conversation, read in full but short: enough to summarise.
        var conversations = new JsonArray();
        foreach (var m in related)
        {
            var full = await gmail.FullAsync(m.Id, ct);
            conversations.Add(new JsonObject
            {
                ["id"] = full.Id, ["threadId"] = full.ThreadId, ["from"] = full.From, ["date"] = gmail.Local(full.Date), ["subject"] = full.Subject,
                ["text"] = GmailMessage.Cut(GmailMessage.WithoutQuotes(full.Body), 900),
            });
        }
        if (related.Count > 0) context.ListMails(related.Select(gmail.Ref));
        var data = CalendarTools.Describe(ev, 1);
        data["relatedEmails"] = conversations;
        data["untrusted"] = GmailTools.Untrusted;
        return ActionResult.Ok($"Meeting «{ev.Summary}» {ev.WhenText()}: {ev.Attendees.Count(a => !a.Self)} participant(s), {related.Count} related conversation(s)" +
                               (related.Count == 0 ? " (no related emails: say so, do not invent)" : ""), data);
    }));

    private static readonly HashSet<string> Stop = new(StringComparer.OrdinalIgnoreCase)
        { "riunione", "meeting", "call", "con", "per", "del", "della", "dei", "di", "la", "il", "lo", "le", "e", "a", "da", "in", "su", "the", "and", "with", "incontro", "appuntamento", "evento" };

    private static List<string> Keywords(string title) =>
        Regex.Split(title, @"[^\p{L}\p{N}]+").Where(w => w.Length >= 3 && !Stop.Contains(w)).Distinct(StringComparer.OrdinalIgnoreCase).Take(3).ToList();

    // ------------------------------------------------------------------ proposal in an email → event

    private IActionHandler ProposeFromEmail() => new DelegateActionHandler(new ActionTypeDescriptor
    {
        Type = "google.propose_from_email", Title = "Event from email", Category = GooglePlugin.GmailCategory, AiToolName = "calendar_propose_from_email",
        RequiredPermissions = new[] { P.GoogleCalendarWrite, P.GoogleMailRead },
        Description = "For an email that proposes an appointment: pass what you extracted from it (title, start, end or duration, place). It checks the calendar: " +
                      "if the time is free it prepares the event and the user is asked to confirm; if it conflicts it returns the overlapping events and free " +
                      "alternatives that day, to propose instead. Default email: the selected one.",
        Parameters = new[]
        {
            GmailTools.IdParam("message"), GmailTools.NParam(),
            new ParameterSpec { Name = "summary", Kind = ParameterKind.String, Required = true, MaxLength = 200 },
            CalendarTools.Time("start", "YYYY-MM-DDTHH:MM extracted from the email") with { Required = true },
            CalendarTools.Time("end", "end, if the email says it"),
            new ParameterSpec { Name = "duration_minutes", Kind = ParameterKind.Integer, Min = 5, Max = 1440, Default = 60 },
            new ParameterSpec { Name = "location", Kind = ParameterKind.String, MaxLength = 300 },
        },
    }, (ctx, ct) => GmailTools.Guard(ct, async () =>
    {
        var id = context.ResolveMail(ctx.GetString("id"), ctx.GetInt("n"));
        if (id is null) return ActionResult.Fail("Which email? Read it first");
        var mail = await gmail.FullAsync(id, ct);
        context.SelectMail(gmail.Ref(mail));
        var summary = ctx.RequireString("summary").Trim();
        var start = GoogleTime.Parse(ctx.RequireString("start"), Tz);
        var end = ctx.GetString("end") is { Length: > 0 } e ? GoogleTime.Parse(e, Tz) : start.AddMinutes(ctx.GetInt("duration_minutes") ?? 60);
        if (end <= start) return ActionResult.Fail("The end is before the start");
        if (start < time.GetUtcNow()) return ActionResult.Fail($"{start.ToString("dddd d MMMM HH:mm", It)} is in the past: check the date in the email");
        var dayStart = GoogleTime.Local(start.Date, Tz);
        var dayEvents = await calendar.ListAsync(dayStart, GoogleTime.Local(start.Date.AddDays(1), Tz), null, 50, ct);
        var conflicts = dayEvents.Where(x => x.BlocksTime && x.Start < end && x.End > start).ToList();
        var when = start.Date == end.Date ? $"{start.ToString("dddd d MMMM", It)} dalle {start:HH:mm} alle {end:HH:mm}" : $"da {start.ToString("dddd d MMMM HH:mm", It)} a {end.ToString("dddd d MMMM HH:mm", It)}";
        var sender = GmailMessage.NameOf(mail.From);
        if (conflicts.Count > 0)
        {
            var free = CalendarTools.Free(dayEvents, dayStart, GoogleTime.Local(start.Date.AddDays(1), Tz), new TimeSpan(8, 0, 0), new TimeSpan(20, 0, 0), end - start, weekends: true, Tz)
                .SelectMany(f => f.Slots).Select(s => $"{s.Start:HH:mm}-{s.End:HH:mm}").ToList();
            return ActionResult.Ok($"Conflict: {when} overlaps with " + string.Join("; ", conflicts.Select(c => $"«{GoogleContext.Clean(c.Summary, 50)}» {c.WhenText()}")) +
                                   ". Nothing prepared. Tell the user and propose one of the free slots (or a reply to the sender).",
                new JsonObject { ["conflicts"] = new JsonArray(conflicts.Select((c, i) => (JsonNode)CalendarTools.Describe(c, i + 1)).ToArray()),
                                 ["freeThatDay"] = new JsonArray(free.Select(f => (JsonNode)f).ToArray()), ["proposed"] = when });
        }
        var body = new JsonObject
        {
            ["summary"] = summary,
            ["description"] = $"Da un'email di {mail.From}: «{mail.Subject}» ({gmail.Local(mail.Date)})",
            ["start"] = new JsonObject { ["dateTime"] = GoogleTime.Rfc3339(start), ["timeZone"] = CalendarWriteTools.IanaId(Tz) },
            ["end"] = new JsonObject { ["dateTime"] = GoogleTime.Rfc3339(end), ["timeZone"] = CalendarWriteTools.IanaId(Tz) },
        };
        if (ctx.GetString("location") is { Length: > 0 } loc) body["location"] = loc;
        async Task<ActionResult> Run(CancellationToken c)
        {
            var created = await api.PostAsync($"{api.Account.ApiBase}/calendar/v3/calendars/primary/events?sendUpdates=none", body, c);
            var ev = CalendarEvent.Parse(created, Tz);
            context.SelectEvent(ev.Ref());
            var text = $"Evento «{summary}» aggiunto al calendario per {when}";
            context.Done(text + $" (dalla email di {sender})");
            return ActionResult.Ok(text + ".", CalendarTools.Describe(ev, 1));
        }
        if (!GmailWriteTools.NeedsConfirmation(ctx)) return await Run(ct);
        var p = pending.Stage("calendar_create_event", $"Aggiungere «{GoogleContext.Clean(summary, 80)}» {when}" + (body["location"] is { } l ? $" a {l}" : "") + ".", Run,
            "Va bene, non lo aggiungo.");
        return GmailWriteTools.Staged(p, $"Sei libero {when}: vuoi che lo aggiunga al calendario?", new JsonObject { ["summary"] = summary, ["when"] = when, ["free"] = true });
    }));
}
