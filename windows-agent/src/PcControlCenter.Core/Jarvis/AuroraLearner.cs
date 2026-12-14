using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace PcControlCenter.Core.Jarvis;

/// <summary>One exchange of a conversation, as the learner sees it: what the user said and Aurora's final answer.</summary>
public sealed record ChatExchange(string User, string Answer);

/// <summary>
/// Lets Aurora learn from the user over time. When a conversation is over (a few minutes of silence, or after several
/// exchanges) one AI call reads only the user's sentences and Aurora's answers, extracts lasting facts (who the user is,
/// studies, projects, tastes, habits, corrections) and saves them as notes in the right area, updating the note on the
/// same subject instead of adding a duplicate. The user's own notes are never changed; secrets are never saved.
/// Conversations made only of PC commands ("alza il volume") cost nothing: they are not sent.
/// </summary>
public sealed class AuroraLearner(AuroraNotes notes, ILlmClient llm, Func<DateTime>? now = null)
{
    public const int MaxFacts = 6;
    public const int MaxExchanges = 8;
    private readonly Func<DateTime> _now = now ?? (() => DateTime.Now);

    /// <summary>Whether a sentence may say something about the user worth remembering (cheap filter before the AI call).</summary>
    public static bool MayTeach(string userText) => Regex.IsMatch(IntentRouter.Norm(userText),
        @"\b(?:io|mi|mio|mia|miei|mie|me|sono|ho|faccio|preferisc\w*|piac\w*|odio|amo|adoro|studi\w*|lavor\w*|abito|vivo|chiamo|" +
        @"di solito|sempre|ogni|domani|settimana|esam\w*|universit\w*|progett\w*|abbiamo|ricordati|ricorda|no|sbagli\w*|invece|veramente|" +
        @"d ora in poi|da ora|voglio|vorrei|non (?:mi|voglio|devi))\b");

    /// <summary>Passwords, keys, codes, bank and card numbers: never written in a note.</summary>
    public static bool Sensitive(string text) => Regex.IsMatch(text,
        @"(?i)\b(?:password|passw\w*|pin|otp|cvv|iban|codice fiscale|token|api ?key|chiave (?:api|segreta)|credenzial\w*)\b|" +
        @"\bsk-[A-Za-z0-9_-]{10,}|\bAIza[0-9A-Za-z_-]{20,}|\b(?:\d[ -]?){13,19}\b|\bIT\d{2}[A-Z]\d{10}");

