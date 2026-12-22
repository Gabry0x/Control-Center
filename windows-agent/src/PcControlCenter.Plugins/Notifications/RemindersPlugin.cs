using System.Globalization;
using System.Text.Json;

namespace PcControlCenter.Plugins.Notifications;

public sealed record Reminder(string Id, string Text, DateTimeOffset Due, DateTimeOffset Created, bool Timer);

/// <summary>Reminders and timers set by voice ("ricordami alle 18 di chiamare Marco", "timer 10 minuti"), on the PC.</summary>
public sealed class ReminderStore
{
    public const int MaxActive = 100;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private readonly string _path;
    private readonly object _lock = new();
    private List<Reminder> _items;

    public TimeProvider Time { get; }

    public ReminderStore(string path, TimeProvider? time = null)
    {
        _path = path;
        Time = time ?? TimeProvider.System;
        try { _items = File.Exists(path) ? JsonSerializer.Deserialize<List<Reminder>>(File.ReadAllText(path), Json) ?? new() : new(); }
        catch (Exception e) when (e is IOException or JsonException) { _items = new(); }
    }

    public IReadOnlyList<Reminder> All() { lock (_lock) return _items.OrderBy(r => r.Due).ToList(); }

    public Reminder Add(string text, DateTimeOffset due, bool timer)
    {
        lock (_lock)
        {
            if (_items.Count >= MaxActive) throw new InvalidOperationException($"Ci sono già {MaxActive} promemoria attivi: cancellane qualcuno");
            var r = new Reminder(Guid.NewGuid().ToString("N")[..8], text.Trim(), due, Time.GetUtcNow(), timer);
            _items.Add(r);
            Save();
            return r;
        }
    }

    public bool Remove(string id)
    {
        lock (_lock)
        {
            if (_items.RemoveAll(r => r.Id == id) == 0) return false;
            Save();
            return true;
        }
    }

    /// <summary>The reminders whose time has come, removed from the list (each one rings once).</summary>
    public IReadOnlyList<Reminder> TakeDue()
    {
        lock (_lock)
        {
            var now = Time.GetUtcNow();
            var due = _items.Where(r => r.Due <= now).OrderBy(r => r.Due).ToList();
            if (due.Count == 0) return due;
            _items.RemoveAll(r => r.Due <= now);
            Save();
            return due;
        }
    }

