namespace PcControlCenter.Core.Storage;

/// <summary>Data a module keeps on this PC that the user can see and delete from the app ("cancella i dati").</summary>
public interface IClearableData
{
    /// <summary>Stable id used by the REST API (e.g. "macros", "file-index").</summary>
    string Id { get; }
    /// <summary>What it is, for the app (Italian, short).</summary>
    string Title { get; }
    /// <summary>What deleting it means (e.g. "si ricrea alla prossima connessione dell'app").</summary>
    string Effect { get; }
    long SizeBytes();
    void Clear();
}

public sealed record LocalDataInfo(string Id, string Title, string Effect, long SizeBytes);

/// <summary>
/// The modules' local data, in one list, so every index and copy kept on the PC is visible and deletable. Aurora's
/// memory folder is not here: it is the user's own data with its own controls.
/// </summary>
public sealed class LocalDataRegistry
{
    private readonly Dictionary<string, IClearableData> _items = new(StringComparer.Ordinal);
    private readonly object _lock = new();

    public void Register(IClearableData data)
    {
        lock (_lock)
        {
            if (!_items.TryAdd(data.Id, data)) throw new InvalidOperationException($"Local data '{data.Id}' is already registered");
        }
    }

    public IReadOnlyList<LocalDataInfo> List()
    {
        lock (_lock) return _items.Values.OrderBy(d => d.Id, StringComparer.Ordinal).Select(d => new LocalDataInfo(d.Id, d.Title, d.Effect, d.SizeBytes())).ToList();
    }

    /// <summary>Deletes one module's data. Returns false when no such data exists.</summary>
    public bool Clear(string id)
    {
        IClearableData? data;
        lock (_lock) _items.TryGetValue(id, out data);
        if (data is null) return false;
        data.Clear();
        return true;
    }
}
