using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PcControlCenter.Core.Ai;

namespace PcControlCenter.Core.Jarvis;

/// <summary>
/// Chooses which tools the model sees for a request. Small models (3–8 B parameters) pick the wrong tool far more often
/// when they get the full catalogue (~50 tools, several kB of schema): a core set plus the categories the request
/// mentions keeps the prompt short and the choice easy. Tools already used in the conversation stay available.
/// </summary>
public static class ToolSelector
{
    /// <summary>
    /// Always offered: the everyday actions. Kept short on purpose: every tool definition is sent with every request
    /// (about 250–1000 characters each); the others come with the topics below or once they have been used.
    /// </summary>
    public static readonly HashSet<string> Core = new(StringComparer.Ordinal)
    {
        "launch_application", "manage_window", "close_application", "research_web", "open_url",
        "set_system_volume", "change_system_volume", "spotify_play_music",
    };

    /// <summary>They read emails and notes with the model on the PC. (Declared before <see cref="Topics"/>, which uses it.)</summary>
    private static readonly string[] PrivateTools = { "summarize_emails_privately", "summarize_notes_privately" };
    private static readonly Regex MailWords = Rx(@"\b(?:e ?mail\w*|mail|posta|gmail|inbox|casella|bozz\w*|allegat\w*|inoltr\w*|rispond\w*|risposta|mittent\w*|newsletter|" +
        @"conversazion\w*|etichett\w*|archivi\w*|non lett\w*|mi ha scritto|ha scritto|hanno scritto|scritto (?:il|la|lo))\b");
    private static readonly Regex CalendarWords = Rx(@"\b(?:calendari\w*|agenda|appuntament\w*|riunion\w*|event[oi]|impegn\w*|meeting|call|promemoria|invit\w*|" +
        @"cosa (?:ho|devo fare|c e) (?:da fare )?(?:oggi|domani|stasera|dopodomani|stamattina|questa|la prossima|lunedi|martedi|mercoledi|giovedi|venerdi|sabato|domenica|nel weekend)|" +
        @"sono liber\w*|(?:quando|che giorno) (?:sono|saro) liber\w*|disponibilit\w*|che impegni|ho tempo|tempo libero)\b");

