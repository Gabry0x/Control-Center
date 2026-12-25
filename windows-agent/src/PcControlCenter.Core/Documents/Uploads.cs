using System.Text.Json;
using PcControlCenter.Core.Storage;

namespace PcControlCenter.Core.Documents;

/// <summary>A file the app sent, as the app shows it (the same shape as a search result).</summary>
public sealed record UploadedFile(long Id, string Name, string Place, string Extension, bool Picture);

/// <summary>The index ids of the latest files sent by the app. Only ids: no names, paths or text.</summary>
public sealed class UploadLog(string path)
{
    public const int Kept = 30;
    private sealed record Saved(List<long> Ids);
    private readonly VersionedJsonFile _file = new(path, 1);
    private readonly object _lock = new();

    /// <summary>Newest first.</summary>
    public IReadOnlyList<long> Ids()
    {
        lock (_lock)
        {
            try { return _file.Load<Saved>()?.Ids ?? new List<long>(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException) { return new List<long>(); }
        }
    }

    public void Add(long id)
    {
        lock (_lock)
        {
            var ids = Ids().Where(x => x != id).Prepend(id).Take(Kept).ToList();
            // The list is only a shortcut: the upload itself has already succeeded.
            try { _file.Save(new Saved(ids)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { }
        }
    }
}
