namespace PcControlCenter.Core.Planning;

/// <summary>A piece of work still without a time.</summary>
public sealed record WorkItem(string Title, int Minutes, string? TaskId = null);

public sealed record Busy(DateTime Start, DateTime End);

public sealed record DayRules(TimeSpan Start, TimeSpan End, bool Sundays, IReadOnlyList<int>? BestHours = null, (TimeSpan From, TimeSpan To)? Lunch = null)
{
    public static DayRules From(PlanPreferences p) => new(Clock(p.DayStart, 9), Clock(p.DayEnd, 20), p.Sundays, Routine.BestHours(p),
        TimeSpan.TryParse(p.LunchStart, System.Globalization.CultureInfo.InvariantCulture, out var a) && TimeSpan.TryParse(p.LunchEnd, System.Globalization.CultureInfo.InvariantCulture, out var b) && b > a
            ? (a, b) : null);

    public static TimeSpan Clock(string? text, int fallbackHour) =>
        TimeSpan.TryParse(text, System.Globalization.CultureInfo.InvariantCulture, out var t) && t >= TimeSpan.Zero && t <= TimeSpan.FromHours(24) ? t : TimeSpan.FromHours(fallbackHour);
}

/// <summary>Puts work into the free time before a deadline. Pure: same input, same plan.</summary>
public static class Scheduler
{
    public const int MaxBlock = 120, MinBlock = 25, Break = 10, SessionBlock = 50;

    /// <summary>Items longer than <paramref name="max"/> are cut in equal parts.</summary>
    public static List<WorkItem> Split(IEnumerable<WorkItem> items, int max = MaxBlock)
    {
        var parts = new List<WorkItem>();
        foreach (var item in items)
        {
            var minutes = Math.Clamp(item.Minutes, 5, 60 * 60);
            var n = (int)Math.Ceiling(minutes / (double)max);
            for (var i = 0; i < n; i++)
            {
                var m = i < n - 1 ? RoundUp(minutes / n) : Math.Max(5, minutes - RoundUp(minutes / n) * (n - 1));
                parts.Add(item with { Title = n > 1 ? $"{item.Title} ({i + 1}/{n})" : item.Title, Minutes = m });
            }
        }
        return parts;
    }

    private static int RoundUp(int m) => (m + 4) / 5 * 5;

    public static DateTime RoundUp(DateTime t, int minutes)
    {
        var step = TimeSpan.FromMinutes(minutes).Ticks;
        return new DateTime((t.Ticks + step - 1) / step * step, t.Kind);
    }

    /// <summary>Free slots of one day, between <paramref name="from"/> and <paramref name="until"/>, around what is busy.</summary>
    public static List<Busy> Free(DateTime day, DateTime from, DateTime until, IEnumerable<Busy> busy, DayRules rules)
    {
        var slots = new List<Busy>();
        if (day.DayOfWeek == DayOfWeek.Sunday && !rules.Sundays) return slots;
        var cursor = Max(day.Date + rules.Start, RoundUp(from, 15));
        var end = Min(day.Date + rules.End, until);
        if (rules.Lunch is { } lunch) busy = busy.Append(new Busy(day.Date + lunch.From, day.Date + lunch.To));
        foreach (var b in busy.Where(b => b.End > cursor && b.Start < end).OrderBy(b => b.Start))
        {
            if (b.Start > cursor) slots.Add(new Busy(cursor, b.Start));
            cursor = Max(cursor, b.End);
        }
        if (end > cursor) slots.Add(new Busy(cursor, end));
        return slots;
    }

    public static int FreeMinutes(DateTime from, DateTime until, IReadOnlyList<Busy> busy, DayRules rules)
    {
        var total = 0.0;
        for (var day = from.Date; day <= until.Date && day < from.Date.AddDays(92); day = day.AddDays(1))
            total += Free(day, from, until, busy, rules).Sum(s => (s.End - s.Start).TotalMinutes);
        return (int)total;
    }

    /// <summary>
    /// Places the items in order between <paramref name="from"/> and <paramref name="deadline"/>. First with a light daily
    /// load that leaves the last day as a margin, then fuller days, then Sundays too. What still does not fit is returned.
    /// </summary>
    public static (List<PlanBlock> Blocks, List<WorkItem> LeftOut) Plan(IEnumerable<WorkItem> items, DateTime from, DateTime deadline, IReadOnlyList<Busy> busy, DayRules rules)
    {
        var parts = Split(items);
        var total = parts.Sum(p => p.Minutes);
        var days = 0;
        for (var day = from.Date; day <= deadline.Date && day < from.Date.AddDays(92); day = day.AddDays(1))
            if (Free(day, from, deadline, busy, rules).Any(s => (s.End - s.Start).TotalMinutes >= MinBlock)) days++;
        var longest = parts.Count > 0 ? parts.Max(p => p.Minutes) : 0;
        var light = Math.Clamp((int)Math.Ceiling(total / (double)Math.Max(1, days - 1)), Math.Max(longest, 60), Math.Max(longest, 240));
        var tries = new[] { (light, rules), (360, rules), (480, rules with { Sundays = true }) };
        (List<PlanBlock>, List<WorkItem>) best = (new(), parts);
        foreach (var (cap, r) in tries)
        {
            best = Fill(parts, from, deadline, busy, r, cap);
            if (best.Item2.Count == 0) break;
        }
        return best;
    }

