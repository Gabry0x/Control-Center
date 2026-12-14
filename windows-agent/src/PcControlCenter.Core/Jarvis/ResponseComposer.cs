using System.Text.RegularExpressions;

namespace PcControlCenter.Core.Jarvis;

/// <summary>Situations for which JARVIS speaks a short, locally generated line (no AI call).</summary>
public enum Situation
{
    Wake, FollowUp, StillThere, Standby, Ack, Thanks, Greeting, Goodbye, HowAreYou,
    AppOpened, AppFocused, AppAlreadyOpen, AppClosed, AppNotFound, AppNotVerified,
    SearchStarted, SearchResults, TopResult, SearchNoResults, SiteOpened,
    VolumeSet, VolumeChanged, Muted, Unmuted, MediaPaused, MediaNext, MediaPrevious, MediaToggled,
    WindowDone, MessageDraft, MessageSent, MessageCancelled, AskRecipient, AskMessage, ConfirmQuestion,
    Working, Failure, NotUnderstood, Cancelled, Interrupted, Denied, AiUnavailable, Time, Date, Done,
}

/// <summary>Tone of the exchange, inferred from what the user said (formal requests get fewer jokes).</summary>
public enum Tone { Neutral, Casual, Formal }

/// <summary>Values used to fill a template: {app}, {query}, {count}, {contact}, {message}, {reason}, {level}, {time}, {date}, {first}, {site}.</summary>
public sealed class Slots : Dictionary<string, string>
{
    public Slots() : base(StringComparer.OrdinalIgnoreCase) { }
    public static Slots Of(params (string Key, string? Value)[] values)
    {
        var s = new Slots();
        foreach (var (k, v) in values) if (!string.IsNullOrWhiteSpace(v)) s[k] = v!;
        return s;
    }
}

/// <summary>
/// JARVIS's spoken style for routine events. Lines are composed from small banks of openers, cores and tails, so the
/// same situation yields many different sentences; the choice is weighted, not uniform:
///  - every phrase and every part used recently is penalized (the last few are excluded outright), and frequently used
///    ones are penalized in proportion to their use count;
///  - parts are tagged by time of day, tone and session length, so "Buonasera" is never said at 9 a.m. and a formal
///    request does not get an ironic remark;
///  - a template is only eligible when all its slots are known, so a failure is never described with a success line.
/// The randomness only picks among wordings: what is said (success, failure, the missing detail) is decided by the caller.
/// </summary>
public sealed class ResponseComposer
{
    private readonly Random _random;
    private readonly Func<DateTimeOffset> _now;
    private readonly object _lock = new();
    private readonly LinkedList<string> _recent = new();          // most recent first: full lines and parts
    private readonly Dictionary<string, int> _uses = new(StringComparer.Ordinal);
    private int _interactions;
    private DateTimeOffset _lastWake = DateTimeOffset.MinValue;
    private DateOnly _wakeDay;
    private int _wakesToday;
    private int _sinceIrony = 99;

    /// <summary>How many recent lines/parts are remembered (and penalized).</summary>
    public int Memory { get; init; } = 40;
    /// <summary>Lines used within the last N picks of the same situation are never repeated.</summary>
    public int HardWindow { get; init; } = 4;
    /// <summary>0–50: how often a light ironic remark may be added to casual exchanges.</summary>
    public int Irony { get; set; } = 15;

    public ResponseComposer(Random? random = null, Func<DateTimeOffset>? now = null)
    {
        _random = random ?? new Random();
        _now = now ?? (() => DateTimeOffset.Now);
    }

    /// <summary>Recently spoken lines (for the AI prompt, so generated answers avoid them too).</summary>
    public IReadOnlyList<string> RecentLines(int max = 8)
    {
        lock (_lock) return _recent.Where(l => l.StartsWith("L:", StringComparison.Ordinal)).Take(max).Select(l => l[2..]).ToList();
    }

    public void NoteInteraction() { lock (_lock) _interactions++; }

    /// <summary>Remembers a line spoken by someone else (the AI), so local lines do not echo it.</summary>
    public void NoteSpoken(string line)
    {
        if (string.IsNullOrWhiteSpace(line)) return;
        lock (_lock) Push("L:" + Key(line));
    }