    private static readonly (Regex Pattern, string[] Categories, string[] Tools)[] Topics =
    {
        (Rx(@"cerca|ricerc|google|youtube|bing|sito|pagina|link|risultat|internet|web|browser|chrome|edge|firefox|\.(?:com|it|org|net)\b"), Array.Empty<string>(),
            new[] { "search_web", "search_browser", "open_website", "open_search_result", "get_page_content" }),
        (Rx(@"scont|coupon|offert|promozion|codice promo"), Array.Empty<string>(), new[] { "find_discounts" }),
        (Rx(@"whatsapp|messagg|scrivi|manda|contatt|chat"), Array.Empty<string>(),
            new[] { "whatsapp_open", "whatsapp_send_message", "whatsapp_status", "whatsapp_save_contact" }),
        (Rx(@"app\b|applicazion|programm|install|finestr|aperte|aperti"), Array.Empty<string>(), new[] { "list_applications", "list_windows" }),
        (Rx(@"muto|silenz|audio"), Array.Empty<string>(), new[] { "set_mute" }),
        (Rx(@"stato del pc|come sta il pc|temperatur|cpu|gpu|ram|hardware|ventol|disco|sensor|tension|voltag|watt|consum|scald|surriscald|rpm"), Array.Empty<string>(), new[] { "get_hardware_status" }),
        (Rx(@"spegn|riavvi|ibern|sospend|blocca|bloccare|disconnett|shutdown|restart"), new[] { "system" }, Array.Empty<string>()),
        (Rx(@"cartell|file|document|apri .*\\|desktop|download"), new[] { "files" }, Array.Empty<string>()),
        (Rx(@"process|memoria|ram|cpu|gpu|temperatur|ventol|prestazion|lento|carico"), new[] { "hardware" }, new[] { "get_running_processes", "get_pc_context", "get_system_info" }),
        (Rx(@"equalizz|bassi|alti|eq\b|preset"), new[] { "equalizer" }, Array.Empty<string>()),
        (Rx(@"sonar|chat ?mix|gaming|microfono|cuffie|casse|altoparlant|dispositiv|uscita audio"), new[] { "audio", "sonar" }, Array.Empty<string>()),
        (Rx(@"spotify|canzon|brano|musica|playlist|shuffle|casuale|ripeti|traccia"), new[] { "media" }, Array.Empty<string>()),
        (Rx(@"volume|audio|muto"), new[] { "audio" }, Array.Empty<string>()),
        (Rx(@"finestr|schermo|minimizz|massimizz|primo piano"), new[] { "windows" }, Array.Empty<string>()),
        (Rx(@"dashboard|macro|pulsant|widget"), new[] { "dashboard", "macro" }, Array.Empty<string>()),
        // Aurora OS modules: everything the command center does is also said to Aurora in plain words.
        (Rx(@"ambient|workspace|postazion|monitor|disposizion|layout|sinistra|destra|meta (?:dello |del )?schermo|schermo intero|sposta .*finestr|metti .*(?:sopra|sotto)"), new[] { "workspaces" }, Array.Empty<string>()),
        (Rx(@"impostazion|settings|bluetooth|wi ?fi|wireless|display|risoluzion|notific|aggiornament|windows update|privacy|stampant|mouse|tastier|sfondo|tema scuro|tema chiaro|risparmio energ|batteria|accessibilit|lingua|data e ora|account"), Array.Empty<string>(),
            new[] { "find_windows_settings", "open_windows_settings" }),
        (Rx(@"chiudi tutt|grupp|gaming|giochi|videogiochi|launcher"), Array.Empty<string>(), new[] { "close_application_group", "list_application_groups" }),
        // File search: "cercami la bolletta della luce", "dove ho messo il contratto", "spostalo in Documenti/Casa".
        (Rx(@"cerca|trova|ritrov|dove (?:ho messo|sta|e finit)|rinomin|cestin|sposta\w* .*(?:in |nella |nel )|copia\w* .*(?:in |nella |nel )|annulla l ultima|bollett|fattur|contratt|ricevut|preventiv|pdf|foto|immagin|screenshot|schermat|scatt|simil|somiglia|scansion|cartelle autorizzat|autorizz\w* .*cartell"),
            new[] { "files" }, Array.Empty<string>()),
        // Projects: "aggiungi alla tesi rileggere il capitolo 3", "cosa devo fare questa settimana", "segna come fatta…".
        (Rx(@"progett|attivit|\btask\b|cose da fare|da fare (?:oggi|domani|questa settimana)|cosa devo fare|devo ancora|segna\w* (?:come )?fatt|fatt[ao] (?:la|il|l')|in ritardo|priorit|tesi\b|scadenz"),
            new[] { "projects" }, Array.Empty<string>()),
        (Rx(@"(?:attivit|cose da fare|task).{0,40}(?:document|contratt|bando|pdf|lettera)|(?:document|contratt|bando|pdf).{0,40}(?:attivit|cose da fare|task)"), new[] { "documents", "projects" }, Array.Empty<string>()),
        // Documents: "riassumimi il contratto", "che scadenze ha la bolletta", "scrivimi una lettera di disdetta", "salvala come pdf".
        (Rx(@"riassum|riassunt|sintesi|scadenz|cosa dice|di cosa parla|dati (?:del|della|dal)|estra[ie]|nel (?:contratto|documento|pdf)|lettera|bozza|verbale|relazione|document|salva\w* (?:come|in) |pdf|word\b|ollama|modello locale"),
            new[] { "documents", "files" }, Array.Empty<string>()),
        // Emails and notes summarised on the PC, without the online model.
        (Rx(@"(?:riassum|riassunt|sintesi).*(?:mail|posta|not[ae]\b|appunt[oi]\b)|(?:mail|posta|not[ae]\b|appunt[oi]\b).*(?:riassum|riassunt|sintesi)"), Array.Empty<string>(), PrivateTools),
        // Pictures looked at on the PC: "descrivimi la foto del mare", "cosa c'è scritto nello screenshot".
        (Rx(@"descriv|(?:foto|immagin|screenshot|schermat|scansion).{0,60}(?:cosa|chi|testo|scritt|spieg|legg)|(?:cosa|chi|testo|scritt|spieg|legg).{0,60}(?:foto|immagin|screenshot|schermat|scansion)"),
            new[] { "documents", "files" }, Array.Empty<string>()),
        // Reminders and timers: "ricordami alle 18 di…", "timer 10 minuti", "avvisami tra mezz'ora", "che promemoria ho".
        (Rx(@"ricord\w*|promemoria|timer|avvis\w* (?:tra|fra|alle|domani)|sveglia\w*|tra \d+ minut|fra \d+ minut"), new[] { "reminders" }, Array.Empty<string>()),
        // Study and work plans: "devo consegnare la relazione venerdì, organizzami", "ho due ore e sono disperso", "iniziamo".
        (Rx(@"\bpian(?:o|i|ifica\w*)\b|organizz|disperso|settimana|consegn\w*|scadenz|sessione|iniziamo|mettiamoci|mi metto|da fare entro|devo (?:finire|studiare|preparare|consegnare|scrivere)|" +
            @"\bstudi\w*|\besam[ei]\b|\btesi\b|relazione|rimand\w*|rinvi\w*|non ho voglia|smett\w*|cosa faccio|piu tempo|in ritardo|blocc[oh]\w*|\bpausa\b|riprend\w*|(?:facciamo|lavoriamo|passiamo) .{0,40}(?:dalle|alle|fino|minuti)|(?:adesso|ora) (?:facciamo|lavoriamo|passiamo)"), new[] { "planning" }, Array.Empty<string>()),
        // Fridge: "cosa scade prima", "ho finito il latte", "ho messo in frigo la mozzarella che scade il 28".
        (Rx(@"frigo|scad[eoa]\w*|scadut|ho finito|abbiamo finito|e finit[oaie]|sono finit|buttat|non c e piu|mozzarell|yogurt|latte\b|formagg|prosciutt|uova\b|affettat"), new[] { "fridge" }, Array.Empty<string>()),
        // "mandami sul telefono la lista della spesa", "scrivimi sul cellulare l'indirizzo".
        (Rx(@"(?:mand|invi|scriv)\w* .*(?:telefon|cellular|smartphone)|(?:telefon|cellular|smartphone)\w* .*(?:mand|invi|scriv)"), Array.Empty<string>(), new[] { "send_to_phone" }),
        (MailWords, new[] { "gmail" }, Array.Empty<string>()),
        (CalendarWords, new[] { "calendar" }, Array.Empty<string>()),
        (Rx(@"organizz\w* (?:la |la mia )?(?:giornata|mattina|settimana)|prepar\w* (?:alla|per la|la) (?:riunion|call|lezion|incontr)|cosa (?:ho|c e) (?:di nuovo|oggi)"), new[] { "gmail", "calendar" }, Array.Empty<string>()),
        (Rx(@"luc[ei]|lampad|led|stris|presa|prese|smart|tapo|condizionator|clima|telecomando|tv\b|televis|accend|spegn|colore|luminosit|termostat|riscald|caldaia|gradi|in casa|umidit|sensor|tapparell|tend[ae]\b|scenari|deumidific|stufa|broadlink"), new[] { "smarthome" }, Array.Empty<string>()),
        // The browser: "vai su … e compila", "prenota", "guarda sul sito quanto costa".
        (Rx(@"compil|modulo|\bform\b|prenot|iscriv|carrello|ordina\w* .*(?:su|dal sito)|compra\w* .*su|naviga|col browser|nel browser|con il browser|(?:vai|entra) (?:su|sul|nel) (?:sito|[a-z0-9-]+\.[a-z]{2,})|sul sito"),
            Array.Empty<string>(), new[] { "use_browser" }),
        // Circuits: "progettami un circuito con arduino", "fammi lo schema di un filtro".
        // Lessons: "fammi una lezione sulla fotosintesi", "interrogami", "cosa devo ripassare".
        (Rx(@"lezion|ripass|interrogami|spiegami|insegnami"), new[] { "lessons" }, Array.Empty<string>()),
        (Rx(@"\bkaggle\b"), new[] { "kaggle", "files" }, Array.Empty<string>()),
        (Rx(@"circuit|arduino|esp32|schema elettric|resistenz|condensator|induttan|microcontroll|breadboard|simulator|trasformator|dc ?dc|convertitor|raddrizzator|alimentator|\bbuck\b|\bboost\b|sketch|amplificator|preamplificat|operazionale|transistor|mosfet|oscillator|\b555\b|passa[ -]?(?:basso|alto|banda)|\brel[èe]\b.*circuit|sulla scheda|carica\w* .*(?:programma|scheda)|montiamo|(?:prossimo|precedente) passo|passo (?:successivo|precedente)|allenatore|ricomincia il montaggio|a (?:che|cosa) serve [a-z]{1,3} ?\d"), new[] { "circuits" }, Array.Empty<string>()),
        (Rx(@"\b(?:schermo|schermata|screenshot|errore|monitor)\b"), Array.Empty<string>(), new[] { "look_at_screen" }),
        // On the server: "accendi il PC", "fammi vedere le schede / il carrello".
        (Rx(WakeWords), Array.Empty<string>(), new[] { "wake_pc" }),
        (Rx(@"\bacced\w+|\baccesso\b|\blog ?in\b|loggar"), Array.Empty<string>(), new[] { "sign_in_browser" }),
        (Rx(@"(?:mand|invi|apri|passa|gira|metti)\w* .*(?:sul|al|nel) (?:mio )?(?:pc|computer)\b"), Array.Empty<string>(), new[] { "open_page_on_pc" }),
        (Rx(ShowBrowserWords), Array.Empty<string>(), new[] { "show_browser_on_pc" }),
        (Rx(UpdateServerWords), Array.Empty<string>(), new[] { "update_server" }),
    };

