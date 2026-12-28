using System.Text.RegularExpressions;

namespace PcControlCenter.Core.Jarvis;

/// <summary>
/// Links between notes, so the Obsidian graph shows them connected. Each note ends with a short block of [[links]] that
/// Aurora rewrites as notes change: titles named in the text first, then notes clearly about the same thing (see
/// <see cref="SameSubject"/>). A note with nothing in common with the others stays alone: a link always says something.
/// No AI and no model: it costs no tokens and no memory. The block is not part of the note's text, so it is never sent to the AI or searched.
/// </summary>
public sealed partial class AuroraNotes
{
    /// <summary>First line of the block (an Obsidian comment, hidden in reading view).</summary>
    public const string LinkMarker = "%% collegamenti di Aurora %%";
    private const int MaxRelated = 4;

    /// <summary>Related notes of each note (by file), as written in its block.</summary>
    private Dictionary<string, List<AuroraNote>> _related = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Words too common to say that two notes are about the same thing.</summary>
    private static readonly HashSet<string> Vague = new(StringComparer.Ordinal)
    {
        "alle", "anno", "anni", "avere", "bene", "circa", "cose", "deve", "devo", "dopo", "essere", "fare", "giorno", "giorni",
        "mese", "mesi", "nella", "note", "nota", "nuovo", "nuova", "ogni", "oggi", "domani", "piace", "piacciono", "preferisce",
        "preferito", "preferita", "prima", "quindi", "sempre", "settimana", "solo", "sulle", "tutti", "tutto", "tutte", "usare",
        "utente", "volte", "vuole", "appunto", "appunti", "conversazioni", "dalle", "delle", "dello", "sono", "stato", "senza",
    };

    private static string WithoutLinkBlock(string text) =>
        Regex.Replace(text, @"(?:\r?\n)*^%% collegamenti di Aurora %%[ \t]*\r?(?:\n🔗[^\n]*)?(?:\n|\z)", "\n", RegexOptions.Multiline);

    private static string WithLinkBlock(string raw, string line)
    {
        var nl = raw.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var body = WithoutLinkBlock(raw).TrimEnd();
        return line.Length == 0 ? body + nl : $"{body}{nl}{nl}{LinkMarker}{nl}{line}{nl}";
    }

    /// <summary>
    /// Whether shared words are enough to link two notes. One word is not: "uscite" may be the outputs of a circuit in one
    /// and the evenings out in the other. It takes a word in both titles or three different words; between notes of the same
    /// area, a word in one title or two words are enough.
    /// </summary>
    private static bool SameSubject(int words, bool inBothTitles, bool inOneTitle, bool sameArea) =>
        inBothTitles || words >= 3 || (sameArea && (inOneTitle || words >= 2));

    /// <summary>Recomputes the links and writes the blocks that changed. Call with the lock held.</summary>
    private void Relink()
    {
        var all = _notes.Where(n => !AuroraMemoryStore.IsConflictCopy(Rel(n.Note.File)))
            .OrderBy(n => Rel(n.Note.File), StringComparer.OrdinalIgnoreCase).ToList();
        var count = all.Count;
        static bool Telling(string w) => w.Length >= 4 && !Stop.Contains(w) && !Vague.Contains(w) && !w.All(char.IsDigit);
        // "progetto" and "progetti" are the same word.
        static string Stem(string w) => w.Length >= 5 ? w[..^1] : w;
        var title = all.Select(n => n.Title.Where(Telling).Select(Stem).ToHashSet()).ToArray();
        var words = all.Select((n, i) => n.Body.Where(Telling).Select(Stem).Concat(title[i]).ToHashSet()).ToArray();
        var text = all.Select(n => " " + string.Join(' ', n.Body) + " ").ToArray();
        var phrase = all.Select(n => n.Title.Length > 0 && string.Concat(n.Title).Length >= 4 && n.Title.Any(w => !Stop.Contains(w))
            ? " " + string.Join(' ', n.Title) + " " : null).ToArray();
        var byWord = new Dictionary<string, List<int>>();
        for (var i = 0; i < count; i++)
            foreach (var w in words[i])
            {
                if (!byWord.TryGetValue(w, out var list)) byWord[w] = list = new();
                list.Add(i);
            }
        var rare = Math.Max(4, count / 5);

        var related = new List<int>[count];
        var written = new HashSet<int>[count]; // links the user (or Aurora) already wrote in the text
        for (var i = 0; i < count; i++)
        {
            var wanted = LinkTitles(all[i].Note.Text).Select(Resolve).OfType<AuroraNote>().Select(n => n.File).ToHashSet(StringComparer.OrdinalIgnoreCase);
            written[i] = Enumerable.Range(0, count).Where(j => wanted.Contains(all[j].Note.File)).ToHashSet();
        }
        for (var i = 0; i < count; i++)
        {
            var shared = new Dictionary<int, (int Words, bool InBothTitles, bool InOneTitle, double Weight)>();
            foreach (var w in words[i])
            {
                var with = byWord[w];
                if (with.Count < 2 || with.Count > rare) continue;
                foreach (var j in with)
                {
                    if (j == i) continue;
                    var points = title[i].Contains(w) || title[j].Contains(w) ? 2 : 1;
                    var s = shared.GetValueOrDefault(j);
                    shared[j] = (s.Words + 1, s.InBothTitles || (title[i].Contains(w) && title[j].Contains(w)), s.InOneTitle || points == 2,
                        s.Weight + points * Math.Log(1 + count / (double)with.Count));
                }
            }
            var mentions = Enumerable.Range(0, count).Where(j => j != i && phrase[j] is { } p && text[i].Contains(p, StringComparison.Ordinal)).ToList();
            related[i] = mentions.Concat(shared.Where(s => SameSubject(s.Value.Words, s.Value.InBothTitles, s.Value.InOneTitle, all[s.Key].Note.Area == all[i].Note.Area))
                    .OrderByDescending(s => s.Value.Weight * (all[s.Key].Note.Area == all[i].Note.Area ? 1.3 : 1)).ThenBy(s => s.Key).Select(s => s.Key))
                .Distinct().Where(j => !written[i].Contains(j) && !written[j].Contains(i)).Take(MaxRelated).ToList();
        }

        var stems = all.Select(n => Path.GetFileNameWithoutExtension(n.Note.File)).ToArray();
        var sameName = stems.GroupBy(s => s, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        string Link(int j)
        {
            var target = sameName.Contains(stems[j]) ? IdOf(all[j].Note)[..^3] : stems[j];
            return target == all[j].Note.Title ? $"[[{target}]]" : $"[[{target}|{Regex.Replace(all[j].Note.Title, @"[\[\]|]", " ")}]]";
        }

        var result = new Dictionary<string, List<AuroraNote>>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < count; i++)
        {
            result[all[i].Note.File] = related[i].Select(j => all[j].Note).ToList();
            var line = related[i].Count == 0 ? "" : "🔗 " + string.Join(" · ", related[i].Select(Link));
            var rel = Rel(all[i].Note.File);
            if (Store.KnownRaw(rel) is not { } known) continue;
            var current = Regex.Match(known.Replace("\r\n", "\n"), $"^{Regex.Escape(LinkMarker)}[ \t]*\n(🔗[^\n]*)", RegexOptions.Multiline).Groups[1].Value.TrimEnd();
            if (current != line) Store.Rewrite(rel, raw => WithLinkBlock(raw, line), MaxNoteChars * 2);
        }
        _related = result;
    }

