using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace PcControlCenter.Core.Jarvis;

/// <summary>
/// One note of Aurora's long-term memory. <paramref name="Area"/> is its subfolder (personale, universita, progetti,
/// preferenze, routine; "generale" for the main folder); <paramref name="Status"/> tells a lasting decision
/// ("definitiva") from something temporary ("provvisoria", archived after <paramref name="Expires"/>) or a guess
/// ("da verificare"); <paramref name="Learned"/> marks what Aurora learned by herself from the conversations;
/// <paramref name="Source"/> says where a note of the user came from (e.g. the summary of a document).
/// </summary>
public sealed record AuroraNote(string Title, string Text, DateTime Updated, string File, string Area = AuroraNotes.General,
    string Status = AuroraNotes.Definitive, DateTime? Expires = null, bool Learned = false, string? Source = null);

/// <summary>A note found by <see cref="AuroraNotes.Search"/>, with the part of it that matches.</summary>
public sealed record NoteHit(AuroraNote Note, double Score, string Excerpt);

/// <summary>
/// Aurora's long-term memory: one Markdown file per note in a folder the user chooses (by default in the agent's data
/// folder; it can be a folder synchronised by Google Drive or OneDrive for desktop, which then keeps a copy in the cloud
/// with no login of ours). Files are plain text, readable and editable by the user; edits made elsewhere are picked up.
/// Search is by keywords (accents and case ignored, rare words count more, the title counts double): no embedding
/// model, so the agent stays light. Only the few notes that match a request are sent to the AI.
/// </summary>
public sealed partial class AuroraNotes
{
    public const int MaxNoteChars = 4000;

    /// <summary>Notes in the main folder (and every note written before 2.9.0).</summary>
    public const string General = "generale";
    /// <summary>Areas, one subfolder each, so a temporary detail of one part of life is not mixed with the rest.</summary>
    public static readonly IReadOnlyList<string> Areas = new[] { "personale", "universita", "progetti", "preferenze", "routine", Conversations };
    /// <summary>Short summaries of past conversations (what was done, decided, left pending), one note per topic, kept 30 days.</summary>
    public const string Conversations = "conversazioni";
    public const int ConversationDays = 30;
    public const string Definitive = "definitiva";
    public const string Temporary = "provvisoria";
    public const string ToVerify = "da verificare";
    /// <summary>Expired temporary notes are moved here (not deleted): never searched, still readable by the user.</summary>
    public const string ArchiveFolder = "archivio";
    /// <summary>Days a temporary note lasts when no duration is given.</summary>
    public const int DefaultTemporaryDays = 7;
    /// <summary>Learned notes not confirmed for this long count less in searches (they "age").</summary>
    public static readonly TimeSpan LearnedAging = TimeSpan.FromDays(120);
    private const string LearnedSource = "imparato da Aurora";
    private const int MaxNotes = 5000;
    private static readonly TimeSpan Rescan = TimeSpan.FromSeconds(20);

    private readonly object _lock = new();
    private List<(AuroraNote Note, string[] Title, string[] Body)> _notes = new();
    private readonly Func<DateTime> _now;
    private readonly Func<string> _folder;
    private string? _loadedFrom;
    private DateTime _scanned;

    /// <param name="folder">The memory folder (e.g. a Google Drive for desktop folder).</param>
    /// <param name="localDir">Agent data folder for the index and the offline queue (see <see cref="AuroraMemoryStore"/>); null = none.</param>
    /// <param name="available">Whether the folder can be reached now (tests); default: its drive exists.</param>
    public AuroraNotes(Func<string> folder, Func<DateTime>? now = null, string? localDir = null, Func<string, bool>? available = null)
    {
        _folder = folder;
        _now = now ?? (() => DateTime.Now);
        Store = new AuroraMemoryStore(folder, localDir, _now, available);
    }

    public string Folder => _folder();
    /// <summary>Files, index, offline queue, conflicts and backups.</summary>
    public AuroraMemoryStore Store { get; }

    /// <summary>State of the memory folder (online, queued changes, conflicts, last backup).</summary>
    public MemorySyncStatus SyncStatus() { lock (_lock) { Load(); return Store.Status(_notes.Count); } }

    /// <summary>Re-reads the folder now and writes the changes queued while it was unreachable.</summary>
    public MemorySyncStatus Sync() { lock (_lock) { _scanned = DateTime.MinValue; Load(); return Store.Status(_notes.Count); } }

