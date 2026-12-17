using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace PcControlCenter.Core.Jarvis;

/// <summary>
/// The tools sent to the AI cost tokens on every call, and their size matters more than their number: a few tools with
/// long descriptions (Gmail, Calendar, Spotify) weigh as much as many small ones. Over <see cref="MaxChars"/> the
/// biggest tools are sent with short descriptions (the first sentence, short parameter notes) until the list fits;
/// names, parameters, types and allowed values never change, so every call stays valid.
/// </summary>
public static class ToolBudget
{
    /// <summary>Most characters of tool definitions sent in full; above it the biggest ones are shortened.</summary>
    public const int MaxChars = 6000;
    public const int ShortDescription = 160;
    public const int ShortParameter = 60;

    public static int Size(JsonArray tools) => tools.ToJsonString().Length;

    /// <summary>Shortens the biggest tools (in place) until the list is under <paramref name="maxChars"/> or nothing more can be cut.</summary>
    public static JsonArray Fit(JsonArray tools, int maxChars = MaxChars)
    {
        var total = Size(tools);
        if (total <= maxChars) return tools;
        foreach (var tool in tools.OfType<JsonObject>().OrderByDescending(t => t.ToJsonString().Length).ToList())
        {
            if (tool["function"] is not JsonObject f) continue;
            var before = tool.ToJsonString().Length;
            if (f["description"]?.ToString() is { } d) f["description"] = Shorten(d, ShortDescription);
            if (f["parameters"]?["properties"] is JsonObject props)
                foreach (var (_, p) in props)
                    if (p is JsonObject po && po["description"]?.ToString() is { } pd) po["description"] = Shorten(pd, ShortParameter);
            total -= before - tool.ToJsonString().Length;
            if (total <= maxChars) break;
        }
        return tools;
    }

    /// <summary>The first sentence (or clause), at most <paramref name="max"/> characters, cut at a word.</summary>
    public static string Shorten(string text, int max)
    {
        var t = Regex.Replace(text.Trim(), @"\s+", " ");
        if (t.Length <= max) return t;
        var end = Regex.Match(t, @"^.{12,}?[.;:](?=\s|$)");
        if (end.Success && end.Length <= max) return end.Value.TrimEnd(';', ':') + (end.Value.EndsWith('.') ? "" : ".");
        var cut = t[..max];
        var space = cut.LastIndexOf(' ');
        return (space > max / 2 ? cut[..space] : cut).TrimEnd(',', ';', ':', ' ') + "…";
    }
}
