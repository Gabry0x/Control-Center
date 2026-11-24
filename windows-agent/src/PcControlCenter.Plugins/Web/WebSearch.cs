using System.Net;
using System.Text.RegularExpressions;

namespace PcControlCenter.Plugins.Web;

public sealed record SearchResult(string Title, string Url);

/// <summary>Returns the top organic results for a query, so "open the second result" refers to a real link.</summary>
public interface IWebSearch
{
    Task<IReadOnlyList<SearchResult>> SearchAsync(string query, int max, CancellationToken ct);
}

/// <summary>
/// DuckDuckGo's HTML endpoint (no account or API key). Only the query is sent. Ads and DuckDuckGo's own links are
/// skipped; titles are plain text. The result is untrusted web content and is handed to the AI as data.
/// </summary>
public sealed partial class DuckDuckGoSearch(HttpMessageHandler? handler = null) : IWebSearch
{
    private readonly HttpClient _http = new(handler ?? new HttpClientHandler()) { Timeout = TimeSpan.FromSeconds(8) };

    public async Task<IReadOnlyList<SearchResult>> SearchAsync(string query, int max, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, "https://html.duckduckgo.com/html/?q=" + Uri.EscapeDataString(query));
        req.Headers.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0 Safari/537.36");
        req.Headers.AcceptLanguage.ParseAdd("it-IT,it;q=0.9,en;q=0.6");
        using var res = await _http.SendAsync(req, ct);
        res.EnsureSuccessStatusCode();
        return Parse(await res.Content.ReadAsStringAsync(ct), max);
    }

    public static IReadOnlyList<SearchResult> Parse(string html, int max)
    {
        var results = new List<SearchResult>();
        foreach (Match m in ResultLink().Matches(html))
        {
            var url = Unwrap(WebUtility.HtmlDecode(m.Groups["href"].Value));
            if (url is null || results.Any(r => r.Url == url)) continue;
            var title = WebUtility.HtmlDecode(Tags().Replace(m.Groups["title"].Value, "")).Trim();
            if (title.Length == 0) continue;
            results.Add(new SearchResult(title.Length > 160 ? title[..160] : title, url));
            if (results.Count >= max) break;
        }
        return results;
    }

    /// <summary>DuckDuckGo wraps links as //duckduckgo.com/l/?uddg=&lt;encoded target&gt;; ads go through /y.js.</summary>
    private static string? Unwrap(string href)
    {
        if (href.StartsWith("//")) href = "https:" + href;
        if (!Uri.TryCreate(href, UriKind.Absolute, out var uri)) return null;
        if (uri.Host.EndsWith("duckduckgo.com", StringComparison.OrdinalIgnoreCase))
        {
            if (uri.AbsolutePath.StartsWith("/y.js")) return null; // sponsored
            var q = uri.Query.TrimStart('?').Split('&').Select(p => p.Split('=', 2)).FirstOrDefault(p => p[0] == "uddg");
            if (q is not { Length: 2 }) return null;
            if (!Uri.TryCreate(Uri.UnescapeDataString(q[1]), UriKind.Absolute, out uri)) return null;
        }
        return uri.Scheme is "http" or "https" ? uri.AbsoluteUri : null;
    }

    [GeneratedRegex("""<a[^>]*class="[^"]*result__a[^"]*"[^>]*href="(?<href>[^"]+)"[^>]*>(?<title>.*?)</a>""", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex ResultLink();

    [GeneratedRegex("<[^>]+>")]
    private static partial Regex Tags();
}
