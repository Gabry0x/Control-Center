using System.Text.RegularExpressions;

namespace PcControlCenter.Core.Browser;

/// <summary>
/// The rules of what Aurora may do on a page, decided by this code and never by the model or by the page's text.
/// </summary>
public static class BrowserGuard
{
    private const RegexOptions I = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    private static readonly Regex Risky = new(
        @"\b(?:invia\w*|manda|spedisci|compr\w*|acquist\w*|ordin[ae]\b|paga\w*|prenot\w*|conferm\w*|iscriv\w*|iscrizione|registr\w*|pubblic\w*|elimin\w*|cancell\w*|rimuovi|disdic\w*|" +
        @"sottoscriv\w*|abbona\w*|send|submit|buy|purchase|order|pay|book|reserve|subscribe|sign ?up|register|publish|post|delete|remove|checkout|confirm)\b", I);

    private static readonly Regex Payment = new(
        @"\b(?:paga(?: ora| adesso| subito)?|pay(?: now)?|effettua (?:il )?pagamento|procedi al pagamento|conferma (?:l.|il )?(?:ordine|acquisto|pagamento)|" +
        @"completa (?:l.|il )?(?:ordine|acquisto)|invia (?:l.)?ordine|ordina (?:ora|e paga)|acquista (?:ora|subito|adesso)|compra (?:ora|subito|con)|buy now|place (?:your )?order|complete (?:order|purchase))\b", I);

    private static readonly Regex SecretName = new(
        @"password|passwd|\bpwd\b|\bpin\b|\botp\b|cvv|cvc|numero (?:della |di )?carta|card ?number|codice fiscale|\biban\b|documento|passaporto|codice (?:di )?(?:verifica|sicurezza|accesso)", I);

    /// <summary>A field Aurora never writes in: the user does.</summary>
    public static bool IsSecretField(PageElement e) =>
        e.InputType is "password" || e.Autocomplete.StartsWith("cc-", StringComparison.OrdinalIgnoreCase)
        || e.Autocomplete.Contains("password", StringComparison.OrdinalIgnoreCase) || e.Autocomplete is "one-time-code"
        || (e.Kind is "field" or "select" && SecretName.IsMatch(e.Name));

    /// <summary>The button that spends money: Aurora never presses it, not even with a yes.</summary>
    public static bool IsPayment(PageElement e, PageSnapshot page)
    {
        if (e.Kind is not ("button" or "link")) return false;
        if (Payment.IsMatch(e.Name)) return true;
        // Whatever it is called, sending a form that holds a card number is paying.
        return e.Submit && page.Elements.Any(x => x.Autocomplete.StartsWith("cc-", StringComparison.OrdinalIgnoreCase));
    }

    private static readonly Regex Cart = new(@"^\W*(?:aggiungi al (?:carrello|cestino)|metti nel carrello|add to (?:cart|basket))\W*(?:\(.*\))?$", I);

    /// <summary>Whether pressing <paramref name="e"/> needs the user's yes. <paramref name="typed"/>: something was written on this site.</summary>
    public static bool NeedsConfirmation(PageElement e, PageSnapshot page, bool typed)
    {
        if (e.Kind is "field" or "select") return false;
        if (e.Kind == "check") return Risky.IsMatch(e.Name);
        if (e.Submit && e.SearchForm) return false;
        // Putting something in the cart sends and spends nothing, and is undone from the cart.
        if (!typed && IsAddToCart(e)) return false;
        if (Risky.IsMatch(e.Name)) return true;
        if (e.Submit) return true;
        if (e.Kind == "link")
            return typed && e.Href.Length > 0 && !e.Href.StartsWith('#') && !SameSite(e.Href, page.Url);
        return typed; // any button after something was written: sites often send with scripts
    }

    public static bool IsAddToCart(PageElement e) => e.Kind == "button" && Cart.IsMatch(e.Name);

    public static bool SameSite(string a, string b) =>
        Uri.TryCreate(a, UriKind.Absolute, out var x) && Uri.TryCreate(b, UriKind.Absolute, out var y) && Site(x.Host) == Site(y.Host);

    /// <summary>"www.shop.example.co.uk" and "shop.example.co.uk" are the same place; other subdomains are not.</summary>
    public static string Site(string host) => host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? host[4..].ToLowerInvariant() : host.ToLowerInvariant();
}