    private const string WakeWords = @"(?:accend|svegli)\w* .{0,20}(?:\bpc\b|computer|fisso)";
    private const string ShowBrowserWords = @"(?:(?:fammi|fai) vedere|mostra\w*|aprimi)\b.{0,30}(?:pagin[ae]|sched[ae]|carrello|browser)";
    private const string UpdateServerWords = @"(?:aggiorn\w*|nuova versione|ultima versione).{0,40}\bserver\b|\bserver\b.{0,40}(?:aggiorn\w*|nuova versione|ultima versione)";
    private static readonly Regex ServerWords = Rx(WakeWords + "|" + ShowBrowserWords + "|" + UpdateServerWords);

    /// <summary>"Accendi il PC", "fammi vedere le schede", "aggiorna il server": not an app to open, so the local shortcuts leave them to the AI.</summary>
    public static bool IsServerRequest(string request) => ServerWords.IsMatch(IntentRouter.Norm(request));

    /// <summary>Specialist tools of a broad category and the words that ask for them.</summary>
    private static readonly (Regex Tool, Regex Words)[] Specialist =
    {
        (Rx(@"equalizer"), Rx(@"equalizz|equaliz|bassi|alti|medi|eq\b|preset|bass boost|treble")),
        (Rx(@"sonar"), Rx(@"sonar|chat ?mix|steelseries|gaming|canal|bilanc|preset")),
        (Rx(@"^(?:set_default_audio_device|set_audio_output_device|list_audio_devices|mute_device|set_device_volume|set_audio_profile)$"),
            Rx(@"cuffi|casse|altoparlant|dispositiv|uscita|output|headset|microfon|profilo|bluetooth|monitor|hdmi|speaker|auricolar")),
    };

