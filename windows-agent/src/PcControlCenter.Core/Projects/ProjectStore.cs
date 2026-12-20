using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using PcControlCenter.Core.Storage;

namespace PcControlCenter.Core.Projects;

/// <summary>One task of a project. <see cref="Due"/> is yyyy-MM-dd or null; <see cref="Priority"/> alta, media, bassa.</summary>
public sealed class ProjectTask
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public bool Done { get; set; }
    public string? Due { get; set; }
    public string Priority { get; set; } = ProjectStore.Medium;
    public string? Note { get; set; }
    /// <summary>Where it came from, e.g. "documento «Bando.pdf»".</summary>
    public string? Source { get; set; }
    /// <summary>Proposed by Aurora (and confirmed by the user) rather than written by the user.</summary>
    public bool ByAurora { get; set; }
    public DateTime Created { get; set; }
    public DateTime? DoneAt { get; set; }
}

public sealed class Project
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    /// <summary>attivo, in pausa, concluso.</summary>
    public string Status { get; set; } = ProjectStore.Active;
    public string? Deadline { get; set; }
    public string Color { get; set; } = "#8555F2";
    /// <summary>Titles of Memoria notes about the project ([[Titolo]] links).</summary>
    public List<string> Notes { get; set; } = new();
    public List<ProjectTask> Tasks { get; set; } = new();
    public DateTime Created { get; set; }
    public DateTime Updated { get; set; }
}

/// <summary>A task due soon or late, with its project, for the agenda.</summary>
public sealed record AgendaItem(Project Project, ProjectTask Task, int DaysLeft);

/// <summary>
/// Projects and their tasks, kept in Aurora's memory folder (<c>progetti/progetti.json</c>, so Google Drive keeps a copy
/// when the memory is there) with the daily backups of <see cref="VersionedJsonFile"/>. Only the user changes them; Aurora
/// changes them through actions that ask the user first.
/// </summary>
public sealed class ProjectStore
{
    public const string Active = "attivo", Paused = "in pausa", Finished = "concluso";
    public const string High = "alta", Medium = "media", Low = "bassa";
    public const string Folder = "progetti";
    public const string FileName = "progetti.json";
    public const int MaxProjects = 200, MaxTasks = 500;
    public static readonly string[] Colors = { "#8555F2", "#22D3EE", "#FBBF24", "#4ADE80", "#F472B6", "#F87171" };

    private sealed class Doc { public List<Project> Projects { get; set; } = new(); }

    private readonly Func<string> _memoryFolder;
    private readonly TimeProvider _time;
    private readonly object _lock = new();
    private List<Project> _projects = new();
    private string? _loadedPath;
    private DateTime _loadedStamp;

    public ProjectStore(Func<string> memoryFolder, TimeProvider? time = null)
    {
        _memoryFolder = memoryFolder;
        _time = time ?? TimeProvider.System;
    }

    public event Action? Changed;

    public string PathOnDisk => System.IO.Path.Combine(_memoryFolder(), Folder, FileName);
    private DateTime Now => _time.GetLocalNow().DateTime;
    private DateOnly Today => DateOnly.FromDateTime(Now);

    public IReadOnlyList<Project> All() { lock (_lock) { Load(); return _projects.OrderBy(p => StatusOrder(p.Status)).ThenByDescending(p => p.Updated).ToList(); } }

    public Project? Get(string id) { lock (_lock) { Load(); return _projects.FirstOrDefault(p => p.Id == id); } }