    public int Count { get { lock (_lock) { Load(); return _notes.Count; } } }

    public IReadOnlyList<AuroraNote> All() { lock (_lock) { Load(); return _notes.Select(n => n.Note).OrderByDescending(n => n.Updated).ToList(); } }

    /// <summary>File of the user's own presentation (name, studies, interests…): sent with every request, not only when it matches.</summary>
    public const string ProfileFile = "profilo.md";
    /// <summary>Most characters of the profile sent with a request (core sections + the ones the request is about).</summary>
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

    /// <summary>Profile sections always sent with it: who the user is and how they want to be answered.</summary>
    private const string CoreSections = @"^(?:nome|come (?:vuoi che )?(?:ti |mi )?chiam\w*|chiamami|soprannome|come preferisc\w* (?:le )?rispost\w*|rispost\w*|stile|nota\b|note\b|importante)";
    /// <summary>Characters of one profile section, so a long one does not push the others out.</summary>
    public const int MaxProfileSectionChars = 450;

    /// <summary>Words of a request that call for a profile section even if the section does not contain them.</summary>
    private static readonly (string Section, string Request)[] SectionTopics =
    {
        (@"^(?:studi|lavor|scuol|univers)", @"\b(?:studi\w*|universit\w*|esam\w*|lezion\w*|corso|tirocini\w*|lavor\w*|laurea|tesi)\b"),
        (@"^progett", @"\b(?:progett\w*|lavorando|sto facendo|sviluppo|server|codice|programm\w*)\b"),
        (@"^(?:interess|hobby|passion)", @"\b(?:consigl\w*|idea|idee|regal\w*|hobby|passion\w*|piac\w*|annoi\w*|tempo libero|weekend|cosa (?:posso|potrei) fare)\b"),
        (@"^music", @"\b(?:music\w*|canzon\w*|spotify|playlist|artist\w*|album|ascolt\w*|metti)\b"),
        (@"^(?:orari|abitudin|routine|giornat)", @"\b(?:orari\w*|domani|oggi|stasera|settimana|giornata|organizz\w*|programm\w* (?:la|il)|abitudin\w*|sveglia|quando)\b"),
        (@"^(?:citta|zona|dove|luogo|abito)", @"\b(?:dove|meteo|vicino|zona|citta|posti|locali|ristorant\w*|tempo fa)\b"),
    };

    /// <summary>
    /// The part of the profile a request needs, on one line: the core sections (name, how to call the user, how they want
    /// answers, important notes) always, the others (studies, projects, interests, music, habits…) only when the request
    /// is about them; within <paramref name="budget"/> characters. Sections are lines like "**Nome:** …" or "## Nome".
    /// </summary>
    public static string ProfileDigest(AuroraNote profile, string request, int budget = MaxProfileChars)
    {
        var sections = ProfileSections(profile.Text);
        if (sections.Count <= 1) return Clip(Flatten(profile.Text), budget);
        var req = Fold(request);
        var terms = Words(request).Where(w => w.Length >= 4 && !Stop.Contains(w)).Distinct().ToList();
        bool Core((string Label, string Text) s) => Regex.IsMatch(Fold(s.Label), CoreSections);
        bool Wanted((string Label, string Text) s) =>
            SectionTopics.Any(t => Regex.IsMatch(Fold(s.Label), t.Section) && Regex.IsMatch(req, t.Request))
            || Words(s.Text).Any(w => terms.Any(t => Match(w, t)));
        string Part((string Label, string Text) s, int max) => Clip((s.Label.Length > 0 ? s.Label + ": " : "") + Flatten(s.Text), max);
        var parts = sections.Where(Core).Select(s => Part(s, MaxProfileSectionChars)).ToList();
        // The sections the request is about share what is left, so two relevant ones both fit (shorter) instead of one.
        var wanted = sections.Where(s => !Core(s) && Wanted(s)).ToList();
        var left = budget - parts.Sum(p => p.Length + 3);
        if (wanted.Count > 0 && left > 60)
            parts.AddRange(wanted.Select(s => Part(s, Math.Min(MaxProfileSectionChars, left / wanted.Count - 3))));
        var sb = new StringBuilder();
        foreach (var part in parts.Where(p => p.Length > 0))
        {
            if (sb.Length + part.Length + 3 > budget) { if (sb.Length == 0) sb.Append(Clip(part, budget)); continue; }
            if (sb.Length > 0) sb.Append(" · ");
            sb.Append(part);
        }
        return sb.ToString();
    }