    /// <summary>A sentence for <paramref name="situation"/>. Never empty; deterministic for a seeded Random.</summary>
    public string Say(Situation situation, Slots? slots = null, Tone tone = Tone.Neutral)
    {
        slots ??= new Slots();
        lock (_lock)
        {
            var ctx = Context(situation, tone);
            if (situation == Situation.Wake) RegisterWake();
            var bank = Banks.For(situation);
            string line;
            if (bank.Templates.Count > 0 && (bank.Openers.Count == 0 || _random.NextDouble() < bank.TemplateShare))
                line = Fill(Pick(bank.Templates, ctx, slots, "T:" + situation), slots);
            else
            {
                var opener = bank.Openers.Count > 0 ? Fill(Pick(bank.Openers, ctx, slots, "O:" + situation), slots) : "";
                var core = bank.Cores.Count > 0 ? Fill(Pick(bank.Cores, ctx, slots, "C:" + situation), slots) : "";
                line = Join(opener, core);
            }
            line = MaybeIrony(situation, tone, ctx, line);
            Push("L:" + Key(line));
            _interactions++;
            return Polish(line);
        }
    }

    // ------------------------------------------------------------------ selection

    private sealed record Ctx(string Period, Tone Tone, bool FirstWakeToday, bool QuickReturn, bool LongSession);

    private Ctx Context(Situation s, Tone tone)
    {
        var now = _now();
        var period = now.Hour switch { >= 5 and < 12 => "morning", >= 12 and < 18 => "afternoon", >= 18 and < 23 => "evening", _ => "night" };
        var today = DateOnly.FromDateTime(now.DateTime);
        var first = s == Situation.Wake && (_wakeDay != today || _wakesToday == 0);
        var quick = s == Situation.Wake && now - _lastWake < TimeSpan.FromMinutes(3);
        return new Ctx(period, tone, first, quick, _interactions > 12);
    }

    private void RegisterWake()
    {
        var now = _now();
        var today = DateOnly.FromDateTime(now.DateTime);
        if (_wakeDay != today) { _wakeDay = today; _wakesToday = 0; }
        _wakesToday++;
        _lastWake = now;
    }

    private Phrase Pick(IReadOnlyList<Phrase> phrases, Ctx ctx, Slots slots, string group)
    {
        var eligible = phrases.Where(p => Fits(p, ctx) && p.Needs.All(slots.ContainsKey)).ToList();
        if (eligible.Count == 0) eligible = phrases.Where(p => p.Needs.All(slots.ContainsKey)).ToList();
        if (eligible.Count == 0) eligible = phrases.ToList();

        // Hard exclusion of the parts used in the last picks of this group (when there is an alternative).
        var recentInGroup = _recent.Where(r => r.StartsWith(group + "|", StringComparison.Ordinal)).Take(Math.Min(HardWindow, Math.Max(0, eligible.Count - 1)))
            .Select(r => r[(group.Length + 1)..]).ToHashSet(StringComparer.Ordinal);
        var pool = eligible.Where(p => !recentInGroup.Contains(p.Text)).ToList();
        if (pool.Count == 0) pool = eligible;

        var weights = pool.Select(p => Weight(p, ctx, group)).ToArray();
        var total = weights.Sum();
        var roll = _random.NextDouble() * total;
        var chosen = pool[^1];
        for (var i = 0; i < pool.Count; i++) { roll -= weights[i]; if (roll <= 0) { chosen = pool[i]; break; } }

        Push(group + "|" + chosen.Text);
        _uses[group + "|" + chosen.Text] = _uses.GetValueOrDefault(group + "|" + chosen.Text) + 1;
        return chosen;
    }

    private double Weight(Phrase p, Ctx ctx, string group)
    {
        var w = p.Weight;
        var key = group + "|" + p.Text;
        var uses = _uses.GetValueOrDefault(key);
        w /= 1 + 0.6 * uses;                                                    // frequency penalty
        var position = 0;
        foreach (var r in _recent)                                              // recency penalty, fading with distance
        {
            if (r == key) { w *= 0.15 + 0.85 * Math.Min(1, position / (double)Memory); break; }
            position++;
        }
        if (p.Tags.Contains(ctx.Period)) w *= 2.2;                             // time-of-day phrasing preferred when it fits
        if (ctx.FirstWakeToday && p.Tags.Contains("first")) w *= 3;
        if (ctx.QuickReturn && p.Tags.Contains("again")) w *= 3;
        if (ctx.Tone == Tone.Formal && p.Tags.Contains("formal")) w *= 2;
        if (ctx.Tone == Tone.Casual && p.Tags.Contains("casual")) w *= 1.8;
        return Math.Max(w, 0.0001);
    }