    /// <summary>The project named like <paramref name="nameOrId"/> (id, exact name, or the only one containing the words).</summary>
    public Project? Find(string nameOrId)
    {
        lock (_lock)
        {
            Load();
            if (_projects.FirstOrDefault(p => p.Id == nameOrId) is { } byId) return byId;
            var n = Fold(nameOrId);
            if (n.Length == 0) return null;
            if (_projects.FirstOrDefault(p => Fold(p.Name) == n) is { } exact) return exact;
            var words = n.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => w.Length >= 3).ToList();
            var hits = _projects.Where(p => words.Count > 0 && words.All(w => Fold(p.Name).Contains(w, StringComparison.Ordinal))).ToList();
            return hits.Count == 1 ? hits[0] : hits.FirstOrDefault(p => p.Status == Active && hits.Count(h => h.Status == Active) == 1);
        }
    }

    /// <summary>The task of <paramref name="project"/> with this id, or the only open one whose title contains the words.</summary>
    public static ProjectTask? FindTask(Project project, string idOrTitle)
    {
        if (project.Tasks.FirstOrDefault(t => t.Id == idOrTitle) is { } byId) return byId;
        var n = Fold(idOrTitle);
        if (project.Tasks.FirstOrDefault(t => Fold(t.Title) == n) is { } exact) return exact;
        var words = n.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => w.Length >= 3).ToList();
        var hits = project.Tasks.Where(t => words.Count > 0 && words.All(w => Fold(t.Title).Contains(w, StringComparison.Ordinal))).ToList();
        var open = hits.Where(t => !t.Done).ToList();
        return open.Count == 1 ? open[0] : hits.Count == 1 ? hits[0] : null;
    }

    public Project Create(string name, string? description = null, string? deadline = null, string? color = null)
    {
        lock (_lock)
        {
            Load();
            name = CleanText(name, 80, "il nome del progetto");
            if (_projects.Any(p => Fold(p.Name) == Fold(name))) throw new ArgumentException($"C'è già un progetto «{name}»");
            if (_projects.Count >= MaxProjects) throw new ArgumentException("Troppi progetti: concludine o cancellane qualcuno");
            var p = new Project
            {
                Id = NewId(), Name = name, Description = Optional(description, 1000), Deadline = Date(deadline),
                Color = color is { } c && Colors.Contains(c) ? c : Colors[_projects.Count % Colors.Length], Created = Now, Updated = Now,
            };
            _projects.Add(p);
            Save();
            return p;
        }
    }

    /// <summary>Changes name, description, status, deadline, colour or linked notes; null = unchanged, "" = clear (deadline/description).</summary>
    public Project Update(string id, string? name = null, string? description = null, string? status = null, string? deadline = null, string? color = null, IReadOnlyList<string>? notes = null)
    {
        lock (_lock)
        {
            var p = Require(id);
            if (name is not null)
            {
                name = CleanText(name, 80, "il nome del progetto");
                if (_projects.Any(x => x != p && Fold(x.Name) == Fold(name))) throw new ArgumentException($"C'è già un progetto «{name}»");
                p.Name = name;
            }
            if (description is not null) p.Description = Optional(description, 1000);
            if (status is not null) p.Status = NormalizeStatus(status);
            if (deadline is not null) p.Deadline = deadline.Length == 0 ? null : Date(deadline);
            if (color is not null && Colors.Contains(color)) p.Color = color;
            if (notes is not null) p.Notes = notes.Select(n => CleanText(n, 100, "il titolo della nota")).Distinct(StringComparer.OrdinalIgnoreCase).Take(30).ToList();
            p.Updated = Now;
            Save();
            return p;
        }
    }

    public bool Delete(string id)
    {
        lock (_lock)
        {
            Load();
            var removed = _projects.RemoveAll(p => p.Id == id) > 0;
            if (removed) Save();
            return removed;
        }
    }

    public ProjectTask AddTask(string projectId, string title, string? due = null, string? priority = null, string? note = null, string? source = null, bool byAurora = false)
    {
        lock (_lock)
        {
            var p = Require(projectId);
            if (p.Tasks.Count >= MaxTasks) throw new ArgumentException("Il progetto ha troppe attività");
            var t = new ProjectTask
            {
                Id = NewId(), Title = CleanText(title, 200, "il titolo dell'attività"), Due = Date(due), Priority = NormalizePriority(priority),
                Note = Optional(note, 1000), Source = Optional(source, 160), ByAurora = byAurora, Created = Now,
            };
            p.Tasks.Add(t);
            p.Updated = Now;
            Save();
            return t;
        }
    }

    /// <summary>Changes a task; null = unchanged; <paramref name="due"/> "" = no due date.</summary>
    public ProjectTask UpdateTask(string projectId, string taskId, string? title = null, string? due = null, string? priority = null, string? note = null, bool? done = null)
    {
        lock (_lock)
        {
            var p = Require(projectId);
            var t = p.Tasks.FirstOrDefault(x => x.Id == taskId) ?? throw new ArgumentException("L'attività non c'è più");
            if (title is not null) t.Title = CleanText(title, 200, "il titolo dell'attività");
            if (due is not null) t.Due = due.Length == 0 ? null : Date(due);
            if (priority is not null) t.Priority = NormalizePriority(priority);
            if (note is not null) t.Note = Optional(note, 1000);
            if (done is { } d && d != t.Done) { t.Done = d; t.DoneAt = d ? Now : null; }
            p.Updated = Now;
            Save();
            return t;
        }
    }

    public bool DeleteTask(string projectId, string taskId)
    {
        lock (_lock)
        {
            var p = Require(projectId);
            var removed = p.Tasks.RemoveAll(t => t.Id == taskId) > 0;
            if (removed) { p.Updated = Now; Save(); }
            return removed;
        }
    }

    /// <summary>Open tasks of active projects that are late or due within <paramref name="days"/> days, soonest first.</summary>
    public IReadOnlyList<AgendaItem> Agenda(int days = 7)
    {
        lock (_lock)
        {
            Load();
            var today = Today;
            return _projects.Where(p => p.Status == Active)
                .SelectMany(p => p.Tasks.Where(t => !t.Done && t.Due is not null).Select(t => new AgendaItem(p, t, DateOnly.ParseExact(t.Due!, "yyyy-MM-dd").DayNumber - today.DayNumber)))
                .Where(a => a.DaysLeft <= days).OrderBy(a => a.DaysLeft).ThenBy(a => PriorityOrder(a.Task.Priority)).ToList();
        }
    }

    /// <summary>"ieri", "oggi", "domani", "tra 3 giorni", "3 giorni fa".</summary>
    public static string When(int daysLeft) => daysLeft switch
    {
        0 => "oggi", 1 => "domani", -1 => "ieri",
        > 1 => $"tra {daysLeft} giorni",
        _ => $"{-daysLeft} giorni fa",
    };

    // ------------------------------------------------------------------ helpers

    public static string NormalizeStatus(string? s)
    {
        var f = Fold(s ?? "");
        if (Regex.IsMatch(f, @"pausa|sospes|ferm")) return Paused;
        if (Regex.IsMatch(f, @"conclu|finit|chius|complet|fatto")) return Finished;
        return Active;
    }

    public static string NormalizePriority(string? s)
    {
        var f = Fold(s ?? "");
        if (Regex.IsMatch(f, @"alta|urgent|importan|high")) return High;
        if (Regex.IsMatch(f, @"bassa|low|poco")) return Low;
        return Medium;
    }

    /// <summary>yyyy-MM-dd, or null for null/empty; anything else is refused.</summary>
    public static string? Date(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        if (DateOnly.TryParseExact(s.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) return d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        throw new ArgumentException("Data non valida: usa AAAA-MM-GG");
    }

    private static int StatusOrder(string s) => s == Active ? 0 : s == Paused ? 1 : 2;
    private static int PriorityOrder(string p) => p == High ? 0 : p == Medium ? 1 : 2;

    private static string CleanText(string? s, int max, string what)
    {
        s = Regex.Replace(s ?? "", @"\s+", " ").Trim();
        if (s.Length == 0) throw new ArgumentException($"Manca {what}");
        return s.Length > max ? s[..max] : s;
    }

    private static string? Optional(string? s, int max)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        s = s.Trim();
        return s.Length > max ? s[..max] : s;
    }

    private static string NewId() => Convert.ToHexString(Guid.NewGuid().ToByteArray())[..10].ToLowerInvariant();

    private Project Require(string id)
    {
        Load();
        return _projects.FirstOrDefault(p => p.Id == id) ?? throw new ArgumentException("Il progetto non c'è più");
    }

    public static string Fold(string s) =>
        Regex.Replace(new string(s.Normalize(NormalizationForm.FormD).Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray())
            .ToLowerInvariant(), @"[^\p{L}\p{N}]+", " ").Trim();

    private VersionedJsonFile File(string path) => new(path, 1, time: _time);

    /// <summary>Reads the file when it changed (also edited elsewhere or synchronised by Drive).</summary>
    private void Load()
    {
        var path = PathOnDisk;
        var stamp = System.IO.File.Exists(path) ? System.IO.File.GetLastWriteTimeUtc(path) : DateTime.MinValue;
        if (_loadedPath == path && stamp == _loadedStamp) return;
        _projects = File(path).Load<Doc>()?.Projects ?? new List<Project>();
        _loadedPath = path;
        _loadedStamp = stamp;
    }

    private void Save()
    {
        var path = PathOnDisk;
        File(path).Save(new Doc { Projects = _projects });
        _loadedPath = path;
        _loadedStamp = System.IO.File.GetLastWriteTimeUtc(path);
        Changed?.Invoke();
    }
}
