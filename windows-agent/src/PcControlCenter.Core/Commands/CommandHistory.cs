using System.Text.Json;
using PcControlCenter.Core.Actions;
using PcControlCenter.Core.Storage;

namespace PcControlCenter.Core.Commands;

/// <summary>
/// The command center's history: the last <see cref="Capacity"/> commands with their real outcome, kept on this PC
/// only (<c>commands/history.jsonl</c>) so a command can be repeated. Listed and deletable like every module's local
/// data. Step data (lists of processes, search results) is not kept, only titles, statuses and messages.
/// </summary>
public sealed class CommandHistory : IClearableData
{
    public const int Capacity = 200;
    private readonly string? _path;
    private readonly object _lock = new();
    private readonly List<CommandRun> _runs = new();

    public CommandHistory(string? path)
    {
        _path = path;
        if (path is null || !File.Exists(path)) return;
        foreach (var line in File.ReadLines(path))
        {
            try { if (JsonSerializer.Deserialize<CommandRun>(line, JsonOptions.Default) is { } r) _runs.Add(r); }
            catch (JsonException) { /* a damaged line is skipped */ }
        }
        if (_runs.Count > Capacity) _runs.RemoveRange(0, _runs.Count - Capacity);
    }

    public string Id => "command-history";
    public string Title => "Cronologia dei comandi";
    public string Effect => "Spariscono i comandi recenti da ripetere; nessun'altra funzione cambia.";

    public void Add(CommandRun run)
    {
        var slim = run with { Steps = run.Steps.Select(s => s with { Data = null }).ToList(), ConfirmationToken = null };
        lock (_lock)
        {
            _runs.Add(slim);
            var trimmed = _runs.Count > Capacity;
            if (trimmed) _runs.RemoveRange(0, _runs.Count - Capacity);
            if (_path is null) return;
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_path))!);
            if (trimmed)
            {
                var tmp = _path + ".tmp";
                File.WriteAllLines(tmp, _runs.Select(r => JsonSerializer.Serialize(r, JsonOptions.Default)));
                File.Move(tmp, _path, overwrite: true);
            }
            else File.AppendAllText(_path, JsonSerializer.Serialize(slim, JsonOptions.Default) + Environment.NewLine);
        }
    }

    /// <summary>Most recent first.</summary>
    public IReadOnlyList<CommandRun> Recent(int max = 50)
    {
        lock (_lock) return Enumerable.Reverse(_runs).Take(Math.Clamp(max, 1, Capacity)).ToList();
    }

    public long SizeBytes() => _path is not null && File.Exists(_path) ? new FileInfo(_path).Length : 0;

    public void Clear()
    {
        lock (_lock)
        {
            _runs.Clear();
            if (_path is not null && File.Exists(_path)) File.Delete(_path);
        }
    }
}
