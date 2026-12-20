using System.Globalization;
using PcControlCenter.Plugins.Google;

namespace PcControlCenter.Plugins.Notifications;

/// <summary>A notification ready to send.</summary>
public sealed record PushMessage(string Kind, string Title, string Body, string Tag, TimeSpan Ttl);

/// <summary>
/// Gmail and Google Calendar seen from the notifications: new important emails (unread, in the inbox, marked important
/// by Gmail, not newsletters) and appointments about to start. Read-only, with the scopes the user already granted.
/// What was already notified is kept in the Google vault, so a restart does not notify it again. The first check only
/// takes note of the emails already there: the user is not flooded with the old ones.
/// </summary>
public sealed class GoogleAlerts(GoogleApi api, TimeProvider time)
{
    public const int MaxRemembered = 200;
    private const string MailSeen = "push.mail.seen", EventsSeen = "push.calendar.seen";

    private GoogleAccount Account => api.Account;
    private TimeZoneInfo Tz => time.LocalTimeZone;

    public async Task<IReadOnlyList<PushMessage>> NewImportantMailAsync(CancellationToken ct)
    {
        if (!Account.IsConnected) return Array.Empty<PushMessage>();
        var users = Account.GmailBase + "/gmail/v1/users/me";
        var list = await api.GetAsync($"{users}/messages?{GoogleApi.Query(("q", "in:inbox is:unread is:important newer_than:2d"), ("maxResults", "15"))}", ct);
        var ids = (list["messages"] as JsonArray ?? new JsonArray()).Select(m => m?["id"]?.ToString() ?? "").Where(s => s.Length > 0).ToList();
        var stored = Account.GetState(MailSeen);
        var seen = Split(stored);
        var fresh = ids.Where(id => !seen.Contains(id)).ToList();
        Remember(MailSeen, seen, fresh);
        if (stored is null || fresh.Count == 0) return Array.Empty<PushMessage>();

        var messages = new List<PushMessage>();
        foreach (var id in fresh.Take(5))
        {
            var m = GmailMessage.Parse(await api.GetAsync($"{users}/messages/{Uri.EscapeDataString(id)}?format=metadata&metadataHeaders=From&metadataHeaders=Subject" +
                "&metadataHeaders=Date&metadataHeaders=List-Unsubscribe&metadataHeaders=Precedence", ct));
            if (m.Bulk) continue; // newsletters and automatic mailings are not worth a buzz
            messages.Add(new PushMessage(PushKind.Mail, "Email da " + m.SenderName, string.IsNullOrWhiteSpace(m.Subject) ? "(senza oggetto)" : m.Subject,
                "mail:" + m.ThreadId, TimeSpan.FromHours(12)));
        }
        if (fresh.Count > 5 && messages.Count > 0)
            messages[^1] = messages[^1] with { Body = messages[^1].Body + $" (e altre {fresh.Count - 5})" };
        return messages;
    }

    /// <summary>Appointments (not all-day, not declined) starting within <paramref name="leadMinutes"/>, each notified once.</summary>
    public async Task<IReadOnlyList<PushMessage>> UpcomingEventsAsync(int leadMinutes, CancellationToken ct)
    {
        if (!Account.IsConnected) return Array.Empty<PushMessage>();
        var now = TimeZoneInfo.ConvertTime(time.GetUtcNow(), Tz);
        var url = Account.ApiBase + "/calendar/v3/calendars/primary/events?" + GoogleApi.Query(
            ("timeMin", GoogleTime.Rfc3339(now)), ("timeMax", GoogleTime.Rfc3339(now.AddMinutes(leadMinutes))),
            ("singleEvents", "true"), ("orderBy", "startTime"), ("maxResults", "10"));
        var body = await api.GetAsync(url, ct);
        var seen = Split(Account.GetState(EventsSeen));
        var events = (body["items"] as JsonArray ?? new JsonArray()).Where(e => e is not null).Select(e => CalendarEvent.Parse(e!, Tz))
            .Where(e => !e.AllDay && !e.Declined && e.Status != "cancelled")
            .Where(e => e.Start > now && e.Start <= now.AddMinutes(leadMinutes)).ToList();
        var fresh = events.Where(e => !seen.Contains(Key(e))).ToList();
        if (fresh.Count == 0) return Array.Empty<PushMessage>();
        Remember(EventsSeen, seen, fresh.Select(Key).ToList());
        return fresh.Select(e =>
        {
            var minutes = Math.Max(1, (int)Math.Round((e.Start - now).TotalMinutes));
            var where = string.IsNullOrWhiteSpace(e.Location) ? e.MeetLink is null ? "" : " · Meet" : " · " + e.Location;
            return new PushMessage(PushKind.Calendar, e.Summary, $"Tra {minutes} minuti, alle {e.Start.ToString("H:mm", CultureInfo.InvariantCulture)}{where}",
                "calendar:" + e.Id, TimeSpan.FromMinutes(leadMinutes + 5));
        }).ToList();
    }

    private static string Key(CalendarEvent e) => e.Id + "@" + e.Start.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);

    private static List<string> Split(string? stored) => (stored ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();

    private void Remember(string key, List<string> seen, IReadOnlyList<string> fresh)
    {
        if (fresh.Count == 0 && Account.GetState(key) is not null) return;
        var all = seen.Concat(fresh).Distinct().ToList();
        if (all.Count > MaxRemembered) all = all.Skip(all.Count - MaxRemembered).ToList();
        Account.SetState(key, string.Join(' ', all));
    }
}
