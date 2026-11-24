using System.Text.RegularExpressions;

namespace PcControlCenter.Core.Versioning;

public sealed partial record SemanticVersion(int Major, int Minor, int Patch, string? PreRelease = null) : IComparable<SemanticVersion>
{
    [GeneratedRegex(@"^v?(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)(?:-([0-9A-Za-z.-]+))?(?:\+[0-9A-Za-z.-]+)?$")]
    private static partial Regex Pattern();

    public static SemanticVersion Parse(string text) =>
        TryParse(text, out var v) ? v! : throw new FormatException($"'{text}' is not a semantic version (MAJOR.MINOR.PATCH)");

    public static bool TryParse(string? text, out SemanticVersion? version)
    {
        version = null;
        if (text is null) return false;
        var m = Pattern().Match(text.Trim());
        if (!m.Success) return false;
        version = new SemanticVersion(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value),
            m.Groups[4].Success ? m.Groups[4].Value : null);
        return true;
    }

    public int CompareTo(SemanticVersion? other)
    {
        if (other is null) return 1;
        var c = Major.CompareTo(other.Major);
        if (c == 0) c = Minor.CompareTo(other.Minor);
        if (c == 0) c = Patch.CompareTo(other.Patch);
        if (c != 0) return c;
        if (PreRelease == other.PreRelease) return 0;
        if (PreRelease is null) return 1;          // 1.0.0 > 1.0.0-beta
        if (other.PreRelease is null) return -1;
        return ComparePreRelease(PreRelease, other.PreRelease);
    }

    private static int ComparePreRelease(string a, string b)
    {
        var pa = a.Split('.'); var pb = b.Split('.');
        for (var i = 0; i < Math.Min(pa.Length, pb.Length); i++)
        {
            var na = int.TryParse(pa[i], out var ia); var nb = int.TryParse(pb[i], out var ib);
            var c = na && nb ? ia.CompareTo(ib) : na ? -1 : nb ? 1 : string.CompareOrdinal(pa[i], pb[i]);
            if (c != 0) return c;
        }
        return pa.Length.CompareTo(pb.Length);
    }

    public static bool operator <(SemanticVersion a, SemanticVersion b) => a.CompareTo(b) < 0;
    public static bool operator >(SemanticVersion a, SemanticVersion b) => a.CompareTo(b) > 0;
    public static bool operator <=(SemanticVersion a, SemanticVersion b) => a.CompareTo(b) <= 0;
    public static bool operator >=(SemanticVersion a, SemanticVersion b) => a.CompareTo(b) >= 0;

    public override string ToString() => PreRelease is null ? $"{Major}.{Minor}.{Patch}" : $"{Major}.{Minor}.{Patch}-{PreRelease}";
}

/// <summary>Version range: space-separated comparators (AND), e.g. "&gt;=1.2.0 &lt;2.0.0", "^1.2.0", "~1.2.0", "1.2.3", "*".</summary>
public sealed class VersionRange
{
    private readonly List<(string Op, SemanticVersion Version)> _comparators = new();
    public string Text { get; }

    private VersionRange(string text) => Text = text;

    public static VersionRange Parse(string? text)
    {
        var range = new VersionRange(string.IsNullOrWhiteSpace(text) ? "*" : text.Trim());
        foreach (var token in range.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (token is "*" or "x") continue;
            var op = token.StartsWith(">=") || token.StartsWith("<=") ? token[..2] : token[0] is '>' or '<' or '^' or '~' or '=' ? token[..1] : "=";
            var v = SemanticVersion.Parse(op == "=" && token[0] != '=' ? token : token[op.Length..]);
            switch (op)
            {
                case "^":
                    range._comparators.Add((">=", v));
                    range._comparators.Add(("<", v.Major > 0 ? new(v.Major + 1, 0, 0) : new(0, v.Minor + 1, 0)));
                    break;
                case "~":
                    range._comparators.Add((">=", v));
                    range._comparators.Add(("<", new(v.Major, v.Minor + 1, 0)));
                    break;
                default:
                    range._comparators.Add((op, v));
                    break;
            }
        }
        return range;
    }

    public bool IsSatisfiedBy(SemanticVersion v) => _comparators.All(c => c.Op switch
    {
        ">=" => v >= c.Version,
        "<=" => v <= c.Version,
        ">" => v > c.Version,
        "<" => v < c.Version,
        _ => v.CompareTo(c.Version) == 0,
    });

    public override string ToString() => Text;
}
