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

    public IReadOnlyList<CircuitEntry> List(int max = 30) => Files().Take(max).Select(f =>
    {
        var m = Outcome().Match(Head(f.FullName));
        return new CircuitEntry(Id(f), Name(Id(f)), new DateTimeOffset(f.LastWriteTimeUtc, TimeSpan.Zero),
            m.Success ? int.Parse(m.Groups[1].Value) : 0, m.Success ? int.Parse(m.Groups[2].Value) : 0);
    }).ToList();

    /// <summary>Only an id of the list opens a file: a path never comes from the request.</summary>
    public CircuitPage? Get(string id) => Files().FirstOrDefault(f => Id(f) == id) is { Length: < 2_000_000 } file
        ? new CircuitPage(id, Name(id), File.ReadAllText(file.FullName)) : null;

    private static string Id(FileInfo f) => f.Name[..^Suffix.Length];
    private static string Name(string id) => Stamp().Match(id) is { Success: true } m ? m.Groups[1].Value : id;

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
