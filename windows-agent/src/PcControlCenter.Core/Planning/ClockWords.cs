using System.Text.RegularExpressions;

namespace PcControlCenter.Core.Planning;

/// <summary>
/// Times and durations as they are said in Italian ("12 meno un quarto", "le undici e mezza", "45 minuti"), on text
/// already normalised (lower case, no accents or punctuation: "11:45" arrives as "11 45").
/// </summary>
public static class ClockWords
{
    private static readonly string[] Names =
        { "zero", "una", "due", "tre", "quattro", "cinque", "sei", "sette", "otto", "nove", "dieci", "undici", "dodici", "tredici", "quattordici",
          "quindici", "sedici", "diciassette", "diciotto", "diciannove", "venti", "ventuno", "ventidue", "ventitre" };

    private static readonly string Hour = @"(?:\d{1,2}|mezzogiorno|mezzanotte|" + string.Join("|", Names.Skip(1).Reverse()) + ")";
    private const string Part = @"(?:\d{1,2}|mezz[oa]|un quarto|tre quarti|dieci|cinque|venti)";

    /// <summary>The pattern of a time of day, with its groups named after <paramref name="name"/>.</summary>
    public static string Time(string name) =>
        $@"(?<{name}h>{Hour})(?:(?: e)? (?<{name}m>{Part})| meno (?<{name}l>{Part}))?";

    public const string Duration = @"(?:(?<dm>\d{1,3}) minuti|(?<dh>mezz ?ora)|(?<d1>un ora e mezz[oa]|un ora|una ora)|(?<dn>\d|due|tre|quattro) ore(?<dhalf> e mezz[oa])?)";

    private static int Number(string s) => s switch
    {
        "mezzo" or "mezza" => 30, "un quarto" => 15, "tre quarti" => 45, "mezzogiorno" => 12, "mezzanotte" => 0,
        _ => int.TryParse(s, out var n) ? n : Array.IndexOf(Names, s),
    };

    /// <summary>The time matched by <see cref="Time"/>; a small hour ("alle 3") means the afternoon.</summary>
    public static TimeSpan? Read(Match m, string name)
    {
        var h = m.Groups[name + "h"];
        if (!h.Success) return null;
        var hour = Number(h.Value);
        if (hour is < 0 or > 23) return null;
        if (hour is > 0 and < 7) hour += 12;
        var time = TimeSpan.FromHours(hour);
        if (m.Groups[name + "m"] is { Success: true } plus)
        {
            var minutes = Number(plus.Value);
            if (minutes is < 0 or > 59) return null;
            time += TimeSpan.FromMinutes(minutes);
        }
        else if (m.Groups[name + "l"] is { Success: true } less) time -= TimeSpan.FromMinutes(Math.Clamp(Number(less.Value), 0, 59));
        return time < TimeSpan.Zero ? null : time;
    }

    /// <summary>The minutes matched by <see cref="Duration"/>.</summary>
    public static int? Minutes(Match m)
    {
        if (m.Groups["dm"].Success) return int.Parse(m.Groups["dm"].Value);
        if (m.Groups["dh"].Success) return 30;
        if (m.Groups["d1"].Success) return m.Groups["d1"].Value.Contains("mezz") ? 90 : 60;
        if (m.Groups["dn"].Success) return Number(m.Groups["dn"].Value) * 60 + (m.Groups["dhalf"].Success ? 30 : 0);
        return null;
    }
}