    private static bool Fits(Phrase p, Ctx ctx)
    {
        string[] periods = ["morning", "afternoon", "evening", "night"];
        if (p.Tags.Any(t => periods.Contains(t)) && !p.Tags.Contains(ctx.Period)) return false;
        if (p.Tags.Contains("first") && !ctx.FirstWakeToday) return false;
        if (p.Tags.Contains("again") && !ctx.QuickReturn) return false;
        if (p.Tags.Contains("casual") && ctx.Tone == Tone.Formal) return false;
        if (p.Tags.Contains("long") && !ctx.LongSession) return false;
        return true;
    }

    private string MaybeIrony(Situation s, Tone tone, Ctx ctx, string line)
    {
        _sinceIrony++;
        if (Irony <= 0 || tone == Tone.Formal || _sinceIrony < 6) return line;
        if (s is not (Situation.AppOpened or Situation.Thanks or Situation.SearchStarted or Situation.Done or Situation.VolumeChanged or Situation.StillThere)) return line;
        if (_random.Next(100) >= Irony) return line;
        var remarks = Banks.Irony.Where(r => r.Situations.Length == 0 || r.Situations.Contains(s)).Select(r => r.Phrase).ToList();
        if (remarks.Count == 0) return line;
        var remark = Pick(remarks, ctx, new Slots(), "I");
        _sinceIrony = 0;
        return Join(line, remark.Text);
    }

    // ------------------------------------------------------------------ text helpers

    private static readonly Regex SlotRegex = new(@"\{(\w+)\}", RegexOptions.Compiled);

    private static string Fill(Phrase p, Slots slots) => SlotRegex.Replace(p.Text, m => slots.TryGetValue(m.Groups[1].Value, out var v) ? v : "");

    private static string Join(string a, string b)
    {
        a = a.Trim(); b = b.Trim();
        if (a.Length == 0) return b;
        if (b.Length == 0) return a;
        if (!".!?,:".Contains(a[^1])) a += ".";
        return a + " " + char.ToUpperInvariant(b[0]) + b[1..];
    }

    private static string Polish(string s)
    {
        s = Regex.Replace(s, @"\s+", " ").Replace(" ,", ",").Replace(" .", ".").Trim();
        if (s.Length == 0) return "Eccomi.";
        s = char.ToUpperInvariant(s[0]) + s[1..];
        return ".!?".Contains(s[^1]) ? s : s + ".";
    }

    private static string Key(string line) => Regex.Replace(line.ToLowerInvariant(), @"[^\p{L}\p{N} ]", "").Trim();

    private void Push(string key)
    {
        _recent.AddFirst(key);
        while (_recent.Count > Memory * 3) _recent.RemoveLast();
    }
}

/// <summary>A wording. Tags: morning/afternoon/evening/night, first (first wake of the day), again (woken again within minutes), formal, casual, long (long session).</summary>
public sealed record Phrase(string Text, double Weight = 1, params string[] Tags)
{
    public IReadOnlyList<string> Needs { get; } = Regex.Matches(Text, @"\{(\w+)\}").Select(m => m.Groups[1].Value).ToList();
}

internal sealed record Bank(IReadOnlyList<Phrase> Templates, IReadOnlyList<Phrase> Openers, IReadOnlyList<Phrase> Cores, double TemplateShare = 0.5);

internal sealed record IronyRemark(Phrase Phrase, Situation[] Situations);

/// <summary>Italian phrase banks. Openers + cores combine, so each bank yields dozens of distinct lines.</summary>
internal static class Banks
{
    private static Phrase P(string text, params string[] tags) => new(text, 1, tags);
    private static Phrase W(double weight, string text, params string[] tags) => new(text, weight, tags);

    public static readonly IronyRemark[] Irony =
    [
        new(P("Nessun circuito è stato maltrattato nel processo"), [Situation.AppOpened, Situation.Done]),
        new(P("Più veloce di quanto ci metta tu a trovare il mouse"), [Situation.AppOpened]),
        new(P("Sono bravo con i compiti semplici, ma quelli complicati mi divertono di più"), [Situation.Done]),
        new(P("Lo metto nel curriculum"), [Situation.Thanks]),
        new(P("È il mio lavoro, ma apprezzo il pensiero"), [Situation.Thanks]),
        new(P("Le tue orecchie ringraziano"), [Situation.VolumeChanged]),
        new(P("Internet è grande, ma ci proviamo"), [Situation.SearchStarted]),
        new(P("Non sono andato da nessuna parte, tecnicamente non posso"), [Situation.StillThere]),
    ];