    private static (List<PlanBlock>, List<WorkItem>) Fill(List<WorkItem> parts, DateTime from, DateTime deadline, IReadOnlyList<Busy> busy, DayRules rules, int cap)
    {
        var blocks = new List<PlanBlock>();
        var left = new List<WorkItem>();
        var taken = busy.ToList();
        var used = new Dictionary<DateTime, int>();
        var cursor = from;
        foreach (var part in parts)
        {
            DateTime? start = null;
            for (var day = cursor.Date; day <= deadline.Date && day < from.Date.AddDays(92) && start is null; day = day.AddDays(1))
            {
                if (used.GetValueOrDefault(day) + part.Minutes > Math.Max(cap, part.Minutes)) continue;
                var slots = Free(day, cursor, deadline, taken, rules).Where(s => (s.End - s.Start).TotalMinutes >= part.Minutes).ToList();
                if (slots.Count == 0) continue;
                // The hours when the user usually gets work done come first.
                var best = (rules.BestHours ?? Array.Empty<int>())
                    .SelectMany(h => slots.Where(s => Max(s.Start, day.AddHours(h)) is var at && at.AddMinutes(part.Minutes) <= s.End && at.Hour == h).Select(s => (DateTime?)Max(s.Start, day.AddHours(h))))
                    .FirstOrDefault();
                start = best ?? slots[0].Start;
            }
            if (start is not { } when) { left.Add(part); continue; }
            var block = new PlanBlock { Id = NewId(), Title = part.Title, TaskId = part.TaskId, Start = when, Minutes = part.Minutes };
            blocks.Add(block);
            used[when.Date] = used.GetValueOrDefault(when.Date) + part.Minutes;
            taken.Add(new Busy(when, block.End.AddMinutes(Break)));
            cursor = block.End.AddMinutes(Break);
        }
        return (blocks, left);
    }

    /// <summary>A session starting now that lasts <paramref name="available"/> minutes: short blocks with breaks.</summary>
    public static (List<PlanBlock> Blocks, List<WorkItem> LeftOut) Session(IEnumerable<WorkItem> items, DateTime now, int available)
    {
        var blocks = new List<PlanBlock>();
        var left = new List<WorkItem>();
        var cursor = RoundUp(now, 5);
        var end = cursor.AddMinutes(Math.Clamp(available, 15, 12 * 60));
        foreach (var part in Split(items, SessionBlock))
        {
            var room = (int)(end - cursor).TotalMinutes;
            if (room < 15) { left.Add(part); continue; }
            var minutes = Math.Min(part.Minutes, room);
            blocks.Add(new PlanBlock { Id = NewId(), Title = part.Title, TaskId = part.TaskId, Start = cursor, Minutes = minutes });
            if (minutes < part.Minutes) left.Add(part with { Minutes = part.Minutes - minutes });
            cursor = cursor.AddMinutes(minutes + (minutes >= 40 ? Break : 0));
        }
        return (blocks, left);
    }

    public static string NewId() => Guid.NewGuid().ToString("N")[..10];
    private static DateTime Max(DateTime a, DateTime b) => a > b ? a : b;
    private static DateTime Min(DateTime a, DateTime b) => a < b ? a : b;
}

/// <summary>What Aurora learns from the blocks done: how long work really takes, and at which hours it gets done.</summary>
public static class Routine
{
    /// <summary>Real time divided by planned time (median of the last blocks), used on Aurora's own estimates.</summary>
    public static double Factor(PlanPreferences p)
    {
        var ratios = p.Samples.Where(s => !s.Postponed && s.Planned > 0 && s.Actual > 0).TakeLast(20).Select(s => s.Actual / (double)s.Planned).Order().ToList();
        return ratios.Count < 3 ? 1 : Math.Clamp(ratios[ratios.Count / 2], 0.75, 1.6);
    }

    /// <summary>Up to three hours of the day with the most finished blocks, without those often postponed.</summary>
    public static IReadOnlyList<int> BestHours(PlanPreferences p) =>
        p.Samples.GroupBy(s => s.Hour).Select(g => (g.Key, Score: g.Count(s => !s.Postponed) - 2 * g.Count(s => s.Postponed)))
            .Where(x => x.Score >= 2).OrderByDescending(x => x.Score).ThenBy(x => x.Key).Take(3).Select(x => x.Key).ToList();
}
