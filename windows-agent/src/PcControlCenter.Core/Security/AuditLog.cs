using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using PcControlCenter.Core.Actions;

namespace PcControlCenter.Core.Security;

public sealed record AuditEntry(
    DateTimeOffset Timestamp, string CorrelationId, ActionSource Source, string ActionType,
    string? ActionName, ActionStatus Status, string Message, int Depth, string? PluginId, JsonObject? Parameters);

public interface IAuditLog
{
    /// <summary>Raised after every record (used to stream action events to connected clients).</summary>
    event Action<AuditEntry>? Recorded;
    void Record(AuditEntry entry);
    IReadOnlyList<AuditEntry> Recent(int max = 100, ActionSource? source = null);
}

public sealed class InMemoryAuditLog : IAuditLog
{
    private readonly ConcurrentQueue<AuditEntry> _entries = new();
    private readonly int _capacity;
    public InMemoryAuditLog(int capacity = 1000) => _capacity = capacity;
    public event Action<AuditEntry>? Recorded;

    public void Record(AuditEntry entry)
    {
        _entries.Enqueue(entry);
        Recorded?.Invoke(entry);
        while (_entries.Count > _capacity) _entries.TryDequeue(out _);
    }

    public IReadOnlyList<AuditEntry> Recent(int max = 100, ActionSource? source = null) =>
        _entries.Reverse().Where(e => source is null || e.Source == source).Take(max).ToList();
}

/// <summary>Appends audit entries as JSON lines and keeps a recent window in memory.</summary>
public sealed class JsonlAuditLog : IAuditLog
{
    private readonly string _path;
    private readonly InMemoryAuditLog _recent = new();
    private readonly object _lock = new();
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly long _maxBytes;

    public JsonlAuditLog(string path, long maxBytes = 5 * 1024 * 1024)
    {
        _path = path;
        _maxBytes = maxBytes;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
    }

    public event Action<AuditEntry>? Recorded
    {
        add => _recent.Recorded += value;
        remove => _recent.Recorded -= value;
    }

    public void Record(AuditEntry entry)
    {
        _recent.Record(entry);
        var line = JsonSerializer.Serialize(entry, Json);
        lock (_lock)
        {
            // Two files at most: the current one and the previous one, so the log never grows without end.
            if (new FileInfo(_path) is { Exists: true } f && f.Length >= _maxBytes) File.Move(_path, _path + ".1", overwrite: true);
            File.AppendAllText(_path, line + Environment.NewLine);
        }
    }

    public IReadOnlyList<AuditEntry> Recent(int max = 100, ActionSource? source = null) => _recent.Recent(max, source);
}
