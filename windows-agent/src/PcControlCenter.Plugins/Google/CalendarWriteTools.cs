using System.Globalization;
using System.Text.RegularExpressions;
using PcControlCenter.Core.Jarvis;

namespace PcControlCenter.Plugins.Google;

/// <summary>
/// Calendar Tools that change the calendar: create, move/change, delete events, answer invitations, reminders, recurrence.
/// What other people see (invitations, changes to events with guests, answers to the organiser) and every deletion are
/// prepared in <see cref="PendingActions"/> and run only after the user's "sì". The user's own private events are created
/// and moved at once (and can be moved back), after a conflict check.
/// </summary>
public sealed class CalendarWriteTools(GoogleApi api, GoogleContext context, CalendarTools reader, TimeProvider time, PendingActions pending)
{
    private string Events => api.Account.ApiBase + "/calendar/v3/calendars/primary/events";
    private TimeZoneInfo Tz => time.LocalTimeZone;
    private static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");

    public IEnumerable<IActionHandler> Handlers()
    {
        yield return Create();
        yield return Update();
        yield return Delete();
        yield return Respond();
    }

    private static ActionTypeDescriptor Tool(string type, string title, string tool, string description, params ParameterSpec[] parameters) =>
        CalendarTools.Tool(type, title, tool, description, readOnly: false, parameters);

    /// <summary>The IANA name Google wants ("Europe/Rome"), also on Windows where the local zone has a Windows id.</summary>
    public static string? IanaId(TimeZoneInfo tz)
    {
        if (tz.HasIanaId) return tz.Id.Contains('/') || tz.Id == "UTC" ? tz.Id : null;
        return TimeZoneInfo.TryConvertWindowsIdToIanaId(tz.Id, out var iana) ? iana : null;
    }

    private static readonly ParameterSpec Attendees = new() { Name = "attendees", Kind = ParameterKind.StringList, Description = "email addresses of the guests (they get an invitation)" };
    private static readonly ParameterSpec Reminders = new() { Name = "reminders_minutes", Kind = ParameterKind.StringList, Description = "popup reminders, minutes before (e.g. [\"10\",\"60\"]); [] = none" };
    private static readonly ParameterSpec Recurrence = new() { Name = "recurrence", Kind = ParameterKind.String, MaxLength = 200,
        Description = "daily, weekdays, weekly, monthly, yearly, or an RRULE (e.g. RRULE:FREQ=WEEKLY;BYDAY=MO,WE)" };

    // ------------------------------------------------------------------ create

