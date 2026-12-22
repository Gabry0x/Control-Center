using System.Globalization;
using System.Text.Json.Nodes;

namespace PcControlCenter.Plugins.Google;

/// <summary>
/// The next appointments and the latest emails for the app's Home (Posta and Calendario widgets). Read-only, apart from
/// Aurora's tools: it never changes what "questa email" or "quell'appuntamento" mean in the conversation. Kept for a few
/// minutes so that opening the Home does not call Google every time.
/// </summary>
public sealed class GoogleOverview(GoogleAccount account, IShellOpener shell, TimeProvider? time = null)
{
    public static readonly TimeSpan CacheFor = TimeSpan.FromMinutes(3);
    public const int MaxMails = 25;
    /// <summary>How far the Calendario widget looks: today and the next 30 days.</summary>
    public const int Days = 30;
    public const int MaxEvents = 40;
    public const int MaxBodyChars = 20000;
    /// <summary>Read and unread, so that the widget is not almost empty once the mail has been read elsewhere.</summary>
    public const string MailQuery = "in:inbox -category:promotions -category:social";
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private (DateTimeOffset At, JsonObject Data)? _cached;

    public async Task<JsonObject> ReadAsync(CancellationToken ct)
    {
        if (!account.IsConnected) { _cached = null; return new JsonObject { ["connected"] = false }; }
        await _gate.WaitAsync(ct);
        try
        {
            var now = _time.GetUtcNow();
            if (_cached is { } c && now - c.At < CacheFor) return (JsonObject)c.Data.DeepClone();
            var data = await FetchAsync(now, ct);
            if (data["error"] is null) _cached = (now, data);
            return (JsonObject)data.DeepClone();
        }
        finally { _gate.Release(); }
    }

    /// <summary>
    /// One email, opened from the Posta widget: it goes only to the app that asked. It is not marked as read, not kept
    /// and not added to the conversation with Aurora.
    /// </summary>
    public async Task<JsonObject> MailAsync(string id, CancellationToken ct)
    {
        static JsonObject Problem(string text) => new() { ["error"] = text };
        if (!account.IsConnected || !account.Has(GoogleAccount.GmailRead)) return Problem("Collega Google ad Aurora con il permesso di leggere la posta");
        if (id.Length is 0 or > 200 || !id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')) return Problem("Email non trovata");
        try
        {
            var api = new GoogleApi(account);
            var m = GmailMessage.Parse(await api.GetAsync($"{account.GmailBase}/gmail/v1/users/me/messages/{id}?format=full", ct));
            var tz = _time.LocalTimeZone;
            return new JsonObject
            {
                ["from"] = m.From, ["to"] = m.To, ["subject"] = m.Subject,
                ["date"] = m.Date is { } d ? TimeZoneInfo.ConvertTime(d, tz).ToString("dddd d MMMM, HH:mm", CultureInfo.GetCultureInfo("it-IT")) : "",
                ["body"] = GmailMessage.Cut(m.Body, MaxBodyChars),
                ["attachments"] = new JsonArray(m.Attachments.Select(a => (JsonNode)a.Name).ToArray()),
            };
        }
        catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            return Problem("Google non ha dato l'email: riprova tra poco");
        }
    }

    /// <summary>"09:12" today, "14 dic" before.</summary>
    private static string Day(DateTimeOffset? date, DateTimeOffset now, TimeZoneInfo tz)
    {
        if (date is not { } d) return "";
        var local = TimeZoneInfo.ConvertTime(d, tz);
        return local.Date == now.Date ? local.ToString("HH:mm", CultureInfo.InvariantCulture) : local.ToString("d MMM", CultureInfo.GetCultureInfo("it-IT"));
    }

    private async Task<JsonObject> FetchAsync(DateTimeOffset utcNow, CancellationToken ct)
    {
        var tz = _time.LocalTimeZone;
        var api = new GoogleApi(account);
        var context = new GoogleContext(_time);
        var gmail = new GmailTools(api, context, _time, shell, GooglePlugin.DefaultDownloads);
        var calendar = new CalendarTools(api, context, _time);
        var result = new JsonObject { ["connected"] = true };
        var now = TimeZoneInfo.ConvertTime(utcNow, tz);
        try
        {
            if (account.Has(GoogleAccount.CalendarRead))
            {
                var events = await calendar.ListAsync(now, GoogleTime.Local(now.Date.AddDays(Days + 1), tz), null, MaxEvents, ct);
                result["events"] = new JsonArray(events.Select(e => (JsonNode)new JsonObject
                {
                    ["title"] = e.Summary,
                    ["date"] = (e.AllDay ? e.Start : TimeZoneInfo.ConvertTime(e.Start, tz)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    ["time"] = e.AllDay ? null : TimeZoneInfo.ConvertTime(e.Start, tz).ToString("HH:mm", CultureInfo.InvariantCulture),
                    ["place"] = e.Location.Length > 0 ? e.Location : null,
                    ["end"] = e.AllDay ? null : TimeZoneInfo.ConvertTime(e.End, tz).ToString("HH:mm", CultureInfo.InvariantCulture),
                    ["details"] = e.Description.Length > 0 ? GmailMessage.Cut(GmailMessage.HtmlToText(e.Description).Trim(), 600) : null,
                }).ToArray());
            }
            if (account.Has(GoogleAccount.GmailRead))
            {
                var mails = await gmail.SearchAsync(MailQuery, MaxMails, ct);
                var me = account.Email;
                result["mails"] = new JsonArray(mails.Select(m => (JsonNode)new JsonObject
                {
                    ["id"] = m.Id, ["from"] = Core.Jarvis.Briefing.Sender(m.From), ["subject"] = GmailMessage.Cut(m.Subject, 120),
                    ["date"] = Day(m.Date, now, tz), ["unread"] = m.Unread, ["needsReply"] = m.Unread && GoogleFlows.NeedsReply(m, me),
                }).ToArray());
            }
        }
        catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            result["error"] = "Google non risponde in questo momento";
        }
        return result;
    }
}