    private static readonly Regex PrivateWords = Rx(@"\b(?:in privato|privatamente|in modo privato|in locale|localmente|offline|modello locale|(?:solo|resti\w*|rimang\w*|rest\w*) (?:sul|nel|dal) (?:mio )?(?:pc|computer)|sul mio (?:pc|computer)|" +
        @"(?:con|usa|usando) (?:qwen\w*|gemma)|senza (?:\w+ ){0,4}(?:online|internet|in rete|fuori|gemini|chatgpt)|non (?:\w+ ){0,4}(?:online|su internet|in rete|a gemini|a chatgpt))\b");
    private static readonly Regex NoteWords = Rx(@"\b(?:not[ae]|appunt[oi]|memoria)\b");

    /// <summary>Emails or notes "senza mandarle online": the online model must not see any of them, whatever it would choose.</summary>
    public static bool IsPrivateRequest(string request)
    {
        var text = IntentRouter.Norm(request);
        return PrivateWords.IsMatch(text) && (MailWords.IsMatch(text) || NoteWords.IsMatch(text));
    }

    /// <summary>For a private request: only the tools that read emails and notes on the PC, none that would show them online.</summary>
    public static IReadOnlyList<AiToolDefinition> OnlyPrivate(IReadOnlyList<AiToolDefinition> all) => all.Where(t => PrivateTools.Contains(t.Name)).ToList();

