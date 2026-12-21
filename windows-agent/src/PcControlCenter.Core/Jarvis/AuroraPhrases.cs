using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PcControlCenter.Core.Storage;

namespace PcControlCenter.Core.Jarvis;

/// <summary>
/// One of the user's own phrases: when Aurora hears it, she does one fixed thing at once, with no AI (no tokens, no
/// wait). "buonanotte Aurora" → shut the PC down. Made in the app (Impostazioni → Voce e ascolto → Frasi tue).
/// </summary>
public sealed record AuroraPhrase
{
    public string Id { get; init; } = "";
    /// <summary>What the user says, one or more ways ("buonanotte", "notte"); the name Aurora before or after is ignored.</summary>
    public List<string> Phrases { get; init; } = new();
    /// <summary>One of <see cref="AuroraPhrases.Actions"/>.</summary>
    public string Action { get; init; } = AuroraPhrases.Say;
    /// <summary>The macro's name (macro) or the address (open_url).</summary>
    public string? Target { get; init; }
    /// <summary>What Aurora answers; empty = her usual words for the action.</summary>
    public string? Reply { get; init; }
    /// <summary>Shutdown and restart wait this long, so "annulla" can still stop them.</summary>
    public int DelaySeconds { get; init; } = AuroraPhrases.DefaultDelay;
}

public sealed record AuroraPhraseDocument
{
    public DateTimeOffset UpdatedAt { get; init; }
    public List<AuroraPhrase> Phrases { get; init; } = new();
}

/// <summary>
/// The user's phrases, kept on the PC (<c>jarvis/phrases.json</c>, versioned with daily backups). Matching is exact
/// on the whole sentence (accents, punctuation, "ehi" and the name Aurora ignored), so "buonanotte a tutti" or a
/// sentence that only contains the phrase never fires it.
/// </summary>
public sealed class AuroraPhrases : IClearableData
{
    public const string Say = "say", Shutdown = "shutdown", Restart = "restart", Sleep = "sleep", Lock = "lock", Macro = "macro", OpenUrl = "open_url";
    public static readonly IReadOnlyList<string> Actions = new[] { Say, Shutdown, Restart, Sleep, Lock, Macro, OpenUrl };
    public const int MaxEntries = 50, MaxPhrasesPerEntry = 6, MaxPhraseLength = 80, MaxReplyLength = 300;
    public const int DefaultDelay = 30, MinDelay = 10, MaxDelay = 600;

    private readonly VersionedJsonFile _file;
    private readonly TimeProvider _time;
    private readonly object _lock = new();
    private AuroraPhraseDocument _doc;
    private Dictionary<string, AuroraPhrase> _index;

    public AuroraPhrases(string path, TimeProvider? time = null)
    {
        _time = time ?? TimeProvider.System;
        _file = new VersionedJsonFile(path, currentVersion: 1, time: _time);
        _doc = _file.Load<AuroraPhraseDocument>() ?? new AuroraPhraseDocument();
        _index = Index(_doc.Phrases);
    }

    public static AuroraPhrases InMemory() => new(Path.Combine(Path.GetTempPath(), "pcc-phrases-" + Guid.NewGuid().ToString("N"), "phrases.json"));

    public string Id => "aurora-phrases";
    public string Title => "Frasi tue di Aurora";
    public string Effect => "Aurora non riconosce più le frasi che hai scritto: vanno rifatte nell'app.";

    public AuroraPhraseDocument Current { get { lock (_lock) return _doc; } }
    public IReadOnlyList<AuroraPhrase> All => Current.Phrases;

    /// <summary>The sentence as it is compared: lowercase, no accents or punctuation, without "ehi", "ok" and the name.</summary>
    public static string Key(string text)
    {
        var n = IntentRouter.Norm(text);
        string previous;
        do
        {
            previous = n;
            n = Regex.Replace(n, @"^(?:ehi|hey|ok|okay|ciao|senti)\s+", "");
            n = Regex.Replace(n, @"^(?:l\s+)?(?:aurora|jarvis)\b\s*", "");
            n = Regex.Replace(n, @"\s*\b(?:aurora|jarvis)$", "");
        } while (n != previous);
        return n.Trim();
    }

