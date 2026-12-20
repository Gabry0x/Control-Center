using System.Globalization;
using Microsoft.Data.Sqlite;
using PcControlCenter.Core.Storage;
using PcControlCenter.Core.Text;

namespace PcControlCenter.Core.FileSearch;

public sealed record IndexedFile(long Id, string FolderId, string RelativePath, string Name, string Extension, long Size, DateTimeOffset Modified, bool HasText)
{
    /// <summary>The folder part of the relative path ("Casa/2026"), empty at the top of the authorised folder.</summary>
    public string RelativeDirectory => Path.GetDirectoryName(RelativePath.Replace('\\', '/'))?.Replace('\\', '/') ?? "";
}

public sealed record FileHit(IndexedFile File, bool InName, bool InText, string? Snippet, double Rank)
{
    /// <summary>Found by meaning (EmbeddingGemma), not by the words typed.</summary>
    public bool BySense { get; init; }
}

/// <summary>What the embedding model reads for one file: its name, place and the start of its text (or, for a picture, the picture).</summary>
public sealed record VectorWork(long Id, long Stamp, string Name, string Place, string Text)
{
    /// <summary>A picture the multimodal model should look at (not just its name).</summary>
    public bool Picture { get; init; }
}

/// <summary>Kinds of file the search can be narrowed to.</summary>
public static class FileKinds
{
    public static readonly IReadOnlyDictionary<string, string[]> Extensions = new Dictionary<string, string[]>(StringComparer.Ordinal)
    {
        ["documenti"] = new[] { ".pdf", ".doc", ".docx", ".odt", ".rtf", ".txt", ".md", ".xls", ".xlsx", ".ods", ".csv", ".ppt", ".pptx", ".odp" },
        ["pdf"] = new[] { ".pdf" },
        ["fogli"] = new[] { ".xls", ".xlsx", ".ods", ".csv" },
        ["presentazioni"] = new[] { ".ppt", ".pptx", ".odp" },
        ["immagini"] = new[] { ".jpg", ".jpeg", ".png", ".gif", ".webp", ".heic", ".bmp", ".tif", ".tiff", ".svg" },
        ["video"] = new[] { ".mp4", ".mkv", ".mov", ".avi", ".webm" },
        ["audio"] = new[] { ".mp3", ".wav", ".flac", ".m4a", ".ogg" },
        ["codice"] = new[] { ".cs", ".kt", ".java", ".py", ".js", ".ts", ".c", ".cpp", ".h", ".rs", ".go", ".ino", ".sql", ".sh", ".ps1" },
        ["archivi"] = new[] { ".zip", ".7z", ".rar", ".tar", ".gz" },
    };

    public static readonly string[] Names = Extensions.Keys.ToArray();
}

/// <summary>
/// The local search index (SQLite + FTS5, BM25 ranking) of the authorised folders: name, place and, when allowed, the
/// text read from the file. It lives in the agent's data folder, never in the Drive memory folder, and can be deleted
/// at any time: it is rebuilt from the folders.
/// </summary>
public sealed class FileIndex : IDisposable
{
    private static readonly DbMigration[] Migrations =
    {
        new(1, """
               CREATE TABLE files(
                 id INTEGER PRIMARY KEY, folder TEXT NOT NULL, rel TEXT NOT NULL, name TEXT NOT NULL, ext TEXT NOT NULL,
                 size INTEGER NOT NULL, modified INTEGER NOT NULL, has_text INTEGER NOT NULL DEFAULT 0, UNIQUE(folder, rel));
               CREATE INDEX files_modified ON files(modified);
               CREATE VIRTUAL TABLE files_fts USING fts5(name, place, body, tokenize = 'unicode61 remove_diacritics 2');
               """),
        new(2, """
               CREATE TABLE vectors(id INTEGER PRIMARY KEY, stamp INTEGER NOT NULL, model TEXT NOT NULL, vec BLOB NOT NULL);
               """),
        // 1 = the vector of a picture was made by looking at it (multimodal model), not only from its name.
        new(3, "ALTER TABLE vectors ADD COLUMN media INTEGER NOT NULL DEFAULT 0;"),
    };

