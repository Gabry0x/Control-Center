namespace PcControlCenter.Core.Browser;

/// <summary>A shop's own results page for what was being searched: never a web search about the shop.</summary>
public static class ShopSearch
{
    private static readonly Dictionary<string, string> Paths = new(StringComparer.Ordinal)
    {
        ["amazon"] = "/s?k=", ["temu"] = "/search_result.html?search_key=", ["ebay"] = "/sch/i.html?_nkw=",
        ["aliexpress"] = "/wholesale?SearchText=", ["zalando"] = "/catalogo/?q=", ["mediaworld"] = "/it/search.html?query=",
        ["subito"] = "/annunci-italia/vendita/usato/?q=",
    };

    private static readonly Dictionary<string, string> Homes = new(StringComparer.Ordinal)
    {
        ["amazon"] = "amazon.it", ["temu"] = "temu.com", ["ebay"] = "ebay.it", ["aliexpress"] = "it.aliexpress.com",
        ["zalando"] = "zalando.it", ["mediaworld"] = "mediaworld.it", ["subito"] = "subito.it",
    };

    /// <summary>
    /// The page to open for a search the user wants in their own browser: the shop's results, or a web search.
    /// <paramref name="site"/>: a shop's name or a domain, or nothing.
    /// </summary>
    public static Uri InUsersBrowser(string? site, string? words)
    {
        var name = site?.Trim().ToLowerInvariant() ?? "";
        words = words?.Trim() ?? "";
        if (name.Contains("://") && Uri.TryCreate(name, UriKind.Absolute, out var given)) name = given.Host;
        name = name.TrimEnd('/');
        var domain = Homes.GetValueOrDefault(name) ?? (name.Contains('.') && Uri.CheckHostName(name) == UriHostNameType.Dns ? name : null);
        if (domain is not null)
        {
            var home = new Uri("https://" + (domain.Split('.').Length == 2 ? "www." : "") + domain);
            if (words.Length == 0) return home;
            var own = For(home, words);
            if (own != home) return own;
            words += " site:" + domain;
        }
        else if (name.Length > 0 && name != "google") words = (words + " " + name).Trim();
        return new Uri(words.Length == 0 ? "https://www.google.com" : "https://www.google.com/search?q=" + Uri.EscapeDataString(words));
    }

    /// <summary>On a known shop, the results for <paramref name="words"/>; otherwise the page itself.</summary>
    public static Uri For(Uri page, string? words)
    {
        if (string.IsNullOrWhiteSpace(words)) return page;
        var site = BrowserGuard.Site(page.Host);
        var name = site.Split('.').FirstOrDefault(Paths.ContainsKey);
        return name is not null && Paths.TryGetValue(name, out var path)
            ? new Uri(page.GetLeftPart(UriPartial.Authority) + path + Uri.EscapeDataString(words.Trim()))
            : page;
    }
}