    private IActionHandler Create() => new DelegateActionHandler(Tool("calendar.create_event", "Create event", "calendar_create_event",
        "Creates an event in the user's Google Calendar. Checks conflicts first: if the time is taken it does not create it and says with what " +
        "(ask the user, then call again with ignore_conflicts=true or another time). With attendees the invitations are prepared and the user is asked to confirm.",
        CreateParams()),
        (ctx, ct) => GmailTools.Guard(ct, async () =>
        {
            var summary = ctx.RequireString("summary").Trim();
            var startText = ctx.GetString("start");
            if (string.IsNullOrWhiteSpace(startText)) return ActionResult.Fail("When? Ask the user the day and time");
            var allDay = ctx.GetBool("all_day") || GoogleTime.IsDateOnly(startText);
            var start = GoogleTime.Parse(startText, Tz);
            var end = ctx.GetString("end") is { Length: > 0 } e ? GoogleTime.Parse(e, Tz, endOfDay: allDay && GoogleTime.IsDateOnly(e))
                : allDay ? start.AddDays(1) : start.AddMinutes(ctx.GetInt("duration_minutes") ?? 60);
            if (end <= start) return ActionResult.Fail("The end is before the start");
            var attendees = ctx.GetStringList("attendees").Select(a => a.Trim()).ToList();
            var bad = attendees.Where(a => !Regex.IsMatch(GmailMessage.AddressOf(a), @"^[^@\s]+@[^@\s]+\.[^@\s]+$")).ToList();
            if (bad.Count > 0) return ActionResult.Fail($"Guests need an email address: {string.Join(", ", bad)} (find it in the emails or ask the user)");

            if (!allDay && !ctx.GetBool("ignore_conflicts") && await ConflictsAsync(start, end, null, ct) is { Count: > 0 } conflicts)
                return Conflict(conflicts, start, end);

            var body = new JsonObject { ["summary"] = summary };
            SetTimes(body, start, end, allDay);
            if (ctx.GetString("location") is { Length: > 0 } loc) body["location"] = loc;
            if (ctx.GetString("description") is { Length: > 0 } desc) body["description"] = desc;
            if (attendees.Count > 0) body["attendees"] = new JsonArray(attendees.Select(a => (JsonNode)new JsonObject { ["email"] = GmailMessage.AddressOf(a) }).ToArray());
            if (Rule(ctx.GetString("recurrence"), ctx.GetInt("count"), ctx.GetString("until")) is { } rule) body["recurrence"] = new JsonArray(rule);
            if (ReminderBody(ctx) is { } rem) body["reminders"] = rem;
            var when = When(start, end, allDay);

            async Task<ActionResult> Run(CancellationToken c)
            {
                var created = await api.PostAsync($"{Events}?sendUpdates={(attendees.Count > 0 ? "all" : "none")}", body, c);
                var ev = CalendarEvent.Parse(created, Tz);
                context.SelectEvent(ev.Ref());
                var text = $"Evento «{summary}» creato per {when}" + (attendees.Count > 0 ? $", inviti mandati a {string.Join(", ", attendees.Select(GmailMessage.NameOf))}" : "");
                context.Done(text);
                return ActionResult.Ok(text + ".", CalendarTools.Describe(ev, 1));
            }
            if (attendees.Count == 0 || !GmailWriteTools.NeedsConfirmation(ctx)) return await Run(ct);
            var guests = string.Join(", ", attendees.Select(GmailMessage.NameOf));
            var p = pending.Stage("calendar_create_event", $"Creare «{GoogleContext.Clean(summary, 80)}» {when} e invitare {guests}.", Run, "Va bene, non creo l'evento e non mando inviti.");
            return GmailWriteTools.Staged(p, $"Vuoi che crei l'evento e mandi l'invito a {guests}?", new JsonObject { ["summary"] = summary, ["when"] = when });
        }));

    private static ParameterSpec[] CreateParams() => new[]
    {
        new ParameterSpec { Name = "summary", Kind = ParameterKind.String, Required = true, MaxLength = 200, Description = "title" },
        CalendarTools.Time("start", "YYYY-MM-DDTHH:MM local, or YYYY-MM-DD for all-day") with { Required = true },
        CalendarTools.Time("end", "end (default start + duration)"),
        new ParameterSpec { Name = "duration_minutes", Kind = ParameterKind.Integer, Min = 5, Max = 1440, Default = 60 },
        new ParameterSpec { Name = "all_day", Kind = ParameterKind.Boolean },
        new ParameterSpec { Name = "location", Kind = ParameterKind.String, MaxLength = 300 },
        new ParameterSpec { Name = "description", Kind = ParameterKind.String, MaxLength = 4000, Private = true },
        Attendees, Recurrence,
        new ParameterSpec { Name = "count", Kind = ParameterKind.Integer, Min = 1, Max = 730, Description = "how many times it repeats" },
        CalendarTools.Time("until", "last date it repeats (YYYY-MM-DD)"),
        Reminders,
        new ParameterSpec { Name = "ignore_conflicts", Kind = ParameterKind.Boolean, Description = "create it even if the time is taken (only after the user said so)" },
    };