    /// <summary>Matches by id or by words of the text (the most recent first).</summary>
    public Reminder? Find(string? query)
    {
        if (string.IsNullOrWhiteSpace(query)) return null;
        var q = query.Trim();
        lock (_lock)
            return _items.FirstOrDefault(r => r.Id == q)
                ?? _items.OrderBy(r => r.Due).FirstOrDefault(r => r.Text.Contains(q, StringComparison.OrdinalIgnoreCase))
                ?? _items.OrderBy(r => r.Due).FirstOrDefault(r => q.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => w.Length > 3)
                    .All(w => r.Text.Contains(w, StringComparison.OrdinalIgnoreCase)) && q.Split(' ').Any(w => w.Length > 3));
    }

    private void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        File.WriteAllText(_path, JsonSerializer.Serialize(_items, Json));
    }

    private static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");

    /// <summary>"oggi alle 18:00", "domani alle 9:30", "venerdì 26 dicembre alle 10:00", "tra 10 minuti".</summary>
    public static string When(DateTimeOffset due, DateTimeOffset now)
    {
        var left = due - now;
        if (left > TimeSpan.Zero && left < TimeSpan.FromMinutes(60)) return $"tra {Math.Max(1, (int)Math.Round(left.TotalMinutes))} minuti";
        var day = (due.Date - now.Date).Days;
        var time = due.ToString("H:mm", CultureInfo.InvariantCulture);
        return day switch
        {
            0 => "oggi alle " + time,
            1 => "domani alle " + time,
            _ => due.ToString("dddd d MMMM", It) + " alle " + time,
        };
    }

    /// <summary>
    /// When a reminder is due: "in_minutes" wins; otherwise "at" as HH:mm (today, or tomorrow when already past) or as
    /// YYYY-MM-DD HH:mm / YYYY-MM-DDTHH:mm in the PC's time zone. Null when neither is usable.
    /// </summary>
    public static DateTimeOffset? Parse(int? inMinutes, string? at, DateTimeOffset localNow)
    {
        if (inMinutes is > 0) return localNow.AddMinutes(inMinutes.Value);
        if (string.IsNullOrWhiteSpace(at)) return null;
        var text = at.Trim().Replace('T', ' ');
        if (PushOptions.TryTime(text, out var t))
        {
            var today = new DateTimeOffset(localNow.Date + t, localNow.Offset);
            return today > localNow ? today : today.AddDays(1);
        }
        if (DateTime.TryParseExact(text, new[] { "yyyy-MM-dd HH:mm", "yyyy-MM-dd H:mm", "yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out var wall))
        {
            if (wall.TimeOfDay == TimeSpan.Zero && !text.Contains(':')) wall = wall.AddHours(9); // a date only: in the morning
            var zone = TimeZoneInfo.Local;
            return new DateTimeOffset(wall, zone.GetUtcOffset(wall));
        }
        return null;
    }
}

/// <summary>
/// "Promemoria": Aurora sets reminders and timers that arrive as a notification on the phone at the right time, also
/// with the app closed. No confirmation: they only ever notify the user. The text is private (not in the audit log).
/// </summary>
public sealed class RemindersPlugin(ReminderStore store, Func<bool> notificationsReady,
    Func<string, string, CancellationToken, Task<int>>? sendToPhone = null, Func<string?>? sendProblem = null) : BuiltinPlugin
{
    public const string PluginId = "com.pcc.reminders";
    public const int MaxMinutes = 60 * 24 * 60; // 60 days

    protected override string Id => PluginId;
    protected override string Name => "Promemoria";
    protected override string Description => "Reminders and timers set by Aurora, and texts sent to your phone, delivered as notifications.";
    protected override string Icon => "alarm";
    protected override string[] RequestedPermissions => new[] { P.Reminders };
    protected override string[] Platforms => new[] { "windows", "linux", "macos" };

    protected override IEnumerable<IActionHandler> Build()
    {
        yield return DelegateActionHandler.Sync(new ActionTypeDescriptor
        {
            Type = "reminders.set", Title = "Set reminder or timer", Category = "reminders",
            Description = "Notifies the user's phone at a time. Give in_minutes (timers, \"tra 20 minuti\") or at (HH:mm, or YYYY-MM-DD HH:mm local time).",
            RequiredPermissions = new[] { P.Reminders }, AiToolName = "set_reminder",
            Parameters = new[]
            {
                Builtin.Str("text", "What to remind, short (e.g. \"chiamare Marco\", \"pasta pronta\")", maxLength: 300) with { Private = true },
                new ParameterSpec { Name = "in_minutes", Kind = ParameterKind.Integer, Min = 1, Max = MaxMinutes, Description = "Minutes from now" },
                Builtin.Str("at", "Time HH:mm or date and time YYYY-MM-DD HH:mm", required: false, maxLength: 20),
            },
        }, ctx =>
        {
            var now = store.Time.GetLocalNow();
            var inMinutes = ctx.GetInt("in_minutes");
            if (ReminderStore.Parse(inMinutes, ctx.GetString("at"), now) is not { } due) return ActionResult.Fail("Serve un orario (at) o tra quanti minuti (in_minutes)");
            if (due <= now) return ActionResult.Fail("Quell'orario è già passato");
            if (due > now.AddMinutes(MaxMinutes)) return ActionResult.Fail("Al massimo 60 giorni da adesso");
            Reminder r;
            try { r = store.Add(ctx.RequireString("text"), due.ToUniversalTime(), timer: inMinutes is > 0); }
            catch (InvalidOperationException e) { return ActionResult.Fail(e.Message); }
            var when = ReminderStore.When(due, now);
            var warn = notificationsReady() ? "" : " (attenzione: le notifiche sul telefono non sono ancora configurate, vedi Impostazioni → Notifiche)";
            return ActionResult.Ok($"Ok, te lo ricordo {when}{warn}", new JsonObject { ["id"] = r.Id, ["when"] = when, ["notificationsReady"] = notificationsReady() })
                .WithUndo(() =>
                {
                    store.Remove(r.Id);
                    return ActionResult.Ok(r.Timer ? "Timer tolto" : "Promemoria tolto");
                });
        });

        if (sendToPhone is not null) yield return new DelegateActionHandler(new ActionTypeDescriptor
        {
            Type = "reminders.send_to_phone", Title = "Send to phone", Category = "reminders",
            Description = "Sends a text to the user's phone now, as a notification with a Copy button (\"mandamelo sul telefono\", \"scrivimi sul telefono la lista della spesa\").",
            RequiredPermissions = new[] { P.Reminders }, AiToolName = "send_to_phone",
            Parameters = new[]
            {
                Builtin.Str("text", "The full text to send, ready to read or copy", maxLength: PushService.MaxNoteChars) with { Private = true },
                Builtin.Str("title", "Short title (e.g. \"Lista della spesa\")", required: false, maxLength: 80),
            },
        }, async (ctx, ct) =>
        {
            if (!notificationsReady()) return ActionResult.Fail("Le notifiche sul telefono non sono configurate: Impostazioni → Notifiche");
            var title = ctx.GetString("title") is { Length: > 0 } t ? t.Trim() : "Da Aurora";
            var sent = await sendToPhone(title, ctx.RequireString("text").Trim(), ct);
            return sent > 0
                ? ActionResult.Ok(sent == 1 ? "Inviato sul telefono" : $"Inviato su {sent} dispositivi", new JsonObject { ["devices"] = sent })
                : ActionResult.Fail("Non sono riuscita a mandarlo" + (sendProblem?.Invoke() is { Length: > 0 } why ? ": " + why : ""));
        });

        yield return DelegateActionHandler.Sync(new ActionTypeDescriptor
        {
            Type = "reminders.list", Title = "List reminders", Category = "reminders", ReadOnly = true,
            Description = "Lists the reminders and timers still to ring.",
            RequiredPermissions = new[] { P.Reminders }, AiToolName = "list_reminders",
        }, _ =>
        {
            var now = store.Time.GetLocalNow();
            var all = store.All();
            var data = new JsonArray(all.Select(r => (JsonNode)new JsonObject
            {
                ["id"] = r.Id, ["text"] = r.Text, ["when"] = ReminderStore.When(r.Due.ToOffset(now.Offset), now), ["timer"] = r.Timer,
            }).ToArray());
            return ActionResult.Ok(all.Count == 0 ? "Nessun promemoria" : $"{all.Count} promemoria", new JsonObject { ["reminders"] = data });
        });

        yield return DelegateActionHandler.Sync(new ActionTypeDescriptor
        {
            Type = "reminders.cancel", Title = "Cancel reminder", Category = "reminders",
            Description = "Cancels a reminder or timer by id or by words of its text.",
            RequiredPermissions = new[] { P.Reminders }, AiToolName = "cancel_reminder",
            Parameters = new[] { Builtin.Str("reminder", "Id or words of the reminder", maxLength: 200) with { Private = true } },
        }, ctx =>
        {
            if (store.Find(ctx.RequireString("reminder")) is not { } r) return ActionResult.Fail("Non trovo quel promemoria");
            store.Remove(r.Id);
            return ActionResult.Ok($"Cancellato il promemoria «{r.Text}»").WithUndo(() =>
            {
                if (r.Due <= store.Time.GetUtcNow()) return ActionResult.Fail("L'orario di quel promemoria è già passato");
                store.Add(r.Text, r.Due, r.Timer);
                return ActionResult.Ok("Promemoria rimesso");
            });
        });
    }
}
