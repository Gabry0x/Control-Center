using System.Text.Json;
using System.Text.Json.Nodes;
using PcControlCenter.Core.Documents;

namespace PcControlCenter.Core.Lessons;

/// <summary>
/// Against made-up facts: what Qwen wrote is read again, its doubts are searched on the web (never for a private
/// lesson) and the slide is corrected or cut; the quiz is solved once more without the answers.
/// </summary>
public sealed partial class LessonService
{
    public const int MaxDoubts = 3;
    private const int CheckTokens = 700;

    private const string CheckFrom =
        "Sei il revisore di una diapositiva universitaria: non fidarti di chi l'ha scritta. Controlla definizioni, formule, unità di misura, valori numerici, " +
        "nomi, date e ipotesi, e rifai tutti i calcoli. ";

    /// <summary>The slide as checked, the pages it now rests on, and whether everything doubtful could be settled.</summary>
    private async Task<(JsonObject Card, IReadOnlyList<LessonPassage> Pages, bool Sure)> CheckAsync(JsonObject card, string material,
        IReadOnlyList<LessonPassage> pages, string topic, bool fromDocument, bool mate, int tokens, CancellationToken ct = default)
    {
        var slide = card.ToJsonString();
        JsonObject review;
        try
        {
            review = await WriteStepAsync(CheckFrom + Guard(fromDocument) +
                "È un dubbio ogni affermazione che " + (fromDocument ? "non sta nel documento" : "non è confermata dai brani e di cui non sei del tutto certo") + ", o un calcolo che non torna. " +
                $"Rispondi solo con un oggetto JSON {{\"doubts\":[{{\"claim\":\"l'affermazione dubbia\",\"query\":\"cosa cercare su internet per verificarla\"}}]}}, al massimo {MaxDoubts}, i più gravi; se è tutto giusto {{\"doubts\":[]}}.",
                $"{material}\n\nDiapositiva:\n{slide}{Passages(pages)}", CheckTokens);
        }
        catch (InvalidOperationException) { ct.ThrowIfCancellationRequested(); return (card, pages, false); }
        var doubts = (review["doubts"] as JsonArray)?.OfType<JsonObject>()
            .Select(d => (Claim: Text(d["claim"], 300), Query: Text(d["query"], 150)))
            .Where(d => d.Claim.Length > 0).Take(MaxDoubts).ToList() ?? new();
        if (doubts.Count == 0) return (card, pages, true);

        // A search for each doubt; what is private never leaves the PC.
        var found = new List<LessonPassage>();
        var unsearched = false;
        if (!fromDocument)
            foreach (var d in doubts)
            {
                var hits = await FindAsync(d.Query.Length > 0 ? d.Query : $"{topic} {d.Claim}", ct);
                if (hits.Count == 0) unsearched = true;
                found.AddRange(hits.Where(h => found.All(f => f.Url != h.Url) && pages.All(p => p.Url != h.Url)));
            }
        var all = pages.Concat(found.Take(MaxDoubts + 1)).ToList();
        ct.ThrowIfCancellationRequested();
        try
        {
            var fixedCard = await WriteStepAsync(Level + Guard(fromDocument) +
                "Correggi questa diapositiva. Per ogni dubbio: se " + (fromDocument ? "il documento" : "i brani") + " lo confermano tienilo, se lo smentiscono correggilo, " +
                "se non trovi conferma togli quell'affermazione (meglio dire di meno che inventare). Non aggiungere dati nuovi non confermati. Il resto resta com'è. " +
                CardShape(mate) + " Rispondi solo con l'oggetto JSON della diapositiva corretta.",
                $"{material}\n\nDiapositiva:\n{slide}\n\nDubbi:\n{string.Join("\n", doubts.Select(d => "- " + d.Claim))}{Passages(all)}", tokens);
            if (Text(fixedCard["title"], 200).Length == 0 || fixedCard["points"] is not JsonArray { Count: > 0 }) return (card, pages, false);
            fixedCard["circuit"] = card["circuit"]?.DeepClone();
            // Without a search engine answering, a correction rests on the model alone.
            return (fixedCard, all, !unsearched);
        }
        catch (InvalidOperationException) { ct.ThrowIfCancellationRequested(); return (card, pages, false); }
    }

    /// <summary>A second go at the quiz without the answers: a question Qwen then answers differently is dropped.</summary>
    private async Task<JsonNode?> CheckQuizAsync(JsonNode? quiz, string written)
    {
        if (quiz is not JsonArray { Count: > 0 } questions) return quiz?.DeepClone();
        var blind = string.Join("\n", questions.OfType<JsonObject>().Select((q, i) =>
            $"{i + 1}. {q["question"]} " + string.Join(" | ", (q["options"] as JsonArray)?.Select((o, k) => $"{k}) {o}") ?? Enumerable.Empty<string>())));
        JsonArray? answers;
        try
        {
            answers = (await WriteStepAsync(
                "Risolvi il quiz, ragionando su ogni domanda. Rispondi solo con un oggetto JSON {\"answers\":[…]}: per ogni domanda, in ordine, la posizione (da 0) della risposta giusta, " +
                "oppure -1 se nessuna è giusta, se più di una lo è o se la domanda è sbagliata.",
                $"Lezione:\n{written}\n\nQuiz:\n{blind}", CheckTokens))["answers"] as JsonArray;
        }
        catch (InvalidOperationException) { return quiz.DeepClone(); }
        if (answers is null || answers.Count != questions.Count) return quiz.DeepClone();
        var kept = questions.Where((q, i) => q?["answer"]?.ToString() == answers[i]?.ToString()).Select(q => q!.DeepClone()).ToArray();
        // All of them refused says more about the second go than about the quiz.
        return kept.Length == 0 ? quiz.DeepClone() : new JsonArray(kept);
    }
}