    /// <summary>A request about emails (Gmail tools).</summary>
    public static bool IsMailRequest(string request) => MailWords.IsMatch(IntentRouter.Norm(request));
    /// <summary>A request about appointments and free time (Calendar tools).</summary>
    public static bool IsCalendarRequest(string request) => CalendarWords.IsMatch(IntentRouter.Norm(request));

    /// <summary>Tools that only resume what Spotify already had loaded.</summary>
    public static readonly HashSet<string> ResumeTools = new(StringComparer.Ordinal) { "spotify_play", "spotify_play_pause" };

    /// <summary>A request to start a specific song, artist, album, playlist or mood (not "riprendi la musica").</summary>
    public static bool WantsSpecificMusic(string request)
    {
        var t = IntentRouter.Clean(request);
        if (IntentRouter.IsPlayMusic(t)) return true;
        var n = IntentRouter.Norm(request);
        return Regex.IsMatch(n, @"\b(?:mett\w*|riproduc\w*|fai partire|fammi (?:sentire|ascoltare)|suon\w*|ascolt\w*|play)\b") &&
               Regex.IsMatch(n, @"\b(?:playlist|canzon\w*|brano|brani|album|disco|artista|pezz\w+)\b") &&
               !Regex.IsMatch(n, @"\b(?:pausa|riprendi|continua|prossim\w|successiv\w|precedent\w)\b");
    }

    private static Regex Rx(string p) => new(p, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private const string Shops = @"(?:amazon|ebay|zalando|subito|aliexpress|temu|shein|booking|airbnb|trenitalia|italo|ryanair|easyjet|skyscanner|mediaworld|unieuro|euronics|ikea|decathlon|vinted|idealista|immobiliare|just ?eat|glovo|deliveroo|thefork)";
    private static readonly Regex OwnBrowser = Rx(@"\b(?:(?:il )?tuo browser|browser di aurora|browser integrato)\b");
    private static readonly Regex OnSite = Rx(@"\b(?:su|sul|sull |in|da|sito di|apri|aprimi|vai su|vai sul sito di) (?:il sito di )?" + Shops + @"\b");
    private static readonly Regex SiteVerbs = Rx(@"\b(?:cerc\w+|ricerc\w+|trov\w+|guard\w+|compr\w+|ordin\w+|prenot\w+|mostr\w+|vedi|controll\w+|confront\w+|quanto cost\w+|prezz[oi]|fai vedere|fammi vedere|metti\w* (?:nel|al) carrello|acced\w+|accesso|login)\b");

    /// <summary>Something to do on a site ("cercami una tastiera su Amazon", "apri il tuo browser"): work for Aurora's own
    /// browser, not for an address opened in the user's one.</summary>
    public static bool IsSiteTask(string request)
    {
        var text = IntentRouter.Norm(request);
        return OwnBrowser.IsMatch(text) || OnSite.IsMatch(text) && SiteVerbs.IsMatch(text) && !IsMailRequest(request);
    }

    private static readonly HashSet<string> OtherWebTools = new(StringComparer.Ordinal)
    { "open_url", "search_browser", "open_website", "open_search_result", "research_web", "search_web", "get_page_content" };

    /// <summary>For a site task only Aurora's browser is offered among the web tools: the model cannot pick the user's one.</summary>
    public static IReadOnlyList<AiToolDefinition> ForSiteTask(IReadOnlyList<AiToolDefinition> selected, IReadOnlyList<AiToolDefinition> all, string request)
    {
        // "nel mio browser": that one tool, and none that would open Aurora's first.
        if (IntentRouter.WantsUsersBrowser(request) && all.FirstOrDefault(t => t.Name == "search_in_my_browser") is { } mine)
            return selected.Where(t => !OtherWebTools.Contains(t.Name) && t.Name is not ("use_browser" or "show_browser_on_pc" or "open_page_on_pc")
                && t.Name != mine.Name).Prepend(mine).ToList();
        if (!IsSiteTask(request) || all.FirstOrDefault(t => t.Name == "use_browser") is not { } browser) return selected;
        return selected.Where(t => !OtherWebTools.Contains(t.Name) && t.Name != browser.Name).Prepend(browser).ToList();
    }

    /// <param name="activeCategories">Categories a recent operation keeps offered (follow-ups such as "leggimi la seconda").</param>
    public static IReadOnlyList<AiToolDefinition> Select(IReadOnlyList<AiToolDefinition> all, string request, IEnumerable<string> usedRecently, int max = 30,
        IEnumerable<string>? activeCategories = null)
    {
        var text = IntentRouter.Norm(request);
        var categories = new HashSet<string>(activeCategories ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);
        var extra = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (pattern, cats, tools) in Topics)
            if (pattern.IsMatch(text)) { categories.UnionWith(cats); extra.UnionWith(tools); }
        var used = usedRecently.ToHashSet(StringComparer.Ordinal);

        var chosen = all.Where(t => Core.Contains(t.Name) || extra.Contains(t.Name) || used.Contains(t.Name) || categories.Contains(t.Category)).ToList();
        // A whole category comes with a generic word ("volume" → audio), but its specialist tools (equalizer, Sonar,
        // output devices: ~7,000 characters of schema) only when the request names them or they were just used.
        chosen.RemoveAll(t => !used.Contains(t.Name) && Specialist.FirstOrDefault(sp => sp.Tool.IsMatch(t.Name)) is { Words: { } words } && !words.IsMatch(text));
        // "metti la playlist X": the resume buttons would restart the old song instead of the one asked for.
        if (WantsSpecificMusic(request)) chosen.RemoveAll(t => ResumeTools.Contains(t.Name));
        if (chosen.Count > max)
            // What the request is about comes first; the everyday core fills the remaining slots.
            chosen = chosen.OrderByDescending(t => extra.Contains(t.Name) && PrivateTools.Contains(t.Name) ? 4 : categories.Contains(t.Category) || extra.Contains(t.Name) ? 3 : used.Contains(t.Name) ? 2 : 1).Take(max).ToList();
        return chosen;
    }
}

