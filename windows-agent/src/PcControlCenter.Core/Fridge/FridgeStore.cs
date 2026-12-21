using System.Globalization;
using System.Text.RegularExpressions;
using PcControlCenter.Core.Projects;
using PcControlCenter.Core.Storage;

namespace PcControlCenter.Core.Fridge;

/// <summary>
/// One food in the fridge. <see cref="Expires"/> is yyyy-MM-dd; <see cref="Kind"/> says what the date means: "scadenza"
/// ("da consumarsi entro", not to be eaten after) or "tmc" ("preferibilmente entro", still fine for a while after).
/// </summary>
public sealed class FridgeItem
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Expires { get; set; } = "";
    public string Kind { get; set; } = FridgeStore.UseBy;
    /// <summary>EAN of the package when it was scanned (to recognise the same product next time).</summary>
    public string? Barcode { get; set; }
    public DateTime Added { get; set; }
}

/// <summary>A food with how many days are left (negative = already expired).</summary>
public sealed record FridgeEntry(FridgeItem Item, int DaysLeft);

/// <summary>
/// The foods in the fridge and when they expire, kept in Aurora's memory folder (<c>frigo/frigo.json</c>, so Google
/// Drive keeps it in sync and phone and tablet see the same list) with the daily backups of <see cref="VersionedJsonFile"/>.
/// Added by scanning the package in the app or by voice, removed when the user says it is finished.
/// </summary>
public sealed class FridgeStore
{
    public const string UseBy = "scadenza", BestBefore = "tmc";
    public const string Folder = "frigo";
    public const string FileName = "frigo.json";
    public const int MaxItems = 300;

    private sealed class Doc { public List<FridgeItem> Items { get; set; } = new(); }

    private readonly Func<string> _memoryFolder;
    private readonly TimeProvider _time;
    private readonly object _lock = new();
    private List<FridgeItem> _items = new();
    private string? _loadedPath;
    private DateTime _loadedStamp;

    public FridgeStore(Func<string> memoryFolder, TimeProvider? time = null)
    {
        _memoryFolder = memoryFolder;
        _time = time ?? TimeProvider.System;
    }

    public event Action? Changed;

    public TimeProvider Time => _time;
    public string PathOnDisk => Path.Combine(_memoryFolder(), Folder, FileName);
    private DateTime Now => _time.GetLocalNow().DateTime;
    public DateOnly Today => DateOnly.FromDateTime(Now);

