using System.Text.Json.Nodes;
using PcControlCenter.Core.Actions;
using PcControlCenter.Core.Platform;
using PcControlCenter.Core.Storage;
using PcControlCenter.Core.Text;

namespace PcControlCenter.Core.Workspaces;

/// <summary>Which monitor a window belongs to, recognised again after a restart or a resolution change.</summary>
public sealed record MonitorRef(string DeviceName, int Width, int Height, int X, int Y, bool Primary)
{
    public static MonitorRef Of(MonitorInfo m) => new(m.DeviceName, m.Bounds.Width, m.Bounds.Height, m.Bounds.X, m.Bounds.Y, m.Primary);
}

/// <summary>
/// Where a window goes: its monitor and its frame as fractions (0-1) of that monitor's work area, so a layout survives
/// a change of resolution or scale. Maximized/minimized windows keep only the monitor.
/// </summary>
public sealed record WindowSpot(MonitorRef Monitor, double X, double Y, double Width, double Height, WindowShowState State = WindowShowState.Normal);

/// <summary>One app of an ambiente: what to open (name or alias, optional folder/file) and where its window goes.</summary>
public sealed record AmbienteApp
{
    public string Application { get; init; } = "";
    /// <summary>Folder or file to open in it (VS Code, Explorer, Notepad, Terminal only).</summary>
    public string? Path { get; init; }
    public WindowSpot? Window { get; init; }
}

/// <summary>
/// An "ambiente" (workspace): a set of apps opened and arranged on the monitors for one activity, plus optional app
/// groups to close first and extra actions to run at the end (volume, a light, a macro). Stored on the PC only.
/// Window titles are never stored (they can contain document names).
/// </summary>
public sealed record Ambiente
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string? Icon { get; init; }
    public List<AmbienteApp> Apps { get; init; } = new();
    /// <summary>App groups closed before opening (e.g. "gaming" for a work ambiente).</summary>
    public List<string> CloseGroups { get; init; } = new();
    /// <summary>Run after the apps are open, as one sequence.</summary>
    public List<ActionDefinition> Actions { get; init; } = new();
    public DateTimeOffset UpdatedAt { get; init; }
}

public sealed record AmbientiDocument
{
    public List<Ambiente> Ambienti { get; init; } = new();
}

/// <summary>The ambienti of this PC (<c>workspaces/ambienti.json</c>: versioned, atomic, daily backup, deletable).</summary>
public sealed class AmbienteStore : IClearableData
{
    public const int MaxAmbienti = 50, MaxApps = 20, MaxNameLength = 60;
    private readonly VersionedJsonFile _file;
    private readonly TimeProvider _time;
    private readonly object _lock = new();
    private AmbientiDocument _doc;

    public AmbienteStore(string path, TimeProvider? time = null)
    {
        _time = time ?? TimeProvider.System;
        _file = new VersionedJsonFile(path, currentVersion: 1, time: _time);
        _doc = _file.Load<AmbientiDocument>() ?? new AmbientiDocument();
    }

    public string Id => "workspaces";
    public string Title => "Ambienti";
    public string Effect => "Spariscono gli ambienti salvati (app e posizioni delle finestre); le app non vengono toccate.";

    public IReadOnlyList<Ambiente> All { get { lock (_lock) return _doc.Ambienti.ToList(); } }

