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

    public static async Task<PlanReply?> HandleAsync(PlanningService planning, string text, CancellationToken ct)
    {
        var n = Regex.Replace(IntentRouter.Norm(IntentRouter.Clean(text)).Replace('\'', ' '), @"\s+", " ").Trim();
        if (n.Length == 0 || n.Length > 90) return null;
        var hasPlans = planning.Store.Read(d => d.Plans.Any(p => !p.Finished));
        var hasSession = planning.Store.Read(d => d.Session is not null);
        if (!hasPlans && !hasSession) return null;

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
