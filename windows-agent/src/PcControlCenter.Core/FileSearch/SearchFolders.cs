using PcControlCenter.Core.Storage;
using PcControlCenter.Core.Text;

namespace PcControlCenter.Core.FileSearch;

/// <summary>A folder the user authorised for search. Only these folders (and their subfolders) are ever read.</summary>
public sealed record SearchFolder
{
    public string Id { get; init; } = "";
    /// <summary>Short name shown and spoken ("Documenti"); unique.</summary>
    public string Name { get; init; } = "";
    public string Path { get; init; } = "";
    public DateTimeOffset AddedAt { get; init; }
}

public sealed record FileSearchOptions
{
    /// <summary>Read the text inside documents (on this PC) so they can be found by what they say.</summary>
    public bool ReadContents { get; init; } = true;
    /// <summary>Update the index when files change in the authorised folders.</summary>
    public bool AutoUpdate { get; init; } = true;
    /// <summary>Allow rename, move, copy and Recycle Bin. Off until the user turns it on; never changed by the AI.</summary>
    public bool AllowChanges { get; init; }
    /// <summary>Also find files by meaning with the local embedding model (only when it is installed in Ollama).</summary>
    public bool SearchByMeaning { get; init; } = true;
    /// <summary>
    /// Also look at the pictures (EmbeddingGemma 2 740M, multimodal): photos are found by what they show. Off until the
    /// user turns it on and downloads the model; the pictures never leave the PC.
    /// </summary>
    public bool ImagesByMeaning { get; init; }
}

public sealed class SearchFoldersDocument
{
    public List<SearchFolder> Folders { get; init; } = new();
    public FileSearchOptions Options { get; init; } = new();
}

/// <summary>
/// The authorised folders and the module's switches (<c>files/folders.json</c>). Refuses drive roots, system folders and
/// the whole user profile, so the disk is never indexed wholesale.
/// </summary>
public sealed class SearchFolderStore
{
    public const int MaxFolders = 20;
    private readonly VersionedJsonFile _file;
    private readonly TimeProvider _time;
    private readonly object _lock = new();
    private SearchFoldersDocument _doc;

    public SearchFolderStore(string path, TimeProvider? time = null)
    {
        _time = time ?? TimeProvider.System;
        _file = new VersionedJsonFile(path, currentVersion: 1, time: _time);
        _doc = _file.Load<SearchFoldersDocument>() ?? new SearchFoldersDocument();
    }

    public event Action? Changed;

    public IReadOnlyList<SearchFolder> Folders { get { lock (_lock) return _doc.Folders.ToList(); } }
    public FileSearchOptions Options { get { lock (_lock) return _doc.Options; } }

    /// <summary>Why this folder cannot be authorised, or null.</summary>
    public static string? Refusal(string fullPath)
    {
        var p = Normalize(fullPath);
        if (System.IO.Path.GetPathRoot(p) is { } root && Normalize(root) == p) return "A whole drive cannot be authorised: choose a folder";
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (profile.Length > 0 && Same(p, profile)) return "The whole user folder cannot be authorised: choose Documents, Desktop or another folder in it";
        foreach (var sys in new[]
                 {
                     Environment.GetFolderPath(Environment.SpecialFolder.Windows), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                     Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                     Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                 })
            if (sys.Length > 0 && (Same(p, sys) || IsInside(p, sys))) return "System and program folders cannot be authorised";
        if (p.Split(System.IO.Path.DirectorySeparatorChar).Any(s => s.Equals(".ssh", StringComparison.OrdinalIgnoreCase) || s.Equals(".gnupg", StringComparison.OrdinalIgnoreCase)))
            return "Credential folders cannot be authorised";
        return null;
    }

