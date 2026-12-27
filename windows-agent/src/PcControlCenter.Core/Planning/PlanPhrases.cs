using System.Text.RegularExpressions;
using PcControlCenter.Core.Jarvis;

namespace PcControlCenter.Core.Planning;

/// <summary>
/// The everyday words about a plan ("ho finito", "mi serve più tempo", "cosa faccio adesso"), understood on the PC with
/// no AI call. Only whole, short sentences that match while there is something in the plan; anything else goes to the AI.
/// </summary>
public static class PlanPhrases
{
    private static Regex Rx(string pattern) => new("^(?:" + pattern + ")$", RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex Done = Rx(@"(?:(?:ho (?:gia )?finito|ho fatto|finito|fatto)(?: prima)?(?: avanti)?)(?: (?:questa cosa|questo|questa|il blocco|la task|questa task|(?:con )?(?:il |la |le |i |gli |l )?(?<what>[\w ]+?)))?(?: prima)?");
    private static readonly Regex MoreTime = Rx(@"(?:mi (?:serve|servono|occorre)|ho bisogno di|aggiungi(?:mi)?|dammi) (?:(?:ancora |un po (?:di |piu ))?(?:piu )?tempo|(?:altri |ancora )?(?<n>\d{1,3}) minuti(?: in piu)?|(?<half>(?:un )?altra )?(?<unit>mezz ?ora|un ora)(?: in piu)?)");
    private static readonly Regex Postpone = Rx(@"(?:oggi non (?:ho voglia|mi va)(?: di farl[oa])? )?(?:(?:sposta|rimanda|rinvia)(?:l[oa])?(?: (?:questa|questo|questa task|il blocco|la task))? (?:a )?domani|(?:ho )?(?:rimandato|spostato) (?:questa task |questa |il blocco )?a domani)|oggi non (?:ho voglia|mi va)(?: di farl[oa])?|lo faccio domani");
    private static readonly Regex Next = Rx(@"(?:e )?(?:adesso |ora )?cosa (?:faccio|devo fare)(?: adesso| ora)?|cosa (?:mi )?tocca(?: adesso| ora)?|da cosa (?:comincio|inizio|parto)");
    private static readonly Regex Start = Rx(@"(?:(?:dai |ok )?(?:iniziamo|cominciamo|inizio|comincio|partiamo)(?: (?:pure|ora|adesso|a lavorare|a studiare|questa task|questo|il blocco|la sessione))?|mi metto (?:al lavoro|a lavorare|a studiare|sotto))");
    private static readonly Regex StopWork = Rx(@"(?:ora |adesso )?(?:(?:lo )?voglio smettere|smetto(?: di (?:lavorare|studiare))?|mi fermo(?: qui)?|per oggi basta|chiudi(?:amo)? la sessione)(?: qui| per oggi| ora)?");
    private static readonly Regex Restore = Rx(@"rimetti (?:il pc |tutto |le app )?come prima");
    private static readonly Regex Replan = Rx(@"(?:riorganizza|ripianifica|risistema)(?:mi)?(?: (?:la settimana|il piano|tutto))?");

    private const string Lead = @"(?:(?:no|guarda|invece|anzi|allora|ok|dai|senti) )*";
    private const string Verb = @"(?:(?<verb>facciamo|lo facciamo|mettiamo|mettilo|spostalo|sposta|iniziamo|cominciamo|studiamo|lavoriamo|lavoro|finiamo)(?: |$))";
    private const string What = @"(?:(?:a|su|con) )?(?:(?:il progetto|il|lo|la|l) )?(?<what>[\w ]+?)??";
    private const string Tail = @"(?: (?:invece|oggi|domani|e basta))?";

    private static readonly Regex Range = Rx(Lead + Verb + "?" + What + @" ?(?:dalle|dall|da) " + ClockWords.Time("a") + @" (?:fino )?(?:alle|all|a) " + ClockWords.Time("b") + Tail);
    private static readonly Regex Until = Rx(Lead + Verb + "?" + What + @" ?fino (?:alle|all|a) " + ClockWords.Time("b") + Tail);
    private static readonly Regex At = Rx(Lead + Verb + What + @" ?(?:alle|all) " + ClockWords.Time("a") + Tail);
    private static readonly Regex For = Rx(Lead + Verb + What + @" ?(?:per |solo )(?:solo )?" + ClockWords.Duration + Tail);
    private static readonly Regex Pause = Rx(Lead + @"(?:(?:faccio|facciamo|mi prendo|prendo) )?(?:(?:una |la )?pausa)(?: (?:di |per )?" + ClockWords.Duration + ")?");
    private static readonly Regex Resume = Rx(Lead + @"(?:riprendo|riprendiamo|ricominciamo|rieccomi|sono tornat[oa]|(?:ho )?finit[oa] (?:la )?pausa|fine (?:della )?pausa)(?: (?:a lavorare|a studiare|il lavoro))?");
    private static readonly Regex BreakRule = Rx(@"(?:(?:voglio |fai |metti )?(?:le )?pause di (?<p>\d{1,2}) minuti(?: ogni (?<w>\d{2,3})(?: minuti)?)?|niente pause|senza pause|non voglio pause)");
    private static readonly Regex Less = Rx(Lead + @"(?:(?:accorcia|togli|riduci)(?:l[oa])?(?: di)? " + ClockWords.Duration + @"(?: di meno| in meno)?)");
    private static readonly Regex Switch = Rx(Lead + @"(?:(?:adesso|ora) (?:facciamo|lavoriamo|studiamo|passiamo)|passiamo|passa|cambiamo(?: progetto)?(?: e)? (?:facciamo|passiamo)) " +
        @"(?:(?:a|al|allo|alla|su|con) )?(?:(?:il progetto|il|lo|la|l) )?(?<what>[\w ]+?)(?: (?:e )?prepara(?:mi)?(?: tu)?(?: l ambiente| il pc)?(?: (?:come|quello che) (?:ritieni|vuoi|preferisci)(?: tu)?)?)?");

    /// <summary>"Ok, adesso facciamo Fisica, prepara tu": only when Fisica is a project or a block of a plan.</summary>
    private static async Task<PlanReply?> SwitchAsync(PlanningService planning, string n, CancellationToken ct)
    {
        if (Switch.Match(n) is not { Success: true } m) return null;
        var what = m.Groups["what"].Value.Trim();
        return Knows(planning, what) ? await planning.ProposeStartAsync(what, ct: ct) : null;
    }

    private static bool Knows(PlanningService planning, string what) =>
        what.Any(char.IsLetter) && (planning.Projects.Find(what) is not null || what.Split(' ').Any(w => w.Length >= 4) && planning.Find(what) is not null);

    /// <summary>"Facciamo dalle 11 alle 12 meno un quarto", "fino alle 18", "per 45 minuti".</summary>
    private static async Task<PlanReply?> TimesAsync(PlanningService planning, string n, bool hasPlans, CancellationToken ct)
    {
        Match m;
        TimeSpan? from = null, to = null;
        int? minutes = null;
        if ((m = Range.Match(n)).Success) (from, to) = (ClockWords.Read(m, "a"), ClockWords.Read(m, "b"));
        else if ((m = Until.Match(n)).Success) to = ClockWords.Read(m, "b");
        else if ((m = At.Match(n)).Success) from = ClockWords.Read(m, "a");
        else if ((m = For.Match(n)).Success) minutes = ClockWords.Minutes(m);
        else return null;
        // "dalle 11 alle 3": the end is in the afternoon.
        if (from is { } f && to is { } t && t <= f && t.TotalHours < 12) to = t + TimeSpan.FromHours(12);

        var what = m.Groups["what"].Value.Trim();
        if (what is "questo" or "questa" or "quello" or "quella" or "questa cosa" or "il blocco") what = "";
        if (what.Length > 0 && !Knows(planning, what)) return null;
        var verb = m.Groups["verb"].Value;
        if (verb == "finiamo" && from is not null && to is null) (from, to) = (null, from);
        var words = what.Length > 0 ? what : null;
        var starting = verb is "iniziamo" or "cominciamo" or "studiamo" or "lavoriamo" or "lavoro" or "facciamo" && from is null;
        // "facciamo Fisica per 45 minuti": start now with that length.
        if (starting && !planning.HasPlanProposal && (words is not null && minutes is not null || verb is "iniziamo" or "cominciamo" && hasPlans))
            return await planning.ProposeStartAsync(words, ct: ct, minutes: minutes, to: to);
        if (!hasPlans && !planning.HasPlanProposal) return null;
        return await planning.ChangeAsync(new PlanChange("retime", words, minutes, n.EndsWith(" domani", StringComparison.Ordinal) ? planning.Tomorrow : null, from, to), ct);
    }

    public static async Task<PlanReply?> HandleAsync(PlanningService planning, string text, CancellationToken ct)
    {
        var n = Regex.Replace(IntentRouter.Norm(IntentRouter.Clean(text)).Replace('\'', ' '), @"\s+", " ").Trim();
        if (n.Length == 0 || n.Length > 90) return null;
        var hasPlans = planning.Store.Read(d => d.Plans.Any(p => !p.Finished));
        var hasSession = planning.Store.Read(d => d.Session is not null);
        if (await SwitchAsync(planning, n, ct) is { } switched) return switched;
        if (await TimesAsync(planning, n, hasPlans, ct) is { } timed) return timed;
        if (!hasPlans && !hasSession) return null;
        if (hasSession && Pause.Match(n) is { Success: true } pause)
            return await planning.ChangeAsync(new PlanChange("pause", Minutes: ClockWords.Minutes(pause)), ct);
        if (hasSession && Resume.IsMatch(n)) return await planning.ChangeAsync(new PlanChange("resume"), ct);
        if (BreakRule.Match(n) is { Success: true } rule)
            return planning.Preferences(breakMinutes: rule.Groups["p"].Success ? int.Parse(rule.Groups["p"].Value) : 0,
                workMinutes: rule.Groups["w"].Success ? int.Parse(rule.Groups["w"].Value) : null);
        if (hasPlans && Less.Match(n) is { Success: true } less)
            return await planning.ChangeAsync(new PlanChange("less_time", Minutes: ClockWords.Minutes(less)), ct);

        if (Restore.IsMatch(n)) return hasSession ? planning.ProposeRestore() : null;
        if (StopWork.IsMatch(n)) return hasSession || planning.Current() is not null ? planning.ProposeStop() : null;
        if (!hasPlans) return null;
        if (Next.IsMatch(n)) return await planning.NextAsync(ct);
        if (Replan.IsMatch(n)) return await planning.ChangeAsync(new PlanChange("replan"), ct);
        if (Start.IsMatch(n)) return await planning.ProposeStartAsync(null, ct: ct);

        if (Done.Match(n) is { Success: true } done)
        {
            var what = done.Groups["what"].Value.Trim();
            // "ho fatto la spesa" is not about the plan: a named thing must be in it, a bare "fatto" needs a block going on.
            if (what.Length > 0 ? planning.Find(what) is null : planning.Current() is null) return null;
            return await planning.ChangeAsync(new PlanChange("done", what.Length > 0 ? what : null), ct);
        }
        if (planning.Current() is null) return null;
        if (MoreTime.Match(n) is { Success: true } more)
        {
            var minutes = more.Groups["n"].Success ? int.Parse(more.Groups["n"].Value) : more.Groups["unit"].Value switch { "un ora" => 60, "" => (int?)null, _ => 30 };
            return await planning.ChangeAsync(new PlanChange("more_time", Minutes: minutes), ct);
        }
        if (Postpone.IsMatch(n)) return await planning.ChangeAsync(new PlanChange("postpone"), ct);
        return null;
    }
}
