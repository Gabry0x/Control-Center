using System.Globalization;
using System.Text.Json.Nodes;
using PcControlCenter.Core.Circuits;

namespace PcControlCenter.Core.Lessons;

/// <summary>A plot on a slide: the model writes the functions, the points are computed here.</summary>
public sealed class LessonChart
{
    public string Title { get; set; } = "";
    public string X { get; set; } = "";
    public string Y { get; set; } = "";
    public double From { get; set; }
    public double To { get; set; }
    public List<LessonSeries> Series { get; set; } = new();
}

public sealed class LessonSeries
{
    public string Name { get; set; } = "";
    /// <summary>Evenly spaced from <see cref="LessonChart.From"/> to <see cref="LessonChart.To"/>; null where the function has no value.</summary>
    public List<double?> Values { get; set; } = new();
}

/// <summary>One sentence of the explanation and what is circled or lit on the slide while it is said.</summary>
public sealed class LessonStep
{
    public string Say { get; set; } = "";
    /// <summary>A component of the schematic.</summary>
    public string? Part { get; set; }
    /// <summary>A stretch of the chart's x axis; only <see cref="From"/> = one instant.</summary>
    public double? From { get; set; }
    public double? To { get; set; }
    /// <summary>A value on the chart's y axis.</summary>
    public double? Level { get; set; }
    /// <summary>"x" or "y": an axis of the chart.</summary>
    public string? Axis { get; set; }
    /// <summary>A bullet of the slide, from 1.</summary>
    public int? Point { get; set; }
    public bool Formula { get; set; }
}

/// <summary>A web page a slide was written from.</summary>
public sealed record LessonSource(string Title, string Url);

/// <summary>A web page found for a slide, with the passages that matter.</summary>
public sealed record LessonPassage(string Title, string Url, string Text);

/// <summary>Charts and circuit schematics of the slides, made from what the model wrote and checked here.</summary>
public static class Visuals
{
    public const int Points = 241, MaxSeries = 3;

    public const string ChartShape =
        "Se un grafico aiuta a capire, aggiungi \"chart\":{\"title\":\"…\",\"x\":\"grandezza (unità)\",\"y\":\"grandezza (unità)\",\"from\":0,\"to\":20,\"series\":[{\"name\":\"…\",\"expr\":\"…\"}]}: " +
        "al massimo 3 curve, expr è una funzione di x con + - * / ^, sin cos tan exp log ln sqrt abs min max mod step pi (esempio: 15.6*abs(sin(2*pi*0.05*x))). Altrimenti non mettere chart. ";

    public static string CircuitShape =>
        "{\"name\":\"…\",\"board\":\"spice\",\"parts\":[{\"id\":\"R1\",\"type\":\"resistor\",\"value\":\"1k\"}],\"wires\":[[\"R1.1\",\"V1.+\"]]}. " +
        "Ci vogliono una sorgente (vdc o vac) e la massa (ground), e ogni pin va collegato. Componenti: " + Power.PartList;

    public static LessonChart? Chart(JsonNode? n)
    {
        if (n is not JsonObject o || o["series"] is not JsonArray list) return null;
        if (Number(o["from"]) is not { } from || Number(o["to"]) is not { } to || !(to > from)) return null;
        var chart = new LessonChart { Title = Text(o["title"]), X = Text(o["x"]), Y = Text(o["y"]), From = from, To = to };
        foreach (var s in list.OfType<JsonObject>().Take(MaxSeries))
        {
            if (Expression.Compile(Text(s["expr"], 200)) is not { } f) continue;
            var values = Enumerable.Range(0, Points).Select(i => f(from + (to - from) * i / (Points - 1)))
                .Select(v => double.IsFinite(v) && Math.Abs(v) < 1e12 ? double.Parse(v.ToString("G5", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture) : (double?)null)
                .ToList();
            if (values.Count(v => v is not null) > 1) chart.Series.Add(new LessonSeries { Name = Text(s["name"]), Values = values });
        }
        return chart.Series.Count > 0 ? chart : null;
    }

    /// <summary>The schematic (SVG) of a circuit, drawn like the ones of Aurora's Circuits; null and why when it cannot be.</summary>
    public static (string? Svg, string? Problem) Schematic(JsonNode? n)
    {
        if (n is not JsonObject o) return (null, "Manca il circuito");
        try
        {
            var d = Circuit.Parse(o.ToJsonString()) with { Board = Power.Board, Sketch = null };
            d = d with { Checks = Array.Empty<CircuitCheck>() };
            var errors = Circuit.Check(d);
            return errors.Count == 0 ? (Circuits.Schematic.Plain(d), null) : (null, string.Join("; ", errors));
        }
        catch (FormatException e) { return (null, e.Message); }
    }

    public const int MaxSteps = 14;

    /// <summary>The sentences with their pointers; a pointer to something the slide does not have is dropped, the sentence stays.</summary>
    public static List<LessonStep> Steps(JsonNode? n, LessonChart? chart, string? schematic, int points, bool formula)
    {
        var steps = new List<LessonStep>();
        foreach (var o in (n as JsonArray)?.OfType<JsonObject>() ?? Enumerable.Empty<JsonObject>())
        {
            var say = Text(o["say"], 400);
            if (say.Length == 0) continue;
            var step = new LessonStep { Say = say, Formula = formula && o["formula"]?.ToString().Equals("true", StringComparison.OrdinalIgnoreCase) == true };
            var part = Text(o["part"], 16);
            if (part.Length > 0 && schematic?.Contains($"data-part=\"{part}\"", StringComparison.Ordinal) == true) step.Part = part;
            if (Number(o["point"]) is { } p && p >= 1 && p <= points) step.Point = (int)p;
            if (chart is not null)
            {
                var (from, to) = (Number(o["from"]), Number(o["to"]));
                if (from >= chart.From && from <= chart.To) (step.From, step.To) = (from, to > from ? Math.Min(to.Value, chart.To) : null);
                step.Level = Number(o["level"]);
                var axis = Text(o["axis"], 1).ToLowerInvariant();
                if (axis is "x" or "y") step.Axis = axis;
            }
            steps.Add(step);
            if (steps.Count == MaxSteps) break;
        }
        return steps;
    }

    private static double? Number(JsonNode? n) =>
        n is JsonValue v && double.TryParse(v.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && double.IsFinite(d) ? d : null;

    private static string Text(JsonNode? n, int max = 60)
    {
        var s = n is JsonValue v && v.TryGetValue<string>(out var t) ? t.Trim() : "";
        return s.Length > max ? s[..max] : s;
    }
}