    /// <summary>The problems of a list sent by the app (empty = valid).</summary>
    public static List<string> Validate(IReadOnlyList<AuroraPhrase> list)
    {
        var errors = new List<string>();
        if (list.Count > MaxEntries) errors.Add($"Al massimo {MaxEntries} frasi");
        var seen = new Dictionary<string, string>(StringComparer.Ordinal);
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var p in list)
        {
            if (string.IsNullOrWhiteSpace(p.Id) || p.Id.Length > 64) errors.Add("Una frase non ha un id");
            else if (!ids.Add(p.Id)) errors.Add($"Id ripetuto '{p.Id}'");
            if (!Actions.Contains(p.Action)) { errors.Add($"Azione sconosciuta '{p.Action}'"); continue; }
            if (p.Phrases.Count is 0 or > MaxPhrasesPerEntry) errors.Add($"Ogni voce vuole da 1 a {MaxPhrasesPerEntry} frasi");
            foreach (var text in p.Phrases)
            {
                var key = Key(text ?? "");
                if (key.Length == 0 || (text ?? "").Length > MaxPhraseLength) { errors.Add($"Frase non valida: «{text}» (dopo il nome deve restare qualcosa, al massimo {MaxPhraseLength} caratteri)"); continue; }
                if (seen.TryGetValue(key, out var other) && other != p.Id) errors.Add($"La frase «{text}» c'è due volte");
                seen[key] = p.Id;
            }
            if ((p.Reply?.Length ?? 0) > MaxReplyLength) errors.Add($"Risposta troppo lunga (al massimo {MaxReplyLength} caratteri)");
            if (p.Action == Say && string.IsNullOrWhiteSpace(p.Reply)) errors.Add("«Rispondi soltanto» vuole il testo della risposta");
            if (p.Action == Macro && string.IsNullOrWhiteSpace(p.Target)) errors.Add("Scegli quale macro eseguire");
            if (p.Action == OpenUrl && !(Uri.TryCreate(p.Target, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps)))
                errors.Add($"Indirizzo non valido: «{p.Target}» (deve iniziare con https://)");
            if (p.Action is Shutdown or Restart && (p.DelaySeconds < MinDelay || p.DelaySeconds > MaxDelay))
                errors.Add($"L'attesa prima di spegnere va da {MinDelay} a {MaxDelay} secondi");
        }
        return errors;
    }

    public AuroraPhraseDocument Replace(IReadOnlyList<AuroraPhrase> list)
    {
        var errors = Validate(list);
        if (errors.Count > 0) throw new ArgumentException(string.Join("; ", errors.Distinct()));
        var doc = new AuroraPhraseDocument
        {
            UpdatedAt = _time.GetUtcNow(),
            Phrases = list.Select(p => p with
            {
                Phrases = p.Phrases.Select(t => t.Trim()).Where(t => t.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                Target = string.IsNullOrWhiteSpace(p.Target) ? null : p.Target.Trim(),
                Reply = string.IsNullOrWhiteSpace(p.Reply) ? null : p.Reply.Trim(),
            }).ToList(),
        };
        lock (_lock)
        {
            _file.Save(doc);
            _doc = doc;
            _index = Index(doc.Phrases);
        }
        return doc;
    }

    /// <summary>The user's phrase that is exactly this sentence, or null.</summary>
    public AuroraPhrase? Match(string text)
    {
        var key = Key(text);
        if (key.Length == 0) return null;
        lock (_lock) return _index.GetValueOrDefault(key);
    }

    /// <summary>
    /// The action that runs for a phrase (null for "say"): the type of the PC action and its parameters. Shutdown and
    /// restart wait <see cref="AuroraPhrase.DelaySeconds"/> so the user can still say "annulla".
    /// </summary>
    public static (string Type, JsonObject Args)? ActionFor(AuroraPhrase p) => p.Action switch
    {
        Shutdown => ("system.shutdown", new JsonObject { ["delaySeconds"] = Math.Clamp(p.DelaySeconds, MinDelay, MaxDelay) }),
        Restart => ("system.restart", new JsonObject { ["delaySeconds"] = Math.Clamp(p.DelaySeconds, MinDelay, MaxDelay) }),
        Sleep => ("system.sleep", new JsonObject()),
        Lock => ("system.lock", new JsonObject()),
        Macro => ("macro.run", new JsonObject { ["macro"] = p.Target ?? "" }),
        OpenUrl => ("web.open", new JsonObject { ["url"] = p.Target ?? "" }),
        _ => null,
    };

    /// <summary>What Aurora says after doing it: the user's reply, plus how to stop a shutdown or restart.</summary>
    public static string ReplyFor(AuroraPhrase p)
    {
        var delay = Math.Clamp(p.DelaySeconds, MinDelay, MaxDelay);
        var custom = p.Reply?.Trim();
        var ownWords = string.IsNullOrEmpty(custom) ? null : custom;
        return p.Action switch
        {
            Shutdown => (ownWords ?? "Buonanotte!") + $" Spengo il PC tra {delay} secondi: se cambi idea dimmi «annulla».",
            Restart => (ownWords ?? "Ok.") + $" Riavvio il PC tra {delay} secondi: se cambi idea dimmi «annulla».",
            Sleep => ownWords ?? "Metto il PC in sospensione.",
            Lock => ownWords ?? "PC bloccato.",
            Macro => ownWords ?? $"Fatto: {p.Target}.",
            OpenUrl => ownWords ?? $"Apro {(Uri.TryCreate(p.Target, UriKind.Absolute, out var u) ? u.Host.Replace("www.", "") : p.Target)}.",
            _ => ownWords ?? "Ok.",
        };
    }

    /// <summary>"annulla", "fermati", "non spegnere": stops the shutdown or restart a phrase has just started.</summary>
    public static bool IsCancel(string text) =>
        Regex.IsMatch(Key(text), @"^(?:no\s+)?(?:annulla\w*|ferma\w*|stop|aspetta|non (?:spegner\w*|spegnere|riavviar\w*)|lascia (?:stare|perdere)|ho cambiato idea|no)(?:\s+(?:tutto|lo spegnimento|il riavvio|non spegnere))?$");

    private static Dictionary<string, AuroraPhrase> Index(IEnumerable<AuroraPhrase> list)
    {
        var d = new Dictionary<string, AuroraPhrase>(StringComparer.Ordinal);
        foreach (var p in list) foreach (var t in p.Phrases) { var k = Key(t); if (k.Length > 0) d.TryAdd(k, p); }
        return d;
    }

    public long SizeBytes() => _file.SizeOnDisk();

    public void Clear()
    {
        lock (_lock)
        {
            _file.Delete();
            _doc = new AuroraPhraseDocument();
            _index = new(StringComparer.Ordinal);
        }
    }
}