    public static List<string> Validate(Ambiente a)
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(a.Name) || a.Name.Trim().Length > MaxNameLength) errors.Add($"The name must be 1-{MaxNameLength} characters");
        if (a.Apps.Count == 0 && a.Actions.Count == 0) errors.Add("Add at least one app or action");
        if (a.Apps.Count > MaxApps) errors.Add($"At most {MaxApps} apps");
        if (a.Apps.Any(x => string.IsNullOrWhiteSpace(x.Application) || x.Application.Length > 120)) errors.Add("Every app needs a name (max 120 characters)");
        if (a.Apps.Any(x => x.Path is { } p && (p.Length > 400 || p.Contains('"')))) errors.Add("A path is too long or contains a quote");
        if (a.Apps.Select(x => x.Window).OfType<WindowSpot>().Any(w => !Fraction(w.X) || !Fraction(w.Y) || w.Width <= 0 || w.Height <= 0 || w.Width > 1.01 || w.Height > 1.01))
            errors.Add("A window position is outside its monitor");
        if (a.Actions.Count > SequenceActionHandler.MaxSteps) errors.Add($"At most {SequenceActionHandler.MaxSteps} extra actions");
        if (a.Actions.Any(s => string.IsNullOrWhiteSpace(s.Type))) errors.Add("An extra action has no type");
        if (a.CloseGroups.Count > 10) errors.Add("At most 10 groups to close");
        return errors;
        static bool Fraction(double v) => v >= -0.01 && v <= 1.0;
    }

    /// <summary>Creates or replaces (same id) an ambiente. A new one gets an id from its name.</summary>
    public Ambiente Save(Ambiente a)
    {
        a = a with { Name = a.Name.Trim() };
        var errors = Validate(a);
        if (errors.Count > 0) throw new ArgumentException(string.Join("; ", errors));
        lock (_lock)
        {
            var list = _doc.Ambienti.ToList();
            if (list.Any(x => x.Id != a.Id && TextMatch.Norm(x.Name) == TextMatch.Norm(a.Name)))
                throw new ArgumentException($"An ambiente called '{a.Name}' already exists");
            if (string.IsNullOrWhiteSpace(a.Id)) a = a with { Id = NewId(a.Name, list) };
            var index = list.FindIndex(x => x.Id == a.Id);
            if (index < 0 && list.Count >= MaxAmbienti) throw new ArgumentException($"At most {MaxAmbienti} ambienti");
            a = a with { UpdatedAt = _time.GetUtcNow() };
            if (index >= 0) list[index] = a; else list.Add(a);
            var doc = new AmbientiDocument { Ambienti = list };
            _file.Save(doc);
            _doc = doc;
            return a;
        }
    }

    public bool Delete(string id)
    {
        lock (_lock)
        {
            var list = _doc.Ambienti.Where(x => x.Id != id).ToList();
            if (list.Count == _doc.Ambienti.Count) return false;
            var doc = new AmbientiDocument { Ambienti = list };
            _file.Save(doc);
            _doc = doc;
            return true;
        }
    }

    /// <summary>Exact id, same name (case/accents ignored), or the only one whose name contains the words.</summary>
    public Ambiente? Find(string query)
    {
        var list = All;
        if (list.FirstOrDefault(a => a.Id == query) is { } byId) return byId;
        var q = TextMatch.Norm(query);
        foreach (var filler in new[] { "l ambiente ", "ambiente ", "il ", "lo ", "la ", "l " })
            if (q.StartsWith(filler, StringComparison.Ordinal) && q.Length > filler.Length) q = q[filler.Length..];
        if (q.Length == 0) return null;
        var exact = list.Where(a => TextMatch.Norm(a.Name) == q).ToList();
        if (exact.Count == 1) return exact[0];
        var partial = list.Where(a => TextMatch.Norm(a.Name).Contains(q, StringComparison.Ordinal) || q.Contains(TextMatch.Norm(a.Name), StringComparison.Ordinal)).ToList();
        return partial.Count == 1 ? partial[0] : null;
    }

    private static string NewId(string name, List<Ambiente> list)
    {
        var slug = new string(TextMatch.Norm(name).Select(c => char.IsLetterOrDigit(c) ? c : '-').ToArray()).Trim('-');
        if (slug.Length == 0) slug = "ambiente";
        if (slug.Length > 40) slug = slug[..40];
        var id = slug;
        for (var i = 2; list.Any(x => x.Id == id); i++) id = $"{slug}-{i}";
        return id;
    }

    public long SizeBytes() => _file.SizeOnDisk();

    public void Clear()
    {
        lock (_lock) { _file.Delete(); _doc = new AmbientiDocument(); }
    }
}

