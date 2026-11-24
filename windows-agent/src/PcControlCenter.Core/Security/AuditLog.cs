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
    void Record(AuditEntry entry);
    IReadOnlyList<AuditEntry> Recent(int max = 100, ActionSource? source = null);
}

public sealed class InMemoryAuditLog : IAuditLog
{
    private readonly ConcurrentQueue<AuditEntry> _entries = new();
    private readonly int _capacity;
    public InMemoryAuditLog(int capacity = 1000) => _capacity = capacity;

    public void Record(AuditEntry entry)
    {
        _entries.Enqueue(entry);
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

    public JsonlAuditLog(string path)
    {
        _path = path;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
    }

    public void Record(AuditEntry entry)
    {
        _recent.Record(entry);
        var line = JsonSerializer.Serialize(entry, Json);
        lock (_lock) File.AppendAllText(_path, line + Environment.NewLine);
    }

    public IReadOnlyList<AuditEntry> Recent(int max = 100, ActionSource? source = null) => _recent.Recent(max, source);
}
