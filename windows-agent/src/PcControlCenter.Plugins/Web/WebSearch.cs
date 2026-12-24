using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;

namespace PcControlCenter.Plugins.Web;

public sealed record SearchResult(string Title, string Url, string? Snippet = null);

/// <summary>Returns the top organic results for a query, so "open the second result" refers to a real link.</summary>
public interface IWebSearch
{
    Task<IReadOnlyList<SearchResult>> SearchAsync(string query, int max, CancellationToken ct);
}

/// <summary>Raised when a search engine answered but refused the automated request (captcha, anomaly page).</summary>
public sealed class SearchBlockedException(string message) : HttpRequestException(message);

internal static class SearchHttp
{
    public static HttpClient Create(HttpMessageHandler? handler) => new(handler ?? new SocketsHttpHandler
    {
        AutomaticDecompression = DecompressionMethods.All,
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
    }) { Timeout = TimeSpan.FromSeconds(8) };

    public static HttpRequestMessage Get(string url)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0 Safari/537.36");
        req.Headers.AcceptLanguage.ParseAdd("it-IT,it;q=0.9,en;q=0.6");
        req.Headers.Accept.ParseAdd("text/html,application/xhtml+xml");
        return req;
    }

    public static string Clean(string html, Regex tags) => Regex.Replace(WebUtility.HtmlDecode(tags.Replace(html, "")), @"\s+", " ").Trim();
}

/// <summary>
/// DuckDuckGo's HTML endpoint (no account or API key). Only the query is sent. Ads and DuckDuckGo's own links are
/// skipped; titles are plain text. DuckDuckGo answers automated traffic it distrusts with HTTP 202 and a challenge page:
/// that is reported as <see cref="SearchBlockedException"/> (it used to be read as "0 results").
/// </summary>
public sealed partial class DuckDuckGoSearch(HttpMessageHandler? handler = null) : IWebSearch
{
    private readonly HttpClient _http = SearchHttp.Create(handler);

    public async Task<IReadOnlyList<SearchResult>> SearchAsync(string query, int max, CancellationToken ct)
    {
        using var req = SearchHttp.Get("https://html.duckduckgo.com/html/?q=" + Uri.EscapeDataString(query) + "&kl=it-it");
        using var res = await _http.SendAsync(req, ct);
        var html = await res.Content.ReadAsStringAsync(ct);
        if (res.StatusCode == HttpStatusCode.Accepted || html.Contains("anomaly-modal", StringComparison.Ordinal) || html.Contains("challenge-form", StringComparison.Ordinal))
            throw new SearchBlockedException("DuckDuckGo refused the automated request (challenge page)");
        res.EnsureSuccessStatusCode();
        return Parse(html, max);
    }

