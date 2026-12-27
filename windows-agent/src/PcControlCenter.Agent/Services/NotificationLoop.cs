using System.Globalization;
using System.Text.Json.Nodes;
using PcControlCenter.Core.Jarvis;
using PcControlCenter.Plugins.Google;
using PcControlCenter.Plugins.Notifications;

namespace PcControlCenter.Agent.Services;

/// <summary>
/// What turns into a notification on the phone: reminders and timers when they are due, the morning briefing at the
/// chosen time, a long research when it is ready, Aurora's questions while no app is open, new important emails and
/// appointments about to start, food in the fridge about to expire (once a day). One light loop (every 15 s; Gmail every 3 minutes, Calendar every 2) and nothing
/// at all while Firebase is not configured or no phone is registered.
/// </summary>
public sealed class NotificationLoop(PushService push, ReminderStore reminders, PcControlCenter.Core.Fridge.FridgeStore fridge, GoogleAccount google, JarvisAssistant assistant,
    JarvisConfirmations confirmations, string dataDirectory, ILogger<NotificationLoop> log, PcControlCenter.Core.Kaggle.KaggleJobs? kaggle = null,
    PcControlCenter.Core.Lessons.LessonService? lessons = null, PcControlCenter.Core.Planning.PlanningService? planning = null) : BackgroundService
{
    public static readonly TimeSpan Tick = TimeSpan.FromSeconds(15);
    public static readonly TimeSpan MailEvery = TimeSpan.FromMinutes(3), CalendarEvery = TimeSpan.FromMinutes(2);
    /// <summary>A briefing more than this late (PC switched on later) is skipped for the day.</summary>
    public static readonly TimeSpan BriefingWindow = TimeSpan.FromHours(2);

    /// <summary>When the quiz review reminder goes out, and how late it may still go.</summary>
    public static readonly TimeSpan ReviewAt = TimeSpan.FromHours(18), ReviewWindow = TimeSpan.FromHours(4);
    /// <summary>When a plan that no longer fits before its deadline is pointed out, once a day.</summary>
    public static readonly TimeSpan PlanCheckAt = TimeSpan.FromHours(9), PlanCheckWindow = TimeSpan.FromHours(10);
    private string PlanStatePath => Path.Combine(dataDirectory, "push", "plans-last.txt");
    private string ReviewStatePath => Path.Combine(dataDirectory, "push", "review-last.txt");

    private readonly GoogleAlerts _alerts = new(new GoogleApi(google), TimeProvider.System);
    private readonly HashSet<string> _researchNotified = new();
    private string BriefingStatePath => Path.Combine(dataDirectory, "push", "briefing-last.txt");
    private string FridgeStatePath => Path.Combine(dataDirectory, "push", "fridge-last.txt");
    /// <summary>The fridge check is done also when the PC is switched on later in the day.</summary>
    public static readonly TimeSpan FridgeWindow = TimeSpan.FromHours(14);
    private DateTimeOffset _lastMail = DateTimeOffset.MinValue, _lastCalendar = DateTimeOffset.MinValue;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        confirmations.Requested += OnQuestion;
        if (assistant.Tasks is { } tasks) tasks.Changed += OnTask;
        if (kaggle is not null) kaggle.Changed += OnKaggle;
        if (lessons is not null) lessons.Finished += OnLesson;
        try
        {
            using var timer = new PeriodicTimer(Tick);
            do
            {
                try { await RunOnceAsync(stoppingToken); }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
                catch (Exception e) { log.LogDebug("Notifications: {Message}", e.Message); }
            } while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) { }
        finally
        {
            confirmations.Requested -= OnQuestion;
            if (assistant.Tasks is { } t) t.Changed -= OnTask;
            if (kaggle is not null) kaggle.Changed -= OnKaggle;
            if (lessons is not null) lessons.Finished -= OnLesson;
        }
    }

    private bool Ready => push.Configured && push.Devices().Count > 0;

    private async Task RunOnceAsync(CancellationToken ct)
    {
        // Reminders are taken even without a phone registered, so a late registration does not ring a pile of old ones.
        foreach (var r in reminders.TakeDue())
            await push.NotifyAsync(PushKind.Reminder, r.Timer ? "Timer finito" : "Promemoria", r.Text, "reminder:" + r.Id, TimeSpan.FromDays(1), ct);
        if (!Ready) return;

        var o = push.Options;
        var now = DateTimeOffset.Now;
        if (o.Briefing && PushOptions.TryTime(o.BriefingTime, out var at) && now.TimeOfDay >= at && now.TimeOfDay < at + BriefingWindow && LastBriefing() != now.Date)
        {
            SaveBriefing(now.Date); // first: a slow or failing briefing is not retried every 15 s
            var text = await assistant.BriefingTextAsync(ct);
            await push.NotifyAsync(PushKind.Briefing, "Buongiorno da Aurora", text, "briefing:" + now.ToString("yyyyMMdd", CultureInfo.InvariantCulture), TimeSpan.FromHours(4), ct);
        }

        if (o.Fridge && PushOptions.TryTime(o.FridgeTime, out var fridgeAt) && now.TimeOfDay >= fridgeAt && now.TimeOfDay < fridgeAt + FridgeWindow
            && LastDay(FridgeStatePath) != now.Date && !o.InQuietHours(now.TimeOfDay))
        {
            SaveDay(FridgeStatePath, now.Date);
            if (fridge.Alert(o.FridgeDays) is { } m)
                await push.NotifyAsync(PushKind.Fridge, m.Title, m.Body, "fridge:" + now.ToString("yyyyMMdd", CultureInfo.InvariantCulture), TimeSpan.FromHours(12), ct);
        }

        if (planning is not null && now.TimeOfDay >= PlanCheckAt && now.TimeOfDay < PlanCheckAt + PlanCheckWindow
            && LastDay(PlanStatePath) != now.Date && !o.InQuietHours(now.TimeOfDay))
        {
            SaveDay(PlanStatePath, now.Date);
            var warnings = await planning.WarningsAsync(ct);
            if (warnings.Count > 0)
                await push.NotifyAsync(PushKind.Reminder, "Piano a rischio", string.Join("; ", warnings.Take(2)) + ".",
                    "plan:" + now.ToString("yyyyMMdd", CultureInfo.InvariantCulture), TimeSpan.FromHours(8), ct);
        }

        // Quiz questions to review: once a day, in the evening.
        if (lessons is not null && now.TimeOfDay >= ReviewAt && now.TimeOfDay < ReviewAt + ReviewWindow
            && LastDay(ReviewStatePath) != now.Date && !o.InQuietHours(now.TimeOfDay))
        {
            SaveDay(ReviewStatePath, now.Date);
            var due = lessons.Store.Due().Count;
            if (due > 0)
                await push.NotifyAsync(PushKind.Reminder, "Ripasso", due == 1 ? "Hai una domanda da ripassare in Aurora OS → Lezioni." : $"Hai {due} domande da ripassare in Aurora OS → Lezioni.",
                    "review:" + now.ToString("yyyyMMdd", CultureInfo.InvariantCulture), TimeSpan.FromHours(6), ct);
        }

        if (!google.IsConnected) return;
        if (o.Mail && now - _lastMail >= MailEvery)
        {
            _lastMail = now;
            foreach (var m in await Safe(_alerts.NewImportantMailAsync(ct))) await push.NotifyAsync(m.Kind, m.Title, m.Body, m.Tag, m.Ttl, ct);
        }
        if (o.Calendar && now - _lastCalendar >= CalendarEvery)
        {
            _lastCalendar = now;
            foreach (var m in await Safe(_alerts.UpcomingEventsAsync(o.CalendarLeadMinutes, ct))) await push.NotifyAsync(m.Kind, m.Title, m.Body, m.Tag, m.Ttl, ct);
        }
    }

    private async Task<IReadOnlyList<PushMessage>> Safe(Task<IReadOnlyList<PushMessage>> check)
    {
        try { return await check; }
        catch (Exception e) when (e is GoogleApiException or GoogleNotConnectedException or HttpRequestException or TaskCanceledException)
        {
            log.LogDebug("Google notifications: {Message}", e.Message);
            return Array.Empty<PushMessage>();
        }
    }

    /// <summary>Aurora waits for a yes (e.g. sensitive data to another service) and no app is open to show the question.</summary>
    private void OnQuestion(JsonObject info)
    {
        if (PcControlCenter.Agent.Api.EventStream.Connected > 0 || !Ready) return;
        var title = info["title"]?.ToString() ?? "Domanda";
        _ = push.NotifyAsync(PushKind.Question, "Aurora: " + title.ToLowerInvariant(), (info["message"]?.ToString() ?? "") + " Apri l'app per rispondere.",
            "question:" + info["id"], TimeSpan.FromMinutes(2));
    }

    private void OnKaggle(PcControlCenter.Core.Kaggle.KaggleJob job)
    {
        if (!Ready) return;
        var done = job.Status == PcControlCenter.Core.Kaggle.KaggleJob.Done;
        _ = push.NotifyAsync(PushKind.Research, done ? "Lavoro Kaggle pronto" : "Lavoro Kaggle non riuscito",
            job.Title + (done ? ". Chiedi ad Aurora com'è andato." : ". Chiedi ad Aurora perché."), "kaggle:" + job.Slug, TimeSpan.FromDays(1));
    }

    private void OnLesson(PcControlCenter.Core.Lessons.Lesson lesson)
    {
        if (!Ready) return;
        var ok = lesson.State == PcControlCenter.Core.Lessons.Lesson.Ready;
        // The title of a lesson made from a document stays out of the notification.
        _ = push.NotifyAsync(PushKind.Note, ok ? "Lezione pronta" : "Lezione non riuscita",
            (lesson.Private ? "La lezione dal documento" : "«" + lesson.Title + "»") + (ok ? " è pronta in Aurora OS → Lezioni." : " non è riuscita: aprila per sapere perché."),
            "lesson:" + lesson.Id, TimeSpan.FromDays(1));
    }

    private void OnTask(BackgroundTask t)
    {
        if (t.Status != BackgroundTask.Done || !Ready) return;
        lock (_researchNotified) if (!_researchNotified.Add(t.Id)) return;
        var body = string.IsNullOrWhiteSpace(t.Summary) ? t.Goal : t.Summary!;
        _ = push.NotifyAsync(PushKind.Research, "Ricerca pronta: " + t.Goal, body + " Chiedi ad Aurora di leggertela.", "research:" + t.Id, TimeSpan.FromDays(1));
    }

    private DateTime? LastBriefing() => LastDay(BriefingStatePath);
    private void SaveBriefing(DateTime day) => SaveDay(BriefingStatePath, day);

    private static DateTime? LastDay(string path)
    {
        try { return File.Exists(path) && DateTime.TryParseExact(File.ReadAllText(path).Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null; }
        catch (IOException) { return null; }
    }

    private static void SaveDay(string path, DateTime day)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
    }
}