    public SearchFolder Add(string path, string? name = null)
    {
        if (string.IsNullOrWhiteSpace(path) || !System.IO.Path.IsPathFullyQualified(path)) throw new ArgumentException("The folder path must be absolute");
        var full = Normalize(path);
        if (!Directory.Exists(full)) throw new ArgumentException("Folder not found");
        if (Refusal(full) is { } why) throw new ArgumentException(why);
        lock (_lock)
        {
            var list = _doc.Folders.ToList();
            if (list.Count >= MaxFolders) throw new ArgumentException($"At most {MaxFolders} folders");
            if (list.FirstOrDefault(f => Same(f.Path, full)) is { } same) return same;
            if (list.Any(f => IsInside(full, f.Path))) throw new ArgumentException("This folder is already inside an authorised folder");
            if (list.Any(f => IsInside(f.Path, full))) throw new ArgumentException("An authorised folder is inside this one: remove it first");
            var label = string.IsNullOrWhiteSpace(name) ? System.IO.Path.GetFileName(full) : name.Trim();
            if (label.Length is 0 or > 60) throw new ArgumentException("The name must be 1-60 characters");
            var baseLabel = label;
            for (var i = 2; list.Any(f => TextMatch.Norm(f.Name) == TextMatch.Norm(label)); i++) label = $"{baseLabel} {i}";
            var folder = new SearchFolder { Id = Guid.NewGuid().ToString("N")[..12], Name = label, Path = full, AddedAt = _time.GetUtcNow() };
            list.Add(folder);
            Write(new SearchFoldersDocument { Folders = list, Options = _doc.Options });
            return folder;
        }
    }

    public bool Remove(string id)
    {
        lock (_lock)
        {
            var list = _doc.Folders.Where(f => f.Id != id).ToList();
            if (list.Count == _doc.Folders.Count) return false;
            Write(new SearchFoldersDocument { Folders = list, Options = _doc.Options });
            return true;
        }
    }

    public FileSearchOptions SetOptions(FileSearchOptions options)
    {
        lock (_lock)
        {
            Write(new SearchFoldersDocument { Folders = _doc.Folders, Options = options });
            return options;
        }
    }

    /// <summary>Folder by id, or by name (case and accents ignored).</summary>
    public SearchFolder? Find(string idOrName)
    {
        var list = Folders;
        return list.FirstOrDefault(f => f.Id == idOrName) ?? list.FirstOrDefault(f => TextMatch.Norm(f.Name) == TextMatch.Norm(idOrName));
    }

    /// <summary>
    /// "Documenti/Casa/2026" (authorised folder name, then subfolders) → the full path, only if it stays inside that
    /// folder. Null when the name is unknown or the path tries to leave it.
    /// </summary>
    public (SearchFolder Folder, string FullPath)? ResolvePlace(string place)
    {
        var parts = place.Replace('\\', '/').Replace('›', '/').Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0) return null;
        var folder = Find(parts[0]);
        if (folder is null) return null;
        if (parts.Skip(1).Any(s => s is "." or ".." || s.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) >= 0 || s.Contains(':'))) return null;
        var full = Normalize(System.IO.Path.Combine(new[] { folder.Path }.Concat(parts.Skip(1)).ToArray()));
        return Same(full, folder.Path) || IsInside(full, folder.Path) ? (folder, full) : null;
    }

    /// <summary>The authorised folder that contains this path, or null.</summary>
    public SearchFolder? Owner(string fullPath)
    {
        var p = Normalize(fullPath);
        return Folders.FirstOrDefault(f => IsInside(p, f.Path));
    }

    private void Write(SearchFoldersDocument doc)
    {
        _file.Save(doc);
        _doc = doc;
        Changed?.Invoke();
    }

    public static string Normalize(string path)
    {
        var full = System.IO.Path.GetFullPath(path);
        var root = System.IO.Path.GetPathRoot(full) ?? "";
        return full.Length > root.Length ? full.TrimEnd(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar) : full;
    }

    private static StringComparison Cmp => OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
    public static bool Same(string a, string b) => string.Equals(Normalize(a), Normalize(b), Cmp);

    /// <summary>True when <paramref name="path"/> is strictly inside <paramref name="folder"/>.</summary>
    public static bool IsInside(string path, string folder)
    {
        var f = Normalize(folder);
        var sep = f.EndsWith(System.IO.Path.DirectorySeparatorChar) ? f : f + System.IO.Path.DirectorySeparatorChar;
        return Normalize(path).StartsWith(sep, Cmp);
    }
}
