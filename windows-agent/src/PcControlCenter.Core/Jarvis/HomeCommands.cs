using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace PcControlCenter.Core.Jarvis;

/// <summary>
/// Light and plug commands without wasting tokens: "il led" with no name is the only light (or a question asked on the
/// PC), and a home command that does need the AI gets only the smart home tools and the device names.
/// </summary>
public static class HomeCommands
{
    /// <summary>What to do with a generic word: one device, a question among <see cref="Ask"/>, or neither (as said).</summary>
    public sealed record Choice(string? Device, IReadOnlyList<(string Name, string? Room)> Ask, string All)
    {
        public static readonly Choice AsSaid = new(null, [], "luci");
    }

    private static readonly HashSet<string> Generic = new(StringComparer.Ordinal)
    {
        "led", "luce", "lampada", "lampade", "lampadina", "lampadine", "lampadario", "striscia", "strisce", "striscia led",
        "strisce led", "faretti", "plafoniera", "abat jour",
    };

    public static bool IsGeneric(string word) => Generic.Contains(word);

    public static bool IsPlural(string text) => Regex.IsMatch(IntentRouter.Norm(text),
        @"\b(?:tutt[ei]|(?:i|gli) led|le (?:luci|strisce|lampade|lampadine)|luci|strisce|lampade|lampadine|faretti)\b");

    /// <param name="devices">The list_smart_devices result (name, room, kind).</param>
    public static Choice Pick(JsonArray devices, string word, bool plural)
    {
        var all = devices.OfType<JsonObject>()
            .Select(d => (Name: d["name"]?.ToString() ?? "", Room: d["room"]?.ToString(), Kind: d["kind"]?.ToString()))
            .Where(d => d.Name.Length > 0 && d.Kind != "remote").ToList();
        // A device or a room called exactly like that: the smart home finds it by itself.
        if (all.Any(d => Same(d.Name, word) || Same(d.Room, word))) return Choice.AsSaid;
        var named = all.Where(d => d.Name.Contains(word, StringComparison.OrdinalIgnoreCase)).ToList();
        var lights = all.Where(d => d.Kind == "light").ToList();
        if (named.Count == 1) return new(named[0].Name, [], "luci");
        if (named.Count > 1) return plural ? Choice.AsSaid : new(null, named.Select(d => (d.Name, d.Room)).ToList(), word);
        if (lights.Count == 1) return new(lights[0].Name, [], "luci");
        return lights.Count == 0 ? Choice.AsSaid : new(null, lights.Select(d => (d.Name, d.Room)).ToList(), "luci");
    }

    private static bool Same(string? a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    public static string Question(Choice c) =>
        "Quale: " + string.Join(", ", c.Ask.Select(d => d.Room is { Length: > 0 } r ? $"{d.Name} ({r})" : d.Name)) + " o tutte?";

    /// <summary>"la striscia", "quella della camera", "la seconda", "tutte": the device meant, or null.</summary>
    public static string? Answer(Choice c, string norm)
    {
        if (Regex.IsMatch(norm, @"^(?:tutt[eio]|tutte quante|tutte e due|tutti e due|entrambe|entrambi)$")) return c.All;
        var a = Regex.Replace(norm, @"^(?:(?:accendi|spegni)\s+)?(?:(?:quell[oa]|quest[oa])\s+)?(?:(?:del|della|dello|dell|di|in|nel|nella)\s+)?(?:(?:il|lo|la|l|i|le)\s+)?", "");
        if (a.Length == 0) return null;
        var ordinal = Array.IndexOf(["prima", "seconda", "terza", "quarta", "quinta"], a);
        if (ordinal < 0) ordinal = Array.IndexOf(["primo", "secondo", "terzo", "quarto", "quinto"], a);
        if (ordinal >= 0) return ordinal < c.Ask.Count ? c.Ask[ordinal].Name : null;
        var exact = c.Ask.Where(d => IntentRouter.Norm(d.Name) == a).ToList();
        if (exact.Count == 1) return exact[0].Name;
        var found = c.Ask.Where(d => Word(IntentRouter.Norm(d.Name), a) || d.Room is { } r && IntentRouter.Norm(r) == a).ToList();
        return found.Count == 1 ? found[0].Name : null;

        static bool Word(string name, string said) => Regex.IsMatch(name, @"\b" + Regex.Escape(said) + @"\b");
    }

    public static IntentPlan WithDevice(IntentPlan plan, string device)
    {
        var slots = new Slots();
        foreach (var (k, v) in plan.Slots) slots[k] = v;
        slots["device"] = device;
        var steps = plan.Steps.Select(s =>
        {
            var args = s.Args.DeepClone().AsObject();
            args["device"] = device;
            return s with { Args = args };
        }).ToList();
        return plan with { Steps = steps, Slots = slots };
    }

    public static string Names(JsonArray devices) => string.Join(", ", devices.OfType<JsonObject>().Select(d =>
    {
        var kind = d["kind"]?.ToString() switch { "light" => "luce", "plug" => "presa", "remote" => "telecomando", var k => k };
        return d["room"]?.ToString() is { Length: > 0 } room ? $"{d["name"]} ({kind}, {room})" : $"{d["name"]} ({kind})";
    }));

    /// <summary>Only about lights and plugs: nothing to open, search, send or do later, which need other tools.</summary>
    public static bool IsHomeCommand(string text)
    {
        var n = IntentRouter.Norm(IntentRouter.Clean(text));
        return Regex.IsMatch(n, @"^(?:accendi|accendimi|spegni|spegnimi|riaccendi|metti|imposta|regola|porta|alza|abbassa|cambia|colora|fai diventare)\b") &&
               Regex.IsMatch(n, @"\b(?:luc[ei]|lampad\w*|led|striscia|strisce|faretti|plafoniera|presa|prese|ciabatta|stufett\w*|ventilatore)\b") &&
               !Regex.IsMatch(n, @"\b(?:pc|computer|schermo|spotify|musica|canzone|volume|apri|chiudi|cerca|manda|scrivi|ricorda\w*|avvis\w*|timer|promemoria|tra|fra|alle|quando|se|domani|stasera|ogni)\b");
    }
}
