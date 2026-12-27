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
