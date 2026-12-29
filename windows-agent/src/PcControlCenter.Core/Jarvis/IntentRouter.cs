using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace PcControlCenter.Core.Jarvis;

public enum IntentKind
{
    Deals, OpenApp, FocusApp, CloseApp, MinimizeWindow, MaximizeWindow,
    WebSearch, BrowserSearch, OpenSite, OfficialSite,
    SendMessage, OpenMessaging,
    SetVolume, ChangeVolume, Mute, Unmute, MediaPause, MediaToggle, MediaNext, MediaPrevious,
    Time, Date, Thanks, Greeting, Ack, HowAreYou, Presence,
    /// <summary>The day's briefing: "buongiorno", "che abbiamo oggi?", "sono a casa" (slot mode = morning | today | home).</summary>
    Briefing,
    SmartPower, SmartBrightness, NowPlaying,
    /// <summary>"che temperatura c'è in casa?": the temperatures read from the Smart Life account.</summary>
    HomeTemperature,
    /// <summary>"cosa scade prima?", "cosa c'è nel frigo?", "cosa sta per scadere?" (slot days when limited).</summary>
    Lesson,
    FridgeList,
    /// <summary>"ho finito il latte", "le uova sono finite", "togli lo yogurt dal frigo" (slot item).</summary>
    FridgeRemove,
}

/// <summary>One tool call of a plan. <see cref="Fallback"/> runs only when this step fails (e.g. app not installed → web site).</summary>
public sealed record PlannedStep(string Tool, JsonObject Args, PlannedStep? Fallback = null);

/// <summary>
/// What the user asked, already resolved to tool calls. <see cref="Remainder"/> is the part of a compound request that
/// could not be resolved locally ("apri Discord e controlla se ho messaggi"): it goes to the AI after the steps ran.
/// <see cref="Missing"/> names the detail to ask for ("contact", "message").
/// </summary>
public sealed record IntentPlan(IntentKind Kind, IReadOnlyList<PlannedStep> Steps, Slots Slots, string? Remainder = null, string? Missing = null)
{
    /// <summary>
    /// When the tool can't find what was named ("nessun dispositivo…", more than one match), the request goes to the AI
    /// instead of reporting the failure: nothing was done yet, and the AI can look the names up and ask.
    /// </summary>
    public bool AiIfNotFound { get; init; }
}

/// <summary>
/// Fast, local understanding of the common Italian requests (no AI round trip: ~0 ms instead of seconds), tolerant to
/// the way people actually speak: "aprimi WhatsApp", "mi apri Chrome per favore", "Jarvis, cerca su Google dei
/// tutorial su KiCad", "apri Chrome e cerca informazioni sugli ESP32", "trova il sito ufficiale di Arduino",
/// "scrivi a Marco che arrivo tra dieci minuti". Anything it is not sure about returns null and goes to the AI,
/// so a wrong guess is avoided rather than executed.
/// </summary>
public static partial class IntentRouter
{
    private const RegexOptions O = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    // The patterns are used through the static Regex API: a larger cache keeps them parsed (the default holds 15).
    static IntentRouter() { if (Regex.CacheSize < 256) Regex.CacheSize = 256; }

