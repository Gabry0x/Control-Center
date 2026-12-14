using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace PcControlCenter.Core.Jarvis;

/// <summary>One note of Aurora's long-term memory.</summary>
public sealed record AuroraNote(string Title, string Text, DateTime Updated, string File);

/// <summary>A note found by <see cref="AuroraNotes.Search"/>, with the part of it that matches.</summary>
public sealed record NoteHit(AuroraNote Note, double Score, string Excerpt);

/// <summary>
/// Aurora's long-term memory: one Markdown file per note in a folder the user chooses (by default in the agent's data
/// folder; it can be a folder synchronised by Google Drive or OneDrive for desktop, which then keeps a copy in the cloud
/// with no login of ours). Files are plain text, readable and editable by the user; edits made elsewhere are picked up.
/// Search is by keywords (accents and case ignored, rare words count more, the title counts double): no embedding
/// model, so the agent stays light. Only the few notes that match a request are sent to the AI.
/// </summary>
public sealed class AuroraNotes(Func<string> folder)
{
    public const int MaxNoteChars = 4000;
    private const int MaxNotes = 5000;
    private static readonly TimeSpan Rescan = TimeSpan.FromSeconds(20);

    private readonly object _lock = new();
    private List<(AuroraNote Note, string[] Title, string[] Body)> _notes = new();
    private string? _loadedFrom;
    private DateTime _scanned;

    public string Folder => folder();

    public int Count { get { lock (_lock) { Load(); return _notes.Count; } } }

    public IReadOnlyList<AuroraNote> All() { lock (_lock) { Load(); return _notes.Select(n => n.Note).OrderByDescending(n => n.Updated).ToList(); } }

    /// <summary>File of the user's own presentation (name, studies, interests…): sent with every request, not only when it matches.</summary>
    public const string ProfileFile = "profilo.md";
    /// <summary>Characters of the profile sent with every request.</summary>
    public const int MaxProfileChars = 1200;

    /// <summary>
    /// The user's profile: the note in <see cref="ProfileFile"/>, or one titled "Profilo" / "Chi sono" / "Su di me".
    /// Null when there is none.
    /// </summary>
    public AuroraNote? Profile()
    {
        lock (_lock)
        {
            Load();
            return _notes.Select(n => n.Note).FirstOrDefault(IsProfile);
        }
    }

    public static bool IsProfile(AuroraNote note) =>
        string.Equals(Path.GetFileName(note.File), ProfileFile, StringComparison.OrdinalIgnoreCase)
        || Regex.IsMatch(Fold(note.Title), @"^(?:profilo|chi sono|su di me|presentazione)\b");