/// <summary>
/// Fixes the argument mistakes small models make before the Action Engine validates them: numbers and booleans sent as
/// strings, the parameter called "name"/"app" instead of "application", nulls for optional values. Every change is
/// reported back to the model in the tool result, so it learns the right shape within the conversation.
/// </summary>
public static class ArgumentRepair
{
    private static readonly Dictionary<string, string[]> Aliases = new(StringComparer.Ordinal)
    {
        ["application"] = new[] { "name", "app", "app_name", "appName", "program", "application_name", "target", "process" },
        ["query"] = new[] { "q", "search", "text", "search_query", "keywords", "term" },
        ["url"] = new[] { "link", "website", "site", "address", "uri" },
        ["level"] = new[] { "volume", "value", "percent", "percentage" },
        ["delta"] = new[] { "change", "amount", "step", "by" },
        ["command"] = new[] { "action", "operation", "mode" },
        ["contact"] = new[] { "to", "recipient", "name", "person", "destinatario" },
        ["message"] = new[] { "text", "body", "content", "msg", "messaggio" },
        ["n"] = new[] { "index", "number", "result", "position", "rank" },
    };

    public static (JsonObject Args, List<string> Notes) Repair(JsonObject args, JsonObject schema)
    {
        var notes = new List<string>();
        var result = new JsonObject();
        var props = schema["properties"] as JsonObject ?? new JsonObject();
        foreach (var (k, v) in args) if (v is not null) result[k] = v.DeepClone();

        // Renamed parameters.
        foreach (var (name, aliases) in Aliases)
        {
            if (!props.ContainsKey(name) || result.ContainsKey(name)) continue;
            var alias = aliases.FirstOrDefault(a => result.ContainsKey(a) && !props.ContainsKey(a));
            if (alias is null) continue;
            result[name] = result[alias]!.DeepClone();
            result.Remove(alias);
            notes.Add($"'{alias}' renamed to '{name}'");
        }

        // Types.
        foreach (var (name, specNode) in props)
        {
            if (specNode is not JsonObject spec || !result.TryGetPropertyValue(name, out var value) || value is null) continue;
            var type = spec["type"]?.ToString();
            if (value is JsonValue jv && jv.TryGetValue<string>(out var s))
            {
                s = s.Trim();
                if (type is "integer" && double.TryParse(s.TrimEnd('%'), NumberStyles.Float, CultureInfo.InvariantCulture, out var d)) { result[name] = (int)Math.Round(d); notes.Add($"'{name}' converted to a number"); }
                else if (type is "number" && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d2)) { result[name] = d2; notes.Add($"'{name}' converted to a number"); }
                else if (type is "boolean" && bool.TryParse(s, out var b)) { result[name] = b; notes.Add($"'{name}' converted to a boolean"); }
                else if (spec["enum"] is JsonArray values)
                {
                    var match = values.Select(x => x?.ToString()).FirstOrDefault(x => string.Equals(x, s, StringComparison.OrdinalIgnoreCase));
                    if (match is not null && match != s) { result[name] = match; notes.Add($"'{name}' normalized to '{match}'"); }
                }
                else if (spec["format"]?.ToString() == "uri" && !s.Contains("://") && Regex.IsMatch(s, @"^[\w-]+(\.[\w-]+)+(/.*)?$")) { result[name] = "https://" + s; notes.Add($"'{name}' completed with https://"); }
            }
            else if (type is "string" && value is JsonValue nv && (nv.TryGetValue<double>(out _) || nv.TryGetValue<int>(out _))) { result[name] = nv.ToString(); notes.Add($"'{name}' converted to text"); }
            else if (type is "integer" && value is JsonValue dv && dv.TryGetValue<double>(out var dd) && dd % 1 != 0) { result[name] = (int)Math.Round(dd); notes.Add($"'{name}' rounded"); }
        }

