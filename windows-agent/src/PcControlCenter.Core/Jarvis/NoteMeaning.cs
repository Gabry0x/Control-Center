using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using PcControlCenter.Core.FileSearch;
using PcControlCenter.Core.Storage;

namespace PcControlCenter.Core.Jarvis;

/// <summary>
/// Search by meaning in Aurora's notes (Memoria) with the local embedding model: "quando scade l'assicurazione" finds
/// the note "Polizza auto". The notes stay in the memory folder; only their vectors are kept, in the agent's data
/// folder on this PC (never on Drive), and they can be deleted at any time: they are made again from the notes.
/// Without the model the search is by words, as before.
/// </summary>
public sealed class NoteMeaning : IClearableData, IDisposable
{
    private static readonly DbMigration[] Migrations =
    {
        new(1, "CREATE TABLE note_vectors(id TEXT PRIMARY KEY, stamp TEXT NOT NULL, model TEXT NOT NULL, vec BLOB NOT NULL);"),
    };

    /// <summary>Notes embedded during one search at most; the others follow in the background.</summary>
    public const int EmbedPerSearch = 48;
    public const float MinScore = 0.4f;

    private readonly AuroraNotes _notes;
    private readonly ITextEmbedder _embedder;
    private readonly string _path;
    private readonly object _lock = new();
    private readonly SemaphoreSlim _embedding = new(1, 1);
    private LocalDatabase _db;

    public NoteMeaning(AuroraNotes notes, ITextEmbedder embedder, string dbPath)
    {
        _notes = notes;
        _embedder = embedder;
        _path = dbPath;
        _db = LocalDatabase.Open(dbPath, Migrations);
    }

    private LocalDatabase Db { get { lock (_lock) return _db; } }

    /// <summary>The user's switch «Cerca anche per significato»; when off, the vectors are deleted and only words are used.</summary>
    public Func<bool> Enabled { get; init; } = () => true;

    // ---- IClearableData ----
    public string Id => "memory-vectors";
    public string Title => "Ricerca per significato nella Memoria";
    public string Effect => "Si ricrea dalle note; le note non vengono toccate.";
    public long SizeBytes() => LocalDatabase.SizeOnDisk(_path);

    public void Clear()
    {
        lock (_lock)
        {
            _db.Dispose();
            LocalDatabase.DeleteFiles(_path);
            _db = LocalDatabase.Open(_path, Migrations);
        }
    }

    public int VectorCount() => (int)Db.Scalar<long>("SELECT COUNT(*) FROM note_vectors WHERE model = $m", ("$m", _embedder.Model));

