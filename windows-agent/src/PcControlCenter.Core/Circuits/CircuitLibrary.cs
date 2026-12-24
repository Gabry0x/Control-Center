using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace PcControlCenter.Core.Circuits;

/// <summary><c>Passed</c> of <c>Total</c> expected results seen in the simulation; Total 0 = not simulated.</summary>
public sealed record CircuitEntry(string Id, string Name, DateTimeOffset Created, int Passed, int Total);

public sealed record CircuitPage(string Id, string Name, string Html);

/// <summary>The saved circuits as the phone reads them: the assembly page of each one (drawing, outcome, list, steps).</summary>
public sealed partial class CircuitLibrary(Func<string> folder)
{
    private const string Suffix = " montaggio.html";

    // "Semaforo 2026-12-22 213000-123"
    [GeneratedRegex(@"^(.+) \d{4}-\d{2}-\d{2} \d{6}-\d{3}$")]
    private static partial Regex Stamp();

    [GeneratedRegex("<meta name=\"aurora-esito\" content=\"(\\d+)/(\\d+)\">")]
    private static partial Regex Outcome();

    public string Folder => folder();

    public IReadOnlyList<CircuitEntry> List(int max = 30) => Files().Take(max).Select(f =>
    {
        var m = Outcome().Match(Head(f.FullName));
        return new CircuitEntry(Id(f), Name(Id(f)), new DateTimeOffset(f.LastWriteTimeUtc, TimeSpan.Zero),
            m.Success ? int.Parse(m.Groups[1].Value) : 0, m.Success ? int.Parse(m.Groups[2].Value) : 0);
    }).ToList();

    /// <summary>Only an id of the list opens a file: a path never comes from the request.</summary>
    public CircuitPage? Get(string id) => Files().FirstOrDefault(f => Id(f) == id) is { Length: < 2_000_000 } file
        ? new CircuitPage(id, Name(id), File.ReadAllText(file.FullName)) : null;

    private static readonly HashSet<string> Filler = new()
    {
        "il", "lo", "la", "i", "gli", "le", "un", "uno", "una", "del", "dello", "della", "dei", "di", "da", "con", "per", "che", "circuito", "schema", "quello",
    };

    /// <summary>
    /// The circuits whose name, or what was asked for them, has every word of the query; newest first, one for each
    /// name (the older versions stay on disk).
    /// </summary>
    public IReadOnlyList<CircuitEntry> Search(string? query, int max = 30)
    {
        var words = Plain(query).Split(new[] { ' ', '\'', '«', '»', '"', ',', '.' }, StringSplitOptions.RemoveEmptyEntries).Where(w => !Filler.Contains(w)).ToList();
        return List(500).Where(e =>
            {
                if (words.Count == 0) return true;
                var text = Plain(e.Name + " " + Request(e.Id));
                return words.All(text.Contains);
            })
            .DistinctBy(e => Plain(e.Name)).Take(max).ToList();
    }

    /// <summary>The same circuit under another name (every version of it); returns the new id of the newest one.</summary>
    public string Rename(string id, string newName)
    {
        var safe = new string(newName.Trim().Take(50).Select(c => char.IsLetterOrDigit(c) || c is ' ' or '-' ? c : '-').ToArray()).Trim(' ', '-');
        if (safe.Length == 0) throw new InvalidOperationException("Dimmi il nuovo nome del circuito");
        var old = Name(id);
        var newest = id;
        foreach (var version in Files().Select(Id).Where(v => Name(v) == old).ToList())
        {
            var to = safe + version[old.Length..];
            foreach (var end in new[] { ".vlx", ".svg", ".cir", ".md", Suffix, CircuitService.ProjectSuffix })
            {
                var from = Path.Combine(folder(), version + end);
                if (!File.Exists(from)) continue;
                var target = Path.Combine(folder(), to + end);
                if (end == Suffix) File.WriteAllText(from, File.ReadAllText(from).Replace($">{System.Net.WebUtility.HtmlEncode(old)}", $">{System.Net.WebUtility.HtmlEncode(safe)}"));
                if (from != target) File.Move(from, target);
            }
            if (version == id) newest = to;
        }
        return newest;
    }

    private string Request(string id)
    {
        try { return JsonNode.Parse(File.ReadAllText(Path.Combine(folder(), id + CircuitService.ProjectSuffix)))?["request"]?.ToString() ?? ""; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return ""; }
    }

    /// <summary>Lower case, without accents.</summary>
    private static string Plain(string? s) => new((s ?? "").ToLowerInvariant().Normalize(NormalizationForm.FormD)
        .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray());

    private static string Id(FileInfo f) => f.Name[..^Suffix.Length];
    public static string Name(string id) => Stamp().Match(id) is { Success: true } m ? m.Groups[1].Value : id;

    private IEnumerable<FileInfo> Files()
    {
        var dir = new DirectoryInfo(folder());
        return dir.Exists ? dir.EnumerateFiles("*" + Suffix).OrderByDescending(f => f.LastWriteTimeUtc).ThenByDescending(f => f.Name) : Array.Empty<FileInfo>();
    }

    private static string Head(string path)
    {
        using var r = new StreamReader(path);
        var buffer = new char[600];
        return new string(buffer, 0, r.ReadBlock(buffer, 0, buffer.Length));
    }
}