        // Unknown parameters: drop them only when everything required is present (otherwise let validation explain).
        if (schema["additionalProperties"] is JsonValue ap && ap.TryGetValue<bool>(out var allowed) && !allowed)
        {
            var required = (schema["required"] as JsonArray)?.Select(r => r?.ToString()).Where(r => r is not null).ToList() ?? new();
            var unknown = result.Select(p => p.Key).Where(k => !props.ContainsKey(k)).ToList();
            if (unknown.Count > 0 && required.All(r => result.ContainsKey(r!)))
                foreach (var k in unknown) { result.Remove(k); notes.Add($"unknown parameter '{k}' ignored"); }
        }
        return (result, notes);
    }

    private static readonly Dictionary<string, string[]> Synonyms = new(StringComparer.OrdinalIgnoreCase)
    {
        ["app"] = new[] { "application" }, ["apps"] = new[] { "application" }, ["program"] = new[] { "application" }, ["programma"] = new[] { "application" },
        ["open"] = new[] { "launch", "open" }, ["start"] = new[] { "launch" }, ["run"] = new[] { "launch" }, ["apri"] = new[] { "launch", "open" },
        ["site"] = new[] { "url" }, ["website"] = new[] { "url" }, ["link"] = new[] { "url" }, ["page"] = new[] { "page", "url" },
        ["sound"] = new[] { "volume" }, ["audio"] = new[] { "volume", "mute" }, ["music"] = new[] { "spotify" }, ["song"] = new[] { "spotify", "track" },
        ["find"] = new[] { "search" }, ["google"] = new[] { "search" }, ["message"] = new[] { "whatsapp", "send", "message" }, ["msg"] = new[] { "whatsapp", "message" },
        ["window"] = new[] { "window" }, ["focus"] = new[] { "window" }, ["close"] = new[] { "close" }, ["kill"] = new[] { "close" },
    };

    /// <summary>Closest tool names to a wrong one ("open_app" → launch_application…), for the error message.</summary>
    public static IReadOnlyList<string> Suggest(string wrong, IEnumerable<string> names)
    {
        var w = wrong.ToLowerInvariant();
        var words = w.Split('_', '-', '.', ' ').Where(x => x.Length > 0).SelectMany(x => Synonyms.TryGetValue(x, out var syn) ? syn.Append(x) : new[] { x }).ToHashSet();
        return names
            .Select(n => (n, overlap: n.Split('_').Count(part => words.Contains(part) || words.Any(x => x.Length > 3 && part.StartsWith(x))), distance: PcControlCenter.Core.Text.TextMatch.Distance(w, n)))
            .OrderByDescending(x => x.overlap).ThenBy(x => x.distance).Take(3).Select(x => x.n).ToList();
    }
}
