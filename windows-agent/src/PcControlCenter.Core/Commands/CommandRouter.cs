using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PcControlCenter.Core.Jarvis;

namespace PcControlCenter.Core.Commands;

/// <summary>A step understood locally: an AI tool name (as the engine publishes it) with its arguments.</summary>
public sealed record LocalStep(string Tool, JsonObject Args, IReadOnlyList<LocalStep>? Fallbacks = null);

/// <summary>
/// Command-center phrases understood without AI, on top of Aurora's <see cref="IntentRouter"/>: macros, Windows
/// Settings pages, closing a group of apps, the heaviest processes, the PC status, an app on an explicit path, and
/// several commands joined by "e"/"poi"/";". Returns null when unsure, so the request goes to the AI (or is reported
/// as not understood when no AI is available) instead of a wrong guess being executed.
/// </summary>
public static class CommandRouter
{
    private const RegexOptions O = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    public static IReadOnlyList<LocalStep>? Route(string text)
    {
        // The whole request first: Aurora's router already understands compounds such as "apri Chrome e cerca …".
        if (Single(text) is { } whole) return whole;
        var parts = Split(text);
        if (parts.Count < 2) return null;
        var all = new List<LocalStep>();
        string? verb = null;
        foreach (var part in parts)
        {
            // "apri Discord, Spotify e Steam": a part without a verb takes the previous one.
            var steps = Single(part) ?? (verb is not null ? Single(verb + " " + part) : null);
            if (steps is null) return null;
            verb = Verb(part) ?? verb;
            all.AddRange(steps);
        }
        return all;
    }

    /// <summary>"apri Discord, Spotify e Steam; poi abbassa il volume" → the separate commands.</summary>
    public static IReadOnlyList<string> Split(string text) =>
        Regex.Split(text.Trim().TrimEnd('.', '!'), @"\s*(?:;|,?\s+e\s+poi\s+|,?\s+poi\s+|,|\s+ed?\s+)\s*", O)
            .Select(p => p.Trim()).Where(p => p.Length > 0).ToList();

    private static string? Verb(string part)
    {
        var m = Regex.Match(IntentRouter.Clean(part), @"^(apri|avvia|lancia|chiudi|esegui|riavvia)\b", O);
        return m.Success ? m.Groups[1].Value.ToLowerInvariant() : null;
    }

