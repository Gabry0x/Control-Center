using System.Text.RegularExpressions;
using PcControlCenter.Core.Actions;

namespace PcControlCenter.Core.Jarvis;

/// <summary>An operation prepared by a tool that waits for the user's spoken or written "sì".</summary>
public sealed record PendingAction(string Id, string Title, string Summary, Func<CancellationToken, Task<ActionResult>> Execute, DateTimeOffset Expires,
    string? OnCancel = null)
{
    /// <summary>The turn in which it was prepared (it survives only while Aurora is still asking about it).</summary>
    public int Turn { get; init; }
}

public enum ConfirmationAnswer { Yes, No, Other }

/// <summary>
/// Permission Manager for sensitive operations started by the AI (send an email, delete, invite people, change an event
/// others see). The tool does not run them: it prepares them here and Aurora asks "Vuoi che la invii?". Only the user's
/// own next words decide, read on the PC by <see cref="Classify"/> — never by the model — so neither the model nor text
/// inside an email can approve anything. One operation waits at a time; a new one replaces it; it expires after
/// <see cref="Lifetime"/> or as soon as the conversation moves on to something else.
/// </summary>
public sealed class PendingActions(TimeProvider? time = null)
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly object _lock = new();
    private PendingAction? _current;

    public TimeSpan Lifetime { get; init; } = TimeSpan.FromMinutes(10);
    /// <summary>Set by the assistant: the number of the request being handled.</summary>
    public int Turn { get; set; }

    public PendingAction? Current
    {
        get
        {
            lock (_lock)
            {
                if (_current is not null && _current.Expires < _time.GetUtcNow()) _current = null;
                return _current;
            }
        }
    }

    /// <summary>Prepares an operation for confirmation (replacing any other waiting one) and returns it.</summary>
    public PendingAction Stage(string title, string summary, Func<CancellationToken, Task<ActionResult>> execute, string? onCancel = null)
    {
        var p = new PendingAction(Guid.NewGuid().ToString("N")[..10], title, summary, execute, _time.GetUtcNow() + Lifetime, onCancel) { Turn = Turn };
        lock (_lock) _current = p;
        return p;
    }

    /// <summary>Removes and returns the waiting operation (to run it after a "sì").</summary>
    public PendingAction? Take()
    {
        lock (_lock)
        {
            var p = _current;
            _current = null;
            return p is not null && p.Expires >= _time.GetUtcNow() ? p : null;
        }
    }

    public void Cancel() { lock (_lock) _current = null; }

    /// <summary>Cancels only if that operation is still the one waiting (it was answered with a button, not by talking).</summary>
    public void Cancel(string id) { lock (_lock) if (_current?.Id == id) _current = null; }

    /// <summary>Words that say yes by themselves, and verbs that name the action ("inviala", "cancellalo", "spostala").</summary>
    private static readonly HashSet<string> YesWords = new(StringComparer.Ordinal)
        { "si", "ok", "okay", "certo", "certamente", "confermo", "conferma", "confermato", "procedi", "vai", "esatto", "perfetto", "sicuro", "assolutamente", "fallo", "yes" };
    private static readonly Regex YesVerb = new(@"^(?:invi|mand|spedisc|elimin|cancell|aggiung|crea|spost|accett|rifiut|salv|inoltr|archivi)\w*$", RegexOptions.CultureInvariant);
    /// <summary>Words that may go with a yes without changing it.</summary>
    private static readonly HashSet<string> Fillers = new(StringComparer.Ordinal) { "pure", "grazie", "aurora", "subito", "adesso", "ora", "dai", "tranquillamente", "allora" };

    private static readonly Regex No = new(
        @"^(?:no|nope|annulla\w*|lascia (?:stare|perdere)|lascia|non\b|niente|aspetta|ferma\w*|stop|meglio di no|ci ripenso|neanche|per niente)(?: |$)", RegexOptions.CultureInvariant);

    /// <summary>
    /// The user's answer to "Vuoi che …?". Only short, unambiguous answers count ("sì", "inviala", "va bene", "no",
    /// "lascia stare"); anything else ("sì ma cambia l'oggetto", "a chi la mandi?") goes to the AI and the operation keeps waiting.
    /// </summary>
    public static ConfirmationAnswer Classify(string text)
    {
        var n = IntentRouter.Norm(IntentRouter.Clean(text)).Trim();
        n = Regex.Replace(n, @"\s+", " ");
        if (n.Length == 0 || n.Split(' ').Length > 6) return ConfirmationAnswer.Other;
        // "sì ma cambia l'oggetto", "no, mandala a Marco invece": a change, for the AI (the operation keeps waiting).
        if (Regex.IsMatch(n, @"\b(?:ma|pero|prima|cambia\w*|modifica\w*|invece|aggiungi\w* (?:anche|pure)|togli\w*|correggi\w*|scrivi\w*|metti\w*|lascia\w* (?:apert[oaie]|acces[oaie])|tieni\w*|dalle|alle|fino a|minuti|mezz ?ora)\b")) return ConfirmationAnswer.Other;
        if (No.IsMatch(n)) return ConfirmationAnswer.No;
        n = Regex.Replace(n, @"\b(?:va bene|d accordo|fai pure|ci sta)\b", "ok");
        var words = n.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var core = words.Count(w => YesWords.Contains(w) || YesVerb.IsMatch(w));
        return core > 0 && words.All(w => YesWords.Contains(w) || YesVerb.IsMatch(w) || Fillers.Contains(w)) ? ConfirmationAnswer.Yes : ConfirmationAnswer.Other;
    }
}
