using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PcControlCenter.Core.Jarvis;

/// <summary>State of the memory folder, shown to the user ("la memoria è sincronizzata?").</summary>
public sealed record MemorySyncStatus(bool Online, string Folder, int Notes, int Pending, IReadOnlyList<string> Conflicts,
    DateTime? LastScan, DateTime? LastBackup, int FilesRead);

/// <summary>
/// File side of Aurora's memory (the "Aurora Memory Manager" storage). The memory folder (usually synchronised by
/// Google Drive for desktop) is the only real copy; this class keeps, in the agent's local data folder:
/// <list type="bullet">
/// <item>an index with the content, size, date and hash of every note, so unchanged files are never read again (with
/// Drive "streaming" every read can be a download) and the memory still answers when the drive is missing;</item>
/// <item>a queue of the changes made while the folder is unreachable, written to the folder as soon as it is back;</item>
/// </list>
/// and in the memory folder: a daily backup (backup\aurora-YYYY-MM-DD.zip, last 7 kept) and a log of conflicts,
/// deletions and archived notes (sistema\registro.md). A note changed elsewhere since Aurora last read it is never
/// overwritten: Aurora's version goes into a "(conflitto …)" copy next to it, so both are kept.
/// </summary>
public sealed class AuroraMemoryStore
{
    public const string BackupFolder = "backup";
    public const string SystemFolder = "sistema";
    public const string LogFile = "registro.md";
    public const int BackupsKept = 7;
    private const int LogLines = 300;
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false };

    private readonly Func<string> _folder;
    private readonly string? _localDir;
    private readonly Func<DateTime> _now;
    private readonly Func<string, bool> _available;
    private Dictionary<string, Entry> _index = new(StringComparer.OrdinalIgnoreCase);
    private List<PendingOp> _pending = new();
    private string? _indexFor;
    private DateTime? _lastScan;
    private DateTime? _lastBackupDay;
    private string? _preparedFor;

    /// <param name="folder">The memory folder (e.g. G:\Il mio Drive\Aurora).</param>
    /// <param name="localDir">Local folder for the index and the offline queue; null = no cache (tests, old setups).</param>
    /// <param name="available">Whether the folder can be reached now; default: its drive exists.</param>
    public AuroraMemoryStore(Func<string> folder, string? localDir = null, Func<DateTime>? now = null, Func<string, bool>? available = null)
    {
        _folder = folder; _localDir = localDir; _now = now ?? (() => DateTime.Now);
        _available = available ?? DriveAvailable;
    }

    public string Folder => _folder();
    public bool Online { get; private set; } = true;
    /// <summary>Files read from the memory folder since start: unchanged files are not counted again.</summary>
    public int FilesRead { get; private set; }
    public IReadOnlyList<string> Conflicts { get; private set; } = Array.Empty<string>();

    public MemorySyncStatus Status(int notes) =>
        new(Online, Folder, notes, _pending.Count, Conflicts, _lastScan, _lastBackupDay, FilesRead);

    /// <summary>Hash of the content as Aurora last saw it (null = unknown file).</summary>
    public string? KnownHash(string rel) => _index.TryGetValue(rel, out var e) ? e.Hash : null;

    /// <summary>Content of the file as Aurora last saw it (null = unknown file).</summary>
    public string? KnownRaw(string rel) => _index.TryGetValue(rel, out var e) ? e.Raw : null;

    /// <summary>
    /// Renames a note, only when the folder can be reached and nothing is waiting to be written. Returns the path the
    /// note has now: <paramref name="rel"/> when it could not be renamed (e.g. the name is taken).
    /// </summary>
    public string Rename(string rel, string newRel)
    {
        var dir = Folder;
        if (!Online || _pending.Count > 0 || !_index.TryGetValue(rel, out var entry)) return rel;
        var from = Path.Combine(dir, rel);
        var to = Path.Combine(dir, newRel);
        try
        {
            if (!string.Equals(rel, newRel, StringComparison.OrdinalIgnoreCase) && File.Exists(to)) return rel;
            BackupOncePerDay(dir);
            File.Move(from, to);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return rel; } // in use: next time
        _index.Remove(rel);
        _index[newRel] = entry;
        SaveIndex();
        Log(dir, $"rinominato {rel} in {newRel}");
        return newRel;
    }

    // ------------------------------------------------------------------ reading

    /// <summary>
    /// Every note: (path relative to the folder, raw content, last change). Reads only files that changed since the last
    /// scan; when the folder is unreachable, answers from the index (with the queued changes).
    /// </summary>
    public IReadOnlyList<(string Rel, string Raw, DateTime Modified)> Scan(int maxFiles, int maxChars)
    {
        var dir = Folder;
        if (_indexFor != dir) LoadIndex(dir);
        Online = _available(dir);
        if (Online)
        {
            try { Directory.CreateDirectory(dir); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Online = false; }
        }
        if (Online)
        {
            Prepare(dir);
            Flush(dir);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var changed = false;
            foreach (var file in Files(dir).Take(maxFiles))
            {
                var rel = Path.GetRelativePath(dir, file);
                try
                {
                    var info = new FileInfo(file);
                    seen.Add(rel);
                    if (_index.TryGetValue(rel, out var known) && known.Size == info.Length && known.Modified == info.LastWriteTimeUtc) continue;
                    var raw = File.ReadAllText(file);
                    FilesRead++;
                    if (raw.Length > maxChars) raw = raw[..maxChars];
                    _index[rel] = new Entry(raw, Hash(raw), info.Length, info.LastWriteTimeUtc);
                    changed = true;
                }
                catch (IOException) { if (_index.ContainsKey(rel)) seen.Add(rel); } // being synchronised: keep the last copy
                catch (UnauthorizedAccessException) { if (_index.ContainsKey(rel)) seen.Add(rel); }
            }
            foreach (var gone in _index.Keys.Where(k => !seen.Contains(k)).ToList()) { _index.Remove(gone); changed = true; }
            Conflicts = _index.Keys.Where(IsConflictCopy).OrderBy(k => k).ToList();
            if (changed) SaveIndex();
        }
        _lastScan = _now();
        return _index.Select(kv => (kv.Key, kv.Value.Raw, kv.Value.Modified.ToLocalTime())).ToList();
    }

    /// <summary>
    /// Creates the area subfolders the first time Aurora reaches a folder, so the user sees at once that it is the right
    /// one (notes themselves are written only when there is something to remember).
    /// </summary>
    private void Prepare(string dir)
    {
        if (_preparedFor == dir) return;
        _preparedFor = dir;
        var created = 0;
        foreach (var area in AuroraNotes.Areas)
        {
            var sub = Path.Combine(dir, area);
            if (Directory.Exists(sub)) continue;
            try { Directory.CreateDirectory(sub); created++; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        if (created > 0) Log(dir, "cartella della memoria collegata: create le sottocartelle delle aree");
    }

    /// <summary>Adds a line to sistema/registro.md (what Aurora learned, or why not), when the folder can be reached.</summary>
    public void Record(string line)
    {
        var dir = Folder;
        if (Online && _available(dir)) Log(dir, line);
    }

    // ------------------------------------------------------------------ writing

    /// <summary>
    /// Writes a note. Returns the path actually written: <paramref name="rel"/>, or a "(conflitto …)" copy when the file
    /// was changed elsewhere since Aurora read it (both versions are kept). Offline, the change is queued.
    /// </summary>
    public string Write(string rel, string raw)
    {
        var dir = Folder;
        var baseHash = KnownHash(rel);
        if (!Online || !_available(dir))
        {
            Online = false;
            Queue(new PendingOp(rel, "write", baseHash), raw);
            _index[rel] = new Entry(raw, Hash(raw), Encoding.UTF8.GetByteCount(raw), DateTime.UtcNow);
            SaveIndex();
            return rel;
        }
        BackupOncePerDay(dir);
        var target = ResolveConflict(dir, rel, baseHash, raw);
        WriteFile(dir, target, raw);
        return target;
    }

    /// <summary>
    /// Small upkeep of a file (the links between notes): <paramref name="edit"/> gets the whole content, also past what is
    /// kept in the index, and returns the new one. Only when the folder can be reached, nothing is waiting to be written
    /// and the file is as Aurora last read it, so it never makes conflict copies. The note keeps its date (plus a second,
    /// so sync apps see the change): linking must not make old notes look new.
    /// </summary>
    public bool Rewrite(string rel, Func<string, string> edit, int maxChars)
    {
        var dir = Folder;
        if (!Online || _pending.Count > 0 || !_index.TryGetValue(rel, out var known) || !_available(dir)) return false;
        var path = Path.Combine(dir, rel);
        try
        {
            var raw = File.ReadAllText(path);
            if (Hash(raw.Length > maxChars ? raw[..maxChars] : raw) != known.Hash) return false; // changed elsewhere: next scan
            var next = edit(raw);
            if (next == raw) return false;
            var modified = File.GetLastWriteTimeUtc(path);
            BackupOncePerDay(dir);
            WriteFile(dir, rel, next);
            File.SetLastWriteTimeUtc(path, modified.AddSeconds(1));
            var info = new FileInfo(path);
            var kept = next.Length > maxChars ? next[..maxChars] : next;
            _index[rel] = new Entry(kept, Hash(kept), info.Length, info.LastWriteTimeUtc);
            SaveIndex();
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; } // in use: next time
    }

    public void Delete(string rel)
    {
        var dir = Folder;
        if (!Online || !_available(dir))
        {
            Online = false;
            Queue(new PendingOp(rel, "delete", KnownHash(rel)), null);
            _index.Remove(rel);
            SaveIndex();
            return;
        }
        BackupOncePerDay(dir);
        var path = Path.Combine(dir, rel);
        if (KnownHash(rel) is { } known && File.Exists(path) && Hash(File.ReadAllText(path)) != known)
        {
            Log(dir, $"non cancellato {rel}: era stato modificato altrove");
            return;
        }
        TryDelete(path);
        _index.Remove(rel);
        SaveIndex();
        Log(dir, $"cancellato {rel}");
    }

    /// <summary>Moves an expired note to the archive (kept, never searched).</summary>
    public void Archive(string rel, string archiveRel)
    {
        var dir = Folder;
        if (!Online) return; // next time
        try
        {
            var target = Unique(Path.Combine(dir, archiveRel));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Move(Path.Combine(dir, rel), target);
            _index.Remove(rel);
            SaveIndex();
            Log(dir, $"archiviato {rel} (scaduto)");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Forces a full check of the folder and sends the queued changes ("sincronizza la memoria").</summary>
    public void Sync() => Scan(int.MaxValue, AuroraNotes.MaxNoteChars * 2);

    private string ResolveConflict(string dir, string rel, string? baseHash, string raw)
    {
        var path = Path.Combine(dir, rel);
        if (!File.Exists(path)) return rel;
        string current;
        try { current = File.ReadAllText(path); } catch (IOException) { return ConflictCopy(dir, rel, "file in uso"); }
        var hash = Hash(current);
        if (hash == Hash(raw) || hash == baseHash) return rel;
        return ConflictCopy(dir, rel, baseHash is null ? "esisteva già un file con questo nome" : "modificato altrove dopo l'ultima lettura");
    }

    private string ConflictCopy(string dir, string rel, string why)
    {
        var stem = Path.Combine(Path.GetDirectoryName(rel) ?? "", Path.GetFileNameWithoutExtension(rel));
        var copy = Path.GetRelativePath(dir, Unique(Path.Combine(dir, $"{stem} (conflitto {Environment.MachineName} {_now():yyyy-MM-dd HHmm}).md")));
        Log(dir, $"conflitto su {rel} ({why}): la versione di Aurora è in {copy}, l'altra è rimasta com'era");
        return copy;
    }

    private void WriteFile(string dir, string rel, string raw)
    {
        var path = Path.Combine(dir, rel);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, raw, new UTF8Encoding(false));
        File.Move(tmp, path, overwrite: true);
        var info = new FileInfo(path);
        _index[rel] = new Entry(raw, Hash(raw), info.Length, info.LastWriteTimeUtc);
        if (IsConflictCopy(rel)) Conflicts = _index.Keys.Where(IsConflictCopy).OrderBy(k => k).ToList();
        SaveIndex();
    }

    // ------------------------------------------------------------------ offline queue

    private void Queue(PendingOp op, string? raw)
    {
        if (_localDir is null) throw new IOException("La cartella della memoria non è raggiungibile");
        // Several changes to the same note while offline: one write, compared with the version before the first change.
        if (_pending.FirstOrDefault(p => string.Equals(p.Rel, op.Rel, StringComparison.OrdinalIgnoreCase)) is { } prev)
        {
            op.BaseHash = prev.BaseHash;
            _pending.Remove(prev);
        }
        _pending.Add(op);
        var file = PendingFile(op.Rel);
        if (raw is not null) { Directory.CreateDirectory(Path.GetDirectoryName(file)!); File.WriteAllText(file, raw, new UTF8Encoding(false)); }
        else TryDelete(file);
        SavePending();
    }

    private void Flush(string dir)
    {
        if (_pending.Count == 0) return;
        foreach (var op in _pending.ToList())
        {
            try
            {
                if (op.Op == "delete")
                {
                    var path = Path.Combine(dir, op.Rel);
                    if (File.Exists(path) && op.BaseHash is { } b && Hash(File.ReadAllText(path)) != b)
                        Log(dir, $"non cancellato {op.Rel}: modificato altrove mentre Aurora era offline");
                    else TryDelete(path);
                }
                else
                {
                    var raw = File.ReadAllText(PendingFile(op.Rel));
                    BackupOncePerDay(dir);
                    WriteFile(dir, ResolveConflict(dir, op.Rel, op.BaseHash, raw), raw);
                    TryDelete(PendingFile(op.Rel));
                }
                _pending.Remove(op);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { break; } // still not reachable
        }
        SavePending();
        Log(dir, "modifiche fatte offline sincronizzate");
    }

    private string PendingFile(string rel) => Path.Combine(_localDir!, "notes-pending", rel);

    // ------------------------------------------------------------------ backup and log

    private void BackupOncePerDay(string dir)
    {
        var today = _now().Date;
        if (_lastBackupDay == today) return;
        try
        {
            var backups = Path.Combine(dir, BackupFolder);
            var zip = Path.Combine(backups, $"aurora-{today:yyyy-MM-dd}.zip");
            if (!File.Exists(zip))
            {
                if (!Files(dir).Any()) return; // nothing to keep yet: back up at the next write
                Directory.CreateDirectory(backups);
                var tmp = zip + ".tmp";
                using (var archive = ZipFile.Open(tmp, ZipArchiveMode.Create))
                    foreach (var file in Files(dir))
                        archive.CreateEntryFromFile(file, Path.GetRelativePath(dir, file).Replace('\\', '/'));
                File.Move(tmp, zip, overwrite: true);
                foreach (var old in Directory.GetFiles(backups, "aurora-*.zip").OrderByDescending(f => f).Skip(BackupsKept)) TryDelete(old);
            }
            _lastBackupDay = today;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { }
    }

    private void Log(string dir, string line)
    {
        try
        {
            var path = Path.Combine(dir, SystemFolder, LogFile);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var lines = File.Exists(path) ? File.ReadAllLines(path).ToList() : new List<string> { "# Registro della memoria di Aurora", "" };
            lines.Add($"- {_now():yyyy-MM-dd HH:mm} {line}");
            if (lines.Count > LogLines) lines.RemoveRange(2, lines.Count - LogLines);
            File.WriteAllLines(path, lines, new UTF8Encoding(false));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    // ------------------------------------------------------------------ index on disk

    private void LoadIndex(string dir)
    {
        _index = new(StringComparer.OrdinalIgnoreCase);
        _pending = new();
        _indexFor = dir;
        if (_localDir is null) return;
        try
        {
            if (File.Exists(IndexPath) && JsonSerializer.Deserialize<IndexFile>(File.ReadAllText(IndexPath), Json) is { } f
                && string.Equals(f.Folder, dir, StringComparison.OrdinalIgnoreCase))
                _index = new(f.Entries, StringComparer.OrdinalIgnoreCase);
            if (File.Exists(PendingPath) && JsonSerializer.Deserialize<List<PendingOp>>(File.ReadAllText(PendingPath), Json) is { } p)
                _pending = p;
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { } // rebuilt from the folder
    }

    private string IndexPath => Path.Combine(_localDir!, "notes-index.json");
    private string PendingPath => Path.Combine(_localDir!, "notes-pending.json");

    private void SaveIndex()
    {
        if (_localDir is null) return;
        try
        {
            Directory.CreateDirectory(_localDir);
            var tmp = IndexPath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(new IndexFile(Folder, _index), Json));
            File.Move(tmp, IndexPath, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private void SavePending()
    {
        if (_localDir is null) return;
        Directory.CreateDirectory(_localDir);
        File.WriteAllText(PendingPath, JsonSerializer.Serialize(_pending, Json));
    }

    // ------------------------------------------------------------------ helpers

    /// <summary>Notes of the main folder and of its subfolders (one level: the areas), not archive, backup or system files.</summary>
    public static IEnumerable<string> Files(string dir)
    {
        if (!Directory.Exists(dir)) yield break;
        foreach (var f in Directory.EnumerateFiles(dir, "*.md")) yield return f;
        foreach (var sub in Directory.EnumerateDirectories(dir))
        {
            var name = Path.GetFileName(sub).ToLowerInvariant();
            if (name.StartsWith('.') || name is AuroraNotes.ArchiveFolder or BackupFolder or SystemFolder or BackgroundTaskManager.ReportsFolder) continue;
            foreach (var f in Directory.EnumerateFiles(sub, "*.md")) yield return f;
        }
    }

    /// <summary>Copies made by Aurora or by the sync app when two versions collide ("nota (conflitto …).md", "nota (1).md").</summary>
    public static bool IsConflictCopy(string rel) =>
        Regex.IsMatch(Path.GetFileName(rel), @"\((?:conflitto[^)]*|conflict[^)]*|\d+)\)\.md$", RegexOptions.IgnoreCase);

    private static bool DriveAvailable(string dir)
    {
        try { return Path.GetPathRoot(Path.GetFullPath(dir)) is { Length: > 0 } root && Directory.Exists(root); }
        catch (Exception e) when (e is ArgumentException or IOException or NotSupportedException) { return false; }
    }

    public static string Hash(string raw) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw.Replace("\r\n", "\n"))))[..16];

    internal static string Unique(string path)
    {
        if (!File.Exists(path)) return path;
        var stem = Path.Combine(Path.GetDirectoryName(path)!, Path.GetFileNameWithoutExtension(path));
        for (var i = 2; ; i++) if (!File.Exists($"{stem}-{i}.md")) return $"{stem}-{i}.md";
    }

    private static void TryDelete(string file)
    {
        try { if (File.Exists(file)) File.Delete(file); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    public sealed record Entry(string Raw, string Hash, long Size, DateTime Modified);
    private sealed record IndexFile(string Folder, Dictionary<string, Entry> Entries);
    public sealed class PendingOp(string rel, string op, string? baseHash)
    {
        public string Rel { get; set; } = rel;
        public string Op { get; set; } = op;
        public string? BaseHash { get; set; } = baseHash;
    }
}
