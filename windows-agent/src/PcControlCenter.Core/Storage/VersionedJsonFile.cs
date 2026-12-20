using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace PcControlCenter.Core.Storage;

/// <summary>
/// A JSON document with a <c>schemaVersion</c>, for the agent's small stores (macros copied from the app, workspaces).
/// <list type="bullet">
/// <item>Writes are atomic (temporary file, then rename): a crash never leaves half a file.</item>
/// <item>Older files are upgraded one version at a time by the given migrations; the original is kept next to it as
/// <c>.v{N}.bak</c> before the upgraded copy replaces it.</item>
/// <item>A file written by a newer agent is not touched: <see cref="Load"/> throws, so a downgrade cannot lose fields
/// it does not know.</item>
/// <item>A file that is not valid JSON is moved aside (<c>.corrupt-…</c>) and treated as missing, so the user's copy
/// is kept for inspection and the module still starts.</item>
/// <item>One backup per day in <c>backup/</c> next to the file, the last <see cref="BackupsKept"/> kept.</item>
/// </list>
/// </summary>
public sealed class VersionedJsonFile
{
    public const int BackupsKept = 7;
    public const string VersionField = "schemaVersion";

    private readonly IReadOnlyDictionary<int, Func<JsonObject, JsonObject>> _migrations;
    private readonly TimeProvider _time;
    private readonly object _lock = new();

    public string Path { get; }
    public int CurrentVersion { get; }

    /// <param name="migrations">Key N upgrades a version-N document to N+1.</param>
    public VersionedJsonFile(string path, int currentVersion, IReadOnlyDictionary<int, Func<JsonObject, JsonObject>>? migrations = null, TimeProvider? time = null)
    {
        if (currentVersion < 1) throw new ArgumentOutOfRangeException(nameof(currentVersion));
        Path = path;
        CurrentVersion = currentVersion;
        _migrations = migrations ?? new Dictionary<int, Func<JsonObject, JsonObject>>();
        _time = time ?? TimeProvider.System;
        for (var v = 1; v < currentVersion; v++)
            if (!_migrations.ContainsKey(v)) throw new ArgumentException($"Missing migration from version {v} to {v + 1}");
    }

    /// <summary>The document at the current version, or null when there is none (or it was unreadable and moved aside).</summary>
    public JsonObject? Load()
    {
        lock (_lock)
        {
            if (!File.Exists(Path)) return null;
            JsonObject doc;
            try
            {
                doc = JsonNode.Parse(File.ReadAllText(Path)) as JsonObject ?? throw new JsonException("Not a JSON object");
            }
            catch (JsonException)
            {
                File.Move(Path, $"{Path}.corrupt-{_time.GetUtcNow():yyyyMMddHHmmss}", overwrite: true);
                return null;
            }

            var version = doc[VersionField] is JsonValue v && v.TryGetValue<int>(out var n) ? n : 1;
            if (version > CurrentVersion)
                throw new InvalidDataException($"'{System.IO.Path.GetFileName(Path)}' was saved by a newer version of the agent (format {version}, this one reads up to {CurrentVersion}). Update the agent.");
            if (version == CurrentVersion) return doc;

            File.Copy(Path, $"{Path}.v{version}.bak", overwrite: true);
            for (; version < CurrentVersion; version++) doc = _migrations[version](doc);
            doc[VersionField] = CurrentVersion;
            WriteAtomic(doc);
            return doc;
        }
    }

    public void Save(JsonObject document)
    {
        lock (_lock)
        {
            document[VersionField] = CurrentVersion;
            WriteAtomic(document);
            DailyBackup();
        }
    }

    public T? Load<T>() where T : class => Load()?.Deserialize<T>(Actions.JsonOptions.Default);

    public void Save<T>(T value) => Save(JsonSerializer.SerializeToNode(value, Actions.JsonOptions.Default) as JsonObject
        ?? throw new ArgumentException("The value must serialise to a JSON object"));

    /// <summary>Deletes the file and its backups (the user's "cancella i dati" for this module).</summary>
    public void Delete()
    {
        lock (_lock)
        {
            if (File.Exists(Path)) File.Delete(Path);
            var dir = BackupDirectory;
            if (Directory.Exists(dir))
                foreach (var f in Directory.EnumerateFiles(dir, BackupPrefix + "*")) File.Delete(f);
        }
    }

    public long SizeOnDisk()
    {
        var size = File.Exists(Path) ? new FileInfo(Path).Length : 0;
        if (Directory.Exists(BackupDirectory)) size += Directory.EnumerateFiles(BackupDirectory, BackupPrefix + "*").Sum(f => new FileInfo(f).Length);
        return size;
    }

    private string BackupDirectory => System.IO.Path.Combine(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(Path))!, "backup");
    private string BackupPrefix => System.IO.Path.GetFileNameWithoutExtension(Path) + "-";

    private void WriteAtomic(JsonObject doc)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(Path))!);
        var tmp = Path + ".tmp";
        File.WriteAllText(tmp, doc.ToJsonString(Actions.JsonOptions.Indented));
        File.Move(tmp, Path, overwrite: true);
    }

    private void DailyBackup()
    {
        Directory.CreateDirectory(BackupDirectory);
        var today = System.IO.Path.Combine(BackupDirectory, BackupPrefix + _time.GetUtcNow().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".json");
        File.Copy(Path, today, overwrite: true);
        foreach (var old in Directory.EnumerateFiles(BackupDirectory, BackupPrefix + "*.json").OrderByDescending(f => f, StringComparer.Ordinal).Skip(BackupsKept))
            File.Delete(old);
    }
}
