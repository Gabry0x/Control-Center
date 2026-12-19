using PcControlCenter.Core.Commands;
using PcControlCenter.Core.Jarvis;
using PcControlCenter.Core.Macros;
using PcControlCenter.Plugins.Applications;
using PcControlCenter.Plugins.WindowsSettings;

namespace PcControlCenter.Plugins.Commands;

/// <summary>
/// What the command center suggests while typing, from what really exists on this PC: installed apps, the app's
/// macros copied here, app groups and Windows Settings pages. Each suggestion is a command the router understands.
/// </summary>
public static class CommandSuggestionSources
{
    private static readonly string[] Verbs = { "apri ", "avvia ", "lancia ", "esegui ", "fai partire ", "chiudi ", "impostazioni ", "macro ", "attiva ", "prepara " };

    /// <summary>The words after the verb ("apri disc" → "disc") and the verb itself ("" when none).</summary>
    public static (string Verb, string Words) SplitVerb(string text)
    {
        var t = IntentRouter.Norm(text);
        foreach (var v in Verbs)
            if ((t + " ").StartsWith(v, StringComparison.Ordinal)) return (v.Trim(), t.Length > v.Length ? t[v.Length..].Trim() : "");
        return ("", t);
    }

    public static void AddAll(CommandCenter center, IApplicationService apps, Func<System.Text.Json.Nodes.JsonObject> appsConfig, PcMacroStore macros, PcControlCenter.Core.Workspaces.AmbienteStore? ambienti = null)
    {
        var catalog = new AppCatalog(apps);
        center.AddSuggestions((text, max) => Apps(catalog, appsConfig(), text, max));
        center.AddSuggestions((text, max) => Macros(macros, text, max));
        center.AddSuggestions((text, max) => Groups(appsConfig(), text));
        center.AddSuggestions((text, max) => Settings(text, max));
        if (ambienti is not null) center.AddSuggestions((text, max) => Ambienti(ambienti, text, max));
    }

    public static IEnumerable<CommandSuggestion> Ambienti(PcControlCenter.Core.Workspaces.AmbienteStore store, string text, int max)
    {
        var (verb, rest) = SplitVerb(text);
        if (verb is not ("" or "apri" or "avvia" or "attiva" or "prepara")) return Array.Empty<CommandSuggestion>();
        rest = rest.Replace("l ambiente", "").Replace("ambiente", "").Trim();
        if (verb == "" && rest.Length < 2) return Array.Empty<CommandSuggestion>();
        return store.All.Where(a => rest.Length == 0 || IntentRouter.Norm(a.Name).Contains(rest, StringComparison.Ordinal))
            .Take(max).Select(a => new CommandSuggestion("ambienti", a.Name, "attiva l'ambiente " + a.Name, $"{a.Apps.Count} app"));
    }

    public static IEnumerable<CommandSuggestion> Apps(AppCatalog catalog, System.Text.Json.Nodes.JsonObject config, string text, int max)
    {
        var (verb, rest) = SplitVerb(text);
        if (verb is not ("" or "apri" or "avvia" or "lancia" or "fai partire") || rest.Length < 2) return Array.Empty<CommandSuggestion>();
        return catalog.Search(rest, config, max).Select(a => new CommandSuggestion("app", a.Name, "apri " + a.Name));
    }

    public static IEnumerable<CommandSuggestion> Macros(PcMacroStore macros, string text, int max)
    {
        var (verb, rest) = SplitVerb(text);
        if (verb is not ("" or "esegui" or "avvia" or "macro")) return Array.Empty<CommandSuggestion>();
        if (rest.Length < 2 && verb != "macro") return Array.Empty<CommandSuggestion>();
        return macros.Current.Macros.Where(m => rest.Length == 0 || IntentRouter.Norm(m.Name).Contains(rest, StringComparison.Ordinal))
            .Take(max).Select(m => new CommandSuggestion("macro", m.Name, "esegui la macro " + m.Name, $"{m.Steps.Count} passi"));
    }

    public static IEnumerable<CommandSuggestion> Groups(System.Text.Json.Nodes.JsonObject config, string text)
    {
        var (verb, rest) = SplitVerb(text);
        if (verb != "chiudi" || rest.Length < 2) return Array.Empty<CommandSuggestion>();
        var group = ApplicationsPlugin.FindGroup(rest.Replace("tutto", "").Replace("quello che riguarda", "").Trim(), config);
        return group is null ? Array.Empty<CommandSuggestion>()
            : new[] { new CommandSuggestion("gruppi", $"Chiudi le app del gruppo {group}", $"chiudi tutto il gruppo {group}", string.Join(", ", ApplicationsPlugin.Groups(config)[group].Take(5))) };
    }

    public static IEnumerable<CommandSuggestion> Settings(string text, int max)
    {
        var (verb, rest) = SplitVerb(text);
        if (verb is not ("" or "apri" or "impostazioni") || rest.Length < 3) return Array.Empty<CommandSuggestion>();
        return SettingsPagesPlugin.Find(rest, max).Select(p => new CommandSuggestion("impostazioni", p.Title, "apri impostazioni " + p.Title));
    }
}