    /// <summary>Creates the note, or replaces the one with the same title.</summary>
    public AuroraNote Save(string title, string text)
    {
        title = Regex.Replace(title.Trim(), @"\s+", " ");
        if (title.Length == 0) throw new ArgumentException("title is required");
        if (title.Length > 100) title = title[..100];
        text = text.Trim();
        if (text.Length > MaxNoteChars) text = text[..MaxNoteChars];
        lock (_lock)
        {
            Load();
            var existing = _notes.FirstOrDefault(n => string.Equals(n.Note.Title, title, StringComparison.OrdinalIgnoreCase)).Note;
            var dir = Folder;
            Directory.CreateDirectory(dir);
            var path = existing?.File ?? Unique(Path.Combine(dir, Slug(title)));
            var now = DateTime.Now;
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, $"# {title}\n\n{text}\n", new UTF8Encoding(false));
            File.Move(tmp, path, overwrite: true);
            _scanned = DateTime.MinValue; // re-read on the next access
            return new AuroraNote(title, text, now, path);
        }
    }

    public bool Delete(string title)
    {
        lock (_lock)
        {
            Load();
            var note = _notes.FirstOrDefault(n => string.Equals(n.Note.Title, title.Trim(), StringComparison.OrdinalIgnoreCase)).Note;
            if (note is null) return false;
            File.Delete(note.File);
            _scanned = DateTime.MinValue;
            return true;
        }
    }

    /// <summary>True when the request shares any keyword with the user's profile (e.g. a hobby or a project named there).</summary>
    public bool TouchesProfile(string query) => Search(query, int.MaxValue, minScore: 0, excerptChars: 1).Any(h => IsProfile(h.Note));

    /// <summary>The notes that best match <paramref name="query"/>; <paramref name="minScore"/> filters weak matches.</summary>
    public IReadOnlyList<NoteHit> Search(string query, int max = 5, double minScore = 0, int excerptChars = 500)
    {
        var terms = Words(query).Where(w => w.Length >= 3 && !Stop.Contains(w)).Distinct().ToList();
        if (terms.Count == 0) return Array.Empty<NoteHit>();
        lock (_lock)
        {
            Load();
            if (_notes.Count == 0) return Array.Empty<NoteHit>();
            var df = terms.ToDictionary(t => t, t => _notes.Count(n => n.Title.Any(w => Match(w, t)) || n.Body.Any(w => Match(w, t))));
            var hits = new List<NoteHit>();
            foreach (var (note, title, body) in _notes)
            {
                double score = 0;
                foreach (var t in terms)
                {
                    if (df[t] == 0) continue;
                    var idf = Math.Log(1 + _notes.Count / (double)df[t]);
                    var tf = title.Count(w => Match(w, t)) * 2 + Math.Min(3, body.Count(w => Match(w, t)));
                    if (tf > 0) score += idf * (1 + Math.Log(tf));
                }
                if (score <= minScore) continue;
                // Fresh notes win ties: the newest version of a fact is usually the right one.
                score += Math.Max(0, 0.05 - (DateTime.Now - note.Updated).TotalDays / 3650);
                hits.Add(new NoteHit(note, score, Excerpt(note.Text, terms, excerptChars)));
            }
            return hits.OrderByDescending(h => h.Score).Take(max).ToList();
        }
    }

    // ------------------------------------------------------------------ files

    private void Load()
    {
        var dir = Folder;
        if (_loadedFrom == dir && DateTime.UtcNow - _scanned < Rescan) return;
        var notes = new List<(AuroraNote, string[], string[])>();
        if (Directory.Exists(dir))
            foreach (var file in Directory.EnumerateFiles(dir, "*.md").Take(MaxNotes))
            {
                try
                {
                    var raw = File.ReadAllText(file);
                    if (raw.Length > MaxNoteChars * 2) raw = raw[..(MaxNoteChars * 2)];
                    var (title, text) = Parse(raw, Path.GetFileNameWithoutExtension(file));
                    notes.Add((new AuroraNote(title, text, File.GetLastWriteTime(file), file), Words(title).ToArray(), Words(text).ToArray()));
                }
                catch (IOException) { } // being synchronised: read it next time
                catch (UnauthorizedAccessException) { }
            }
        _notes = notes;
        _loadedFrom = dir;
        _scanned = DateTime.UtcNow;
    }

    /// <summary>"# Title" on the first line, the rest is the text. Files written by hand without a title use the file name.</summary>
    private static (string Title, string Text) Parse(string raw, string fileName)
    {
        var lines = raw.Replace("\r\n", "\n").Split('\n');
        if (lines.Length > 0 && lines[0].StartsWith("# ", StringComparison.Ordinal))
            return (lines[0][2..].Trim(), string.Join("\n", lines.Skip(1)).Trim());
        return (fileName.Replace('-', ' '), raw.Trim());
    }

    private static string Slug(string title)
    {
        var s = Regex.Replace(Fold(title), @"[^a-z0-9]+", "-").Trim('-');
        if (s.Length > 60) s = s[..60].Trim('-');
        return (s.Length == 0 ? "nota" : s) + ".md";
    }

    private static string Unique(string path)
    {
        if (!File.Exists(path)) return path;
        var stem = Path.Combine(Path.GetDirectoryName(path)!, Path.GetFileNameWithoutExtension(path));
        for (var i = 2; ; i++) if (!File.Exists($"{stem}-{i}.md")) return $"{stem}-{i}.md";
    }

    // ------------------------------------------------------------------ text

    /// <summary>Same word, or the same stem for longer words ("compleanno"/"compleanni", "progetto"/"progetti").</summary>
    private static bool Match(string word, string term) =>
        word == term || (term.Length >= 5 && word.Length >= 5 && word[..^1] == term[..^1]);

    private static string Excerpt(string text, List<string> terms, int max)
    {
        if (text.Length <= max) return text;
        var lines = text.Split('\n').Where(l => l.Trim().Length > 0).ToList();
        var best = lines.Select((l, i) => (i, hits: Words(l).Count(w => terms.Any(t => Match(w, t))))).OrderByDescending(x => x.hits).ThenBy(x => x.i).First().i;
        var sb = new StringBuilder();
        for (var i = Math.Max(0, best - 1); i < lines.Count && sb.Length < max; i++) sb.AppendLine(lines[i].Trim());
        var s = sb.ToString().Trim();
        return s.Length > max ? s[..max] + "…" : s;
    }

    private static string Fold(string s) =>
        new string(s.Normalize(NormalizationForm.FormD).Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray()).ToLowerInvariant();

    private static IEnumerable<string> Words(string s) => Regex.Split(Fold(s), @"[^\p{L}\p{N}]+").Where(w => w.Length > 0);

    private static readonly HashSet<string> Stop = new(StringComparer.Ordinal)
    {
        "che", "chi", "con", "per", "tra", "fra", "del", "della", "dello", "dei", "degli", "delle", "nel", "nella", "sul", "sulla", "una", "uno",
        "gli", "come", "cosa", "sono", "sei", "hai", "ho", "mio", "mia", "miei", "mie", "tuo", "tua", "suo", "sua", "dove", "quando", "quale", "quali",
        "questo", "questa", "quello", "quella", "anche", "ancora", "molto", "poi", "non", "piu", "dal", "dalla", "alla", "allo", "agli", "alle",
        "aurora", "ricordi", "ricordami", "ricorda", "sai", "dimmi", "detto", "fatto", "the", "and", "for", "with",
    };
}