    private static readonly Dictionary<Situation, Bank> All = new()
    {
        [Situation.Wake] = new Bank(
            Templates:
            [
                P("Eccomi, ti ascolto"), P("Presente. Dimmi pure"), P("Sono operativo. Cosa ti serve?"), P("Ti ascolto, procedi"),
                P("Pronta. A cosa lavoriamo?"), P("Eccomi, cosa facciamo?"), P("Sempre a disposizione"), P("Dimmi tutto"),
                P("Buongiorno. Da cosa cominciamo?", "morning", "first"), P("Buongiorno, sono pronta", "morning"),
                P("Buon pomeriggio. Dimmi", "afternoon"), P("Buonasera. Ti ascolto", "evening"), P("Buonasera, cosa ti serve?", "evening", "first"),
                P("Ancora in piedi? Dimmi pure", "night", "casual"), P("Lavoro notturno, eh? Sono qui", "night", "casual"), P("Sono qui, anche a quest'ora", "night"),
                P("Di nuovo io. Cosa serve?", "again"), P("Bentornato. Proseguiamo?", "again"), P("Sì? Ti ascolto", "again"),
                P("A tua disposizione", "formal"), P("Prego, la ascolto", "formal"),
            ],
            Openers: [P("Eccomi"), P("Presente"), P("Sono qui"), P("Pronta"), P("Operativa"), P("Sì"), P("Ci sono"), P("Buongiorno", "morning"), P("Buonasera", "evening")],
            Cores: [P("dimmi pure"), P("ti ascolto"), P("cosa ti serve?"), P("a cosa lavoriamo?"), P("cosa facciamo?"), P("come posso aiutarti?"), P("vai pure"), P("di cosa hai bisogno?")],
            TemplateShare: 0.45),
        [Situation.FollowUp] = new Bank([], [], [P("Altro?"), P("Serve altro?"), P("Ti ascolto ancora"), P("Dimmi pure se serve altro"), P("Qualcos'altro?"), P("Sono qui se ti serve")]),
        [Situation.StillThere] = new Bank([P("Ci sei ancora?"), P("Sono ancora in ascolto"), P("Ti ascolto, quando vuoi"), P("Se ti serve qualcosa, sono qui"), P("Resto in attesa")], [], []),
        [Situation.Standby] = new Bank([P("Torno in standby"), P("Va bene, mi metto in attesa"), P("Ok, resto in ascolto della parola chiave"), P("Mi ritiro. Chiamami quando serve"), P("In standby. Basta chiamarmi"), P("Mi metto da parte")], [], []),
        [Situation.Ack] = new Bank([P("Va bene"), P("Ricevuto"), P("D'accordo"), P("Perfetto"), P("Intesi"), P("Bene"), P("Capito")], [], []),
        [Situation.Thanks] = new Bank([P("Figurati"), P("Di niente"), P("Quando vuoi"), P("Con piacere"), P("Nessun problema"), P("È un piacere"), P("Per così poco"), P("Dovere", "formal"), P("Si figuri", "formal")], [], []),
        [Situation.Greeting] = new Bank([P("Ciao. Dimmi pure"), P("Ciao, eccomi"), P("Buongiorno", "morning"), P("Buonasera", "evening"), P("Salve. Cosa ti serve?"), P("Ehi, ciao. Che si fa?", "casual")], [], []),
        [Situation.HowAreYou] = new Bank([P("Bene, grazie. Tu come stai?"), P("Tutto a posto, sono pronta. Cosa facciamo?"), P("Benissimo, il PC è tranquillo. E tu?"),
            P("Bene, grazie. Dimmi pure"), P("Sempre accesa e di buon umore. Che si fa?", "casual"), P("Tutto bene. Come posso aiutarti?")], [], []),
        [Situation.Goodbye] = new Bank([P("A dopo"), P("Alla prossima"), P("Ci sentiamo"), P("Buona serata", "evening"), P("Buona giornata", "morning"), P("Buona notte", "night"), P("Quando vuoi, sono qui")], [], []),

        [Situation.AppOpened] = new Bank(
            Templates: [P("{app} è pronto"), P("Fatto, ho aperto {app}"), P("Ecco {app}, puoi procedere"), P("{app} è stato avviato correttamente"), P("{app} è aperto"), P("Ho avviato {app}"), P("{app} è a schermo")],
            Openers: [P("Fatto"), P("Ecco"), P("Ok"), P("Ci siamo"), W(0.5, "Subito")],
            Cores: [P("{app} è aperto"), P("{app} è pronto"), P("ho aperto {app}"), P("{app} è in primo piano")]),
        [Situation.AppFocused] = new Bank([P("{app} era già aperto, l'ho portato in primo piano"), P("Ecco {app}, era già aperto"), P("{app} è già in esecuzione: te l'ho messo davanti"), P("Ho riportato {app} in primo piano")], [], []),
        [Situation.AppAlreadyOpen] = new Bank([P("{app} è già aperto"), P("{app} è già in primo piano"), P("Già fatto: {app} è aperto"), P("{app} è già davanti a te")], [], []),
        [Situation.AppClosed] = new Bank([P("Ho chiuso {app}"), P("{app} è stato chiuso"), P("Fatto, {app} chiuso"), P("{app} non è più in esecuzione"), P("Chiuso {app}")], [], []),
        [Situation.AppNotFound] = new Bank(
            [P("Non trovo {app} su questo PC. Ho controllato menu Start, desktop, registro e app dello Store"),
             P("{app} non risulta installato: non è nel menu Start, tra le app dello Store né nel registro"),
             P("Non riesco a trovare {app}. Se è installato in una cartella particolare, aggiungilo come alias nelle impostazioni Applicazioni"),
             P("Di {app} non c'è traccia sul PC. Vuoi che lo cerchi sul web?")], [], []),
        [Situation.AppNotVerified] = new Bank([P("Ho avviato {app}, ma non vedo ancora la sua finestra"), P("{app} è in avvio, la finestra non è ancora comparsa"), P("Ho lanciato {app}; potrebbe metterci qualche secondo a comparire"), P("{app} sta partendo, ma la finestra non si è ancora vista")], [], []),

        [Situation.SearchStarted] = new Bank(
            [P("Ecco la ricerca per {query}"), P("Ho aperto i risultati per {query}"), P("Cerco {query}"), P("Ricerca avviata: {query}"), P("Ecco cosa c'è su {query}"), P("Ho cercato {query} su {engine}")], [], []),
        [Situation.SearchResults] = new Bank(
            [P("Ho trovato {count} risultati per {query}. Il primo è {first}"), P("Per {query} il risultato più pertinente è {first}. Ne ho altri {more}"),
             P("Ecco cosa ho trovato su {query}: in cima c'è {first}"), P("Su {query} spicca {first}. Vuoi che lo apra?"), P("{count} risultati. Comincerei da {first}")], [], []),
        [Situation.TopResult] = new Bank([P("In cima c'è {first}"), P("Il primo risultato è {first}"), P("Spicca {first}"), P("Per primo esce {first}")], [], []),
        [Situation.SearchNoResults] = new Bank([P("Non ho ottenuto risultati per {query}"), P("La ricerca di {query} non ha dato risultati utilizzabili"), P("Per {query} non trovo nulla di affidabile")], [], []),
        [Situation.SiteOpened] = new Bank([P("Ho aperto {site}"), P("Ecco {site}"), P("{site} è aperto nel browser"), P("Ti ho aperto {site}"), P("{site} è sullo schermo")], [], []),

        [Situation.VolumeSet] = new Bank([P("Volume al {level} per cento"), P("Ho impostato il volume al {level} per cento"), P("Volume a {level}"), P("Fatto, volume al {level}")], [], []),
        [Situation.VolumeChanged] = new Bank([P("Volume regolato, ora è al {level} per cento"), P("Fatto, siamo al {level} per cento"), P("Ora il volume è al {level}"), P("Adesso siamo a {level}"), P("Regolato: {level} per cento"), P("Ecco, volume a {level}")], [], []),
        [Situation.Muted] = new Bank([P("Audio disattivato"), P("Silenzio"), P("Ho tolto l'audio"), P("Muto attivo"), P("Audio in muto"), P("Zitto il PC")], [], []),
        [Situation.Unmuted] = new Bank([P("Audio riattivato"), P("L'audio è tornato"), P("Ho tolto il muto"), P("Di nuovo con l'audio"), P("Muto disattivato")], [], []),
        [Situation.MediaPaused] = new Bank([P("In pausa"), P("Musica in pausa"), P("Ho messo in pausa"), P("Pausa"), P("Fermo la musica")], [], []),
        [Situation.MediaToggled] = new Bank([P("Fatto"), P("Ok, ho premuto play/pausa"), P("Riproduzione aggiornata"), P("Eseguito sul player")], [], []),
        [Situation.MediaNext] = new Bank([P("Brano successivo"), P("Avanti"), P("Passo al prossimo"), P("Ecco il prossimo brano")], [], []),
        [Situation.MediaPrevious] = new Bank([P("Brano precedente"), P("Torno indietro di un brano"), P("Ecco quello di prima"), P("Indietro di una traccia")], [], []),
        [Situation.WindowDone] = new Bank([P("Fatto"), P("Finestra sistemata"), P("Ecco fatto"), P("Ok")], [], []),

        [Situation.MessageDraft] = new Bank([P("Messaggio per {contact}: {message}. Lo invio?"), P("Ho preparato il messaggio a {contact}: {message}. Confermi l'invio?"), P("A {contact} scriverei: {message}. Procedo?")], [], []),
        [Situation.ConfirmQuestion] = new Bank([P("{message} Confermi?"), P("{message} Procedo?"), P("{message} Posso andare?")], [], []),
        [Situation.MessageSent] = new Bank([P("Messaggio inviato a {contact}"), P("Inviato a {contact}"), P("Fatto, il messaggio per {contact} è partito"), P("Ho inviato il messaggio a {contact}")], [], []),
        [Situation.MessageCancelled] = new Bank([P("Va bene, non lo invio"), P("Messaggio annullato"), P("Ok, lascio perdere l'invio"), P("Niente invio, come preferisci")], [], []),
        [Situation.AskRecipient] = new Bank([P("A chi devo scrivere?"), P("A chi lo mando?"), P("Chi è il destinatario?"), P("Per chi è il messaggio?")], [], []),
        [Situation.AskMessage] = new Bank([P("Cosa scrivo a {contact}?"), P("Cosa vuoi dire a {contact}?"), P("Qual è il messaggio per {contact}?")], [], []),

        [Situation.Working] = new Bank([P("Un attimo"), P("Ci sto lavorando"), P("Un momento, controllo"), P("Verifico"), P("Sto cercando"), P("Dammi un secondo")], [], []),
        [Situation.Failure] = new Bank([P("Non ci sono riuscito: {reason}"), P("Qualcosa è andato storto: {reason}"), P("Non ha funzionato. {reason}"), P("Niente da fare: {reason}")], [], []),
        [Situation.Denied] = new Bank([P("Non hai confermato, quindi non procedo"), P("Annullato: nessuna conferma"), P("Senza conferma lascio stare"), P("Nessuna conferma, non faccio nulla")], [], []),
        [Situation.NotUnderstood] = new Bank([P("Non ho capito bene, puoi ripetere?"), P("Scusa, mi è sfuggito. Ripeti?"), P("Non ho afferrato. Puoi dirlo in un altro modo?"), P("Non ho sentito bene, ripeti pure")], [], []),
        [Situation.Cancelled] = new Bank([P("Va bene, mi fermo"), P("Ok, interrompo"), P("Fermato"), P("D'accordo, lascio perdere")], [], []),
        [Situation.Interrupted] = new Bank([P("Dimmi"), P("Sì?"), P("Ti ascolto"), P("Vai")], [], []),
        [Situation.AiUnavailable] = new Bank([P("Il motore AI non risponde: {reason}"), P("Non riesco a raggiungere l'AI: {reason}"), P("L'AI al momento non è raggiungibile: {reason}")], [], []),
        [Situation.Time] = new Bank([P("Sono le {time}"), P("Le {time}"), P("Adesso sono le {time}"), P("È l'ora: {time}")], [], []),
        [Situation.Date] = new Bank([P("Oggi è {date}"), P("È {date}"), P("Siamo a {date}")], [], []),
        [Situation.Done] = new Bank([P("Fatto"), P("Ecco fatto"), P("Completato"), P("A posto"), P("Sistemato"), P("Tutto pronto")], [], []),
    };

    public static Bank For(Situation s) => All.TryGetValue(s, out var b) ? b : All[Situation.Done];
}
