using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace PcControlCenter.Core.Jarvis;

/// <summary>
/// Recognizes, locally and in microseconds (no model is asked), what the user says that should not end up where it may
/// be used to train an AI: passwords and codes, bank and card numbers, tax and identity documents, health matters.
/// Used when ChatGPT (with training switched off by the user) cannot answer and the request would move to Gemini's free
/// tier or FreeLLMAPI's providers: Aurora then asks on the phone first. Only the user's own words are checked, not
/// Aurora's tool results (an e-mail read from Gmail does not stop every request).
/// It errs on the side of asking: a false alarm costs a tap, a miss sends the data.
/// </summary>
public static class SensitiveData
{
    /// <summary>
    /// "strict" (default): only data with a precise shape, so false alarms are rare: an IBAN with valid check digits, a
    /// card number that passes the Luhn check, a codice fiscale, an API key, a password or PIN written with its value
    /// (with a digit or symbol in it), a document number, explicit medical documents. "broad" also counts mentions without
    /// a value (PIN, CVV) and health words. "off": never.
    /// </summary>
    public const string Strict = "strict", Broad = "broad", Off = "off";

    private const RegexOptions I = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    private static readonly (string What, Regex Pattern, bool StrictToo)[] Rules =
    {
        // "la password del wifi è Gatto2024!", "pin: 4821" — not "la password è sbagliata" (no digit or symbol in the value).
        ("una password o un codice di accesso", new(@"\b(?:password|passw|pwd|passcode|parola d'?ordine|pin|puk|otp|codice (?:segreto|di accesso|pin|otp|di sblocco|di verifica))(?:\s+[\w']+){0,4}?\s*(?:è|e'|:|=|sarebbe|vale)\s*[""«']?(?=[^\s""»'.,;]*[\d_!@#$%^&*?+\-])[^\s""»'.,;]{4,}", I), true),
        ("una chiave segreta", new(@"\b(?:sk-[A-Za-z0-9_\-]{20,}|AIza[0-9A-Za-z_\-]{30,}|gh[pousr]_[A-Za-z0-9]{30,}|xox[abp]-[A-Za-z0-9\-]{10,}|freellmapi-[A-Za-z0-9]{16,})", RegexOptions.CultureInvariant), true),
        ("un IBAN", new(@"\b[A-Z]{2}\d{2}(?:\s?[A-Z0-9]{4}){3,7}(?:\s?[A-Z0-9]{1,4})?\b", I), true),
        ("un codice fiscale", new(@"\b[A-Z]{6}\d{2}[A-EHLMPR-T]\d{2}[A-Z]\d{3}[A-Z]\b", I), true),
        ("un documento d'identità", new(@"\b(?:passaporto|carta d'?identit[àa]|patente|tessera sanitaria)\b(?:\s+[\w']+){0,3}?\s*(?:n(?:\.|°|umero)?|è|:)\s*(?=[A-Z0-9]*\d)[A-Z0-9]{6,}\b", I), true),
        ("dati sulla salute", new(@"\b(?:mi hanno diagnosticato|diagnosi d[i']|referto|cartella clinica|esami del sangue|analisi del sangue|ricetta medica|sono (?:sieropositiv|in terapia)\w*)", I), true),
        ("dati di pagamento", new(@"\b(?:cvv|cvc|codice di sicurezza della carta|pin del bancomat|pin della carta)\b", I), false),
        ("dati sulla salute", new(@"\b(?:diagnos[iy]|malatti\w+|sintom\w+|terapi\w+|farmac\w+|psicolog\w+|psichiatr\w+|depression\w*|tumor\w+|cancro|hiv|gravidanz\w+|ricover\w+|glicemia|colesterolo)\b", I), false),
        ("una password o un codice di accesso", new(@"\b(?:password|passcode|pin|otp|codice di accesso)\b", I), false),
    };

    /// <summary>What kind of sensitive data <paramref name="text"/> contains ("un IBAN"), null when none.</summary>
    public static string? Find(string? text, string level = Strict)
    {
        if (string.IsNullOrWhiteSpace(text) || level == Off) return null;
        var broad = level == Broad;
        foreach (var (what, pattern, strictToo) in Rules)
        {
            if (!strictToo && !broad) continue;
            foreach (Match m in pattern.Matches(text))
                if (what != "un IBAN" || IbanLike(m.Value)) return what;
        }
        // A card number: 13–19 digits (spaces or dashes allowed) that pass the Luhn check.
        foreach (Match m in Regex.Matches(text, @"\b(?:\d[ \-]?){12,18}\d\b"))
            if (Luhn(Regex.Replace(m.Value, @"\D", ""))) return "un numero di carta di pagamento";
        return null;
    }