    /// <summary>At most this many files get a vector (the rest stay findable by words).</summary>
    public const int MaxVectors = 50_000;

    /// <summary>Words that say what to do, not what to find ("cercami il file della luce").</summary>
    private static readonly HashSet<string> StopWords = new(StringComparer.Ordinal)
    {
        "il", "lo", "la", "i", "gli", "le", "l", "un", "una", "uno", "di", "del", "della", "dello", "dei", "delle", "degli", "da", "dal", "dalla",
        "a", "al", "alla", "in", "nel", "nella", "su", "sul", "per", "con", "e", "o", "che", "mi", "me", "cerca", "cercami", "trova", "trovami",
        "file", "documento", "documenti", "quel", "quello", "quella", "the", "of", "and",
    };

    private readonly string _path;
    private LocalDatabase _db;
    private readonly object _lock = new();

    public FileIndex(string path)
    {
        _path = path;
        _db = LocalDatabase.Open(path, Migrations);
    }

    private LocalDatabase Db { get { lock (_lock) return _db; } }

    public long SizeBytes() => LocalDatabase.SizeOnDisk(_path);

    /// <summary>Deletes the index file and starts an empty one.</summary>
    public void Reset()
    {
        lock (_lock)
        {
            _db.Dispose();
            LocalDatabase.DeleteFiles(_path);
            _db = LocalDatabase.Open(_path, Migrations);
        }
    }

    public int Count(string? folderId = null) => folderId is null
        ? (int)Db.Scalar<long>("SELECT COUNT(*) FROM files")
        : (int)Db.Scalar<long>("SELECT COUNT(*) FROM files WHERE folder = $f", ("$f", folderId));

    /// <summary>What is indexed for one folder: relative path → (id, size, modified ticks, has text).</summary>
    public Dictionary<string, (long Id, long Size, long Modified, bool HasText)> Known(string folderId) => Db.Use(c =>
    {
        var map = new Dictionary<string, (long, long, long, bool)>(StringComparer.Ordinal);
        using var cmd = LocalDatabase.Command(c, "SELECT rel, id, size, modified, has_text FROM files WHERE folder = $f", ("$f", folderId));
        using var r = cmd.ExecuteReader();
        while (r.Read()) map[r.GetString(0)] = (r.GetInt64(1), r.GetInt64(2), r.GetInt64(3), r.GetInt64(4) == 1);
        return map;
    });

    /// <summary>Adds or replaces one file. <paramref name="text"/> null = findable by name and place only.</summary>
    public long Upsert(string folderId, string folderName, string rel, long size, DateTimeOffset modified, string? text)
    {
        rel = rel.Replace('\\', '/');
        var name = Path.GetFileName(rel);
        var ext = Path.GetExtension(rel).ToLowerInvariant();
        long id = 0;
        Db.InTransaction((c, tx) =>
        {
            using (var cmd = LocalDatabase.Command(c, """
                INSERT INTO files(folder, rel, name, ext, size, modified, has_text) VALUES($f, $r, $n, $e, $s, $m, $t)
                ON CONFLICT(folder, rel) DO UPDATE SET name = $n, ext = $e, size = $s, modified = $m, has_text = $t
                RETURNING id
                """, ("$f", folderId), ("$r", rel), ("$n", name), ("$e", ext), ("$s", size), ("$m", modified.UtcTicks), ("$t", text is null ? 0 : 1)))
            {
                cmd.Transaction = tx;
                id = Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
            }
            using (var del = LocalDatabase.Command(c, "DELETE FROM files_fts WHERE rowid = $id", ("$id", id))) { del.Transaction = tx; del.ExecuteNonQuery(); }
            using var ins = LocalDatabase.Command(c, "INSERT INTO files_fts(rowid, name, place, body) VALUES($id, $n, $p, $b)",
                ("$id", id), ("$n", Words(Path.GetFileNameWithoutExtension(name)) + " " + ext.TrimStart('.')), ("$p", folderName + " " + Words(Path.GetDirectoryName(rel) ?? "")), ("$b", text ?? ""));
            ins.Transaction = tx;
            ins.ExecuteNonQuery();
        });
        return id;
    }