    /// <summary>
    /// Notes by words and by meaning, merged by rank. A note found only by meaning gets the start of its text as excerpt.
    /// If the model is missing or does not answer, it is the search by words.
    /// </summary>
    public async Task<IReadOnlyList<NoteHit>> SearchAsync(string query, int max = 5, int excerptChars = 500, string? area = null, CancellationToken ct = default)
    {
        var words = _notes.Search(query, max, excerptChars: excerptChars, area: area);
        if (string.IsNullOrWhiteSpace(query)) return words;
        if (!Enabled())
        {
            if (VectorCount() > 0) Clear();
            return words;
        }
        try
        {
            if (!await _embedder.ReadyAsync(ct)) return words;
            int remaining;
            // Notes not embedded yet wait while a document is being read; the search itself still goes by meaning.
            try { remaining = await EmbedPendingAsync(EmbedPerSearch, ct); }
            catch (Documents.ModelBusyException) { remaining = 0; }
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(20));
            var q = (await _embedder.EmbedAsync(new[] { query.Trim() }, query: true, timeout.Token))[0];
            var sense = Closest(q, max, area, excerptChars);
            if (remaining > 0) _ = Task.Run(() => EmbedPendingAsync(int.MaxValue, CancellationToken.None));
            return Merge(words, sense, max);
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or SqliteException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            return words;
        }
    }

    /// <summary>Gives a vector to up to <paramref name="max"/> notes that miss one or changed. Returns how many still miss one.</summary>
    public async Task<int> EmbedPendingAsync(int max, CancellationToken ct)
    {
        if (!await _embedding.WaitAsync(0, ct)) return 0;
        try
        {
            var model = _embedder.Model;
            var known = Known(model);
            var todo = _notes.All().Select(n => (Note: n, Id: _notes.IdOf(n), Stamp: Stamp(n)))
                .Where(x => !known.TryGetValue(x.Id, out var s) || s != x.Stamp).ToList();
            var now = todo.Take(max).ToList();
            foreach (var batch in now.Chunk(16))
            {
                ct.ThrowIfCancellationRequested();
                var vectors = await _embedder.EmbedAsync(batch.Select(x => OllamaEmbedder.Document(x.Note.Title, x.Note.Text)).ToList(), query: false, ct);
                for (var i = 0; i < batch.Length; i++)
                    Db.Execute("INSERT INTO note_vectors(id, stamp, model, vec) VALUES($id, $s, $m, $v) ON CONFLICT(id) DO UPDATE SET stamp = $s, model = $m, vec = $v",
                        ("$id", batch[i].Id), ("$s", batch[i].Stamp), ("$m", model), ("$v", Vectors.ToBytes(vectors[i])));
            }
            // Notes deleted or renamed: their vectors go too.
            var ids = _notes.All().Select(n => _notes.IdOf(n)).ToHashSet(StringComparer.Ordinal);
            foreach (var stale in known.Keys.Where(k => !ids.Contains(k)))
                Db.Execute("DELETE FROM note_vectors WHERE id = $id", ("$id", stale));
            return todo.Count - now.Count;
        }
        finally { _embedding.Release(); }
    }

    private Dictionary<string, string> Known(string model) => Db.Use(c =>
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        using var cmd = LocalDatabase.Command(c, "SELECT id, stamp, model FROM note_vectors");
        using var r = cmd.ExecuteReader();
        // A vector of another model counts as missing (stamp that never matches).
        while (r.Read()) map[r.GetString(0)] = r.GetString(2) == model ? r.GetString(1) : "";
        return map;
    });

    private List<NoteHit> Closest(float[] query, int max, string? area, int excerptChars)
    {
        var scores = new Dictionary<string, float>(StringComparer.Ordinal);
        Db.Use(c =>
        {
            using var cmd = LocalDatabase.Command(c, "SELECT id, vec FROM note_vectors WHERE model = $m", ("$m", _embedder.Model));
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var s = Vectors.Dot(query, Vectors.FromBytes((byte[])r.GetValue(1)));
                if (s >= MinScore) scores[r.GetString(0)] = s;
            }
        });
        return _notes.All()
            .Where(n => (area is null || n.Area == area) && scores.ContainsKey(_notes.IdOf(n)))
            .Select(n => new NoteHit(n, scores[_notes.IdOf(n)], n.Text.Length > excerptChars ? n.Text[..excerptChars] + "…" : n.Text))
            .OrderByDescending(h => h.Score).Take(Math.Max(1, max)).ToList();
    }

    /// <summary>Reciprocal rank fusion; a note in both lists keeps the words hit (its excerpt shows the words).</summary>
    public static IReadOnlyList<NoteHit> Merge(IReadOnlyList<NoteHit> words, IReadOnlyList<NoteHit> sense, int max)
    {
        const double K = 60;
        var score = new Dictionary<string, (double Score, NoteHit Hit)>(StringComparer.Ordinal);
        for (var i = 0; i < words.Count; i++) score[words[i].Note.File] = (1 / (K + i + 1), words[i]);
        for (var i = 0; i < sense.Count; i++)
        {
            var key = sense[i].Note.File;
            score[key] = score.TryGetValue(key, out var have) ? (have.Score + 1 / (K + i + 1), have.Hit) : (1 / (K + i + 1), sense[i]);
        }
        return score.Values.OrderByDescending(v => v.Score).Take(Math.Max(1, max)).Select(v => v.Hit).ToList();
    }

    private static string Stamp(AuroraNote n) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(n.Title + "\n" + n.Text)))[..16];

    public void Dispose()
    {
        lock (_lock) _db.Dispose();
        _embedding.Dispose();
    }
}