    /// <summary>Well-known web sites: "apri YouTube" opens the site when no YouTube app is installed.</summary>
    public static readonly IReadOnlyDictionary<string, string> KnownSites = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["youtube"] = "https://www.youtube.com", ["google"] = "https://www.google.com", ["gmail"] = "https://mail.google.com",
        ["github"] = "https://github.com", ["amazon"] = "https://www.amazon.it", ["netflix"] = "https://www.netflix.com",
        ["twitch"] = "https://www.twitch.tv", ["chatgpt"] = "https://chatgpt.com", ["facebook"] = "https://www.facebook.com",
        ["instagram"] = "https://www.instagram.com", ["reddit"] = "https://www.reddit.com", ["wikipedia"] = "https://it.wikipedia.org",
        ["google maps"] = "https://maps.google.com", ["maps"] = "https://maps.google.com", ["google drive"] = "https://drive.google.com",
        ["drive"] = "https://drive.google.com", ["outlook"] = "https://outlook.live.com", ["linkedin"] = "https://www.linkedin.com",
        ["twitter"] = "https://x.com", ["x"] = "https://x.com", ["whatsapp web"] = "https://web.whatsapp.com", ["prime video"] = "https://www.primevideo.com",
        ["disney plus"] = "https://www.disneyplus.com", ["stack overflow"] = "https://stackoverflow.com", ["traduttore"] = "https://translate.google.com",
    };

    private static readonly Dictionary<string, string> Browsers = new(StringComparer.OrdinalIgnoreCase)
    {
        ["chrome"] = "chrome", ["google chrome"] = "chrome", ["edge"] = "edge", ["microsoft edge"] = "edge", ["firefox"] = "firefox",
        ["il browser"] = "default", ["browser"] = "default",
    };

    private static readonly Dictionary<string, string> Engines = new(StringComparer.OrdinalIgnoreCase)
    {
        ["google"] = "google", ["youtube"] = "youtube", ["bing"] = "bing", ["github"] = "github", ["duckduckgo"] = "duckduckgo",
        ["internet"] = "google", ["web"] = "google", ["rete"] = "google", ["online"] = "google",
    };

    public static IntentPlan? Route(string text)
    {
        if (ToolSelector.IsServerRequest(text)) return null;
        var t = Clean(text);
        // Only the name ("Aurora", "ehi Aurora"): she answers at once, no AI.
        if (t.Length == 0) return Regex.IsMatch(Norm(text), @"\b(?:aurora|jarvis)\b") ? new(IntentKind.Presence, [], S()) : null;

        var small = SmallTalk(t);
        if (small is not null) return small;
        // Email and calendar requests ("cerca l'ultima email di…", "apri l'appuntamento di domani") go to the AI and its
        // Gmail/Calendar tools: the local search, open-app and WhatsApp patterns would misread them.
        if (ToolSelector.IsMailRequest(t) || ToolSelector.IsCalendarRequest(t)) return null;
        var plan = Deals(t) ?? Lesson(t) ?? Fridge(t) ?? Messaging(t) ?? Volume(t) ?? Media(t) ?? TimeAndDate(t) ?? SmartHome(t);
        if (plan is not null) return plan;
        // "metti Blinding Lights", "fammi sentire qualcosa di rilassante": the AI picks the music (spotify_play_music).
        if (IsPlayMusic(t)) return null;
        return CompoundBrowserSearch(t)
            ?? OfficialSite(t)
            ?? OpenUrl(t)
            ?? Search(t)
            ?? WindowCommand(t)
            ?? OpenOrFocus(t);
    }

    /// <summary>Removes the name, greetings, politeness and filler so "Jarvis, mi potresti aprire Chrome per favore?" → "aprire Chrome".</summary>
    public static string Clean(string text)
    {
        var t = text.Trim().Replace('’', '\'').Replace('‘', '\'');
        t = Regex.Replace(t, @"\s+", " ");
        string previous;
        do
        {
            previous = t;
            t = t.Trim().TrimEnd('.', '!', '?', ',', ';', ':').Trim();
            t = Regex.Replace(t, @"^(?:ehi|hey|ok|okay|allora|senti|ascolta)?[\s,]*(?:aurora|jarvis|jervis|giarvis|jarvi)\b[\s,!.]*", "", O);
            t = Regex.Replace(t, @"[\s,]+(?:aurora|jarvis|jervis|giarvis)$", "", O);
            t = Regex.Replace(t, @"^(?:per favore|per piacere|perfavore|cortesemente|gentilmente|dai|ok|allora|senti|ascolta|ehi|ciao)\b[\s,]*(?=\S)", "", O);
            t = Regex.Replace(t, @"[\s,]+(?:per favore|per piacere|perfavore|grazie|dai|subito|adesso|ora)$", "", O);
            t = Regex.Replace(t, @"^(?:puoi|potresti|riesci a|ti va di|vorrei che (?:tu )?|ho bisogno che (?:tu )?|ti chiedo di|mi serve che (?:tu )?|devi|dovresti|voglio che (?:tu )?)\s*", "", O);
            t = Regex.Replace(t, @"^(?:mi|me|ci)\s+(?=(?:accendi|accendere|accenderesti|spegni|spegnere|spegneresti|riaccendi|riaccendere|apri|aprire|avvii|avviare|lanci|lanciare|cerchi|cercare|trovi|trovare|metti|mettere|alzi|alzare|abbassi|abbassare|chiudi|chiudere|mandi|mandare|scrivi|scrivere|dici|dire|porti|portare|fai|fare)\b)", "", O);
            // Infinitives after "puoi …" → imperative-like stems the patterns know.
            t = Regex.Replace(t, @"^(?:accendere|accenderesti|accendermi)\b", "accendi", O);
            t = Regex.Replace(t, @"^(?:spegnere|spegneresti|spegnermi)\b", "spegni", O);
            t = Regex.Replace(t, @"^(?:riaccendere|riaccendermi)\b", "riaccendi", O);
            t = Regex.Replace(t, @"^(accendi|accendimi|spegni|spegnimi|riaccendi)\s+(?:anche|pure)\s+", "$1 ", O);
            t = Regex.Replace(t, @"^aprire\b", "apri", O);
            t = Regex.Replace(t, @"^(?:avviare|avvii)\b", "avvia", O);
            t = Regex.Replace(t, @"^(?:lanciare|lanci)\b", "lancia", O);
            t = Regex.Replace(t, @"^(?:cercare|cerchi)\b", "cerca", O);
            t = Regex.Replace(t, @"^(?:trovare|trovi)\b", "trova", O);
            t = Regex.Replace(t, @"^(?:chiudere)\b", "chiudi", O);
            t = Regex.Replace(t, @"^(?:mettere)\b", "metti", O);
            t = Regex.Replace(t, @"^(?:alzare|alzi)\b", "alza", O);
            t = Regex.Replace(t, @"^(?:abbassare|abbassi)\b", "abbassa", O);
            t = Regex.Replace(t, @"^(?:mandare|mandi)\b", "manda", O);
            t = Regex.Replace(t, @"^(?:scrivere)\b", "scrivi", O);
            t = Regex.Replace(t, @"^(?:dire|dici)\b", "di", O);
        } while (t != previous);
        return t.Trim();
    }

    private static Slots S(params (string, string?)[] values) => Slots.Of(values);
    private static JsonObject A(params (string Key, JsonNode? Value)[] values)
    {
        var o = new JsonObject();
        foreach (var (k, v) in values) if (v is not null) o[k] = v;
        return o;
    }

    // ------------------------------------------------------------------ small talk

    private static IntentPlan? SmallTalk(string t)
    {
        var n = Norm(t);
        if (BriefingMode(n) is { } mode) return new(IntentKind.Briefing, [], S(("mode", mode)));
        if (Regex.IsMatch(n, @"^(?:ok |va bene |perfetto |ottimo )?(?:grazie(?: mille| tante| davvero)?|ti ringrazio|thanks|thank you)$")) return new(IntentKind.Thanks, [], S());
        if (Regex.IsMatch(n, @"^(?:ciao|buongiorno|buonasera|buon pomeriggio|salve|hey|ehi)$")) return new(IntentKind.Greeting, [], S());
        if (Regex.IsMatch(n, @"^(?:ok|okay|va bene|perfetto|ottimo|d accordo|bene|capito|benissimo)$")) return new(IntentKind.Ack, [], S());
        if (Regex.IsMatch(n, @"^(?:(?:ciao|ehi|hey|buongiorno|buonasera|salve) )?(?:come (?:stai|va|te la passi|butta)|tutto (?:bene|ok|a posto)|stai bene)$")) return new(IntentKind.HowAreYou, [], S());
        if (Regex.IsMatch(n, @"^(?:(?:ciao|ehi|hey) )?(?:ci sei|sei li|sei qui|sei sveglia|mi senti|svegliati|sveglia|sei accesa|mi ascolti)$")) return new(IntentKind.Presence, [], S());
        return null;
    }

    /// <summary>
    /// "buongiorno" → morning, "che abbiamo oggi?" / "com'è la mia giornata" → today, "sono a casa" → home; null when the
    /// words are not a briefing request ("cosa ho oggi in calendario" stays a calendar question for the AI).
    /// </summary>
    public static string? BriefingMode(string norm)
    {
        var n = Regex.Replace(norm, @"\b(?:aurora|jarvis)\b", " ").Trim();
        n = Regex.Replace(n, @"\s+", " ");
        if (Regex.IsMatch(n, @"^(?:ciao |ehi )?(?:buongiorno|buon giorno|buondi)(?: a te| anche a te)?$")) return "morning";
        if (Regex.IsMatch(n, @"^(?:(?:ciao|eccomi|ehi) )?(?:sono|eccomi|siamo) (?:a casa|tornat[oai](?: a casa)?|rientrat[oai](?: a casa)?)$")) return "home";
        if (Regex.IsMatch(n, @"^(?:allora |dimmi |ok )?(?:che|cosa|che cosa) (?:abbiamo|ho|c e|mi aspetta|si fa|ci aspetta) (?:di bello )?oggi$")
            || Regex.IsMatch(n, @"^(?:com e|come sara|come si presenta) (?:la )?(?:mia )?giornata(?: di oggi)?$")
            || Regex.IsMatch(n, @"^(?:fammi |dammi )?(?:il )?(?:punto|riepilogo|briefing|resoconto) (?:della giornata|di oggi|del giorno|mattutino)$")
            || n is "briefing" or "fammi il briefing" or "il briefing")
            return "today";
        return null;
    }

    private static IntentPlan? TimeAndDate(string t)
    {
        var n = Norm(t);
        if (Regex.IsMatch(n, @"^(?:(?:mi )?(?:dici|sai dirmi) )?(?:che ore sono|che ora e|che ora fa|dimmi l ora|l ora|ora esatta)$")) return new(IntentKind.Time, [], S());
        if (Regex.IsMatch(n, @"^(?:(?:mi )?(?:dici|sai dirmi) )?(?:che giorno e(?: oggi)?|oggi che giorno e|che data e(?: oggi)?|dimmi la data|la data di oggi|quanti ne abbiamo(?: oggi)?)$")) return new(IntentKind.Date, [], S());
        return null;
    }

    // ------------------------------------------------------------------ audio & media

    /// <summary>A request to play specific music or a mood (not "apri Spotify", not pause/next: those are handled above).</summary>
    public static bool IsPlayMusic(string t)
    {
        var n = Norm(t);
        var m = Regex.Match(n, @"^(?<v>metti|mettimi|fammi sentire|fammi ascoltare|fai partire|riproduci|suona|suonami|voglio ascoltare|voglio sentire|ascoltiamo|play)\s+(?<x>.+)$");
        if (!m.Success) return false;
        var x = Regex.Replace(m.Groups["x"].Value, @"^(?:su |un po di |un po' di )", "");
        if (Regex.IsMatch(x, @"^(?:spotify|l app di spotify|l applicazione spotify)$|\b(?:prossim\w|successiv\w|precedent\w|pausa|volume)\b")) return false;
        var strongVerb = m.Groups["v"].Value is not ("metti" or "mettimi" or "fai partire");
        return strongVerb || Regex.IsMatch(x, @"\b(?:spotify|canzon\w*|brano|brani|playlist|album|musica|disco|pezz\w+|traccia|qualcosa|artista|radio|hit|successi)\b");
    }

    private static readonly Dictionary<string, int> NumberWords = new()
    {
        ["zero"] = 0, ["cinque"] = 5, ["dieci"] = 10, ["quindici"] = 15, ["venti"] = 20, ["venticinque"] = 25, ["trenta"] = 30, ["trentacinque"] = 35,
        ["quaranta"] = 40, ["quarantacinque"] = 45, ["cinquanta"] = 50, ["cinquantacinque"] = 55, ["sessanta"] = 60, ["sessantacinque"] = 65,
        ["settanta"] = 70, ["settantacinque"] = 75, ["ottanta"] = 80, ["ottantacinque"] = 85, ["novanta"] = 90, ["novantacinque"] = 95, ["cento"] = 100,
        ["massimo"] = 100, ["metà"] = 50, ["meta"] = 50,
    };

    private static int? Number(string s)
    {
        s = s.Trim();
        if (int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)) return n;
        return NumberWords.TryGetValue(Norm(s), out var w) ? w : null;
    }

    private static IntentPlan? Volume(string t)
    {
        var n = Norm(t);
        var m = Regex.Match(n, @"^(?:metti|imposta|porta|regola|setta|alza|abbassa)?\s*(?:il\s+)?volume\s+(?:a|al|allo|su|del)\s+(?<n>\d{1,3}|[a-z]+)(?:\s*(?:per cento|percento|%))?$");
        if (!m.Success) m = Regex.Match(n, @"^(?:metti|imposta|porta)\s+(?:l audio|l audio del pc|il pc)\s+(?:a|al)\s+(?<n>\d{1,3}|[a-z]+)(?:\s*(?:per cento|percento|%))?$");
        if (m.Success && Number(m.Groups["n"].Value) is int level && level is >= 0 and <= 100)
            return new(IntentKind.SetVolume, [new("set_system_volume", A(("level", level)))], S(("level", level.ToString(CultureInfo.InvariantCulture))));

        var up = Regex.Match(n, @"^(?:alza|aumenta|sali con|alzami)\s+(?:un po(?: il)?\s+|il\s+|l\s+)?(?:volume|audio)(?:\s+di\s+(?<n>\d{1,2}|[a-z]+))?(?:\s+(?:per cento|punti))?$|^(?:volume|audio) piu (?:alto|forte)$|^piu forte$|^alza(?: un po)?$");
        if (up.Success) return new(IntentKind.ChangeVolume, [new("change_system_volume", A(("delta", Number(up.Groups["n"].Value) ?? 10)))], S());
        var down = Regex.Match(n, @"^(?:abbassa|diminuisci|riduci|abbassami)\s+(?:un po(?: il)?\s+|il\s+|l\s+)?(?:volume|audio)(?:\s+di\s+(?<n>\d{1,2}|[a-z]+))?(?:\s+(?:per cento|punti))?$|^(?:volume|audio) piu (?:basso|piano)$|^piu piano$|^abbassa(?: un po)?$");
        if (down.Success) return new(IntentKind.ChangeVolume, [new("change_system_volume", A(("delta", -(Number(down.Groups["n"].Value) ?? 10))))], S());

        if (Regex.IsMatch(n, @"^(?:metti(?: in)? muto|muto|silenzia(?: l audio| il pc| tutto)?|togli l audio|disattiva l audio|azzera l audio)$"))
            return new(IntentKind.Mute, [new("set_mute", A(("mode", "mute")))], S());
        if (Regex.IsMatch(n, @"^(?:togli(?: il)? muto|riattiva(?: l)? audio|rimetti l audio|attiva l audio|smuta)$"))
            return new(IntentKind.Unmute, [new("set_mute", A(("mode", "unmute")))], S());
        return null;
    }

    private static IntentPlan? Media(string t)
    {
        var n = Norm(t);
        const string what = @"(?:\s+(?:la\s+)?(?:musica|canzone|brano|traccia|pezzo|spotify|riproduzione))?";
        if (Regex.IsMatch(n, @"^(?:metti(?: in)? pausa|pausa|ferma|stoppa|interrompi)" + what + "$") && (n.Contains("pausa") || Regex.IsMatch(n, "musica|canzone|brano|spotify|riproduzione")))
            return new(IntentKind.MediaPause, [new("spotify_pause", new JsonObject(), new PlannedStep("spotify_play_pause", new JsonObject()))], S());
        if (Regex.IsMatch(n, @"^(?:riprendi|fai ripartire|riparti con|play|metti play|continua)" + what + "$"))
            return new(IntentKind.MediaToggle, [new("spotify_play", new JsonObject(), new PlannedStep("spotify_play_pause", new JsonObject()))], S());
        if (Regex.IsMatch(n, @"^(?:(?:metti|vai al(?:la)?|passa al(?:la)?)\s+)?(?:prossima|successiva|prossimo|successivo)(?:\s+(?:canzone|traccia|brano|pezzo))?$|^(?:canzone|traccia|brano|pezzo) successiv[oa]$|^(?:salta|skippa)(?:\s+(?:questa|questo))?" + what + "$|^next$"))
            return new(IntentKind.MediaNext, [new("spotify_next_track", new JsonObject())], S());
        if (Regex.IsMatch(n, @"^(?:(?:metti|torna al(?:la)?|vai al(?:la)?)\s+)?(?:precedente)(?:\s+(?:canzone|traccia|brano|pezzo))?$|^(?:canzone|traccia|brano|pezzo) precedente$|^torna indietro di (?:una canzone|un brano)$"))
            return new(IntentKind.MediaPrevious, [new("spotify_previous_track", new JsonObject())], S());
        return null;
    }

    // ------------------------------------------------------------------ lights, plugs, now playing

    private const string LightWords = @"(?:luc[ei]|lampad\w*|plafonier\w*|abat jour|lampadar\w*|faretti|striscia(?: led)?|strisce led|led)";
    private const string PlugWords = @"(?:presa|prese|ciabatta|ventilatore|stufett\w*|deumidificatore|umidificatore)";
    private const string Of = @"(?:del|della|dello|dell|dei|degli|delle|di|in|nel|nella|nello|sul|sulla)";

    /// <summary>
    /// "accendi la luce del salotto", "spegni tutte le luci", "luce della cucina al 30%", "che canzone è?". Only with a
    /// word of a light or a plug, so "accendi Spotify" still opens the app. A device the PC doesn't know goes to the AI
    /// (it can list the devices and ask), see <see cref="IntentPlan.AiIfNotFound"/>.
    /// </summary>
    private static IntentPlan? SmartHome(string t)
    {
        var n = Norm(t);
        if (Regex.IsMatch(n, @"^(?:che (?:canzone|brano|pezzo|musica) (?:e|e questa|e questo|sta (?:suonando|andando)|stai suonando)|cosa (?:sta suonando|stai suonando|sto ascoltando|sta andando su spotify)|chi canta(?: questa canzone)?|come si chiama questa canzone)$"))
            return new(IntentKind.NowPlaying, [new("spotify_now_playing", new JsonObject())], S());

        // "in casa"/"a casa" is required, so "che temperatura ha la CPU" still goes to the PC sensors.
        if (Regex.IsMatch(n, @"^(?:(?:dimmi|sai dirmi|mi dici)\s+)?(?:che|quale|quanta|la)?\s*temperatura\s+(?:c e|ce|fa|abbiamo|ho|c e adesso)?\s*(?:in|a|di|della|dentro)\s+casa$|^quanti gradi\s+(?:ci sono|fa|abbiamo|ho|ci sono adesso)\s+(?:in|a|dentro)\s+casa$|^(?:quanto )?(?:fa )?caldo o freddo in casa$"))
            return new(IntentKind.HomeTemperature, [new("read_smart_life", new JsonObject())], S());

        var m = Regex.Match(n, @"^(?<v>accendi|accendimi|spegni|spegnimi|riaccendi)\s+(?<all>tutte le\s+|tutti i\s+|tutte\s+)?(?:(?:la|le|il|lo|i|gli|l)\s+)?(?<w>" + LightWords + "|" + PlugWords + @")(?:\s+(?<x>.{1,40}))?$");
        if (m.Success && (m.Groups["all"].Success && !m.Groups["x"].Success ? (Regex.IsMatch(m.Groups["w"].Value, "^luc") ? "luci" : null) : Device(m.Groups["w"].Value, m.Groups["x"].Value)) is { } device)
        {
            var on = !m.Groups["v"].Value.StartsWith("spegn", StringComparison.Ordinal);
            return new(IntentKind.SmartPower, [new("set_smart_device_power", A(("device", device), ("on", on)))], S(("device", device), ("state", on ? "on" : "off"))) { AiIfNotFound = true };
        }

        m = Regex.Match(n, @"^(?:(?:metti|imposta|porta|regola|abbassa|alza|setta)\s+)?(?:(?:la|le|il|lo|i|gli|l)\s+)?(?<w>" + LightWords + @")(?:\s+(?<x>.{1,40}?))?\s+(?:a|al|allo)\s+(?<n>\d{1,3}|[a-z]+)(?:\s*(?:per cento|percento|%))?$");
        if (m.Success && Number(m.Groups["n"].Value) is int level && level is >= 1 and <= 100 && Device(m.Groups["w"].Value, m.Groups["x"].Value) is { } dimmed)
            return new(IntentKind.SmartBrightness, [new("set_light_brightness", A(("device", dimmed), ("level", level)))], S(("device", dimmed), ("level", level.ToString(CultureInfo.InvariantCulture)))) { AiIfNotFound = true };
        return null;
    }

    // ------------------------------------------------------------------ fridge

    private const string Art = @"(?:(?:il|lo|la|i|gli|le|l|un|uno|una|del|dello|della|dei|degli|delle|quel|quella|quei|quelle|quello)\s+)?";

    /// <summary>"Fammi una lezione sulla fotosintesi": straight to the model on the PC, no online AI.</summary>
    private const string DealNoun = @"(?:(?:dei|degli|delle|un|uno|qualche|eventuali|i|gli|le)\s+)?(?:(?:buon[oi]|codic[ei]|coupon)(?:\s+(?:sconto|promozionali?|promo|coupon))?|(?<o>offerte|promozioni|sconti))";

    /// <summary>
    /// "cercami codici sconto per Temu", "sto comprando su AliExpress, ci sono coupon?": the PC looks for them itself.
    /// Without a shop's name the AI asks which one.
    /// </summary>
    private static IntentPlan? Deals(string t)
    {
        var lead = Regex.Match(t, @"^(?:sto\s+(?:comprando|acquistando|ordinando|facendo\s+(?:un\s+ordine|acquisti))|devo\s+(?:comprare|ordinare))\b[^,]{0,40}?\s+(?:su|da)\s+(?<s>[^,]{2,40}),\s*", O);
        var rest = lead.Success ? t[lead.Length..] : t;
        var m = Regex.Match(rest, @"^(?:(?:cerca|cercami|trova|trovami|dammi|hai|avresti|ci sono|c'è|mi servono|mi cerchi|mi trovi|esistono)\s+)?" + DealNoun +
                                  @"(?:\s+(?:o|e)\s+(?:le\s+|delle\s+)?(?:offerte|promozioni|sconti))?" +
                                  @"(?:\s+(?:attiv[ie]|valid[ie]|disponibil[ei]|in corso|di questo periodo|del momento))?" +
                                  @"(?:\s+(?:per|su|di|da|del sito|sul sito(?:\s+di)?)\s+(?<s>.{2,40}?))?" +
                                  @"(?:\s+(?:in questo periodo|adesso|oggi|ora))?$", O);
        if (!m.Success) return null;
        var shop = m.Groups["s"].Success ? m.Groups["s"].Value : lead.Success ? lead.Groups["s"].Value : "";
        shop = Regex.Replace(shop.Trim(), @"\s+(?:in questo periodo|adesso|oggi|ora)$", "", O);
        if (shop.Length == 0 || shop.Split(' ').Length > 3 || shop.Contains(',')) return null;
        // "offerte di lavoro", "offerte per i voli": not a shop.
        if (Regex.IsMatch(Norm(shop), @"^(?:lavoro|voli|volo|treni|hotel|un|una|uno|il|lo|la|i|gli|le|questo|quest\w*)\b")) return null;
        return new(IntentKind.Deals, [new("find_discounts", A(("shop", shop)))], S(("shop", shop)));
    }

    private static IntentPlan? Lesson(string t)
    {
        var m = Regex.Match(t, @"^(?:fammi|preparami|prepara|fai|crea|creami)\s+una\s+lezione\s+(?:(?:su|sul|sullo|sulla|sui|sugli|sulle|di)\s+|sull'\s*)(?<s>[^,;]{2,200})$", O);
        if (!m.Success) return null;
        var topic = m.Groups["s"].Value.Trim();
        // "su questo PDF", "sul documento del mutuo": the file has to be found first.
        if (Regex.IsMatch(Norm(topic), @"\b(?:quest[oaie]|document\w*|pdf|file)\b")) return null;
        return new(IntentKind.Lesson, [new("create_lesson", A(("topic", topic)))], S(("topic", topic)));
    }

    private static IntentPlan? Fridge(string t)
    {
        var n = Norm(t);
        if (Regex.IsMatch(n, @"^(?:(?:dimmi|sai dirmi|mi dici|fammi sapere)\s+)?(?:che cosa|cosa|che|quale cibo|quali cibi|cos)\s+(?:mi\s+)?(?:scade|scadra|scadono|scadranno)\s+(?:per primo|per prima|prima|per primi|presto|a breve)(?:\s+(?:nel|in)\s+frigo(?:rifero)?)?$")
            || Regex.IsMatch(n, @"^(?:(?:dimmi|sai dirmi|mi dici)\s+)?(?:che cosa|cosa|che|cos)\s+(?:c e|ce|ho|abbiamo|e rimasto|resta)\s+(?:nel|in)\s+frigo(?:rifero)?$")
            || Regex.IsMatch(n, @"^(?:che cosa|cosa|cos|c e qualcosa(?: che)?|qualcosa)\s+(?:sta|stanno)\s+per\s+scadere(?:\s+(?:nel|in)\s+frigo(?:rifero)?)?$")
            || Regex.IsMatch(n, @"^(?:(?:dimmi|leggimi|fammi sentire)\s+)?(?:le\s+)?scadenze\s+(?:del|nel|in)\s+frigo(?:rifero)?$")
            || Regex.IsMatch(n, @"^(?:cosa|che cosa|cos)\s+(?:scade|scadra)\s+(?:oggi|domani)$"))
        {
            var days = Regex.IsMatch(n, @"per scadere|presto|a breve") ? "3" : Regex.IsMatch(n, @"oggi$") ? "0" : Regex.IsMatch(n, @"domani$") ? "1" : null;
            return new(IntentKind.FridgeList, [new("list_fridge", days is null ? new JsonObject() : A(("within_days", int.Parse(days, CultureInfo.InvariantCulture))))], S(("days", days)));
        }

        // "ho finito il latte", "abbiamo finito le uova", "il latte è finito", "non c'è più lo yogurt", "togli/cancella il latte dal frigo".
        // Without "frigo" the words could be anything ("ho finito il capitolo"): when no such food is in the list the
        // request goes to the AI instead (AiIfNotFound).
        string? item = null;
        var inFridge = false;
        Match m;
        if ((m = Regex.Match(n, @"^(?:ho|abbiamo|hanno|ha)\s+(?:finito|mangiato tutt[oaie]|buttato(?: via)?|consumato)\s+" + Art + @"(?<x>.{2,40}?)(?:\s+(?<f>(?:nel|del|dal|in)\s+frigo(?:rifero)?))?$")).Success
            || (m = Regex.Match(n, @"^" + Art + @"(?<x>.{2,40}?)\s+(?:e|sono|e gia|sono gia)\s+(?:finit[oaie]|scadut[oaie] e (?:l ho|li ho|le ho|la ho) buttat[oaie])$")).Success
            || (m = Regex.Match(n, @"^(?:non\s+(?:c e|ce|ci sono)\s+piu|e finito|sono finit[ie]|e finita)\s+" + Art + @"(?<x>.{2,40}?)(?:\s+(?<f>(?:nel|in)\s+frigo(?:rifero)?))?$")).Success
            || (m = Regex.Match(n, @"^(?:togli|toglimi|cancella|elimina|rimuovi|leva)\s+" + Art + @"(?<x>.{2,40}?)\s+(?<f>(?:dal|dalla lista del|dalle scadenze del)\s+frigo(?:rifero)?|dalle scadenze|dalla lista delle scadenze)$")).Success)
        {
            item = m.Groups["x"].Value.Trim();
            inFridge = m.Groups["f"].Success;
        }
        if (item is null || Regex.IsMatch(item, @"\b(?:di|che|e|perche|quando|se|per|lavoro|compiti|libro|film|serie|gioco|partita|capitolo|esame|turno)\b")) return null;
        return new(IntentKind.FridgeRemove, [new("remove_fridge_item", A(("item", item)))], S(("item", item))) { AiIfNotFound = !inFridge };
    }

    /// <summary>
    /// The device as the smart home finds it: "luci" (all lights), a room or name after "del/della" ("salotto"), or the
    /// words as said ("lampada scrivania", "presa"). Null when the rest is not a place or a name (a question, an order).
    /// </summary>
    private static string? Device(string word, string rest)
    {
        rest = rest.Trim();
        if (rest.Length == 0) return Regex.IsMatch(word, @"^luc[ei]$") ? (word == "luci" ? "luci" : "luce") : word;
        if (Regex.IsMatch(rest, @"\b(?:e|poi|perche|quando|se|che|tra|fra|alle|per)\b")) return null; // "accendi la luce e apri…", "tra 10 minuti": the AI
        var place = Regex.Match(rest, "^" + Of + @"\s+(?:(?:la|le|il|lo|i|gli|l|mia|mio)\s+)?(?<p>.+)$");
        if (place.Success) return place.Groups["p"].Value.Trim();
        return (word + " " + rest).Trim();
    }

    // ------------------------------------------------------------------ web
    // ------------------------------------------------------------------ web

    private const string SearchVerb = @"(?:cerca|cercami|ricerca|fai una ricerca|fammi una ricerca|trova|trovami|googla|guarda)";

    /// <summary>"apri Chrome e cerca informazioni sugli ESP32" → open the search in Chrome + read the results.</summary>
    private static IntentPlan? CompoundBrowserSearch(string t)
    {
        var m = Regex.Match(t, @"^(?:apri|aprimi|avvia|lancia|vai su|usa)\s+(?<b>google chrome|chrome|microsoft edge|edge|firefox|il browser|browser)\s*(?:,\s*|\s+)(?:e\s+|ed\s+|poi\s+|e poi\s+|e quindi\s+)?" + SearchVerb + @"(?:\s+(?:su|in|con)\s+(?<e>google|youtube|bing|github))?\s+(?<q>.+)$", O);
        if (!m.Success) return null;
        var browser = Browsers[m.Groups["b"].Value.ToLowerInvariant()];
        var engine = m.Groups["e"].Success ? Engines[m.Groups["e"].Value] : "google";
        var q = Query(m.Groups["q"].Value);
        if (q.Length == 0) return null;
        return new(IntentKind.BrowserSearch,
            [new("search_browser", A(("query", q), ("engine", engine), ("browser", browser))), new("search_web", A(("query", q), ("engine", engine)))],
            S(("query", q), ("engine", EngineName(engine)), ("browser", m.Groups["b"].Value)));
    }

    private static readonly Dictionary<string, string> SignInSites = new(StringComparer.OrdinalIgnoreCase)
    {
        ["temu"] = "https://www.temu.com", ["ebay"] = "https://www.ebay.it", ["zalando"] = "https://www.zalando.it",
        ["booking"] = "https://www.booking.com", ["aliexpress"] = "https://it.aliexpress.com", ["subito"] = "https://www.subito.it",
    };

    /// <summary>"Accedi a mano (a Temu)": null when the request is not that; otherwise the address, or empty.</summary>
    public static string? ManualSignIn(string text)
    {
        var t = text.ToLowerInvariant().Replace('’', '\'').Trim().TrimEnd('.', '!', '?');
        var m = Regex.Match(t, @"^(?:aurora,? )?(?:(?:voglio|devo|fammi) )?(?:accedi|accedere|fai (?:l'|l )?accesso|fare (?:l'|l )?accesso|accesso|login)(?: a mano| manualmente)(?: (?:a|ad|al|su|in|con|per) (?<s>[a-z0-9.\-/: ]+))?$", O);
        if (!m.Success) m = Regex.Match(t, @"^(?:aurora,? )?(?:(?:voglio|devo|fammi) )?(?:accedi|accedere|fai (?:l'|l )?accesso|fare (?:l'|l )?accesso) (?:a|ad|al|su|in) (?<s>[a-z0-9.\-/: ]+?) (?:a mano|manualmente)$", O);
        if (!m.Success) return null;
        var site = m.Groups["s"].Value.Trim();
        if (site.Length == 0) return "";
        if (site == "google") return "https://accounts.google.com";
        if (KnownSites.TryGetValue(site, out var known) || SignInSites.TryGetValue(site, out known)) return known;
        if (site.Contains('.') && !site.Contains(' ')) return site;
        // Guessing an address could land on someone else's: search for it instead.
        return "https://duckduckgo.com/?q=" + Uri.EscapeDataString(site + " accedi");
    }

    /// <summary>"cerca … nel mio browser", "nel Chrome del computer": the user's browser, not Aurora's.</summary>
    public static bool WantsUsersBrowser(string text)
    {
        var t = Norm(text);
        return !Regex.IsMatch(t, @"\bnon (?:\w+ ){0,3}?(?:mio (?:browser|chrome)|(?:browser|chrome) (?:del|sul))", O)
            && Regex.IsMatch(t, @"\b(?:mio (?:browser|chrome)|(?:browser|chrome) (?:del|sul) (?:mio )?(?:pc|computer|fisso))\b", O);
    }

    private const string ThePc = @"(?:sul|al|nel) (?:mio )?(?:pc|computer)";

    /// <summary>"…e mandamelo sul PC": the result of a task is also wanted on the computer.</summary>
    public static bool WantsOnPc(string text) =>
        Regex.IsMatch(Norm(text), @"\b(?:mand\w+|invi[ae]\w*|apri\w*|aprir\w+|passa\w*|gira(?:mi|melo|mela)|metti(?:mi|melo|mela)) (?:[\w']+ ){0,3}?" + ThePc + @"\b", O);

    /// <summary>Only that ("mandamelo sul PC"), about what was just found.</summary>
    public static bool IsSendPageToPc(string text) => Regex.IsMatch(Norm(text).Trim().TrimEnd('.', '!', '?'),
        @"^(?:aurora,? )?(?:(?:ok|si|dai|allora|ora|adesso),? )?(?:mandamel[oaie]|inviamel[oaie]|passamel[oaie]|aprimel[oaie]|aprimi(?:l[oa])?|april[oaie]|apri|mandami|inviami|manda|mettimel[oa])" +
        @"(?: (?:(?:la|quella) pagina|il link|quel link|il risultato|quello|quella))? " + ThePc + @"$", O);

    private static IntentPlan? OfficialSite(string t)
    {
        var m = Regex.Match(t, @"^(?:trova|trovami|cerca|cercami|apri|aprimi|vai (?:su|al)|portami (?:su|al)|mostrami|qual e|qual è|dimmi)\s+(?:il\s+|l')?sito\s+(?:web\s+|internet\s+)?(?:ufficiale\s+)?(?:di|del|della|dello|dell'|degli|delle|dei)\s*(?<x>.+)$", O);
        if (!m.Success) m = Regex.Match(t, @"^(?:trova|apri|vai su)\s+(?<x>.+?)\s+sito\s+ufficiale$", O);
        if (!m.Success) return null;
        var subject = Query(m.Groups["x"].Value);
        if (subject.Length == 0) return null;
        var domainHint = Regex.Replace(Norm(subject), @"[^a-z0-9]", "");
        return new(IntentKind.OfficialSite,
            [new("search_web", A(("query", subject + " sito ufficiale"))), new("open_search_result", A(("prefer", domainHint)))],
            S(("query", subject), ("site", subject)));
    }

    private static IntentPlan? OpenUrl(string t)
    {
        var m = Regex.Match(t, @"^(?:apri|aprimi|vai su|vai a|visita|portami su|carica)\s+(?:il sito\s+|la pagina\s+)?(?<u>(?:https?://)?(?:[\w-]+\.)+(?:com|it|org|net|io|dev|cc|edu|gov|eu|co|tv|app|ai|me|info)(?:/\S*)?)$", O);
        if (!m.Success)
        {
            // "apri il sito di YouTube" / "apri YouTube" when it is a well-known site (fallback only if no app is installed: see OpenOrFocus).
            var s = Regex.Match(t, @"^(?:apri|aprimi|vai su|portami su)\s+(?:il\s+)?sito\s+(?:di\s+|del\s+|della\s+)?(?<s>.+)$", O);
            if (s.Success && KnownSites.TryGetValue(Query(s.Groups["s"].Value), out var known))
                return new(IntentKind.OpenSite, [new("open_url", A(("url", known)))], S(("site", Query(s.Groups["s"].Value))));
            return null;
        }
        var url = m.Groups["u"].Value;
        if (!url.StartsWith("http", StringComparison.OrdinalIgnoreCase)) url = "https://" + url;
        return new(IntentKind.OpenSite, [new("open_url", A(("url", url)))], S(("site", m.Groups["u"].Value)));
    }

    private static IntentPlan? Search(string t)
    {
        // "cerca su Google dei tutorial su KiCad" / "cerca su YouTube …" → the user asked for that engine: open it, and read the results.
        var m = Regex.Match(t, "^" + SearchVerb + @"(?:\s+(?:qualcosa|informazioni|info))?\s+(?:su|in|con|nel|sul|via)\s+(?<e>google|youtube|bing|github|duckduckgo|internet|web|rete)\s+(?<q>.+)$", O);
        if (!m.Success) m = Regex.Match(t, "^" + SearchVerb + @"\s+(?<q>.+?)\s+(?:su|in|con|nel|sul)\s+(?<e>google|youtube|bing|github|duckduckgo|internet)$", O);
        if (m.Success)
        {
            var engine = Engines[m.Groups["e"].Value];
            var q = Query(m.Groups["q"].Value);
            if (q.Length == 0) return null;
            var explicitEngine = m.Groups["e"].Value.ToLowerInvariant() is "google" or "youtube" or "bing" or "github" or "duckduckgo";
            return explicitEngine
                ? new(IntentKind.BrowserSearch, [new("search_browser", A(("query", q), ("engine", engine))), new("search_web", A(("query", q), ("engine", engine)))], S(("query", q), ("engine", EngineName(engine))))
                : null; // "cerca su internet …": a question to answer, the AI researches it (research_web)
        }
        // "cerca i migliori tutorial su KiCad": the user wants an answer, not a list of titles. The AI reads the top
        // pages (research_web) and answers with what they say; a local reply could only read out the result titles.
        return null;
    }

    private static string EngineName(string engine) => engine switch
    {
        "youtube" => "YouTube", "bing" => "Bing", "github" => "GitHub", "duckduckgo" => "DuckDuckGo", _ => "Google",
    };

    /// <summary>"dei tutorial su KiCad" → "tutorial su KiCad", "informazioni sugli ESP32" → "ESP32".</summary>
    public static string Query(string q)
    {
        q = q.Trim().Trim('"', '\'', '«', '»').Trim();
        string prev;
        do
        {
            prev = q;
            q = Regex.Replace(q, @"^(?:per favore\s+)?(?:dei|degli|delle|del|della|dello|i|gli|le|il|lo|la|l'|un|uno|una|qualche|alcuni|alcune|cosa sia|che cos'è|che cosa è)\s+", "", O);
            q = Regex.Replace(q, @"^(?:informazioni|info|notizie|dettagli|qualcosa)\s+(?:su|sul|sulla|sullo|sull'|sui|sugli|sulle|riguardo(?:\s+a)?|per|di)\s*", "", O);
            q = Regex.Replace(q, @"\s+(?:per favore|grazie|su internet|sul web|online|in rete)$", "", O);
        } while (q != prev);
        return q.Trim().TrimEnd('.', '!', '?', ',');
    }

    // ------------------------------------------------------------------ apps & windows

    private const string Article = @"(?:(?:l'|la |il |lo |le |i |gli |un |una |uno )?(?:app(?:licazione)?|programma|software|client)\s+(?:di\s+|del\s+|della\s+)?|l'|la |il |lo |le |i |gli |un |una |uno )?";

    private static IntentPlan? WindowCommand(string t)
    {
        var m = Regex.Match(t, @"^(?:riduci a icona|minimizza|nascondi|riducimi)\s+" + Article + @"(?<a>.+)$", O);
        if (m.Success && App(m.Groups["a"].Value) is { } a1)
            return new(IntentKind.MinimizeWindow, [new("manage_window", A(("application", a1), ("command", "minimize")))], S(("app", Display(a1))));
        m = Regex.Match(t, @"^(?:massimizza|ingrandisci|metti a (?:tutto )?schermo(?: intero)?|allarga)\s+" + Article + @"(?<a>.+)$", O);
        if (m.Success && App(m.Groups["a"].Value) is { } a2)
            return new(IntentKind.MaximizeWindow, [new("manage_window", A(("application", a2), ("command", "maximize")))], S(("app", Display(a2))));
        m = Regex.Match(t, @"^(?:chiudi|chiudimi|termina|esci da|chiudere)\s+" + Article + @"(?<a>.+)$", O);
        if (m.Success && App(m.Groups["a"].Value) is { } a3 && !Regex.IsMatch(Norm(a3), @"^(?:tutto|tutte|tutti|la finestra|questa|questo|quello)$"))
            return new(IntentKind.CloseApp, [new("close_application", A(("application", a3)))], S(("app", Display(a3))));
        return null;
    }

    private static IntentPlan? OpenOrFocus(string t)
    {
        var m = Regex.Match(t, @"^(?<v>apri|aprimi|apra|riapri|avvia|avviami|avvii|lancia|lanciami|esegui|fai partire|accendi|metti su|vai su|passa a|torna su|torna a|mostrami|fammi vedere|porta in primo piano|metti in primo piano|portami su)\s+" + Article + @"(?<a>.+)$", O);
        if (!m.Success) return null;
        var target = m.Groups["a"].Value.Trim();
        string? remainder = null;
        var split = Regex.Match(target, @"^(?<app>.+?)\s*(?:,\s*|\s+)(?:e|ed|poi|e poi|e quindi|dopodiché)\s+(?<rest>.+)$", O);
        if (split.Success) { target = split.Groups["app"].Value; remainder = split.Groups["rest"].Value.Trim(); }
        var app = App(target);
        if (app is null) return null;
        if (Regex.IsMatch(Norm(app), @"^(?:cartella|file|documento|foto|impostazioni di|pagina)\b")) return null;

        var focusOnly = Regex.IsMatch(m.Groups["v"].Value, @"^(?:passa a|torna su|torna a|porta in primo piano|metti in primo piano|mostrami|fammi vedere)$", O);
        var normalized = Norm(app);
        if (normalized is "whatsapp")
            return new(IntentKind.OpenApp, [new("whatsapp_open", new JsonObject())], S(("app", "WhatsApp")), remainder);

        var site = KnownSites.TryGetValue(normalized, out var url) ? new PlannedStep("open_url", A(("url", url))) : null;
        var step = focusOnly
            ? new PlannedStep("manage_window", A(("application", app), ("command", "focus")), new PlannedStep("launch_application", A(("application", app)), site))
            : new PlannedStep("launch_application", A(("application", app)), site);
        // "e cerca …" after a browser is the compound search handled above; any other remainder goes to the AI.
        if (remainder is not null && Route(remainder) is { Steps.Count: > 0 } follow && follow.Remainder is null && follow.Missing is null && follow.Kind != IntentKind.OpenApp)
            return new(follow.Kind, [step, .. follow.Steps], MergeSlots(S(("app", Display(app))), follow.Slots));
        return new(focusOnly ? IntentKind.FocusApp : IntentKind.OpenApp, [step], S(("app", Display(app))), remainder);
    }

    private static Slots MergeSlots(Slots a, Slots b)
    {
        var s = new Slots();
        foreach (var (k, v) in a) s[k] = v;
        foreach (var (k, v) in b) s[k] = v;
        return s;
    }

    /// <summary>An application name: 1–4 words, no verbs or questions in it.</summary>
    private static string? App(string raw)
    {
        var a = raw.Trim().Trim('"', '\'', '«', '»').TrimEnd('.', '!', '?', ',').Trim();
        a = Regex.Replace(a, @"\s+(?:per favore|grazie|subito|adesso|ora|sul pc|sul computer|nel pc)$", "", O);
        a = Regex.Replace(a, @"^(?:l'|la |il |lo |le |i |gli )", "", O);
        if (a.Length is 0 or > 60) return null;
        var words = a.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length > 4) return null;
        if (Regex.IsMatch(Norm(a), @"\b(?:cerca|trova|scrivi|manda|controlla|leggi|dimmi|come|perche|quando|cosa|che)\b")) return null;
        return a;
    }

    private static readonly Dictionary<string, string> DisplayNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["chrome"] = "Chrome", ["google chrome"] = "Chrome", ["whatsapp"] = "WhatsApp", ["discord"] = "Discord", ["spotify"] = "Spotify",
        ["steam"] = "Steam", ["edge"] = "Edge", ["firefox"] = "Firefox", ["kicad"] = "KiCad", ["vscode"] = "Visual Studio Code", ["vs code"] = "Visual Studio Code",
        ["youtube"] = "YouTube", ["telegram"] = "Telegram", ["obs"] = "OBS", ["arduino"] = "Arduino IDE", ["word"] = "Word", ["excel"] = "Excel",
        ["blocco note"] = "Blocco note", ["notepad"] = "Blocco note", ["calcolatrice"] = "Calcolatrice", ["esplora file"] = "Esplora file",
    };

    public static string Display(string app) =>
        DisplayNames.TryGetValue(app.Trim(), out var d) ? d : app.Length > 0 && char.IsLower(app[0]) ? char.ToUpperInvariant(app[0]) + app[1..] : app;

    // ------------------------------------------------------------------ messaging

    private const string Messenger = @"(?:\s+(?:su|con|via|tramite|in)\s+whatsapp)?";

    private static IntentPlan? Messaging(string t)
    {
        var to = @"(?<to>[\p{L}][\p{L}'.]*(?:\s+[\p{L}][\p{L}'.]*){0,3}?)";
        var m = Regex.Match(t, @"^(?:scrivi|scrivimi|manda|invia|mandagli|mandale|scrivigli|scrivile)(?:\s+un\s+(?:messaggio|whatsapp|messaggino|sms))?" + Messenger + @"\s+a\s+" + to + Messenger
            + @"\s*(?:che|dicendo(?:gli|le)? che|per dir(?:gli|le) che|con scritto|scrivendo|:|,)\s*(?<msg>.+)$", O);
        if (!m.Success) m = Regex.Match(t, @"^(?:di|dì|dici|digli|dille)\s+a\s+" + to + Messenger + @"\s+che\s+(?<msg>.+)$", O);
        if (m.Success)
        {
            var contact = m.Groups["to"].Value.Trim();
            if (Regex.IsMatch(Norm(contact), @"^(?:me|mia|mio|whatsapp)$")) return null;
            var message = Message(m.Groups["msg"].Value);
            if (message.Length == 0) return null;
            return new(IntentKind.SendMessage, [new("whatsapp_send_message", A(("contact", contact), ("message", message)))], S(("contact", contact), ("message", message)));
        }
        // Recipient without text: "manda un messaggio a Marco su WhatsApp".
        m = Regex.Match(t, @"^(?:scrivi|manda|invia)(?:\s+un\s+(?:messaggio|whatsapp))?" + Messenger + @"\s+a\s+" + to + Messenger + "$", O);
        if (m.Success && !Regex.IsMatch(Norm(m.Groups["to"].Value), @"^(?:me|whatsapp)$"))
        {
            var contact = m.Groups["to"].Value.Trim();
            return new(IntentKind.OpenMessaging, [new("whatsapp_open", new JsonObject())], S(("contact", contact), ("app", "WhatsApp")), Missing: "message");
        }
        // "Mandami un messaggio su WhatsApp", "scrivi un messaggio su WhatsApp": no recipient.
        if (Regex.IsMatch(t, @"^(?:manda|mandami|invia|inviami|scrivi|scrivimi)\s+un\s+(?:messaggio|whatsapp|messaggino)" + Messenger + "$", O))
            return new(IntentKind.OpenMessaging, [new("whatsapp_open", new JsonObject())], S(("app", "WhatsApp")), Missing: "contact");
        return null;
    }

    /// <summary>"che arrivo tra dieci minuti" → "Arrivo tra dieci minuti".</summary>
    public static string Message(string raw)
    {
        var s = raw.Trim().Trim('"', '«', '»', '\'').Trim();
        if (s.Length == 0) return s;
        return char.ToUpper(s[0], CultureInfo.GetCultureInfo("it-IT")) + s[1..];
    }

    // ------------------------------------------------------------------ helpers

    /// <summary>Lowercase, no accents, no punctuation (apostrophes become spaces).</summary>
    public static string Norm(string s)
    {
        var d = s.ToLowerInvariant().Normalize(System.Text.NormalizationForm.FormD);
        var sb = new System.Text.StringBuilder(d.Length);
        foreach (var c in d)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            sb.Append(char.IsLetterOrDigit(c) || c == '%' ? c : ' ');
        }
        return Regex.Replace(sb.ToString(), @"\s+", " ").Trim();
    }

    /// <summary>Formal register ("potrebbe", "Lei", "cortesemente") or casual ("ehi", "dai", slang): used to pick the tone of the reply.</summary>
    public static Tone DetectTone(string text)
    {
        var n = Norm(text);
        if (Regex.IsMatch(n, @"\b(?:potrebbe|cortesemente|gentilmente|la prego|le chiedo|vorrebbe)\b")) return Tone.Formal;
        if (Regex.IsMatch(n, @"\b(?:ehi|dai|bella|raga|fratello|zio|vai|daje|figo)\b")) return Tone.Casual;
        return Tone.Neutral;
    }
}