    /// <summary>Extracts and saves what is worth keeping; returns the notes written.</summary>
    public async Task<IReadOnlyList<AuroraNote>> LearnAsync(IReadOnlyList<ChatExchange> exchanges, CancellationToken ct = default)
    {
        var chat = exchanges.TakeLast(MaxExchanges).ToList();
        if (!chat.Any(e => MayTeach(e.User))) return Array.Empty<AuroraNote>();

        // Only the notes on the same subjects go with the request: the model sees what it already knows and updates it.
        var said = string.Join(" ", chat.Select(e => e.User));
        var known = notes.Search(said, 10, minScore: 0, excerptChars: 200).Where(h => !AuroraNotes.IsProfile(h.Note)).ToList();
        var profile = notes.Profile();

        var system = new StringBuilder("""
            Sei la memoria a lungo termine di Aurora, l'assistente dell'utente. Dalla conversazione estrai SOLO fatti sull'utente
            utili anche tra settimane: chi è, studio, progetti, gusti, abitudini e orari, persone importanti, come preferisce le
            risposte, correzioni che fa ad Aurora. Ignora comandi al PC, domande generiche e ciò che Aurora ha cercato su internet.
            Mai password, chiavi, codici, dati bancari o di salute. Se non c'è niente di nuovo restituisci una lista vuota.
            area: personale, universita, progetti, preferenze, routine.
            stato: "definitiva" per fatti stabili e decisioni prese; "provvisoria" con "giorni" (1-60) per cose temporanee
            (un esame venerdì, questa settimana, un impegno); "da verificare" se è solo un'ipotesi.
            Se un fatto riguarda un appunto esistente, usa lo stesso titolo e riscrivi il testo intero aggiornato: il nuovo prevale.
            Una decisione definitiva cambia solo se l'utente la smentisce chiaramente. Testi brevi, in terza persona ("Preferisce…").
            "riassunto": una frase su cosa si è fatto, deciso o lasciato in sospeso, solo se la conversazione riguardava un'attività
            o un argomento da riprendere (non per semplici comandi); altrimenti "". Serve a continuare dopo, anche con un altro modello.
            Rispondi solo con JSON: {"fatti":[{"area":"…","titolo":"…","testo":"…","stato":"…","giorni":0}],"riassunto":""}
            """);
        if (profile is not null) system.Append("\nGià nel profilo scritto dall'utente (non ripeterlo): ").Append(Short(profile.Text, 400));
        if (known.Count > 0)
            system.Append("\nAppunti esistenti:\n").Append(string.Join("\n", known.Select(h =>
                $"- [{h.Note.Area}, {h.Note.Status}{(h.Note.Learned ? "" : ", scritto dall'utente")}] {h.Note.Title}: {Short(h.Excerpt, 200)}")));
        var conversation = string.Join("\n", chat.Select(e => $"Utente: {Short(e.User, 500)}\nAurora: {Short(e.Answer, 300)}"));

        var reply = await llm.CompleteAsync(new List<JsonObject>
        {
            new() { ["role"] = "system", ["content"] = system.ToString() },
            new() { ["role"] = "user", ["content"] = "Conversazione:\n" + conversation },
        }, new JsonArray(), ct);

        var (facts, summary) = Parse(reply.Content);
        var saved = new List<AuroraNote>();
        foreach (var fact in facts.Take(MaxFacts))
        {
            if (AuroraNotes.NormalizeArea(fact.Area) == AuroraNotes.Conversations) continue;
            if (fact.Title.Length == 0 || fact.Text.Length == 0 || Sensitive(fact.Title + " " + fact.Text)) continue;
            var area = AuroraNotes.NormalizeArea(fact.Area);
            var existing = notes.Find(fact.Title) ?? notes.Similar(fact.Title, area);
            if (existing is not null && (!existing.Learned || AuroraNotes.IsProfile(existing))) continue; // the user's own words win
            var status = AuroraNotes.NormalizeStatus(fact.Status);
            DateTime? expires = status == AuroraNotes.Temporary ? _now().Date.AddDays(Math.Clamp(fact.Days is > 0 ? fact.Days.Value : AuroraNotes.DefaultTemporaryDays, 1, 60)) : null;
            saved.Add(notes.Save(existing?.Title ?? fact.Title, fact.Text, area, status, expires, learned: true));
        }
        if (summary.Length > 0 && !Sensitive(summary)) saved.Add(notes.AddConversationSummary(summary));
        return saved;
    }

    private sealed record Fact(string Area, string Title, string Text, string Status, int? Days);

    private static (List<Fact> Facts, string Summary) Parse(string? content)
    {
        var none = (new List<Fact>(), "");
        if (string.IsNullOrWhiteSpace(content)) return none;
        var start = content.IndexOf('{');
        var end = content.LastIndexOf('}');
        if (start < 0 || end <= start) return none;
        JsonNode? root;
        try { root = JsonNode.Parse(content[start..(end + 1)]); }
        catch (JsonException) { return none; }
        var facts = new List<Fact>();
        if ((root?["fatti"] ?? root?["facts"]) is JsonArray list)
            foreach (var f in list.OfType<JsonObject>())
            {
                string S(params string[] keys) => keys.Select(k => f[k]?.ToString()?.Trim()).FirstOrDefault(v => !string.IsNullOrEmpty(v)) ?? "";
                int? days = int.TryParse(S("giorni", "days"), out var d) ? d : null;
                facts.Add(new Fact(S("area"), Short(S("titolo", "title"), 100), Short(S("testo", "text"), 600), S("stato", "status"), days));
            }
        var summary = Short((root?["riassunto"] ?? root?["summary"])?.ToString() ?? "", 300);
        return (facts, summary);
    }

    private static string Short(string s, int max)
    {
        s = Regex.Replace(s.Trim(), @"\s+", " ");
        return s.Length > max ? s[..max] + "…" : s;
    }
}
