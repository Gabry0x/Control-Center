using System.Collections.Concurrent;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using PcControlCenter.Core.Platform;
using PcControlCenter.Core.Storage;

namespace PcControlCenter.Core.FileSearch;

public enum FolderIndexState { Waiting, Indexing, Ready, Missing, Error }

public sealed record FolderStatus(FolderIndexState State, int Files, int Processed, DateTimeOffset? LastIndexed, string? Problem);

/// <summary>Result of a change to a file (rename, move, copy, recycle, undo).</summary>
public sealed record FileChange(bool Ok, string Message, long? NewId = null);

/// <summary>Search by meaning: on (option), model present in Ollama, files with a vector out of those that can have one.</summary>
public sealed record MeaningStatus(bool Enabled, bool ModelReady, string Model, int WithVector, int Files)
{
    /// <summary>The user turned on search in pictures.</summary>
    public bool PicturesWanted { get; init; }
    /// <summary>The multimodal model is in use: pictures are being looked at.</summary>
    public bool PicturesOn { get; init; }
    public int Pictures { get; init; }
    public int PicturesSeen { get; init; }
    /// <summary>Indexing waits because a document is being read (the two models never share the memory).</summary>
    public bool WaitingForDocuments { get; init; }
}

/// <summary>
/// The file search module: keeps the index of the authorised folders up to date (in the background, incrementally, and
/// on changes when allowed) and makes the changes the user confirms. Paths never go to logs: only counts and the
/// folders' ids.
/// </summary>
public sealed class FileSearchService : IClearableData, IDisposable
{
    public const int MaxFilesPerFolder = 300_000;
    public const int UndoKept = 20;

    private static readonly HashSet<string> SkippedDirs = new(StringComparer.OrdinalIgnoreCase)
    {
        "node_modules", "bin", "obj", "__pycache__", "$RECYCLE.BIN", "System Volume Information", "build", ".gradle", "venv", ".venv",
    };

    public static bool IsSkippedFolder(string name) => SkippedDirs.Contains(name);

    private readonly IRecycleBin _recycle;
    private readonly ILogger _log;
    private readonly TimeProvider _time;
    private readonly Channel<string?> _queue = Channel.CreateUnbounded<string?>(new UnboundedChannelOptions { SingleReader = true });
    private readonly ConcurrentDictionary<string, FolderStatus> _status = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, (FileSystemWatcher Watcher, Timer Debounce)> _watchers = new(StringComparer.Ordinal);
    private readonly object _undoLock = new();
    private readonly LinkedList<(string Kind, string From, string To)> _undo = new();
    private readonly object _scanLock = new();

    public SearchFolderStore Folders { get; }
    public FileIndex Index { get; }
    /// <summary>Wait after the last change in a folder before updating its index.</summary>
    public TimeSpan WatchDelay { get; set; } = TimeSpan.FromSeconds(8);
    /// <summary>The local embedding model for search by meaning; null = search by words only.</summary>
    public ITextEmbedder? Embedder { get; set; }
    /// <summary>Files embedded per call to the model, and pause between calls (the PC stays usable).</summary>
    public int EmbedBatch { get; set; } = 16;
    /// <summary>Pictures sent to the model per call (each is a JPEG of up to 1024 px).</summary>
    public int PictureBatch { get; set; } = 4;
    public TimeSpan EmbedPause { get; set; } = TimeSpan.FromMilliseconds(400);
    private readonly SemaphoreSlim _embedSignal = new(0);

    public FileSearchService(SearchFolderStore folders, FileIndex index, IRecycleBin recycle, ILogger? log = null, TimeProvider? time = null)
    {
        Folders = folders;
        Index = index;
        _recycle = recycle;
        _log = log ?? NullLogger.Instance;
        _time = time ?? TimeProvider.System;
    }

    // ---- IClearableData ----------------------------------------------------------------------------------------
    public string Id => "file-index";
    public string Title => "Indice dei file";
    public string Effect => "Si ricrea dalle cartelle autorizzate; i tuoi file non vengono toccati. Per non averlo più, togli le cartelle.";
    public long SizeBytes() => Index.SizeBytes();

    public void Clear()
    {
        lock (_scanLock)
        {
            Index.Reset();
            _status.Clear();
        }
        Request(null);
    }

