using System.Globalization;
using System.Text.Json.Nodes;

namespace PcControlCenter.Plugins.Google;

/// <summary>
/// The next appointments and the unread emails for the app's Home (Posta and Calendario widgets). Read-only, apart from
/// Aurora's tools: it never changes what "questa email" or "quell'appuntamento" mean in the conversation. Kept for a few
/// minutes so that opening the Home does not call Google every time.
/// </summary>
public sealed class GoogleOverview(GoogleAccount account, IShellOpener shell, TimeProvider? time = null)
{
    public static readonly TimeSpan CacheFor = TimeSpan.FromMinutes(3);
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
                var events = await calendar.ListAsync(now, GoogleTime.Local(now.Date.AddDays(8), tz), null, 12, ct);
                result["events"] = new JsonArray(events.Select(e => (JsonNode)new JsonObject
                {
                    ["title"] = e.Summary,
                    ["date"] = (e.AllDay ? e.Start : TimeZoneInfo.ConvertTime(e.Start, tz)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    ["time"] = e.AllDay ? null : TimeZoneInfo.ConvertTime(e.Start, tz).ToString("HH:mm", CultureInfo.InvariantCulture),
                    ["place"] = e.Location.Length > 0 ? e.Location : null,
                }).ToArray());
            }
            if (account.Has(GoogleAccount.GmailRead))
            {
                var mails = await gmail.SearchAsync("in:inbox is:unread newer_than:3d -category:promotions -category:social", 10, ct);
                var me = account.Email;
                result["mails"] = new JsonArray(mails.Select(m => (JsonNode)new JsonObject
                {
                    ["from"] = Core.Jarvis.Briefing.Sender(m.From), ["subject"] = GmailMessage.Cut(m.Subject, 120), ["needsReply"] = GoogleFlows.NeedsReply(m, me),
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