    public void Remove(long id) => Db.InTransaction((c, tx) =>
    {
        foreach (var sql in new[] { "DELETE FROM files_fts WHERE rowid = $id", "DELETE FROM vectors WHERE id = $id", "DELETE FROM files WHERE id = $id" })
        {
            using var cmd = LocalDatabase.Command(c, sql, ("$id", id));
            cmd.Transaction = tx;
            cmd.ExecuteNonQuery();
        }
    });

    public void RemoveFolder(string folderId) => Db.InTransaction((c, tx) =>
    {
        foreach (var sql in new[] { "DELETE FROM files_fts WHERE rowid IN (SELECT id FROM files WHERE folder = $f)", "DELETE FROM vectors WHERE id IN (SELECT id FROM files WHERE folder = $f)", "DELETE FROM files WHERE folder = $f" })
        {
            using var cmd = LocalDatabase.Command(c, sql, ("$f", folderId));
            cmd.Transaction = tx;
            cmd.ExecuteNonQuery();
        }
    });

    /// <summary>Folders in the index that are no longer authorised (removed while the agent was off).</summary>
    public IReadOnlyList<string> FolderIds() => Db.Use(c =>
    {
        using var cmd = LocalDatabase.Command(c, "SELECT DISTINCT folder FROM files");
        using var r = cmd.ExecuteReader();
        var list = new List<string>();
        while (r.Read()) list.Add(r.GetString(0));
        return list;
    });

    public IndexedFile? Get(long id) => Db.Use(c =>
    {
        using var cmd = LocalDatabase.Command(c, "SELECT id, folder, rel, name, ext, size, modified, has_text FROM files WHERE id = $id", ("$id", id));
        using var r = cmd.ExecuteReader();
        return r.Read() ? Read(r) : null;
    });

