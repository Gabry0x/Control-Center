using System.Text.Json.Nodes;
using PcControlCenter.Core.Actions;
using PcControlCenter.Core.Storage;
using PcControlCenter.Core.Text;

namespace PcControlCenter.Core.Macros;

/// <summary>A macro as the app defines it (shared/Contracts/pc-macros.schema.json).</summary>
public sealed record PcMacro
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string? Icon { get; init; }
    public List<ActionDefinition> Steps { get; init; } = new();
}

public sealed record PcMacroDocument
{
    public DateTimeOffset UpdatedAt { get; init; }
    public string? FromDevice { get; init; }
    public List<PcMacro> Macros { get; init; } = new();
}

/// <summary>
/// The PC's copy of the macros made in the app. Macros are created and edited only in the app; every phone or tablet
/// sends the full list when it connects and whenever it changes, so Aurora, the command center and workspaces on the
/// PC can run them. The last list received wins. Stored in <c>macros/macros.json</c> (versioned, atomic, daily backup).
/// </summary>
public sealed class PcMacroStore : IClearableData
{
    public const int MaxMacros = 200;
    public const int MaxNameLength = 80;

    private readonly VersionedJsonFile _file;
    private readonly TimeProvider _time;
    private readonly object _lock = new();
    private PcMacroDocument _doc;

    public PcMacroStore(string path, TimeProvider? time = null)
    {
        _time = time ?? TimeProvider.System;
        _file = new VersionedJsonFile(path, currentVersion: 1, time: _time);
        _doc = _file.Load<PcMacroDocument>() ?? new PcMacroDocument();
    }

    /// <summary>In-memory store (tests).</summary>
    public static PcMacroStore InMemory() => new(Path.Combine(Path.GetTempPath(), "pcc-macros-" + Guid.NewGuid().ToString("N"), "macros.json"));

    public string Id => "macros";
    public string Title => "Copia delle macro sul PC";
    public string Effect => "L'app la invia di nuovo alla prossima connessione; finché non arriva, Aurora sul PC non trova le macro.";

    public PcMacroDocument Current { get { lock (_lock) return _doc; } }
    public IReadOnlyList<PcMacro> All => Current.Macros;

    /// <summary>Checks a list sent by the app. Returns the problems found (empty = valid).</summary>
    public static List<string> Validate(IReadOnlyList<PcMacro> macros)
    {
        var errors = new List<string>();
        if (macros.Count > MaxMacros) errors.Add($"At most {MaxMacros} macros");
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var m in macros)
        {
            var label = string.IsNullOrWhiteSpace(m.Name) ? m.Id : m.Name;
            if (string.IsNullOrWhiteSpace(m.Id)) errors.Add($"Macro '{label}' has no id");
            else if (!ids.Add(m.Id)) errors.Add($"Duplicate macro id '{m.Id}'");
            if (string.IsNullOrWhiteSpace(m.Name) || m.Name.Length > MaxNameLength) errors.Add($"Macro '{label}' needs a name of 1-{MaxNameLength} characters");
            if (m.Steps.Count > SequenceActionHandler.MaxSteps) errors.Add($"Macro '{label}' has more than {SequenceActionHandler.MaxSteps} steps");
            if (m.Steps.Any(s => string.IsNullOrWhiteSpace(s.Type))) errors.Add($"Macro '{label}' has a step without a type");
        }
        return errors;
    }

    /// <summary>Replaces the whole list (the app always sends all its macros).</summary>
    public PcMacroDocument Replace(IReadOnlyList<PcMacro> macros, string? fromDevice)
    {
        var errors = Validate(macros);
        if (errors.Count > 0) throw new ArgumentException(string.Join("; ", errors));
        var doc = new PcMacroDocument
        {
            UpdatedAt = _time.GetUtcNow(),
            FromDevice = fromDevice,
            Macros = macros.Select(m => m with { Name = m.Name.Trim(), Steps = m.Steps.Select(s => s with { Parameters = (JsonObject)s.Parameters.DeepClone() }).ToList() }).ToList(),
        };
        lock (_lock)
        {
            _file.Save(doc);
            _doc = doc;
        }
        return doc;
    }

    /// <summary>
    /// The macro the user means: exact id, then the same name (case and accents ignored), then the only macro whose
    /// name contains the words asked. Null when none or more than one match.
    /// </summary>
    public PcMacro? Find(string query)
    {
        var list = All;
        var byId = list.FirstOrDefault(m => m.Id == query);
        if (byId is not null) return byId;
        var q = TextMatch.Norm(query);
        if (q.Length == 0) return null;
        var exact = list.Where(m => TextMatch.Norm(m.Name) == q).ToList();
        if (exact.Count == 1) return exact[0];
        if (exact.Count > 1) return null;
        var partial = list.Where(m => TextMatch.Norm(m.Name).Contains(q, StringComparison.Ordinal)).ToList();
        return partial.Count == 1 ? partial[0] : null;
    }

    public long SizeBytes() => _file.SizeOnDisk();

    public void Clear()
    {
        lock (_lock)
        {
            _file.Delete();
            _doc = new PcMacroDocument();
        }
    }
}