/// <summary>Turns window frames into monitor-relative spots and back; finds a saved monitor among today's.</summary>
public static class WindowLayout
{
    /// <summary>The saved monitor now: same device and size, else same size and position, else same role (primary or not) by order, else primary.</summary>
    public static MonitorInfo? Resolve(MonitorRef saved, IReadOnlyList<MonitorInfo> monitors)
    {
        if (monitors.Count == 0) return null;
        return monitors.FirstOrDefault(m => m.DeviceName == saved.DeviceName && m.Bounds.Width == saved.Width && m.Bounds.Height == saved.Height)
            ?? monitors.FirstOrDefault(m => m.Bounds.Width == saved.Width && m.Bounds.Height == saved.Height && m.Bounds.X == saved.X && m.Bounds.Y == saved.Y)
            ?? monitors.FirstOrDefault(m => m.DeviceName == saved.DeviceName)
            ?? (saved.Primary ? monitors.FirstOrDefault(m => m.Primary) : monitors.FirstOrDefault(m => !m.Primary))
            ?? monitors.FirstOrDefault(m => m.Primary) ?? monitors[0];
    }

    /// <summary>The monitor holding most of the frame (its centre), or the primary one.</summary>
    public static MonitorInfo? MonitorOf(PixelRect frame, IReadOnlyList<MonitorInfo> monitors)
    {
        var cx = frame.X + frame.Width / 2;
        var cy = frame.Y + frame.Height / 2;
        return monitors.FirstOrDefault(m => m.Bounds.Contains(cx, cy)) ?? monitors.FirstOrDefault(m => m.Primary) ?? monitors.FirstOrDefault();
    }

    public static WindowSpot ToSpot(PixelRect frame, MonitorInfo monitor, WindowShowState state)
    {
        var w = monitor.WorkArea;
        static double R(double v) => Math.Round(v, 4);
        return new WindowSpot(MonitorRef.Of(monitor),
            R(Math.Clamp((frame.X - w.X) / (double)w.Width, 0, 1)), R(Math.Clamp((frame.Y - w.Y) / (double)w.Height, 0, 1)),
            R(Math.Clamp(frame.Width / (double)w.Width, 0.05, 1)), R(Math.Clamp(frame.Height / (double)w.Height, 0.05, 1)), state);
    }

    /// <summary>The frame in pixels on <paramref name="monitor"/>, kept inside its work area.</summary>
    public static PixelRect ToFrame(WindowSpot spot, MonitorInfo monitor)
    {
        var w = monitor.WorkArea;
        var width = (int)Math.Round(Math.Min(spot.Width, 1) * w.Width);
        var height = (int)Math.Round(Math.Min(spot.Height, 1) * w.Height);
        var x = w.X + (int)Math.Round(spot.X * w.Width);
        var y = w.Y + (int)Math.Round(spot.Y * w.Height);
        x = Math.Clamp(x, w.X, w.Right - width);
        y = Math.Clamp(y, w.Y, w.Bottom - height);
        return new PixelRect(x, y, width, height);
    }

    /// <summary>Halves and quarters for "metti VS Code a sinistra": left, right, top, bottom, top-left…, full.</summary>
    public static WindowSpot? Named(string where, MonitorInfo monitor)
    {
        var (x, y, w, h) = TextMatch.Norm(where) switch
        {
            "sinistra" or "a sinistra" or "left" => (0, 0, .5, 1),
            "destra" or "a destra" or "right" => (.5, 0, .5, 1),
            "sopra" or "in alto" or "top" => (0, 0, 1, .5),
            "sotto" or "in basso" or "bottom" => (0, .5, 1, .5),
            "in alto a sinistra" => (0, 0, .5, .5),
            "in alto a destra" => (.5, 0, .5, .5),
            "in basso a sinistra" => (0, .5, .5, .5),
            "in basso a destra" => (.5, .5, .5, .5),
            "schermo intero" or "intero" or "tutto" or "massimizzata" => (-1, -1, -1, -1),
            _ => (-2d, 0d, 0d, 0d),
        };
        if (x < -1.5) return null;
        return x < 0 ? new WindowSpot(MonitorRef.Of(monitor), 0, 0, 1, 1, WindowShowState.Maximized) : new WindowSpot(MonitorRef.Of(monitor), x, y, w, h);
    }
}