    /// <summary>(label, text) of each "**Label:** text" / "## Label" section; text before the first one has no label.</summary>
    public static List<(string Label, string Text)> ProfileSections(string text)
    {
        var list = new List<(string Label, string Text)>();
        string label = "";
        var body = new StringBuilder();
        void Flush() { if (body.ToString().Trim().Length > 0 || label.Length > 0) list.Add((label, body.ToString().Trim())); body.Clear(); }
        foreach (var line in text.Replace("\r\n", "\n").Split('\n'))
        {
            var m = Regex.Match(line, @"^\s*(?:#{2,6}\s*(?<l>[^:\n]+?)\s*:?\s*$|\*\*(?<l>[^*:\n]+?)\s*:?\s*\*\*\s*:?\s*(?<rest>.*)$)");
            if (m.Success)
            {
                Flush();
                label = m.Groups["l"].Value.Trim();
                body.AppendLine(m.Groups["rest"].Value);
            }
            else body.AppendLine(line);
        }
        Flush();
        return list;
    }

    private static string Flatten(string text) =>
        Regex.Replace(Regex.Replace(text, @"\*\*|^\s*(?:[-*]|\d+\.)\s+", "", RegexOptions.Multiline), @"\s*\n\s*", " · ").Trim(' ', '·');

    private static string Clip(string s, int max) => s.Length > max ? s[..Math.Max(0, max - 1)].TrimEnd() + "…" : s;

    public static bool IsProfile(AuroraNote note) =>
        string.Equals(Path.GetFileName(note.File), ProfileFile, StringComparison.OrdinalIgnoreCase)
        || Regex.IsMatch(Fold(note.Title), @"^(?:profilo|chi sono|su di me|presentazione)\b");

    /// <summary>
    /// Creates the note, or replaces the one with the same title (in any area; a new area moves it). Area and status not
    /// given = those of the existing note, else "generale" / "definitiva". A temporary note without a date lasts
    /// <see cref="DefaultTemporaryDays"/> days. A note saved this way by the user (not <paramref name="learned"/>) is the user's own.
    /// </summary>
    public AuroraNote Save(string title, string text, string? area = null, string? status = null, DateTime? expires = null, bool learned = false, string? source = null)
    {
        title = Regex.Replace(title.Trim(), @"\s+", " ");
        if (title.Length == 0) throw new ArgumentException("title is required");
        if (title.Length > 100) title = title[..100];
        text = WithoutLinkBlock(text).Trim();
        if (text.Length > MaxNoteChars) text = text[..MaxNoteChars];
        lock (_lock)
        {
            // No rescan here: if the file changed elsewhere since Aurora last read it, the store keeps both versions.
            if (_loadedFrom != Folder) Load();
            var existing = Find(title);
            // A note of another area never takes the place of a conversation that happens to have the same title.
            if (existing?.Area == Conversations && area is not null && NormalizeArea(area) != Conversations) existing = null;
            var now = _now();
            var a = area is null ? existing?.Area ?? General : NormalizeArea(area);
            var st = status is null ? existing?.Status ?? Definitive : NormalizeStatus(status);
            DateTime? until = st == Temporary ? (expires ?? (status is null ? existing?.Expires : null) ?? now.Date.AddDays(DefaultTemporaryDays)) : null;
            var dir = a == General ? "" : a;
            var rel = existing is not null && string.Equals(Path.GetDirectoryName(Rel(existing.File)) ?? "", dir, StringComparison.OrdinalIgnoreCase)
                ? Rel(existing.File) : UniqueRel(Path.Combine(dir, FileName(title)));
            var head = new StringBuilder($"# {title}\n").Append($"stato: {st}\n");
            if (until is { } u) head.Append($"scade: {u:yyyy-MM-dd}\n");
            source = learned ? null : CleanSource(source ?? existing?.Source);
            if (learned) head.Append($"fonte: {LearnedSource}\n");
            else if (source is not null) head.Append($"fonte: {source}\n");
            // Properties added in Obsidian stay at the top of the file, where Obsidian wants them.
            var properties = existing is null ? "" : Frontmatter(Store.KnownRaw(Rel(existing.File)) ?? "");
            var written = Store.Write(rel, $"{properties}{head}\n{text}\n");
            if (existing is not null && Rel(existing.File) != rel && written == rel) // moved to another area
            {
                Store.Delete(Rel(existing.File));
                _notes.RemoveAll(n => n.Note.File == existing.File);
            }
            var note = new AuroraNote(written == rel ? title : $"{title} (conflitto)", text, now, Path.Combine(Folder, written), a, st, until, learned, source);
            _notes.RemoveAll(n => string.Equals(n.Note.File, note.File, StringComparison.OrdinalIgnoreCase));
            _notes.Add((note, Words(note.Title).ToArray(), Words(text).ToArray()));
            Relink();
            return note;
        }
    }