    private static IReadOnlyList<LocalStep>? Single(string text)
    {
        var t = IntentRouter.Clean(text);
        var n = IntentRouter.Norm(t);
        if (n.Length == 0) return null;

        var m = Regex.Match(n, @"^(?:esegui|avvia|lancia|fai partire|attiva)(?: la| il)? macro\s+(?<m>.+)$", O);
        if (m.Success) return One("run_macro", ("macro", m.Groups["m"].Value));

        m = Regex.Match(n, @"^(?:attiva|avvia|apri|prepara|carica|passa a)(?: l| il| lo| la)? ambiente\s+(?<w>.+)$", O);
        if (m.Success) return One("activate_workspace", ("workspace", m.Groups["w"].Value));
        m = Regex.Match(n, @"^(?:salva|memorizza|ricorda)(?: le finestre| la disposizione| queste finestre| tutto)?(?: come| nell| nel| in)?(?: l| un| il)? ?ambiente\s+(?<w>.+)$", O);
        if (m.Success) return One("save_workspace", ("name", m.Groups["w"].Value));
        m = Regex.Match(n, @"^(?:metti|sposta|porta)\s+(?<a>.+?)\s+(?<p>a sinistra|a destra|in alto a sinistra|in alto a destra|in basso a sinistra|in basso a destra|in alto|in basso|a schermo intero)(?:\s+(?:sul|nel|nello)\s+(?:monitor|schermo)\s+(?<m>\d))?$", O);
        if (m.Success)
        {
            var pos = m.Groups["p"].Value switch { "a sinistra" => "sinistra", "a destra" => "destra", "in alto" => "sopra", "in basso" => "sotto", "a schermo intero" => "schermo intero", var v => v };
            var args = new List<(string, JsonNode?)> { ("application", m.Groups["a"].Value), ("position", pos) };
            if (m.Groups["m"].Success) args.Add(("monitor", int.Parse(m.Groups["m"].Value, System.Globalization.CultureInfo.InvariantCulture)));
            return One("place_window", args.ToArray());
        }

        m = Regex.Match(n, @"^(?:apri|cerca|mostra|mostrami|vai)(?: nelle| le| alle| in)? impostazioni(?: di windows)?(?:\s+(?:del|della|dello|dei|delle|di|per|sul|sulla|su))?\s+(?<p>.+)$", O);
        if (m.Success) return One("open_windows_settings", ("page", m.Groups["p"].Value));

        m = Regex.Match(n, @"^chiudi (?:tutto|tutte le app\w*|tutti i programmi|tutti i giochi|le app)(?: quello| quelli| quelle)?(?: che (?:riguarda|riguardano|ha a che fare con|c entra con)| relativ\w* (?:a|al|alla|ai|agli)| (?:del|dello|della|dei|degli|delle|di|per))?(?: il| la| lo| i| gli| le| l)?\s*(?<g>.+)$", O);
        if (m.Success) return One("close_application_group", ("group", m.Groups["g"].Value));

        if (Regex.IsMatch(n, @"\b(?:programm\w*|process\w*|app\w*|applicazion\w*)\b") && Regex.IsMatch(n, @"\b(?:consum\w*|usa\w*|occup\w*|pesant\w*|pi[uù]|mangia\w*)\b"))
        {
            if (Regex.IsMatch(n, @"\b(?:cpu|processore)\b")) return One("get_running_processes", ("sortBy", "cpu"), ("limit", 10));
            if (Regex.IsMatch(n, @"\b(?:ram|memoria)\b")) return One("get_running_processes", ("sortBy", "memory"), ("limit", 10));
        }
        if (Regex.IsMatch(n, @"^(?:mostra(?:mi)?|dimmi|come sta|com e|stato|controlla|fammi vedere)\b.*\b(?:hardware|temperatur\w*|stato del pc|cpu|gpu|ram)\b") || n is "stato del pc" or "hardware")
            return One("get_hardware_status");

        // Aurora OS modules: "cerca il file della bolletta", "trovami i pdf del contratto", "cosa devo fare questa settimana?".
        m = Regex.Match(n, @"^(?:cerca|cercami|trova|trovami)(?: il| i| un| dei| quel)? (?<k>file|documento|documenti|pdf)\s+(?<q>.+)$", O);
        if (m.Success)
        {
            var args = new List<(string, JsonNode?)> { ("query", m.Groups["q"].Value) };
            if (m.Groups["k"].Value == "pdf") args.Add(("kind", "pdf"));
            else if (m.Groups["k"].Value.StartsWith("document", StringComparison.Ordinal)) args.Add(("kind", "documenti"));
            return One("search_files", args.ToArray());
        }
        m = Regex.Match(n, @"^(?:cosa|che cosa|che) (?:devo fare|ho da fare|scade|c e da fare)(?: nei progetti| per i progetti)?(?<w> oggi| domani| questa settimana| nei prossimi giorni)?$|^(?:mostrami |dimmi )?(?:le )?scadenze(?: dei progetti)?(?<w> di oggi| di domani| della settimana)?$", O);
        if (m.Success)
        {
            var days = m.Groups["w"].Value.Trim() switch { "oggi" or "di oggi" => 0, "domani" or "di domani" => 1, _ => 7 };
            return One("project_agenda", ("days", days));
        }

        // "apri VS Code in C:\Progetti\Aurora": an explicit absolute path (named places come with workspaces).
        var raw = Regex.Match(t, @"^(?:apri|avvia|lancia)\s+(?<a>.+?)\s+(?:in|nella cartella|sulla cartella|su|con)\s+(?<p>[A-Za-z]:\\[^""]*)$", O);
        if (raw.Success) return One("launch_application", ("application", raw.Groups["a"].Value.Trim()), ("path", raw.Groups["p"].Value.Trim()));

        var plan = IntentRouter.Route(text);
        if (plan is null || plan.Steps.Count == 0 || plan.Missing is not null) return null;
        var steps = plan.Steps.Select(Convert).ToList();
        if (plan.Remainder is { Length: > 0 } rest)
        {
            var more = Route(rest) ?? (Verb(text) is { } v ? Route(v + " " + rest) : null);
            if (more is null) return null;
            steps.AddRange(more);
        }
        return steps;
    }

    private static LocalStep Convert(PlannedStep s)
    {
        var fallbacks = new List<LocalStep>();
        for (var f = s.Fallback; f is not null; f = f.Fallback) fallbacks.Add(new LocalStep(f.Tool, f.Args));
        return new LocalStep(s.Tool, s.Args, fallbacks);
    }

    private static IReadOnlyList<LocalStep> One(string tool, params (string Key, JsonNode? Value)[] args)
    {
        var o = new JsonObject();
        foreach (var (k, v) in args) o[k] = v is JsonValue jv && jv.TryGetValue<string>(out var str) ? str.Trim() : v;
        return new[] { new LocalStep(tool, o) };
    }
}
