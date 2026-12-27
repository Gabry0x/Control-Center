namespace PcControlCenter.Core.Planning;

/// <summary>The breaks inside a long stretch of work: after every <c>work</c> minutes, <c>pause</c> minutes off.</summary>
public static class Breaks
{
    public static List<Busy> Inside(DateTime from, DateTime to, PlanPreferences p)
    {
        var breaks = new List<Busy>();
        if (p.BreakMinutes <= 0 || p.WorkMinutes < 10) return breaks;
        // No break when less than ten minutes of work would be left after it.
        for (var at = from.AddMinutes(p.WorkMinutes); at.AddMinutes(p.BreakMinutes + 10) <= to && breaks.Count < 12; at = at.AddMinutes(p.WorkMinutes + p.BreakMinutes))
            breaks.Add(new Busy(at, at.AddMinutes(p.BreakMinutes)));
        return breaks;
    }

    /// <summary>Minutes of break already gone by at <paramref name="now"/>.</summary>
    public static int Taken(IEnumerable<Busy> breaks, DateTime now) =>
        (int)breaks.Sum(b => Math.Max(0, ((now < b.End ? now : b.End) - b.Start).TotalMinutes));
}