    /// <summary>
    /// Adds a line to the summary of a conversation: in the note named after its topic <paramref name="topic"/>, or, when
    /// there is no usable title, in today's "Conversazioni del …" note. Archived after <see cref="ConversationDays"/> days.
    /// </summary>
    public AuroraNote AddConversationSummary(string summary, string? topic = null)
    {
        lock (_lock)
        {
            var now = _now();
            var title = TopicTitle(topic) is { } t ? ConversationTitle(t) : null;
            var line = title is null ? $"- {now:HH:mm} {summary.Trim()}" : $"- {now:dd/MM HH:mm} {summary.Trim()}";
            title ??= $"Conversazioni del {now:dd/MM/yyyy}";
            var before = Find(title);
            var lines = (before?.Text.Split('\n') ?? Array.Empty<string>()).Append(line);
            return Save(before?.Title ?? title, Newest(lines), Conversations, Temporary, now.Date.AddDays(ConversationDays), learned: true);
        }
    }

    /// <summary>A topic usable as a title (tidied, short), or null: empty or as generic as "Conversazione".</summary>
    public static string? TopicTitle(string? topic)
    {
        var t = Regex.Replace(topic ?? "", @"[\[\]#\p{Cc}]", " ");
        t = Regex.Replace(t, @"\s+", " ").Trim(' ', '.', ',', ':', ';', '"', '\'', '«', '»', '“', '”', '-');
        if (t.Length > 60) t = t[..(t.LastIndexOf(' ', 60) is > 20 and var cut ? cut : 60)];
        if (t.Length < 3 || Regex.IsMatch(Fold(t), @"^(?:conversazion[ei](?: del\b.*)?|chiacchierata|argomento|titolo|varie|generico|riassunto)$")) return null;
        return char.ToUpperInvariant(t[0]) + t[1..];
    }

    /// <summary>The title to use for a conversation on this topic, never the one of another note; null when both are taken.</summary>
    private string? ConversationTitle(string topic)
    {
        foreach (var title in new[] { topic, topic + " (conversazione)" })
            if (Find(title) is not { } other || other.Area == Conversations && other.Learned)
                return title;
        return null;
    }

    /// <summary>The last lines that fit in a note: when it is full the oldest summaries go, not the newest.</summary>
    private static string Newest(IEnumerable<string> lines)
    {
        var list = lines.ToList();
        while (list.Count > 1 && list.Sum(l => l.Length + 1) > MaxNoteChars) list.RemoveAt(0);
        return string.Join("\n", list);
    }

    /// <summary>One summary line of a note still named after its day, with that day.</summary>
    public sealed record DatedSummary(AuroraNote Note, DateTime Day, string Line);