    /// <summary>The note a [[link]] opens: by title, or by file name as Obsidian does.</summary>
    private AuroraNote? Resolve(string target)
    {
        var t = Fold(target.Trim());
        return _notes.Select(n => n.Note).FirstOrDefault(n => Fold(n.Title) == t)
            ?? _notes.Select(n => n.Note).FirstOrDefault(n => Fold(Path.GetFileNameWithoutExtension(n.File)) == t);
    }

    /// <summary>
    /// Titles written as [[Titolo]] in a text, also in the longer forms Obsidian writes: [[Titolo|testo]],
    /// [[Titolo#sezione]] and [[cartella/Titolo]] for an area folder.
    /// </summary>
    public static IReadOnlyList<string> LinkTitles(string text) =>
        Regex.Matches(text, @"\[\[([^\[\]\n]{1,100})\]\]").Select(m => LinkTarget(m.Groups[1].Value)).Where(t => t.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    private static string LinkTarget(string link)
    {
        var t = link.Split('|', '#')[0].Trim();
        var slash = t.IndexOf('/');
        return slash > 0 && Areas.Contains(t[..slash].ToLowerInvariant()) ? t[(slash + 1)..].Trim() : t;
    }

    /// <summary>The whole graph for the app: every note and each connection once (no note text).</summary>
    public (IReadOnlyList<AuroraNote> Notes, IReadOnlyList<(string From, string To)> Edges) Graph()
    {
        lock (_lock)
        {
            Load();
            var notes = _notes.Select(n => n.Note).Where(n => !AuroraMemoryStore.IsConflictCopy(Rel(n.File))).ToList();
            var byFile = notes.ToDictionary(n => n.File, StringComparer.OrdinalIgnoreCase);
            var edges = new HashSet<(string, string)>();
            foreach (var n in notes)
                foreach (var t in LinkTitles(n.Text).Select(Resolve).OfType<AuroraNote>().Concat(_related.GetValueOrDefault(n.File) ?? new()))
                {
                    if (t.File == n.File || !byFile.ContainsKey(t.File)) continue;
                    var (x, y) = (IdOf(n), IdOf(t));
                    edges.Add(string.CompareOrdinal(x, y) < 0 ? (x, y) : (y, x));
                }
            return (notes, edges.OrderBy(e => e.Item1, StringComparer.Ordinal).ThenBy(e => e.Item2, StringComparer.Ordinal).ToList());
        }
    }

    /// <summary>Notes this one links to (in its text or among the related ones) and notes that link to it.</summary>
    public (IReadOnlyList<AuroraNote> Links, IReadOnlyList<AuroraNote> Backlinks) Links(AuroraNote note)
    {
        lock (_lock)
        {
            Load();
            IEnumerable<AuroraNote> From(AuroraNote n) => LinkTitles(n.Text).Select(Resolve).OfType<AuroraNote>()
                .Concat(_related.GetValueOrDefault(n.File) ?? new())
                .Where(t => t.File != n.File).DistinctBy(t => t.File);
            var links = From(note).ToList();
            var back = _notes.Select(n => n.Note).Where(n => n.File != note.File && From(n).Any(t => t.File == note.File)).OrderByDescending(n => n.Updated).ToList();
            return (links, back);
        }
    }
}