    // ---- Status ------------------------------------------------------------------------------------------------
    public FolderStatus Status(string folderId) => _status.TryGetValue(folderId, out var s) ? s : new FolderStatus(FolderIndexState.Waiting, Index.Count(folderId), 0, null, null);

    /// <summary>Asks for a rescan of one folder (null: all). Cheap when nothing changed: only size and date are compared.</summary>
    public void Request(string? folderId) => _queue.Writer.TryWrite(folderId);

    /// <summary>The background loop: indexes everything once, then whatever is requested (folder added, files changed).</summary>
    public async Task RunAsync(CancellationToken ct)
    {
        Folders.Changed += OnFoldersChanged;
        try
        {
            SyncWatchers();
            Request(null);
            _ = Task.Run(() => EmbedLoopAsync(ct), ct);
            await foreach (var folderId in _queue.Reader.ReadAllAsync(ct))
            {
                var targets = folderId is null ? Folders.Folders : Folders.Folders.Where(f => f.Id == folderId).ToList();
                foreach (var f in targets)
                {
                    ct.ThrowIfCancellationRequested();
                    await Task.Run(() => Scan(f, ct), ct);
                }
                if (folderId is null) DropUnauthorised();
                WakeEmbedder();
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        finally
        {
            Folders.Changed -= OnFoldersChanged;
            StopWatchers();
        }
    }

    private void OnFoldersChanged()
    {
        DropUnauthorised();
        SyncWatchers();
        Request(null);
    }

    private void DropUnauthorised()
    {
        var ids = Folders.Folders.Select(f => f.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var stale in Index.FolderIds().Where(id => !ids.Contains(id)))
        {
            Index.RemoveFolder(stale);
            _status.TryRemove(stale, out _);
        }
    }

    /// <summary>Brings one folder's index up to date. Public for tests and for "Aggiorna adesso".</summary>
    public void Scan(SearchFolder folder, CancellationToken ct = default)
    {
        lock (_scanLock)
        {
            if (!Directory.Exists(folder.Path))
            {
                _status[folder.Id] = new FolderStatus(FolderIndexState.Missing, Index.Count(folder.Id), 0, null, "La cartella non c'è più (disco scollegato o spostata)");
                return;
            }
            var readText = Folders.Options.ReadContents;
            var known = Index.Known(folder.Id);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            int processed = 0, changed = 0;
            string? problem = null;
            _status[folder.Id] = new FolderStatus(FolderIndexState.Indexing, known.Count, 0, Status(folder.Id).LastIndexed, null);
            try
            {
                foreach (var file in Walk(folder.Path, ct))
                {
                    if (seen.Count >= MaxFilesPerFolder) { problem = $"Più di {MaxFilesPerFolder} file: indicizzati solo i primi"; break; }
                    var rel = Path.GetRelativePath(folder.Path, file.FullName).Replace('\\', '/');
                    seen.Add(rel);
                    processed++;
                    var modified = file.LastWriteTimeUtc.Ticks;
                    if (known.TryGetValue(rel, out var k) && k.Size == file.Length && k.Modified == modified && (readText || !k.HasText)) continue;
                    var text = readText ? TextExtractor.Extract(file.FullName) : null;
                    Index.Upsert(folder.Id, folder.Name, rel, file.Length, new DateTimeOffset(modified, TimeSpan.Zero), text);
                    changed++;
                    if (changed % 200 == 0) _status[folder.Id] = new FolderStatus(FolderIndexState.Indexing, seen.Count, processed, null, null);
                }
                foreach (var (rel, k) in known)
                    if (!seen.Contains(rel) && problem is null) Index.Remove(k.Id);
                _status[folder.Id] = new FolderStatus(FolderIndexState.Ready, Index.Count(folder.Id), processed, _time.GetUtcNow(), problem);
                _log.LogInformation("File index: folder {Folder} has {Count} files ({Changed} updated)", folder.Id, seen.Count, changed);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
            {
                _status[folder.Id] = new FolderStatus(FolderIndexState.Error, Index.Count(folder.Id), processed, null, "Non riesco a leggere la cartella");
                _log.LogWarning("File index: folder {Folder} failed ({Error})", folder.Id, e.GetType().Name);
            }
        }
    }

    /// <summary>Files under <paramref name="root"/>, skipping hidden/system items, links (they could lead outside), and build or package folders.</summary>
    private static IEnumerable<FileInfo> Walk(string root, CancellationToken ct)
    {
        var options = new EnumerationOptions { RecurseSubdirectories = false, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint };
        var stack = new Stack<DirectoryInfo>();
        stack.Push(new DirectoryInfo(root));
        while (stack.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var dir = stack.Pop();
            IEnumerable<FileSystemInfo> entries;
            try { entries = dir.EnumerateFileSystemInfos("*", options).ToList(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
            foreach (var e in entries)
            {
                if (e.Name.StartsWith('.') || e.Name.StartsWith("~$", StringComparison.Ordinal)) continue;
                if (e is DirectoryInfo d) { if (!SkippedDirs.Contains(d.Name)) stack.Push(d); }
                else if (e is FileInfo f) yield return f;
            }
        }
    }

    // ---- Search ------------------------------------------------------------------------------------------------
    /// <summary>
    /// Finds files by the words typed and, when the embedding model is there, by meaning ("la bolletta della luce" finds
    /// "Enel fattura dicembre.pdf"). The two lists are merged by rank (reciprocal rank fusion). If the model does not
    /// answer, the search by words is returned as it is.
    /// </summary>
    public async Task<IReadOnlyList<FileHit>> SearchAsync(string query, string? kind, DateTimeOffset? since, int max, CancellationToken ct)
    {
        var words = Index.Search(query, kind, since, max);
        if (Embedder is not { } e || !Folders.Options.SearchByMeaning || string.IsNullOrWhiteSpace(query)) return words;
        IReadOnlyList<FileHit> sense;
        try
        {
            if (!await e.ReadyAsync(ct) || Index.VectorCount(e.Model) == 0) return words;
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(20));
            var q = (await e.EmbedAsync(new[] { query.Trim() }, query: true, timeout.Token))[0];
            sense = Index.SemanticSearch(q, e.Model, kind, since, max);
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            _log.LogWarning("File search: search by meaning failed ({Error}), using words only", ex.GetType().Name);
            return words;
        }
        return Merge(words, sense, max);
    }

    /// <summary>Reciprocal rank fusion of the two lists; a file in both keeps the words hit (with its snippet).</summary>
    public static IReadOnlyList<FileHit> Merge(IReadOnlyList<FileHit> words, IReadOnlyList<FileHit> sense, int max)
    {
        const double K = 60;
        var score = new Dictionary<long, (double Score, FileHit Hit)>();
        for (var i = 0; i < words.Count; i++) score[words[i].File.Id] = (1 / (K + i + 1), words[i]);
        for (var i = 0; i < sense.Count; i++)
        {
            var id = sense[i].File.Id;
            score[id] = score.TryGetValue(id, out var have) ? (have.Score + 1 / (K + i + 1), have.Hit) : (1 / (K + i + 1), sense[i]);
        }
        return score.Values.OrderByDescending(v => v.Score).Take(Math.Max(1, max)).Select(v => v.Hit).ToList();
    }

    public async Task<MeaningStatus> MeaningStatusAsync(CancellationToken ct)
    {
        var e = Embedder;
        var ready = false;
        if (e is not null)
            try { ready = await e.ReadyAsync(ct); }
            catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or TaskCanceledException && !ct.IsCancellationRequested) { }
        var picturesOn = e is { Images: true } && ready;
        return new MeaningStatus(Folders.Options.SearchByMeaning, ready, e?.Model ?? "", e is null ? 0 : Index.VectorCount(e.Model), Math.Min(Index.Count(), FileIndex.MaxVectors))
        {
            PicturesWanted = Folders.Options.ImagesByMeaning, PicturesOn = picturesOn,
            Pictures = Index.PictureCount(), PicturesSeen = picturesOn ? Index.PictureVectorCount(e!.Model) : 0,
            WaitingForDocuments = e is { Busy: true },
        };
    }

    /// <summary>
    /// Files that look like (or mean the same as) the file <paramref name="id"/>: its stored vector against the others.
    /// No model is loaded for this. Empty when the file has no vector yet.
    /// </summary>
    public IReadOnlyList<FileHit> Similar(long id, string? kind, int max)
    {
        if (Embedder is not { } e || !Folders.Options.SearchByMeaning || Index.VectorOf(id, e.Model) is not { } v) return Array.Empty<FileHit>();
        return Index.SemanticSearch(v, e.Model, kind, null, max, minScore: 0.5f, except: id);
    }

    /// <summary>Wakes the background embedding (after a scan, a download of the model, an option turned on).</summary>
    public void WakeEmbedder()
    {
        if (_embedSignal.CurrentCount == 0) _embedSignal.Release();
    }

    /// <summary>
    /// Gives a vector to the files that miss one, a few at a time, only when search by meaning is on and the model is
    /// installed. Returns how many files got one. Public for tests.
    /// </summary>
    public async Task<int> EmbedPendingAsync(CancellationToken ct, int maxBatches = int.MaxValue)
    {
        if (Embedder is not { } e || !Folders.Options.SearchByMeaning || !await e.ReadyAsync(ct)) return 0;
        var done = 0;
        var model = e.Model;
        Index.DropOtherModels(model);
        for (var b = 0; b < maxBatches; b++)
        {
            ct.ThrowIfCancellationRequested();
            // A document is being read: Gemma 3 4B has the memory. Stop here, the loop tries again later.
            if (e.Busy) throw new Documents.ModelBusyException();
            if (e.Model != model) break;
            var pictures = e.Images && Folders.Options.ImagesByMeaning;
            var work = Index.NeedingVectors(model, EmbedBatch, pictures);
            if (work.Count == 0) break;
            // Words first in big batches, pictures a few at a time (each one is a small JPEG in the request).
            var batch = work[0].Picture ? work.Where(w => w.Picture).Take(Math.Max(1, PictureBatch)).ToList() : work.Where(w => !w.Picture).ToList();
            var items = new List<EmbedInput>(batch.Count);
            foreach (var w in batch)
            {
                if (!w.Picture) { items.Add(new EmbedInput(OllamaEmbedder.Document(w.Name, (w.Place + ". " + w.Text).Trim()))); continue; }
                var path = Resolve(w.Id)?.FullPath;
                var jpeg = path is null ? null : await Task.Run(() => ImagePrep.ForModel(path), ct);
                items.Add(new EmbedInput(OllamaEmbedder.Document(w.Name, w.Place.Trim()), jpeg));
            }
            var vectors = await e.EmbedMediaAsync(items, ct);
            // A picture that cannot be read keeps the vector of its name and is not tried again until it changes.
            for (var i = 0; i < batch.Count; i++) Index.SetVector(batch[i].Id, batch[i].Stamp, model, vectors[i], media: batch[i].Picture);
            done += batch.Count;
            if (EmbedPause > TimeSpan.Zero) await Task.Delay(EmbedPause, ct);
        }
        if (done > 0) _log.LogInformation("File index: {Count} files can now be found by meaning", done);
        return done;
    }

    private async Task EmbedLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var wait = TimeSpan.FromMinutes(10);
            try { await EmbedPendingAsync(ct); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (Documents.ModelBusyException)
            {
                // Try again once the documents model has been unloaded.
                wait = Documents.OllamaTextModel.KeepAliveSpan + TimeSpan.FromSeconds(15);
            }
            catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or TaskCanceledException or Microsoft.Data.Sqlite.SqliteException)
            {
                _log.LogWarning("File index: search by meaning paused ({Error})", ex.GetType().Name);
                wait = TimeSpan.FromMinutes(15);
            }
            try { await _embedSignal.WaitAsync(wait, ct); }
            catch (OperationCanceledException) { return; }
        }
    }

    // ---- Watchers ----------------------------------------------------------------------------------------------
    private void SyncWatchers()
    {
        var wanted = Folders.Options.AutoUpdate ? Folders.Folders.Where(f => Directory.Exists(f.Path)).ToDictionary(f => f.Id) : new Dictionary<string, SearchFolder>();
        foreach (var id in _watchers.Keys.Where(id => !wanted.ContainsKey(id)).ToList())
            if (_watchers.TryRemove(id, out var w)) { w.Watcher.Dispose(); w.Debounce.Dispose(); }
        foreach (var (id, folder) in wanted)
        {
            if (_watchers.ContainsKey(id)) continue;
            try
            {
                var timer = new Timer(_ => Request(id), null, Timeout.Infinite, Timeout.Infinite);
                var watcher = new FileSystemWatcher(folder.Path) { IncludeSubdirectories = true, NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size };
                void Poke(object? _, EventArgs __) => timer.Change(WatchDelay, Timeout.InfiniteTimeSpan);
                watcher.Created += Poke; watcher.Changed += Poke; watcher.Deleted += Poke; watcher.Renamed += Poke;
                watcher.Error += (_, _) => Request(id);
                watcher.EnableRaisingEvents = true;
                _watchers[id] = (watcher, timer);
            }
            catch (Exception e) when (e is IOException or ArgumentException or PlatformNotSupportedException)
            {
                _log.LogWarning("File index: cannot watch folder {Folder} ({Error})", id, e.GetType().Name);
            }
        }
    }

    private void StopWatchers()
    {
        foreach (var id in _watchers.Keys.ToList())
            if (_watchers.TryRemove(id, out var w)) { w.Watcher.Dispose(); w.Debounce.Dispose(); }
    }

    /// <summary>Call after changing <see cref="FileSearchOptions"/>: turning text reading on or off rebuilds the index.</summary>
    public FileSearchOptions SetOptions(FileSearchOptions options)
    {
        var before = Folders.Options;
        Folders.SetOptions(options);
        if (before.ReadContents != options.ReadContents)
            lock (_scanLock) foreach (var f in Folders.Folders) Index.RemoveFolder(f.Id);
        if (!options.SearchByMeaning) Index.ClearVectors();
        else if (!before.SearchByMeaning || before.ImagesByMeaning != options.ImagesByMeaning)
        {
            (Embedder as OllamaEmbedder)?.Refresh();
            WakeEmbedder();
        }
        return options;
    }

    // ---- Files -------------------------------------------------------------------------------------------------
    /// <summary>An indexed file that still exists inside a folder that is still authorised.</summary>
    public (IndexedFile File, SearchFolder Folder, string FullPath)? Resolve(long id)
    {
        if (Index.Get(id) is not { } file) return null;
        if (Folders.Folders.FirstOrDefault(f => f.Id == file.FolderId) is not { } folder) return null;
        var full = SearchFolderStore.Normalize(Path.Combine(folder.Path, file.RelativePath));
        if (!SearchFolderStore.IsInside(full, folder.Path) || !File.Exists(full)) return null;
        return (file, folder, full);
    }

    /// <summary>"Documenti › Casa › 2026": where a file is, without the disk path.</summary>
    public static string Place(SearchFolder folder, IndexedFile file) =>
        string.Join(" › ", new[] { folder.Name }.Concat(file.RelativeDirectory.Split('/', StringSplitOptions.RemoveEmptyEntries)));

    public static string? NameProblem(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 200) return "Il nome deve avere da 1 a 200 caratteri";
        if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.IndexOfAny(new[] { '/', '\\', ':', '*', '?', '"', '<', '>', '|' }) >= 0) return "Il nome contiene caratteri non permessi";
        if (name.Trim() is "." or ".." || name.EndsWith('.') || name.EndsWith(' ')) return "Nome non valido";
        return null;
    }

    public FileChange Rename(long id, string newName)
    {
        if (Resolve(id) is not { } r) return Gone();
        newName = newName.Trim();
        if (Path.GetExtension(newName).Length == 0) newName += Path.GetExtension(r.FullPath);
        if (NameProblem(newName) is { } problem) return new FileChange(false, problem);
        var target = Path.Combine(Path.GetDirectoryName(r.FullPath)!, newName);
        if (SearchFolderStore.Same(target, r.FullPath)) return new FileChange(true, "Ha già questo nome", id);
        if (File.Exists(target) || Directory.Exists(target)) return new FileChange(false, $"C'è già un file chiamato «{newName}» lì");
        File.Move(r.FullPath, target);
        Remember("move", r.FullPath, target);
        Index.Remove(id);
        return new FileChange(true, $"Rinominato in «{newName}»", Reindex(r.Folder, target));
    }

    public FileChange Move(long id, string place) => Transfer(id, place, copy: false);
    public FileChange Copy(long id, string place) => Transfer(id, place, copy: true);

    private FileChange Transfer(long id, string place, bool copy)
    {
        if (Resolve(id) is not { } r) return Gone();
        if (Folders.ResolvePlace(place) is not { } dest) return new FileChange(false, "La destinazione deve essere dentro una cartella autorizzata (es. «Documenti/Casa»)");
        var target = Path.Combine(dest.FullPath, r.File.Name);
        if (SearchFolderStore.Same(target, r.FullPath)) return new FileChange(true, "È già lì", id);
        if (File.Exists(target) || Directory.Exists(target)) return new FileChange(false, $"In {PlaceOf(dest.Folder, dest.FullPath)} c'è già un file chiamato «{r.File.Name}»");
        Directory.CreateDirectory(dest.FullPath);
        if (copy) File.Copy(r.FullPath, target, overwrite: false);
        else
        {
            File.Move(r.FullPath, target);
            Index.Remove(id);
        }
        Remember(copy ? "copy" : "move", r.FullPath, target);
        var newId = Reindex(dest.Folder, target);
        return new FileChange(true, $"{(copy ? "Copiato" : "Spostato")} in {PlaceOf(dest.Folder, dest.FullPath)}", newId);
    }

    public FileChange Recycle(long id)
    {
        if (Resolve(id) is not { } r) return Gone();
        if (!_recycle.IsSupported) return new FileChange(false, "Il Cestino c'è solo su Windows");
        _recycle.Recycle(r.FullPath);
        Index.Remove(id);
        return new FileChange(true, $"«{r.File.Name}» è nel Cestino di Windows: lo puoi ripristinare da lì");
    }

    /// <summary>Undoes the last rename, move or copy made here (kept in memory only, so no path is written anywhere).</summary>
    public FileChange UndoLast()
    {
        (string Kind, string From, string To) last;
        lock (_undoLock)
        {
            if (_undo.First is null) return new FileChange(false, "Non c'è nessuna modifica da annullare");
            last = _undo.First.Value;
            _undo.RemoveFirst();
        }
        var fromFolder = Folders.Owner(last.From);
        var toFolder = Folders.Owner(last.To);
        if (fromFolder is null || toFolder is null) return new FileChange(false, "La cartella non è più autorizzata: non posso annullare");
        if (!File.Exists(last.To)) return new FileChange(false, "Il file non è più dove l'avevo messo: non posso annullare");
        if (last.Kind == "copy")
        {
            if (!_recycle.IsSupported) return new FileChange(false, "Il Cestino c'è solo su Windows");
            _recycle.Recycle(last.To);
            RemoveFromIndex(toFolder, last.To);
            return new FileChange(true, "Ho tolto la copia (è nel Cestino)");
        }
        if (File.Exists(last.From)) return new FileChange(false, "Al posto di prima c'è già un file con lo stesso nome");
        File.Move(last.To, last.From);
        RemoveFromIndex(toFolder, last.To);
        return new FileChange(true, $"Annullato: «{Path.GetFileName(last.From)}» è tornato com'era", Reindex(fromFolder, last.From));
    }

    private long Reindex(SearchFolder folder, string fullPath)
    {
        var info = new FileInfo(fullPath);
        var rel = Path.GetRelativePath(folder.Path, fullPath).Replace('\\', '/');
        var text = Folders.Options.ReadContents ? TextExtractor.Extract(fullPath) : null;
        return Index.Upsert(folder.Id, folder.Name, rel, info.Length, new DateTimeOffset(info.LastWriteTimeUtc.Ticks, TimeSpan.Zero), text);
    }

    private void RemoveFromIndex(SearchFolder folder, string fullPath)
    {
        var rel = Path.GetRelativePath(folder.Path, fullPath).Replace('\\', '/');
        if (Index.Known(folder.Id).TryGetValue(rel, out var k)) Index.Remove(k.Id);
    }

    private void Remember(string kind, string from, string to)
    {
        lock (_undoLock)
        {
            _undo.AddFirst((kind, from, to));
            while (_undo.Count > UndoKept) _undo.RemoveLast();
        }
    }

    private static string PlaceOf(SearchFolder folder, string fullPath)
    {
        var rel = SearchFolderStore.Same(fullPath, folder.Path) ? "" : Path.GetRelativePath(folder.Path, fullPath).Replace('\\', '/');
        return string.Join(" › ", new[] { folder.Name }.Concat(rel.Split('/', StringSplitOptions.RemoveEmptyEntries)));
    }

    private static FileChange Gone() => new(false, "Non trovo più il file (spostato, cancellato o cartella non più autorizzata): rifai la ricerca");

    public void Dispose()
    {
        StopWatchers();
        Index.Dispose();
        _embedSignal.Dispose();
    }
}