    /// <summary>The summaries still in notes called "Conversazioni del …", oldest first.</summary>
    public IReadOnlyList<DatedSummary> DatedSummaries()
    {
        lock (_lock)
        {
            Load();
            var list = new List<DatedSummary>();
            foreach (var note in _notes.Select(n => n.Note).Where(n => n.Area == Conversations && n.Learned))
            {
                var m = Regex.Match(note.Title, @"^Conversazion[ei] del (\d{2}/\d{2}/\d{4})$", RegexOptions.IgnoreCase);
                if (!m.Success || !DateTime.TryParseExact(m.Groups[1].Value, "dd/MM/yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)) continue;
                // A line that does not start with "- " goes on from the one above.
                list.AddRange(Regex.Split(note.Text.Trim(), @"\n(?=- )").Where(l => l.Trim().Length > 0).Select(l => new DatedSummary(note, day, l.Trim())));
            }
            return list.OrderBy(s => s.Day).ToList();
        }
    }

    /// <summary>
    /// Moves summaries from the notes named after a day to notes named after their topic. A summary without a usable
    /// topic stays where it is; an emptied day note is deleted. Returns the topic notes written.
    /// </summary>
    public IReadOnlyList<AuroraNote> Retitle(IReadOnlyList<(DatedSummary Summary, string? Topic)> summaries)
    {
        lock (_lock)
        {
            Load();
            var moved = new HashSet<DatedSummary>();
            var written = new List<AuroraNote>();
            // Written oldest first, so the most recent topic is also the most recently saved.
            var topics = summaries.Where(s => TopicTitle(s.Topic) is not null)
                .GroupBy(s => Fold(TopicTitle(s.Topic)!), s => s).OrderBy(g => g.Max(s => s.Summary.Day));
            foreach (var group in topics)
            {
                if (ConversationTitle(TopicTitle(group.First().Topic)!) is not { } title) continue;
                var existing = Find(title);
                var lines = group.Select(s => Regex.Replace(s.Summary.Line, @"^- (?=\d{2}:\d{2} )", $"- {s.Summary.Day:dd/MM} "))
                    .Concat(existing?.Text.Split('\n') ?? Array.Empty<string>());
                var until = group.Max(s => s.Summary.Note.Expires) ?? _now().Date.AddDays(ConversationDays);
                if (existing?.Expires > until) until = existing.Expires.Value;
                written.Add(Save(existing?.Title ?? title, Newest(lines), Conversations, Temporary, until, learned: true));
                moved.UnionWith(group.Select(s => s.Summary));
            }
            foreach (var day in summaries.Select(s => s.Summary).GroupBy(s => s.Note.Title).ToList())
            {
                if (!day.Any(moved.Contains)) continue;
                var left = day.Where(s => !moved.Contains(s)).Select(s => s.Line).ToList();
                if (left.Count == 0) Delete(day.Key);
                else Save(day.Key, string.Join("\n", left), Conversations, Temporary, day.First().Note.Expires, learned: true);
            }
            return written;
        }
    }

    /// <summary>The most recent conversation summary, or null.</summary>
    public AuroraNote? LastConversation() { lock (_lock) { Load(); return _notes.Select(n => n.Note).Where(n => n.Area == Conversations).MaxBy(LastSaid); } }

    /// <summary>When the last line of a conversation note was said (retitling rewrites old ones, so not the file's date).</summary>
    private static DateTime LastSaid(AuroraNote note)
    {
        var day = Regex.Match(note.Title, @"\d{2}/\d{2}/\d{4}");
        DateTime? last = null;
        foreach (Match m in Regex.Matches(note.Text, @"^- (?:(\d{2}/\d{2}) )?(\d{2}:\d{2}) ", RegexOptions.Multiline))
        {
            var date = m.Groups[1].Success ? $"{m.Groups[1].Value}/{note.Updated.Year}" : day.Success ? day.Value : $"{note.Updated:dd/MM/yyyy}";
            if (!DateTime.TryParseExact($"{date} {m.Groups[2].Value}", "dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var at)) continue;
            if (at > note.Updated.AddDays(1)) at = at.AddYears(-1); // said in December, saved in January
            if (last is null || at > last) last = at;
        }
        return last ?? note.Updated;
    }

    /// <summary>The note with this title (case and accents ignored), or null.</summary>
    public AuroraNote? Find(string title)
    {
        lock (_lock)
        {
            Load();
            var t = Fold(title.Trim());
            // A fact and a conversation may share a title: the fact wins.
            return _notes.Select(n => n.Note).Where(n => Fold(n.Title) == t).OrderBy(n => n.Area == Conversations).FirstOrDefault();
        }
    }

    /// <summary>
    /// A note of the same area about the same thing as <paramref name="title"/> ("Musica preferita" / "Musica che
    /// preferisco"): at least half of the title's words in common. Used to update instead of adding a duplicate.
    /// </summary>
    public AuroraNote? Similar(string title, string area)
    {
        var words = Words(title).Where(w => w.Length >= 3 && !Stop.Contains(w)).Distinct().ToList();
        if (words.Count == 0) return null;
        lock (_lock)
        {
            Load();
            area = NormalizeArea(area);
            return _notes.Where(n => n.Note.Area == area)
                .Select(n => (n.Note, common: words.Count(w => n.Title.Any(x => Match(x, w))), size: Math.Min(words.Count, Math.Max(1, n.Title.Count(x => x.Length >= 3 && !Stop.Contains(x))))))
                .Where(x => x.common > 0 && x.common * 2 >= x.size)
                .OrderByDescending(x => x.common).Select(x => x.Note).FirstOrDefault();
        }
    }

    /// <summary>Area named in any common way ("Università", "studio", "gusti"…); unknown = "generale".</summary>
    public static string NormalizeArea(string? area)
    {
        var a = Fold(area ?? "").Trim();
        if (Regex.IsMatch(a, @"^personal")) return "personale";
        if (Regex.IsMatch(a, @"^(?:univ|studi|scuol|esam)")) return "universita";
        if (Regex.IsMatch(a, @"^progett")) return "progetti";
        if (Regex.IsMatch(a, @"^(?:prefer|gust)")) return "preferenze";
        if (Regex.IsMatch(a, @"^(?:routin|abitudin|orari)")) return "routine";
        if (Regex.IsMatch(a, @"^convers")) return Conversations;
        return General;
    }

    public static string NormalizeStatus(string? status)
    {
        var s = Fold(status ?? "");
        if (Regex.IsMatch(s, @"provvis|tempor")) return Temporary;
        if (Regex.IsMatch(s, @"verific|dubb|incert|ipotes")) return ToVerify;
        return Definitive;
    }

    /// <summary>The area a request is most likely about, to favour its notes; null when it says nothing about it.</summary>
    public static string? GuessArea(string text)
    {
        var t = Fold(text);
        if (Regex.IsMatch(t, @"\b(?:universit\w*|esam\w*|lezion\w*|cors[oi]|professor\w*|tesi|cfu|crediti|appell\w*|sessione|studi\w*)\b")) return "universita";
        if (Regex.IsMatch(t, @"\b(?:progett\w*|esp32|arduino|raspberry|prototip\w*|codice|repository)\b")) return "progetti";
        if (Regex.IsMatch(t, @"\b(?:sveglia|mattin\w*|orari\w*|routine|abitudin\w*|palestra|ogni giorno|di solito|allenament\w*)\b")) return "routine";
        if (Regex.IsMatch(t, @"\b(?:piac\w*|prefer\w*|musica|canzon\w*|gust\w*|consigl\w*|film|serie|mangi\w*|cibo)\b")) return "preferenze";
        if (Regex.IsMatch(t, @"\b(?:famigli\w*|amic\w*|compleann\w*|fidanzat\w*|ragazz[ao]|mamma|papa|fratell\w*|sorell\w*)\b")) return "personale";
        return null;
    }

    public bool Delete(string title)
    {
        lock (_lock)
        {
            Load();
            var note = Find(title);
            if (note is null) return false;
            Store.Delete(Rel(note.File));
            _notes.RemoveAll(n => n.Note.File == note.File);
            Relink();
            return true;
        }
    }

    // ------------------------------------------------------------------ knowledge base (Aurora OS → Memoria)

    /// <summary>Id of a note for the app: its path inside the memory folder, with '/' (never a full path).</summary>
    public string IdOf(AuroraNote note) => Rel(note.File).Replace('\\', '/');

    /// <summary>The note with this id, or null (ids outside the memory folder are refused).</summary>
    public AuroraNote? ById(string id)
    {
        // ".." only as a folder of the path: a title such as "Aspetta... e poi" is a normal file name.
        if (string.IsNullOrWhiteSpace(id) || id.Split('/', '\\').Contains("..") || Path.IsPathRooted(id)) return null;
        lock (_lock)
        {
            Load();
            return _notes.Select(n => n.Note).FirstOrDefault(n => string.Equals(IdOf(n), id.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase));
        }
    }

    /// <summary>
    /// The user edits a note (also its title): it becomes the user's own (no longer "learned"), keeps its source, and a
    /// new title must not belong to another note. <paramref name="id"/> null = a new note.
    /// </summary>
    public AuroraNote Edit(string? id, string title, string text, string? area, string? status, DateTime? expires)
    {
        lock (_lock)
        {
            var old = id is null ? null : ById(id) ?? throw new ArgumentException("La nota non c'è più: ricarica l'elenco");
            var same = Find(title);
            if (same is not null && (old is null || same.File != old.File))
                throw new ArgumentException($"C'è già una nota «{same.Title}»: cambia titolo o modifica quella");
            var saved = Save(title, text, area ?? old?.Area, status ?? old?.Status, expires ?? old?.Expires, learned: false, source: old?.Source);
            if (old is not null && !string.Equals(old.File, saved.File, StringComparison.OrdinalIgnoreCase) && Fold(old.Title) != Fold(saved.Title))
            {
                Store.Delete(Rel(old.File));
                _notes.RemoveAll(n => n.Note.File == old.File);
                Relink();
            }
            return saved;
        }
    }

    /// <summary>"Giusto": a note Aurora learned or marked to verify becomes a lasting note of the user.</summary>
    public AuroraNote? Confirm(string id)
    {
        lock (_lock)
        {
            var n = ById(id);
            if (n is null) return null;
            return Save(n.Title, n.Text, n.Area, n.Status == ToVerify ? Definitive : n.Status, n.Expires, learned: false, source: n.Source);
        }
    }

    public bool DeleteById(string id)
    {
        lock (_lock)
        {
            var n = ById(id);
            if (n is null) return false;
            Store.Delete(Rel(n.File));
            _notes.RemoveAll(x => x.Note.File == n.File);
            Relink();
            return true;
        }
    }

    /// <summary>Notes to review: learned by Aurora or to verify (daily conversation summaries excluded).</summary>
    public IReadOnlyList<AuroraNote> ToReview()
    {
        lock (_lock)
        {
            Load();
            return _notes.Select(n => n.Note).Where(n => n.Area != Conversations && (n.Learned || n.Status == ToVerify)).OrderByDescending(n => n.Updated).ToList();
        }
    }

    private static string? CleanSource(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        s = Regex.Replace(s, @"\s+", " ").Trim();
        return s.Length > 160 ? s[..160] : s;
    }

    /// <summary>True when the request shares any keyword with the user's profile (e.g. a hobby or a project named there).</summary>
    public bool TouchesProfile(string query) => Search(query, int.MaxValue, minScore: 0, excerptChars: 1).Any(h => IsProfile(h.Note));

    /// <summary>The notes that best match <paramref name="query"/>; <paramref name="minScore"/> filters weak matches.</summary>
    public IReadOnlyList<NoteHit> Search(string query, int max = 5, double minScore = 0, int excerptChars = 500, string? area = null, int projectExcerptChars = 0)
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
                // The area the request is about counts more; guesses and old learned notes count less.
                if (area is not null && note.Area == area) score *= 1.5;
                if (note.Status == ToVerify) score *= 0.8;
                if (note.Learned && _now() - note.Updated > LearnedAging) score *= 0.6;
                // Fresh notes win ties: the newest version of a fact is usually the right one.
                score += Math.Max(0, 0.05 - (_now() - note.Updated).TotalDays / 3650);
                hits.Add(new NoteHit(note, score, Excerpt(note.Text, terms, note.Area == "progetti" && projectExcerptChars > excerptChars ? projectExcerptChars : excerptChars)));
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
        var today = _now().Date;
        foreach (var (rel, raw, modified) in Store.Scan(MaxNotes, MaxNoteChars * 2))
        {
            var (title, text, meta) = Parse(raw, Path.GetFileNameWithoutExtension(rel));
            var sub = Path.GetDirectoryName(rel) is { Length: > 0 } d ? d.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)[0] : "";
            var area = sub.Length > 0 ? NormalizeArea(sub) : meta.TryGetValue("area", out var ma) ? NormalizeArea(ma) : General;
            var status = meta.TryGetValue("stato", out var ms) ? NormalizeStatus(ms) : Definitive;
            DateTime? expires = meta.TryGetValue("scade", out var me) && DateTime.TryParseExact(me, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var e) ? e : null;
            if (status == Temporary && expires is { } until && until < today) { Store.Archive(rel, Path.Combine(ArchiveFolder, area, Path.GetFileName(rel))); continue; }
            var learned = meta.TryGetValue("fonte", out var mf) && Fold(mf).StartsWith("imparat", StringComparison.Ordinal) && Fold(mf).Contains("aurora", StringComparison.Ordinal);
            var source = !learned && mf is { Length: > 0 } ? mf : null;
            var file = IsSlugNamed(raw, rel, title) ? Store.Rename(rel, Path.Combine(Path.GetDirectoryName(rel) ?? "", FileName(title))) : rel;
            notes.Add((new AuroraNote(title, text, modified, Path.Combine(dir, file), area, status, expires, learned, source), Words(title).ToArray(), Words(text).ToArray()));
        }
        _notes = notes;
        _loadedFrom = dir;
        _scanned = DateTime.UtcNow;
        Relink();
        ObsidianStyle.Apply(dir);
    }

    private string Rel(string file) => Path.GetRelativePath(Folder, file);

    private string UniqueRel(string rel)
    {
        if (!_notes.Any(n => string.Equals(Rel(n.Note.File), rel, StringComparison.OrdinalIgnoreCase)) && !File.Exists(Path.Combine(Folder, rel))) return rel;
        var stem = Path.Combine(Path.GetDirectoryName(rel) ?? "", Path.GetFileNameWithoutExtension(rel));
        for (var i = 2; ; i++)
        {
            var r = $"{stem}-{i}.md";
            if (!_notes.Any(n => string.Equals(Rel(n.Note.File), r, StringComparison.OrdinalIgnoreCase)) && !File.Exists(Path.Combine(Folder, r))) return r;
        }
    }

    /// <summary>
    /// "# Title" on the first line, then optional "stato:", "scade:", "fonte:", "area:" lines, then the text. Files written
    /// by hand without a title use the file name; without those lines they are lasting notes of the user.
    /// </summary>
    private static (string Title, string Text, Dictionary<string, string> Meta) Parse(string raw, string fileName)
    {
        var lines = WithoutLinkBlock(raw.Replace("\r\n", "\n")).Split('\n').ToList();
        lines.RemoveRange(0, Frontmatter(raw).Count(c => c == '\n'));
        // "esame-di-analisi" is read as words; a name with spaces is already the title, hyphens included.
        var title = fileName.Contains(' ') ? fileName : fileName.Replace('-', ' ');
        if (lines.Count > 0 && lines[0].StartsWith("# ", StringComparison.Ordinal)) { title = lines[0][2..].Trim(); lines.RemoveAt(0); }
        var meta = new Dictionary<string, string>(StringComparer.Ordinal);
        var i = 0;
        while (i < lines.Count && lines[i].Trim().Length == 0) i++;
        for (; i < lines.Count; i++)
        {
            var m = Regex.Match(lines[i], @"^\s*(area|stato|scade|fonte)\s*:\s*(.*?)\s*$", RegexOptions.IgnoreCase);
            if (!m.Success) break;
            meta[m.Groups[1].Value.ToLowerInvariant()] = m.Groups[2].Value;
        }
        return (title, string.Join("\n", lines.Skip(i)).Trim(), meta);
    }

    /// <summary>The "---" block of properties at the top of a file (Obsidian), line ends normalised; "" when there is none.</summary>
    private static string Frontmatter(string raw)
    {
        var m = Regex.Match(raw.Replace("\r\n", "\n"), @"\A---\n(?:.*\n)*?---[ \t]*\n");
        return m.Success ? m.Value : "";
    }

    private static readonly Regex ReservedName = new(@"^(?:con|prn|aux|nul|com\d|lpt\d)(?:\.|$)", RegexOptions.IgnoreCase);

    /// <summary>
    /// The file is named after the title, so that [[Titolo]] also opens the note in Obsidian. Characters that Windows or
    /// Obsidian do not allow in a name are replaced.
    /// </summary>
    public static string FileName(string title)
    {
        var s = Regex.Replace(title, @"\s*:\s+", " - ");
        s = Regex.Replace(s, @"[/\\:|]", "-");
        s = Regex.Replace(s, @"[*?""<>#^\[\]\p{Cc}]", " ");
        s = Regex.Replace(s, @"\s+", " ").Trim(' ', '.');
        if (s.Length > 80) s = s[..80].Trim(' ', '.');
        if (ReservedName.IsMatch(s)) s = $"nota {s}";
        return (s.Length == 0 ? "nota" : s) + ".md";
    }

    /// <summary>
    /// A note written by an earlier Aurora, which named files "esame-di-analisi.md": it has its "# Titolo" line and
    /// the name made from it. Files named by the user are left as they are, and so is the profile.
    /// </summary>
    private static bool IsSlugNamed(string raw, string rel, string title)
    {
        var name = Path.GetFileName(rel);
        if (string.Equals(name, ProfileFile, StringComparison.OrdinalIgnoreCase)) return false;
        var body = raw.Replace("\r\n", "\n")[Frontmatter(raw).Length..];
        if (!body.StartsWith("# ", StringComparison.Ordinal)) return false;
        var slug = Regex.Replace(Fold(title), @"[^a-z0-9]+", "-").Trim('-');
        if (slug.Length > 60) slug = slug[..60].Trim('-');
        var stem = Path.GetFileNameWithoutExtension(name);
        return slug.Length > 0 && Regex.IsMatch(stem, $@"^{slug}(?:-\d{{1,3}})?$") && !string.Equals(name, FileName(title), StringComparison.Ordinal);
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