    /// <summary>Every food, the one that expires first at the top.</summary>
    public IReadOnlyList<FridgeEntry> All()
    {
        lock (_lock)
        {
            Load();
            var today = Today;
            return _items.Select(i => new FridgeEntry(i, Days(i, today))).OrderBy(e => e.DaysLeft).ThenBy(e => e.Item.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }
    }

    /// <summary>Foods expired or expiring within <paramref name="days"/> days (0 = today), soonest first.</summary>
    public IReadOnlyList<FridgeEntry> Expiring(int days) => All().Where(e => e.DaysLeft <= days).ToList();

    public FridgeItem Add(string name, string expires, string? kind = null, string? barcode = null)
    {
        lock (_lock)
        {
            Load();
            name = Regex.Replace(name ?? "", @"\s+", " ").Trim();
            if (name.Length == 0) throw new ArgumentException("Manca il nome del cibo");
            if (name.Length > 80) name = name[..80];
            var date = ProjectStore.Date(expires) ?? throw new ArgumentException("Manca la data di scadenza");
            if (DateOnly.ParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture) < Today.AddYears(-1) ||
                DateOnly.ParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture) > Today.AddYears(10))
                throw new ArgumentException("Quella data di scadenza non sembra giusta");
            if (_items.Count >= MaxItems) throw new ArgumentException("La lista del frigo è piena: togli qualcosa di finito");
            var item = new FridgeItem
            {
                Id = Convert.ToHexString(Guid.NewGuid().ToByteArray())[..10].ToLowerInvariant(),
                Name = name, Expires = date, Kind = NormalizeKind(kind),
                Barcode = barcode is { Length: >= 6 and <= 14 } b && b.All(char.IsAsciiDigit) ? b : null, Added = Now,
            };
            _items.Add(item);
            Save();
            return item;
        }
    }

    public FridgeItem Update(string id, string? name = null, string? expires = null, string? kind = null)
    {
        lock (_lock)
        {
            Load();
            var item = _items.FirstOrDefault(i => i.Id == id) ?? throw new ArgumentException("Quel cibo non è più nella lista");
            if (!string.IsNullOrWhiteSpace(name)) item.Name = Regex.Replace(name, @"\s+", " ").Trim() is var n && n.Length > 80 ? n[..80] : n;
            if (!string.IsNullOrWhiteSpace(expires)) item.Expires = ProjectStore.Date(expires)!;
            if (!string.IsNullOrWhiteSpace(kind)) item.Kind = NormalizeKind(kind);
            Save();
            return item;
        }
    }

    public bool Remove(string id)
    {
        lock (_lock)
        {
            Load();
            if (_items.RemoveAll(i => i.Id == id) == 0) return false;
            Save();
            return true;
        }
    }

    /// <summary>
    /// The foods the words name: by id, exact name, or every food whose name contains all the words ("latte" → "Latte
    /// intero Granarolo"), the one expiring first at the top. Plurals and articles are ignored ("gli yogurt" → "Yogurt").
    /// </summary>
    public IReadOnlyList<FridgeEntry> Find(string? query)
    {
        if (string.IsNullOrWhiteSpace(query)) return Array.Empty<FridgeEntry>();
        var all = All();
        if (all.FirstOrDefault(e => e.Item.Id == query.Trim()) is { } byId) return new[] { byId };
        var q = ProjectStore.Fold(query);
        q = Regex.Replace(q, @"^(?:il|lo|la|i|gli|le|l|un|uno|una|del|dello|della|dei|degli|delle)\s+", "");
        if (q.Length == 0) return Array.Empty<FridgeEntry>();
        var exact = all.Where(e => ProjectStore.Fold(e.Item.Name) == q).ToList();
        if (exact.Count > 0) return exact;
        var words = q.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => w.Length >= 2).Select(Stem).ToList();
        if (words.Count == 0) return Array.Empty<FridgeEntry>();
        return all.Where(e =>
        {
            var name = ProjectStore.Fold(e.Item.Name).Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(Stem).ToList();
            return words.All(w => name.Any(n => n.StartsWith(w, StringComparison.Ordinal) || w.StartsWith(n, StringComparison.Ordinal) && n.Length >= 3));
        }).ToList();
    }

    public static string NormalizeKind(string? kind)
    {
        var f = ProjectStore.Fold(kind ?? "");
        return Regex.IsMatch(f, @"tmc|prefer|best|termine minimo") ? BestBefore : UseBy;
    }

    /// <summary>"è scaduto ieri", "scade oggi", "scade domani", "scade tra 3 giorni", "scade venerdì 26 dicembre".</summary>
    public static string When(FridgeEntry e, DateOnly today)
    {
        var d = e.DaysLeft;
        if (d < 0) return d == -1 ? "è scaduto ieri" : $"è scaduto da {-d} giorni";
        if (d == 0) return "scade oggi";
        if (d == 1) return "scade domani";
        if (d < 7) return "scade " + today.AddDays(d).ToString("dddd d MMMM", CultureInfo.GetCultureInfo("it-IT"));
        return $"scade il {today.AddDays(d).ToString("d MMMM", CultureInfo.GetCultureInfo("it-IT"))}" + (today.AddDays(d).Year != today.Year ? " " + today.AddDays(d).Year : "");
    }

    /// <summary>One spoken line: "Latte scade domani, Yogurt è scaduto ieri (preferibilmente entro: ancora buono di solito)".</summary>
    public static string Describe(FridgeEntry e, DateOnly today) =>
        $"{e.Item.Name} {When(e, today)}" + (e.Item.Kind == BestBefore && e.DaysLeft < 0 ? " (era un «preferibilmente entro», controlla se è ancora buono)" : "");

    /// <summary>
    /// "Frigo: il latte scade oggi" / "Frigo: 3 cose in scadenza" with each food and when, or null when nothing expires
    /// within <paramref name="days"/> days. Already expired food is included (so it gets thrown away or removed).
    /// </summary>
    public (string Title, string Body)? Alert(int days)
    {
        var list = Expiring(days);
        if (list.Count == 0) return null;
        var today = Today;
        var title = list.Count == 1 ? $"Frigo: {list[0].Item.Name} {When(list[0], today)}" : $"Frigo: {list.Count} cose in scadenza";
        var body = list.Count == 1 ? "Se l'hai già finito, dillo ad Aurora e lo tolgo dalla lista."
            : string.Join("\n", list.Take(8).Select(e => Describe(e, today))) + (list.Count > 8 ? $"\n…e altre {list.Count - 8}" : "");
        return (title, body);
    }

    private static int Days(FridgeItem i, DateOnly today) =>
        DateOnly.TryParseExact(i.Expires, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d.DayNumber - today.DayNumber : 9999;

    /// <summary>Drops a final vowel so singular and plural match ("uova"/"uovo", "zucchine"/"zucchina").</summary>
    private static string Stem(string w) => w.Length > 3 && "aeiou".Contains(w[^1]) ? w[..^1] : w;

    private VersionedJsonFile File(string path) => new(path, 1, time: _time);

    /// <summary>Reads the file when it changed (also edited on another PC or synchronised by Drive).</summary>
    private void Load()
    {
        var path = PathOnDisk;
        var stamp = System.IO.File.Exists(path) ? System.IO.File.GetLastWriteTimeUtc(path) : DateTime.MinValue;
        if (_loadedPath == path && stamp == _loadedStamp) return;
        _items = File(path).Load<Doc>()?.Items ?? new List<FridgeItem>();
        _loadedPath = path;
        _loadedStamp = stamp;
    }

    private void Save()
    {
        var path = PathOnDisk;
        File(path).Save(new Doc { Items = _items });
        _loadedPath = path;
        _loadedStamp = System.IO.File.GetLastWriteTimeUtc(path);
        Changed?.Invoke();
    }
}
