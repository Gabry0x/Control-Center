using PcControlCenter.Core.Actions;

namespace PcControlCenter.Core.Jarvis;

/// <summary>Something Aurora did: <see cref="Undo"/> null = it cannot be taken back.</summary>
public sealed record DoneAction(int Turn, string ActionType, Func<CancellationToken, Task<ActionResult>>? Undo, DateTimeOffset At);

/// <summary>
/// What Aurora did lately, newest last, so "annulla" can put it back. In memory only: it empties when the agent restarts,
/// and entries older than <see cref="Lifetime"/> are forgotten.
/// </summary>
public sealed class UndoJournal(TimeProvider? time = null)
{
    public const int MaxKept = 20;
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(15);

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly List<DoneAction> _done = new();

    public void Record(int turn, string actionType, Func<CancellationToken, Task<ActionResult>>? undo)
    {
        lock (_done)
        {
            _done.Add(new DoneAction(turn, actionType, undo, _time.GetUtcNow()));
            if (_done.Count > MaxKept) _done.RemoveAt(0);
        }
    }

    /// <summary>Removes and returns everything done by the latest request that did something, newest first.</summary>
    public IReadOnlyList<DoneAction> TakeLast()
    {
        lock (_done)
        {
            _done.RemoveAll(d => _time.GetUtcNow() - d.At > Lifetime);
            if (_done.Count == 0) return Array.Empty<DoneAction>();
            var turn = _done[^1].Turn;
            var last = _done.Where(d => d.Turn == turn).Reverse().ToList();
            _done.RemoveAll(d => d.Turn == turn);
            return last;
        }
    }

    /// <summary>Drops the latest entry of this type (it was already put back another way).</summary>
    public void Forget(string actionType)
    {
        lock (_done)
        {
            var i = _done.FindLastIndex(d => d.ActionType == actionType);
            if (i >= 0) _done.RemoveAt(i);
        }
    }

    public void Clear() { lock (_done) _done.Clear(); }
}
