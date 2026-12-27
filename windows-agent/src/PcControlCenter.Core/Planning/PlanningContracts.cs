using System.Text.Json.Nodes;

namespace PcControlCenter.Core.Planning;

/// <summary>The user's calendar (Google). Times are the PC's local time.</summary>
public interface IPlanCalendar
{
    bool Connected { get; }
    /// <summary>What blocks time between two moments; <c>Id</c> lets a plan ignore its own events.</summary>
    Task<IReadOnlyList<(DateTime Start, DateTime End, string? Id)>> BusyAsync(DateTime from, DateTime to, CancellationToken ct);
    Task<string?> CreateAsync(string title, DateTime start, DateTime end, string description, CancellationToken ct);
    Task MoveAsync(string id, string title, DateTime start, DateTime end, CancellationToken ct);
    Task DeleteAsync(string id, CancellationToken ct);
}

/// <summary>Reminders and timers that ring on the PC and arrive on the phone.</summary>
public interface IPlanTimers
{
    string? Set(string text, DateTime at, bool timer);
    void Cancel(string id);
}

/// <param name="Say">Italian text for the user (read aloud as it is when no AI is involved).</param>
/// <param name="Staged">Nothing was done: it waits for "vai".</param>
public sealed record PlanReply(string Say, bool Ok = true, bool Staged = false, JsonObject? Data = null)
{
    public static PlanReply Fail(string say) => new(say, Ok: false);
}

/// <param name="Items">What to do, with the estimated minutes (0 = not said).</param>
/// <param name="AvailableMinutes">A session that starts now and lasts this long; null = spread until the deadline.</param>
public sealed record PlanRequest(string Title, IReadOnlyList<(string Title, int Minutes)> Items, DateTime? Deadline = null, int? AvailableMinutes = null,
    IReadOnlyList<string>? Materials = null, IReadOnlyList<string>? Apps = null, bool UserEstimates = false, IReadOnlyList<string>? Searches = null);

/// <param name="Action">done, more_time, less_time, retime, pause, resume, postpone, add, remove, replan, drop.</param>
/// <param name="From">retime: the new start; <paramref name="To"/>: the new end. <paramref name="Minutes"/>: or how long.</param>
public sealed record PlanChange(string Action, string? Block = null, int? Minutes = null, DateTime? Date = null, TimeSpan? From = null, TimeSpan? To = null);
