using PcControlCenter.Core.Storage;

namespace PcControlCenter.Core.Planning;

/// <summary>One block of work at a set time. <see cref="Start"/> is the PC's local time.</summary>
public sealed class PlanBlock
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public DateTime Start { get; set; }
    public int Minutes { get; set; }
    public bool Done { get; set; }
    public DateTime? DoneAt { get; set; }
    /// <summary>Project task this block works on (ticked when all its blocks are done).</summary>
    public string? TaskId { get; set; }
    public string? EventId { get; set; }
    public string? ReminderId { get; set; }
    public DateTime End => Start.AddMinutes(Minutes);
    public PlanBlock Copy() => (PlanBlock)MemberwiseClone();
}

/// <summary>Something needed for the work: a file found on the PC, a note, or something still missing.</summary>
public sealed class PlanMaterial
{
    public string Name { get; set; } = "";
    public bool Found { get; set; }
    /// <summary>Id in the file index, when it is a file.</summary>
    public long? FileId { get; set; }
    /// <summary>"nei tuoi file", "in Memoria"…</summary>
    public string? Where { get; set; }
}

public sealed class WorkPlan
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string? ProjectId { get; set; }
    public DateTime Deadline { get; set; }
    public List<PlanBlock> Blocks { get; set; } = new();
    public List<string> Apps { get; set; } = new();
    public List<PlanMaterial> Materials { get; set; } = new();
    /// <summary>Web searches opened in the browser when work starts.</summary>
    public List<string> Searches { get; set; } = new();
    /// <summary>What did not fit before the deadline (or in the session).</summary>
    public List<string> LeftOut { get; set; } = new();
    /// <summary>Where the user stopped last time.</summary>
    public string? Resume { get; set; }
    public DateTime Created { get; set; }
    public bool Finished => Blocks.Count > 0 && Blocks.All(b => b.Done);
    public int Remaining => Blocks.Where(b => !b.Done).Sum(b => b.Minutes);
}

/// <summary>How long a block really took, and at what hour: what routines learn from.</summary>
public sealed record WorkSample(int Planned, int Actual, int Hour, bool Postponed);

public sealed class PlanPreferences
{
    public string DayStart { get; set; } = "09:00";
    public string DayEnd { get; set; } = "20:00";
    public bool Sundays { get; set; }
    /// <summary>Apps never closed when preparing the PC.</summary>
    public List<string> KeepOpen { get; set; } = new() { "spotify" };
    public List<WorkSample> Samples { get; set; } = new();
    /// <summary>Minutes of work before a break inside a long session, and the break itself (0 = no breaks).</summary>
    public int WorkMinutes { get; set; } = 50;
    public int BreakMinutes { get; set; } = 10;
    /// <summary>Kept free when planning; empty = no lunch break.</summary>
    public string LunchStart { get; set; } = "13:00";
    public string LunchEnd { get; set; } = "14:00";
}

/// <summary>The block being worked on now and what was done to the PC for it.</summary>
public sealed class WorkSession
{
    public string PlanId { get; set; } = "";
    public string BlockId { get; set; } = "";
    public DateTime Started { get; set; }
    /// <summary>When the block ends, breaks included; a pause pushes it forward.</summary>
    public DateTime EndsAt { get; set; }
    public string? TimerId { get; set; }
    /// <summary>Since when the user is on a break they asked for.</summary>
    public DateTime? PausedAt { get; set; }
    /// <summary>Minutes of the breaks they asked for, already over.</summary>
    public int PausedMinutes { get; set; }
    /// <summary>Timers of the breaks inside the session.</summary>
    public List<string> BreakTimers { get; set; } = new();
    /// <summary>Apps closed to make room, reopened by "rimetti come prima".</summary>
    public List<string> Closed { get; set; } = new();
    /// <summary>Apps opened that were not open before.</summary>
    public List<string> Opened { get; set; } = new();
}

public sealed class PlanDocument
{
    public List<WorkPlan> Plans { get; set; } = new();
    public PlanPreferences Preferences { get; set; } = new();
    public WorkSession? Session { get; set; }
}

/// <summary>Plans in Aurora's memory folder (<c>progetti/piani.json</c>), next to the projects, with daily backups.</summary>
public sealed class PlanStore(Func<string> memoryFolder, TimeProvider? time = null)
{
    public const int MaxPlans = 60, MaxSamples = 40;
    private readonly object _lock = new();
    private PlanDocument _doc = new();
    private string? _path;
    private DateTime _stamp;

    public string PathOnDisk => System.IO.Path.Combine(memoryFolder(), "progetti", "piani.json");

    public T Read<T>(Func<PlanDocument, T> read) { lock (_lock) { Load(); return read(_doc); } }

    public void Change(Action<PlanDocument> change)
    {
        lock (_lock)
        {
            Load();
            change(_doc);
            var samples = _doc.Preferences.Samples;
            if (samples.Count > MaxSamples) samples.RemoveRange(0, samples.Count - MaxSamples);
            while (_doc.Plans.Count > MaxPlans) _doc.Plans.Remove(_doc.Plans.OrderByDescending(p => p.Finished).ThenBy(p => p.Created).First());
            var path = PathOnDisk;
            File(path).Save(_doc);
            (_path, _stamp) = (path, System.IO.File.GetLastWriteTimeUtc(path));
        }
    }

    private VersionedJsonFile File(string path) => new(path, 1, time: time);

    private void Load()
    {
        var path = PathOnDisk;
        var stamp = System.IO.File.Exists(path) ? System.IO.File.GetLastWriteTimeUtc(path) : DateTime.MinValue;
        if (_path == path && stamp == _stamp) return;
        _doc = File(path).Load<PlanDocument>() ?? new PlanDocument();
        (_path, _stamp) = (path, stamp);
    }
}