    public static IReadOnlyList<SearchResult> Parse(string html, int max)
    {
        var results = new List<SearchResult>();
        var snippets = Snippet().Matches(html).Select(m => SearchHttp.Clean(m.Groups["s"].Value, Tags())).ToList();
        var index = 0;
        foreach (Match m in ResultLink().Matches(html))
        {
            var url = Unwrap(WebUtility.HtmlDecode(m.Groups["href"].Value));
            var snippet = index < snippets.Count ? snippets[index] : null;
            index++;
            if (url is null || results.Any(r => r.Url == url)) continue;
            var title = SearchHttp.Clean(m.Groups["title"].Value, Tags());
            if (title.Length == 0) continue;
            results.Add(new SearchResult(title.Length > 160 ? title[..160] : title, url, snippet is { Length: > 300 } ? snippet[..300] : snippet));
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

    [GeneratedRegex("""<a[^>]*class="[^"]*result__snippet[^"]*"[^>]*>(?<s>.*?)</a>""", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex Snippet();

    [GeneratedRegex("<[^>]+>")]
    private static partial Regex Tags();
}

/// <summary>
/// Bing results page (no key). Organic results are &lt;li class="b_algo"&gt; with the link in the &lt;h2&gt;; Bing wraps
/// it as bing.com/ck/a?…&amp;u=a1&lt;base64url(target)&gt;, which is decoded here.
/// </summary>
public sealed partial class BingSearch(HttpMessageHandler? handler = null) : IWebSearch
{
    private readonly HttpClient _http = SearchHttp.Create(handler);

    public async Task<IReadOnlyList<SearchResult>> SearchAsync(string query, int max, CancellationToken ct)
    {
        using var req = SearchHttp.Get("https://www.bing.com/search?q=" + Uri.EscapeDataString(query) + "&setlang=it&cc=IT");
        using var res = await _http.SendAsync(req, ct);
        res.EnsureSuccessStatusCode();
        var html = await res.Content.ReadAsStringAsync(ct);
        var results = Parse(html, max);
        if (results.Count == 0 && html.Contains("captcha", StringComparison.OrdinalIgnoreCase)) throw new SearchBlockedException("Bing asked for a captcha");
        return results;
    }

    public static IReadOnlyList<SearchResult> Parse(string html, int max)
    {
        var results = new List<SearchResult>();
        var blocks = html.Split("<li class=\"b_algo\"", StringSplitOptions.None).Skip(1);
        foreach (var block in blocks)
        {
            var h2 = Heading().Match(block);
            if (!h2.Success) continue;
            var url = Unwrap(WebUtility.HtmlDecode(h2.Groups["href"].Value));
            if (url is null || results.Any(r => r.Url == url)) continue;
            var title = SearchHttp.Clean(h2.Groups["title"].Value, Tags());
            if (title.Length == 0) continue;
            var p = Paragraph().Match(block);
            var snippet = p.Success ? SearchHttp.Clean(p.Groups["s"].Value, Tags()) : null;
            results.Add(new SearchResult(title.Length > 160 ? title[..160] : title, url, snippet is { Length: > 300 } ? snippet[..300] : snippet));
            if (results.Count >= max) break;
        }
        return results;
    }

    internal static string? Unwrap(string href)
    {
        if (!Uri.TryCreate(href, UriKind.Absolute, out var uri)) return null;
        if (uri.Host.EndsWith("bing.com", StringComparison.OrdinalIgnoreCase) && uri.AbsolutePath.StartsWith("/ck/"))
        {
            var u = uri.Query.TrimStart('?').Split('&').Select(p => p.Split('=', 2)).FirstOrDefault(p => p[0] == "u");
            if (u is not { Length: 2 } || !u[1].StartsWith("a1")) return null;
            var b64 = u[1][2..].Replace('-', '+').Replace('_', '/');
            b64 = b64.PadRight(b64.Length + (4 - b64.Length % 4) % 4, '=');
            try { href = Encoding.UTF8.GetString(Convert.FromBase64String(Uri.UnescapeDataString(b64))); }
            catch (FormatException) { return null; }
            if (!Uri.TryCreate(href, UriKind.Absolute, out uri)) return null;
        }
        if (uri.Host.EndsWith("bing.com", StringComparison.OrdinalIgnoreCase) || uri.Host.EndsWith("microsoft.com", StringComparison.OrdinalIgnoreCase) && uri.AbsolutePath.Contains("/bing", StringComparison.OrdinalIgnoreCase)) return null;
        return uri.Scheme is "http" or "https" ? uri.AbsoluteUri : null;
    }

    [GeneratedRegex("""<h2[^>]*>\s*<a[^>]*href="(?<href>[^"]+)"[^>]*>(?<title>.*?)</a>""", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex Heading();

    [GeneratedRegex("""<p[^>]*>(?<s>.*?)</p>""", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex Paragraph();

    [GeneratedRegex("<[^>]+>")]
    private static partial Regex Tags();
}

/// <summary>Tries each engine in turn until one returns results; the error of every engine is kept for the message.</summary>
public sealed class FallbackWebSearch(params IWebSearch[] engines) : IWebSearch
{
    public string? LastEngine { get; private set; }

    public async Task<IReadOnlyList<SearchResult>> SearchAsync(string query, int max, CancellationToken ct)
    {
        var errors = new List<string>();
        foreach (var engine in engines)
        {
            try
            {
                var r = await engine.SearchAsync(query, max, ct);
                if (r.Count > 0) { LastEngine = engine.GetType().Name.Replace("Search", ""); return r; }
                errors.Add(engine.GetType().Name.Replace("Search", "") + ": no results");
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
            {
                errors.Add(engine.GetType().Name.Replace("Search", "") + ": " + e.Message);
            }
        }
        if (errors.All(e => e.EndsWith("no results"))) return Array.Empty<SearchResult>();
        throw new HttpRequestException("No search engine answered (" + string.Join("; ", errors) + ")");
    }
}

/// <summary>Downloads a public web page and returns its readable text.</summary>
public interface IPageReader
{
    Task<(string Title, string Text, string Url)> ReadAsync(Uri url, int maxChars, CancellationToken ct);

    /// <summary>
    /// The page with every line kept, also the short ones: a discount code usually stands alone on its line.
    /// </summary>
    Task<(string Title, string Text, string Url)> ReadLinesAsync(Uri url, int maxChars, CancellationToken ct) => ReadAsync(url, maxChars, ct);
}

/// <summary>
/// Reads public http(s) pages only: hosts that resolve to private, loopback or link-local addresses are refused
/// (no access to the LAN, the router or the agent itself through the assistant), redirects are followed manually and
/// re-checked, and the download is capped at 2 MB.
/// </summary>
public sealed partial class HttpPageReader(HttpMessageHandler? handler = null) : IPageReader
{
    private readonly HttpClient _http = new(handler ?? new SocketsHttpHandler { AllowAutoRedirect = false, AutomaticDecompression = DecompressionMethods.All }) { Timeout = TimeSpan.FromSeconds(10) };
    public Func<string, CancellationToken, Task<IPAddress[]>> Resolve { get; init; } = (host, ct) => Dns.GetHostAddressesAsync(host, ct);

    public Task<(string Title, string Text, string Url)> ReadAsync(Uri url, int maxChars, CancellationToken ct) => DownloadAsync(url, maxChars, Extract, ct);

    public Task<(string Title, string Text, string Url)> ReadLinesAsync(Uri url, int maxChars, CancellationToken ct) => DownloadAsync(url, maxChars, ExtractLines, ct);

    private async Task<(string Title, string Text, string Url)> DownloadAsync(Uri url, int maxChars, Func<string, (string, string)> extract, CancellationToken ct)
    {
        for (var hop = 0; hop < 5; hop++)
        {
            if (url.Scheme is not ("http" or "https")) throw new InvalidOperationException("Only http(s) pages can be read");
            await EnsurePublicAsync(url, ct);
            using var req = SearchHttp.Get(url.AbsoluteUri);
            using var res = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
            if ((int)res.StatusCode is >= 300 and < 400 && res.Headers.Location is { } location)
            {
                url = location.IsAbsoluteUri ? location : new Uri(url, location);
                continue;
            }
            res.EnsureSuccessStatusCode();
            var type = res.Content.Headers.ContentType?.MediaType ?? "text/html";
            if (!type.Contains("html") && !type.StartsWith("text/")) throw new InvalidOperationException($"Not a web page ({type})");
            await using var stream = await res.Content.ReadAsStreamAsync(ct);
            var buffer = new MemoryStream();
            var chunk = new byte[16384];
            int read;
            while ((read = await stream.ReadAsync(chunk, ct)) > 0 && buffer.Length < 2_000_000) buffer.Write(chunk, 0, read);
            var html = Encoding.UTF8.GetString(buffer.ToArray());
            var (title, text) = extract(html);
            return (title, text.Length > maxChars ? text[..maxChars] + "…" : text, url.AbsoluteUri);
        }
        throw new InvalidOperationException("Too many redirects");
    }

    private async Task EnsurePublicAsync(Uri url, CancellationToken ct)
    {
        var addresses = IPAddress.TryParse(url.Host, out var literal) ? new[] { literal } : await Resolve(url.Host, ct);
        if (addresses.Length == 0 || addresses.Any(IsPrivate)) throw new InvalidOperationException("Pages on the local network or this PC cannot be read");
    }

    public static bool IsPrivate(IPAddress ip)
    {
        if (IPAddress.IsLoopback(ip)) return true;
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (ip.AddressFamily == AddressFamily.InterNetworkV6) return ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || ip.IsIPv6UniqueLocal || ip.Equals(IPAddress.IPv6Any);
        var b = ip.GetAddressBytes();
        return b[0] == 10 || b[0] == 127 || b[0] == 0 || (b[0] == 172 && b[1] is >= 16 and <= 31) || (b[0] == 192 && b[1] == 168)
               || (b[0] == 169 && b[1] == 254) || (b[0] == 100 && b[1] is >= 64 and <= 127) || b[0] >= 224;
    }

    public static (string Title, string Text) Extract(string html)
    {
        var title = SearchHttp.Clean(TitleTag().Match(html).Groups["t"].Value, Tags());
        var body = Remove().Replace(html, " ");
        var main = MainTag().Match(body);
        if (main.Success && main.Length > 500) body = main.Value;
        body = Regex.Replace(body, @"<(?:br|/p|/div|/li|/h[1-6]|/tr)[^>]*>", "\n", RegexOptions.IgnoreCase);
        var text = WebUtility.HtmlDecode(Tags().Replace(body, " "));
        var lines = text.Split('\n').Select(l => Regex.Replace(l, @"\s+", " ").Trim()).Where(l => l.Length > 30 || (l.Length > 0 && l.EndsWith('.')));
        return (title, string.Join("\n", lines));
    }

    public static (string Title, string Text) ExtractLines(string html)
    {
        var title = SearchHttp.Clean(TitleTag().Match(html).Groups["t"].Value, Tags());
        // Codes hidden behind a "show" button are often in the button's attributes.
        var body = CodeAttribute().Replace(Remove().Replace(html, " "), "$0\ncodice sconto ${c}\n");
        body = Regex.Replace(body, @"<(?:br|/p|/div|/li|/h[1-6]|/tr|/button|/article|/section)[^>]*>", "\n", RegexOptions.IgnoreCase);
        var text = WebUtility.HtmlDecode(Tags().Replace(body, " "));
        var lines = text.Split('\n').Select(l => Regex.Replace(l, @"\s+", " ").Trim()).Where(l => l.Length > 0);
        return (title, string.Join("\n", lines));
    }

    [GeneratedRegex("""<[a-z][^<>]*\bdata-(?:clipboard-text|coupon-code|voucher-code|promo-code|coupon)\s*=\s*"(?<c>[A-Z0-9]{4,20})"[^<>]*>""", RegexOptions.IgnoreCase)] private static partial Regex CodeAttribute();
    [GeneratedRegex("<title[^>]*>(?<t>.*?)</title>", RegexOptions.Singleline | RegexOptions.IgnoreCase)] private static partial Regex TitleTag();
    [GeneratedRegex(@"<(script|style|noscript|svg|nav|footer|header|form|iframe)\b.*?</\1>", RegexOptions.Singleline | RegexOptions.IgnoreCase)] private static partial Regex Remove();
    [GeneratedRegex(@"<(main|article)\b.*?</\1>", RegexOptions.Singleline | RegexOptions.IgnoreCase)] private static partial Regex MainTag();
    [GeneratedRegex("<[^>]+>")] private static partial Regex Tags();
}