    /// <summary>The first sensitive data in the user's messages of a request, with the message it is in.</summary>
    public static (string What, string Text)? InUserMessages(IReadOnlyList<JsonObject> messages, string level = Strict)
    {
        foreach (var m in messages)
        {
            if (m["role"]?.ToString() != "user") continue;
            var text = m["content"] switch
            {
                JsonValue v when v.TryGetValue<string>(out var s) => s,
                JsonArray parts => string.Join(" ", parts.Select(p => p?["text"]?.ToString())),
                _ => null,
            };
            if (Find(text, level) is { } what) return (what, text!);
        }
        return null;
    }

    // Secrets that are never useful to a model: cut out of what tools return (emails, files, web pages) and out of
    // the notes in the system prompt before anything leaves the PC. The user's own words are not rewritten (he may be
    // asking to save one): for those the confirmation above applies. Only precise shapes, so ordinary text stays as is.
    private const string Hidden = "[oscurato]";

    private static readonly Regex KeyShapes = new(
        @"-----BEGIN [A-Z ]*PRIVATE KEY-----[\s\S]*?(?:-----END [A-Z ]*PRIVATE KEY-----|$)" +
        @"|\b(?:sk-[A-Za-z0-9_\-]{20,}|AIza[0-9A-Za-z_\-]{30,}|gh[pousr]_[A-Za-z0-9]{30,}|github_pat_[A-Za-z0-9_]{30,}|xox[abp]-[A-Za-z0-9\-]{10,}" +
        @"|freellmapi-[A-Za-z0-9]{16,}|ya29\.[A-Za-z0-9_\-]{20,}|GOCSPX-[A-Za-z0-9_\-]{20,}|eyJ[A-Za-z0-9_\-]{10,}\.[A-Za-z0-9_\-]{10,}\.[A-Za-z0-9_\-]{10,})",
        RegexOptions.CultureInvariant);

    // "password: Gatto2024!", "\"client_secret\": \"…\"", "Authorization: Bearer …": only the value is replaced.
    private static readonly Regex NamedValue = new(
        @"(?<lead>\b(?:password|passw|pwd|passcode|parola d'?ordine|pin|puk|otp|codice (?:segreto|di accesso|pin|otp|di sblocco|di verifica)" +
        @"|api[_ \-]?key|client[_ \-]?secret|access[_ \-]?token|refresh[_ \-]?token|token|secret|local[_ \-]?key)" +
        @"(?:\s+[\w']+){0,4}?[""\\]*\s*(?:è|e'|:|=|sarebbe|vale)\s*[""«'\\]*)" +
        @"(?<value>(?=[^\s""»'.,;\\]*[\d_!@#$%^&*?+\-])[^\s""»'.,;\\]{4,})" +
        @"|(?<lead>\bBearer\s+)(?<value>[A-Za-z0-9._~+/\-]{16,}=*)", I);

    /// <summary>The text with keys, passwords and tokens replaced by "[oscurato]".</summary>
    public static string Redact(string text) =>
        NamedValue.Replace(KeyShapes.Replace(text, Hidden), m => m.Groups["lead"].Value + Hidden);

    /// <summary>The request as it may be sent to a model: tool results and system notes without secrets (the originals
    /// are left untouched; the same list comes back when there is nothing to hide).</summary>
    public static IReadOnlyList<JsonObject> RedactForModel(IReadOnlyList<JsonObject> messages)
    {
        List<JsonObject>? copy = null;
        for (var i = 0; i < messages.Count; i++)
        {
            var m = messages[i];
            if (m["role"]?.ToString() is not ("tool" or "system") || m["content"] is not JsonValue v || !v.TryGetValue<string>(out var text)) continue;
            var clean = Redact(text);
            if (clean == text) continue;
            copy ??= messages.ToList();
            var changed = (JsonObject)m.DeepClone();
            changed["content"] = clean;
            copy[i] = changed;
        }
        return copy ?? messages;
    }

    private static bool IbanLike(string value)
    {
        var s = Regex.Replace(value, @"\s", "").ToUpperInvariant();
        if (s.Length < 15 || s.Length > 34) return false;
        // ISO 13616 check digits: move the first four characters to the end, letters → numbers, mod 97 = 1.
        var rearranged = s[4..] + s[..4];
        var remainder = 0;
        foreach (var c in rearranged)
        {
            var digits = char.IsLetter(c) ? (c - 'A' + 10).ToString() : c.ToString();
            foreach (var d in digits) remainder = (remainder * 10 + (d - '0')) % 97;
        }
        return remainder == 1;
    }

    private static bool Luhn(string digits)
    {
        if (digits.Length is < 13 or > 19) return false;
        var sum = 0;
        var doubleIt = false;
        for (var i = digits.Length - 1; i >= 0; i--)
        {
            var d = digits[i] - '0';
            if (doubleIt) { d *= 2; if (d > 9) d -= 9; }
            sum += d;
            doubleIt = !doubleIt;
        }
        return sum % 10 == 0;
    }
}