    /// <summary>
    /// Finds files whose name, place or text contain all the words (prefixes too: "bollett" finds "bolletta"); if none
    /// has all of them, those with any. Ranked by BM25 with the name counting most.
    /// </summary>
    public IReadOnlyList<FileHit> Search(string query, string? kind = null, DateTimeOffset? since = null, int max = 10, IReadOnlyCollection<string>? folderIds = null)
    {
        var words = TextMatch.Norm(query).Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => !StopWords.Contains(w)).Distinct().Take(12).ToList();
        if (words.Count == 0) return Array.Empty<FileHit>();
        var terms = words.Select(w => "\"" + w.Replace("\"", "") + "\"*").ToList();
        var hits = Run(string.Join(" ", terms), words, kind, since, max, folderIds);
        if (hits.Count == 0 && terms.Count > 1) hits = Run(string.Join(" OR ", terms), words, kind, since, max, folderIds);
        return hits;
    }

    private List<FileHit> Run(string match, List<string> words, string? kind, DateTimeOffset? since, int max, IReadOnlyCollection<string>? folderIds)
    {
        var filters = new List<string>();
        var args = new List<(string, object?)> { ("$q", match), ("$max", Math.Clamp(max, 1, 50)) };
        if (kind is not null && FileKinds.Extensions.TryGetValue(kind, out var exts))
        {
            filters.Add("f.ext IN (" + string.Join(",", exts.Select((_, i) => "$e" + i)) + ")");
            args.AddRange(exts.Select((e, i) => ("$e" + i, (object?)e)));
        }
        if (since is { } s) { filters.Add("f.modified >= $since"); args.Add(("$since", s.UtcTicks)); }
        if (folderIds is { Count: > 0 })
        {
            filters.Add("f.folder IN (" + string.Join(",", folderIds.Select((_, i) => "$d" + i)) + ")");
            args.AddRange(folderIds.Select((d, i) => ("$d" + i, (object?)d)));
        }
        var where = filters.Count == 0 ? "" : " AND " + string.Join(" AND ", filters);
        return Db.Use(c =>
        {
            using var cmd = LocalDatabase.Command(c, $"""
                SELECT f.id, f.folder, f.rel, f.name, f.ext, f.size, f.modified, f.has_text,
                       bm25(files_fts, 10.0, 3.0, 1.0) AS rank, snippet(files_fts, 2, char(2), char(3), '…', 14), files_fts.name
                FROM files_fts JOIN files f ON f.id = files_fts.rowid
                WHERE files_fts MATCH $q{where}
                ORDER BY rank LIMIT $max
                """, args.ToArray());
            using var r = cmd.ExecuteReader();
            var list = new List<FileHit>();
            while (r.Read())
            {
                var file = Read(r);
                var nameWords = TextMatch.Norm(r.GetString(10));
                var inName = words.Any(w => nameWords.Split(' ').Any(n => n.StartsWith(w, StringComparison.Ordinal)));
                var snippet = r.IsDBNull(9) ? null : r.GetString(9);
                var inText = snippet is not null && snippet.Contains('\u0002');
                list.Add(new FileHit(file, inName, inText, inText ? snippet!.Replace('\u0002', '«').Replace('\u0003', '»') : null, r.GetDouble(8)));
            }
            return list;
        });
    }

    // ---- Search by meaning ------------------------------------------------------------------------------------
    /// <summary>
    /// Files without an up-to-date vector of <paramref name="model"/>, files with text first, newest first. With
    /// <paramref name="pictures"/>, a picture whose vector came only from its name counts as missing too and is marked
    /// <see cref="VectorWork.Picture"/>.
    /// </summary>
    public IReadOnlyList<VectorWork> NeedingVectors(string model, int max, bool pictures = false)
    {
        var exts = ImagePrep.Readable;
        var inList = string.Join(",", exts.Select((_, i) => "$x" + i));
        var args = new List<(string, object?)> { ("$m", model), ("$cap", MaxVectors), ("$max", Math.Max(1, max)), ("$pic", pictures ? 1 : 0) };
        args.AddRange(exts.Select((e, i) => ("$x" + i, (object?)e)));
        return Db.Use(c =>
        {
            using var cmd = LocalDatabase.Command(c, $"""
                SELECT f.id, f.modified, files_fts.name, files_fts.place, substr(files_fts.body, 1, 1500), ($pic = 1 AND f.ext IN ({inList})) AS pic
                FROM files f JOIN files_fts ON files_fts.rowid = f.id LEFT JOIN vectors v ON v.id = f.id
                WHERE (v.id IS NULL OR v.stamp <> f.modified OR v.model <> $m OR ($pic = 1 AND f.ext IN ({inList}) AND v.media = 0))
                  AND f.id IN (SELECT id FROM files ORDER BY has_text DESC, modified DESC LIMIT $cap)
                ORDER BY f.has_text DESC, f.modified DESC LIMIT $max
                """, args.ToArray());
            using var r = cmd.ExecuteReader();
            var list = new List<VectorWork>();
            while (r.Read())
                list.Add(new VectorWork(r.GetInt64(0), r.GetInt64(1), r.GetString(2), r.GetString(3), r.IsDBNull(4) ? "" : r.GetString(4)) { Picture = r.GetInt64(5) == 1 });
            return list;
        });
    }

    /// <param name="media">The vector was made by looking at the picture.</param>
    public void SetVector(long id, long stamp, string model, float[] vector, bool media = false) =>
        Db.Execute("INSERT INTO vectors(id, stamp, model, vec, media) SELECT $id, $s, $m, $v, $media WHERE EXISTS(SELECT 1 FROM files WHERE id = $id) " +
                   "ON CONFLICT(id) DO UPDATE SET stamp = $s, model = $m, vec = $v, media = $media",
            ("$id", id), ("$s", stamp), ("$m", model), ("$v", Vectors.ToBytes(vector)), ("$media", media ? 1 : 0));

    /// <summary>Pictures that can be found by what they show (vector made by looking at them).</summary>
    public int PictureVectorCount(string model) => (int)Db.Scalar<long>("SELECT COUNT(*) FROM vectors WHERE model = $m AND media = 1", ("$m", model));

    /// <summary>Indexed pictures the multimodal model can read (within the vector cap).</summary>
    public int PictureCount()
    {
        var exts = ImagePrep.Readable;
        return (int)Db.Scalar<long>("SELECT COUNT(*) FROM files WHERE ext IN (" + string.Join(",", exts.Select((_, i) => "$x" + i)) + ")",
            exts.Select((e, i) => ("$x" + i, (object?)e)).ToArray());
    }

    /// <summary>The stored vector of a file (to find similar ones); null when it has none for this model.</summary>
    public float[]? VectorOf(long id, string model) => Db.Use(c =>
    {
        using var cmd = LocalDatabase.Command(c, "SELECT vec FROM vectors WHERE id = $id AND model = $m", ("$id", id), ("$m", model));
        return cmd.ExecuteScalar() is byte[] b ? Vectors.FromBytes(b) : null;
    });

    public int VectorCount(string model) => (int)Db.Scalar<long>("SELECT COUNT(*) FROM vectors WHERE model = $m", ("$m", model));

    public void ClearVectors() => Db.Execute("DELETE FROM vectors");

    /// <summary>Vectors of a model no longer used (they cannot be compared with the new ones).</summary>
    public void DropOtherModels(string model) => Db.Execute("DELETE FROM vectors WHERE model <> $m", ("$m", model));

    /// <summary>
    /// The files closest in meaning to <paramref name="query"/> (a normalised vector), with the same filters as
    /// <see cref="Search"/>. Only similarities of at least <paramref name="minScore"/> count.
    /// </summary>
    public IReadOnlyList<FileHit> SemanticSearch(float[] query, string model, string? kind = null, DateTimeOffset? since = null, int max = 10,
        IReadOnlyCollection<string>? folderIds = null, float minScore = 0.4f, long? except = null)
    {
        var filters = new List<string> { "v.model = $m" };
        var args = new List<(string, object?)> { ("$m", model) };
        if (except is { } x) { filters.Add("v.id <> $except"); args.Add(("$except", x)); }
        if (kind is not null && FileKinds.Extensions.TryGetValue(kind, out var exts))
        {
            filters.Add("f.ext IN (" + string.Join(",", exts.Select((_, i) => "$e" + i)) + ")");
            args.AddRange(exts.Select((e, i) => ("$e" + i, (object?)e)));
        }
        if (since is { } s) { filters.Add("f.modified >= $since"); args.Add(("$since", s.UtcTicks)); }
        if (folderIds is { Count: > 0 })
        {
            filters.Add("f.folder IN (" + string.Join(",", folderIds.Select((_, i) => "$d" + i)) + ")");
            args.AddRange(folderIds.Select((d, i) => ("$d" + i, (object?)d)));
        }
        var best = new List<(float Score, long Id)>();
        Db.Use(c =>
        {
            using var cmd = LocalDatabase.Command(c, "SELECT v.id, v.vec FROM vectors v JOIN files f ON f.id = v.id WHERE " + string.Join(" AND ", filters), args.ToArray());
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var score = Vectors.Dot(query, Vectors.FromBytes((byte[])r.GetValue(1)));
                if (score >= minScore) best.Add((score, r.GetInt64(0)));
            }
        });
        return best.OrderByDescending(b => b.Score).Take(Math.Clamp(max, 1, 50))
            .Select(b => Get(b.Id) is { } f ? new FileHit(f, false, false, null, -b.Score) { BySense = true } : null)
            .Where(h => h is not null).Select(h => h!).ToList();
    }

    private static IndexedFile Read(SqliteDataReader r) => new(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetInt64(5),
        new DateTimeOffset(r.GetInt64(6), TimeSpan.Zero), r.GetInt64(7) == 1);

    /// <summary>"bolletta_luce-dic2026" → "bolletta luce dic 2026": names split into the words people say.</summary>
    public static string Words(string name)
    {
        var s = System.Text.RegularExpressions.Regex.Replace(name, @"(?<=[a-z])(?=[A-Z])|(?<=[A-Za-z])(?=\d)|(?<=\d)(?=[A-Za-z])", " ");
        return TextMatch.Norm(s);
    }

    public void Dispose()
    {
        lock (_lock) _db.Dispose();
    }
}