    private void SetTimes(JsonObject body, DateTimeOffset start, DateTimeOffset end, bool allDay)
    {
        var zone = IanaId(Tz);
        if (allDay)
        {
            body["start"] = new JsonObject { ["date"] = start.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) };
            body["end"] = new JsonObject { ["date"] = end.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) };
            return;
        }
        body["start"] = new JsonObject { ["dateTime"] = GoogleTime.Rfc3339(start), ["timeZone"] = zone };
        body["end"] = new JsonObject { ["dateTime"] = GoogleTime.Rfc3339(end), ["timeZone"] = zone };
    }

    private static string When(DateTimeOffset start, DateTimeOffset end, bool allDay) => allDay
        ? (end.Date > start.Date.AddDays(1) ? $"da {start.ToString("dddd d MMMM", It)} a {end.AddDays(-1).ToString("dddd d MMMM", It)}" : start.ToString("dddd d MMMM", It) + ", tutto il giorno")
        : start.Date == end.Date ? $"{start.ToString("dddd d MMMM", It)} dalle {start:HH:mm} alle {end:HH:mm}" : $"da {start.ToString("dddd d MMMM HH:mm", It)} a {end.ToString("dddd d MMMM HH:mm", It)}";

    /// <summary>RRULE from simple words or a given rule; null = not recurring.</summary>
    public static string? Rule(string? recurrence, int? count, string? until)
    {
        var r = recurrence?.Trim();
        if (string.IsNullOrEmpty(r) || r is "none" or "no") return null;
        var rule = r.ToLowerInvariant() switch
        {
            "daily" or "ogni giorno" => "RRULE:FREQ=DAILY",
            "weekdays" or "giorni feriali" => "RRULE:FREQ=WEEKLY;BYDAY=MO,TU,WE,TH,FR",
            "weekly" or "ogni settimana" => "RRULE:FREQ=WEEKLY",
            "monthly" or "ogni mese" => "RRULE:FREQ=MONTHLY",
            "yearly" or "ogni anno" => "RRULE:FREQ=YEARLY",
            _ when Regex.IsMatch(r, @"^RRULE:[A-Z0-9=;,:\-+]+$", RegexOptions.IgnoreCase) => r.ToUpperInvariant(),
            _ => throw new ArgumentException($"Recurrence '{r}' not understood: use daily, weekdays, weekly, monthly, yearly or an RRULE"),
        };
        if (count is > 0 && !rule.Contains("COUNT=")) rule += $";COUNT={count}";
        else if (!string.IsNullOrWhiteSpace(until) && !rule.Contains("UNTIL=") && DateTime.TryParseExact(until.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var u))
            rule += $";UNTIL={u:yyyyMMdd}T235959Z";
        return rule;
    }

    private static JsonObject? ReminderBody(ActionExecutionContext ctx)
    {
        if (ctx.Parameters["reminders_minutes"] is not JsonArray) return null;
        var minutes = ctx.GetStringList("reminders_minutes").Select(m => int.TryParse(m.Trim(), out var v) ? v : -1).Where(v => v is >= 0 and <= 40320).Distinct().Take(5).ToList();
        return new JsonObject
        {
            ["useDefault"] = false,
            ["overrides"] = new JsonArray(minutes.Select(m => (JsonNode)new JsonObject { ["method"] = "popup", ["minutes"] = m }).ToArray()),
        };
    }

    private async Task<List<CalendarEvent>> ConflictsAsync(DateTimeOffset start, DateTimeOffset end, string? except, CancellationToken ct) =>
        (await reader.ListAsync(start, end, null, 50, ct)).Where(e => e.BlocksTime && (except is null || e.Id != except && e.RecurringEventId != except) && e.Start < end && e.End > start).ToList();

    private static ActionResult Conflict(List<CalendarEvent> conflicts, DateTimeOffset start, DateTimeOffset end) => new()
    {
        Status = ActionStatus.Failed,
        Message = $"NOT created: the time {start:HH:mm}-{end:HH:mm} overlaps with " + string.Join("; ", conflicts.Select(c => $"«{GoogleContext.Clean(c.Summary, 50)}» {c.WhenText()}")) +
                  ". Tell the user and ask: another time (calendar_find_free_time) or create it anyway (ignore_conflicts=true).",
        Data = new JsonObject { ["conflicts"] = new JsonArray(conflicts.Select((c, i) => (JsonNode)CalendarTools.Describe(c, i + 1)).ToArray()) },
    };

    // ------------------------------------------------------------------ update / move

    private async Task<(CalendarEvent Event, JsonNode Raw)?> TargetAsync(ActionExecutionContext ctx, bool series, CancellationToken ct)
    {
        var id = context.ResolveEvent(ctx.GetString("id"), ctx.GetInt("n"));
        if (id is null) return null;
        var raw = await api.GetAsync($"{Events}/{Uri.EscapeDataString(id)}", ct);
        var ev = CalendarEvent.Parse(raw, Tz);
        if (series && ev.RecurringEventId is { } master)
        {
            raw = await api.GetAsync($"{Events}/{Uri.EscapeDataString(master)}", ct);
            ev = CalendarEvent.Parse(raw, Tz);
        }
        return (ev, raw);
    }

    private static readonly ParameterSpec Scope = new() { Name = "scope", Kind = ParameterKind.Enum, EnumValues = new[] { "this", "series" }, Default = "this",
        Description = "recurring events: this occurrence only, or the whole series" };

    private IActionHandler Update() => new DelegateActionHandler(Tool("calendar.update_event", "Change event", "calendar_update_event",
        "Moves or changes an event (id/n, default the one being discussed): new start (the duration is kept unless end/duration is given), " +
        "title, place, description, guests to add or remove, reminders, recurrence (series). Checks conflicts when the time changes. " +
        "If other people are invited they are notified, so the user is asked to confirm.",
        GmailTools.IdParam("event"), GmailTools.NParam(), Scope,
        CalendarTools.Time("start", "new start"), CalendarTools.Time("end", "new end"),
        new ParameterSpec { Name = "duration_minutes", Kind = ParameterKind.Integer, Min = 5, Max = 1440 },
        new ParameterSpec { Name = "summary", Kind = ParameterKind.String, MaxLength = 200 },
        new ParameterSpec { Name = "location", Kind = ParameterKind.String, MaxLength = 300 },
        new ParameterSpec { Name = "description", Kind = ParameterKind.String, MaxLength = 4000, Private = true },
        new ParameterSpec { Name = "add_attendees", Kind = ParameterKind.StringList },
        new ParameterSpec { Name = "remove_attendees", Kind = ParameterKind.StringList },
        Reminders, Recurrence,
        new ParameterSpec { Name = "ignore_conflicts", Kind = ParameterKind.Boolean }),
        (ctx, ct) => GmailTools.Guard(ct, async () =>
        {
            var series = ctx.GetString("scope") == "series";
            if (await TargetAsync(ctx, series, ct) is not var (ev, raw)) return ActionResult.Fail("Which event? List the events first (calendar_list_events)");
            var patch = new JsonObject();
            var changes = new List<string>();
            var newStart = ev.Start; var newEnd = ev.End;
            var timeChanged = false;
            if (ctx.GetString("start") is { Length: > 0 } s)
            {
                var allDay = GoogleTime.IsDateOnly(s);
                newStart = GoogleTime.Parse(s, Tz);
                newEnd = ctx.GetString("end") is { Length: > 0 } e2 ? GoogleTime.Parse(e2, Tz, endOfDay: GoogleTime.IsDateOnly(e2))
                    : ctx.GetInt("duration_minutes") is { } dm ? newStart.AddMinutes(dm) : newStart + (ev.End - ev.Start);
                if (series && ev.IsRecurring && !allDay && !ev.AllDay)
                {
                    // Moving a series keeps its first date and changes the time of every occurrence.
                    newStart = GoogleTime.Local(ev.Start.Date + newStart.TimeOfDay, Tz);
                    newEnd = newStart + (newEnd - GoogleTime.Parse(s, Tz));
                }
                SetTimes(patch, newStart, newEnd, allDay);
                timeChanged = true;
            }
            else if (ctx.GetString("end") is { Length: > 0 } e || ctx.GetInt("duration_minutes") is not null)
            {
                newEnd = ctx.GetString("end") is { Length: > 0 } e3 ? GoogleTime.Parse(e3, Tz) : newStart.AddMinutes(ctx.GetInt("duration_minutes")!.Value);
                SetTimes(patch, newStart, newEnd, ev.AllDay);
                timeChanged = true;
            }
            if (newEnd <= newStart) return ActionResult.Fail("The end would be before the start");
            if (timeChanged) changes.Add($"da {ev.WhenText()} a {When(newStart, newEnd, ev.AllDay && GoogleTime.IsDateOnly(ctx.GetString("start") ?? "x"))}");
            if (ctx.GetString("summary") is { Length: > 0 } title) { patch["summary"] = title; changes.Add($"titolo «{title}»"); }
            if (ctx.GetString("location") is { } loc) { patch["location"] = loc; changes.Add(loc.Length == 0 ? "senza luogo" : $"luogo {loc}"); }
            if (ctx.GetString("description") is { } desc) { patch["description"] = desc; changes.Add("descrizione aggiornata"); }
            var add = ctx.GetStringList("add_attendees").Select(GmailMessage.AddressOf).ToList();
            var remove = ctx.GetStringList("remove_attendees").Select(a => a.Trim()).ToList();
            if (add.Any(a => !a.Contains('@'))) return ActionResult.Fail("Guests need an email address");
            if (add.Count > 0 || remove.Count > 0)
            {
                var list = (raw["attendees"] as JsonArray ?? new JsonArray()).Where(a => a is not null).Select(a => a!.DeepClone().AsObject())
                    .Where(a => !remove.Any(r => (a["email"]?.ToString() ?? "").Equals(GmailMessage.AddressOf(r), StringComparison.OrdinalIgnoreCase)
                                              || (a["displayName"]?.ToString() ?? "").Equals(r, StringComparison.OrdinalIgnoreCase))).ToList();
                foreach (var a in add.Where(a => !list.Any(x => (x["email"]?.ToString() ?? "").Equals(a, StringComparison.OrdinalIgnoreCase))))
                    list.Add(new JsonObject { ["email"] = a });
                if (list.Count > 0 && !list.Any(x => x["self"]?.GetValue<bool>() == true) && api.Account.Email is { } me && !list.Any(x => x["email"]?.ToString() == me))
                    list.Insert(0, new JsonObject { ["email"] = me, ["responseStatus"] = "accepted" });
                patch["attendees"] = new JsonArray(list.Select(x => (JsonNode)x).ToArray());
                if (add.Count > 0) changes.Add("invitati " + string.Join(", ", add));
                if (remove.Count > 0) changes.Add("tolti " + string.Join(", ", remove));
            }
            if (ReminderBody(ctx) is { } rem) { patch["reminders"] = rem; changes.Add("promemoria aggiornati"); }
            if (ctx.GetString("recurrence") is { Length: > 0 } rec)
            {
                if (!ev.IsRecurring && !series && rec is not "none") { patch["recurrence"] = new JsonArray(Rule(rec, null, null)); changes.Add("ora si ripete"); }
                else if (rec is "none") { patch["recurrence"] = new JsonArray(); changes.Add("non si ripete più"); }
                else { patch["recurrence"] = new JsonArray(Rule(rec, null, null)); changes.Add("ripetizione cambiata"); }
            }
            if (patch.Count == 0) return ActionResult.Fail("Nothing to change: say what to change");
            if (timeChanged && !ev.AllDay && !ctx.GetBool("ignore_conflicts") && await ConflictsAsync(newStart, newEnd, ev.Id, ct) is { Count: > 0 } conflicts)
                return Conflict(conflicts, newStart, newEnd);

            var others = ev.Attendees.Where(a => !a.Self).Select(a => a.Name.Length > 0 ? a.Name : a.Email).Concat(add).Distinct().ToList();
            var notify = others.Count > 0;
            var id = ev.Id;
            var what = $"«{GoogleContext.Clean(ev.Summary, 60)}»" + (series && ev.IsRecurring ? " (tutta la serie)" : "") + ": " + string.Join(", ", changes);
            async Task<ActionResult> Run(CancellationToken c)
            {
                var updated = await api.SendJsonAsync(HttpMethod.Patch, $"{Events}/{Uri.EscapeDataString(id)}?sendUpdates={(notify ? "all" : "none")}", patch, c);
                var after = CalendarEvent.Parse(updated, Tz);
                context.SelectEvent(after.Ref());
                var text = $"Evento {what}" + (notify ? $"; avvisati {string.Join(", ", others)}" : "");
                context.Done(text);
                return ActionResult.Ok(text + ".", CalendarTools.Describe(after, 1));
            }
            if (!(notify || series && ev.IsRecurring) || !GmailWriteTools.NeedsConfirmation(ctx)) return await Run(ct);
            var p = pending.Stage("calendar_update_event", $"Modificare {what}" + (notify ? $" e avvisare {string.Join(", ", others)}." : "."), Run, "Va bene, l'evento resta com'era.");
            return GmailWriteTools.Staged(p, notify ? $"Vuoi che lo cambi e avvisi {string.Join(", ", others)}?" : "Vuoi che cambi tutta la serie?",
                new JsonObject { ["event"] = ev.Summary, ["changes"] = string.Join(", ", changes) });
        }));

    // ------------------------------------------------------------------ delete

    private IActionHandler Delete() => new DelegateActionHandler(Tool("calendar.delete_event", "Delete event", "calendar_delete_event",
        "Deletes an event (id/n, default the one being discussed; scope=series for a whole recurring series). Always asks the user to confirm; guests are notified.",
        GmailTools.IdParam("event"), GmailTools.NParam(), Scope),
        (ctx, ct) => GmailTools.Guard(ct, async () =>
        {
            var series = ctx.GetString("scope") == "series";
            if (await TargetAsync(ctx, series, ct) is not var (ev, _)) return ActionResult.Fail("Which event? List the events first (calendar_list_events)");
            var others = ev.Attendees.Where(a => !a.Self).Select(a => a.Name.Length > 0 ? a.Name : a.Email).ToList();
            var what = $"«{GoogleContext.Clean(ev.Summary, 60)}» {(series && ev.IsRecurring ? "(tutte le ripetizioni)" : ev.WhenText())}";
            async Task<ActionResult> Run(CancellationToken c)
            {
                await api.SendJsonAsync(HttpMethod.Delete, $"{Events}/{Uri.EscapeDataString(ev.Id)}?sendUpdates={(others.Count > 0 ? "all" : "none")}", null, c);
                context.ForgetEvent(ev.Id);
                var text = $"Evento {what} eliminato" + (others.Count > 0 ? $", avvisati {string.Join(", ", others)}" : "");
                context.Done(text);
                return ActionResult.Ok(text + ".");
            }
            if (!GmailWriteTools.NeedsConfirmation(ctx)) return await Run(ct);
            context.SelectEvent(ev.Ref());
            var p = pending.Stage("calendar_delete_event", $"Eliminare l'evento {what}" + (others.Count > 0 ? $" e avvisare {string.Join(", ", others)}." : "."), Run, "Va bene, l'evento resta.");
            return GmailWriteTools.Staged(p, $"Vuoi che elimini {what}?", new JsonObject { ["event"] = ev.Summary, ["when"] = ev.WhenText() });
        }));

    // ------------------------------------------------------------------ invitations

    private IActionHandler Respond() => new DelegateActionHandler(Tool("calendar.respond", "Answer invitation", "calendar_respond_invitation",
        "Accepts, declines or answers 'forse' to an invitation (id/n, default the event being discussed). The organiser is notified, so the user is asked to confirm.",
        GmailTools.IdParam("event"), GmailTools.NParam(),
        new ParameterSpec { Name = "response", Kind = ParameterKind.Enum, Required = true, EnumValues = new[] { "accepted", "declined", "tentative" } }),
        (ctx, ct) => GmailTools.Guard(ct, async () =>
        {
            if (await TargetAsync(ctx, false, ct) is not var (ev, raw)) return ActionResult.Fail("Which invitation? List the events first");
            var list = (raw["attendees"] as JsonArray ?? new JsonArray()).Where(a => a is not null).Select(a => a!.DeepClone().AsObject()).ToList();
            var self = list.FirstOrDefault(a => a["self"]?.GetValue<bool>() == true);
            if (self is null) return ActionResult.Fail($"The user is not a guest of «{ev.Summary}»: there is no invitation to answer");
            var response = ctx.RequireString("response");
            self["responseStatus"] = response;
            var word = response switch { "accepted" => "accettato", "declined" => "rifiutato", _ => "risposto forse a" };
            var what = $"«{GoogleContext.Clean(ev.Summary, 60)}» {ev.WhenText()}";
            async Task<ActionResult> Run(CancellationToken c)
            {
                await api.SendJsonAsync(HttpMethod.Patch, $"{Events}/{Uri.EscapeDataString(ev.Id)}?sendUpdates=all", new JsonObject { ["attendees"] = new JsonArray(list.Select(x => (JsonNode)x).ToArray()) }, c);
                var text = $"Hai {word} l'invito {what}; {(ev.Organizer.Length > 0 ? ev.Organizer : "l'organizzatore")} è avvisato";
                context.Done(text);
                return ActionResult.Ok(text + ".");
            }
            if (!GmailWriteTools.NeedsConfirmation(ctx)) return await Run(ct);
            context.SelectEvent(ev.Ref());
            var verb = response switch { "accepted" => "accetti", "declined" => "rifiuti", _ => "risponda forse a" };
            var p = pending.Stage("calendar_respond_invitation", $"Rispondere «{word}» all'invito {what}.", Run, "Va bene, non rispondo per ora.");
            return GmailWriteTools.Staged(p, $"Vuoi che {verb} l'invito {what}?", new JsonObject { ["event"] = ev.Summary, ["response"] = response });
        }));
}
