using System.Text.Json.Nodes;
using PcControlCenter.Plugins.Web;

namespace PcControlCenter.Tests;

/// <summary>research_web: the top pages are read in parallel and only the passages relevant to the question are kept.</summary>
public class WebResearchTests
{
    private sealed class Search(params SearchResult[] results) : IWebSearch
    {
        public Task<IReadOnlyList<SearchResult>> SearchAsync(string query, int max, CancellationToken ct) => Task.FromResult<IReadOnlyList<SearchResult>>(results);
    }

    private sealed class Pages(Dictionary<string, Func<CancellationToken, Task<string>>> pages) : IPageReader
    {
        public List<string> Read { get; } = new();
        public async Task<(string Title, string Text, string Url)> ReadAsync(Uri url, int maxChars, CancellationToken ct)
        {
            lock (Read) Read.Add(url.Host);
            if (!pages.TryGetValue(url.Host, out var page)) throw new HttpRequestException("404");
            return (url.Host + " title", await page(ct), url.AbsoluteUri);
        }
    }

    private static Func<CancellationToken, Task<string>> Text(string text) => _ => Task.FromResult(text);

    [Fact]
    public async Task Reads_the_top_pages_one_per_site_skipping_videos()
    {
        var reader = new Pages(new()
        {
            ["www.hdblog.it"] = Text("Menu\nLa RTX 5080 costa 1.199 euro nel listino italiano, disponibile dal 30 gennaio.\nCommenti dei lettori sul sito e altre notizie."),
            ["it.wikipedia.org"] = Text("La GeForce RTX 5080 è una scheda video di NVIDIA basata su architettura Blackwell con 16 GB di memoria GDDR7."),
            ["www.amazon.it"] = Text("Prezzo RTX 5080: 1.249,00 €"),
        });
        var host = new TestHost(webSearch: new Search(
            new SearchResult("RTX 5080 recensione video", "https://www.youtube.com/watch?v=x"),
            new SearchResult("RTX 5080 prezzo Italia", "https://www.hdblog.it/rtx-5080-prezzo"),
            new SearchResult("RTX 5080 altro articolo", "https://www.hdblog.it/altro"),
            new SearchResult("GeForce RTX 5080", "https://it.wikipedia.org/wiki/RTX_5080"),
            new SearchResult("RTX 5080 su Amazon", "https://www.amazon.it/rtx-5080"),
            new SearchResult("Quinto", "https://example.com/5")), pageReader: reader);

        var res = await host.Run("web.research", J.O(("query", "prezzo RTX 5080")));
        Assert.True(res.IsSuccess, res.Message);
        var pages = res.Data!["pages"]!.AsArray();
        Assert.Equal(new[] { "hdblog.it", "it.wikipedia.org", "amazon.it" }, pages.Select(p => p!["site"]!.ToString()));
        Assert.DoesNotContain("www.youtube.com", reader.Read);
        Assert.Contains("1.199 euro", pages[0]!["excerpt"]!.ToString());
        Assert.DoesNotContain("Menu", pages[0]!["excerpt"]!.ToString());
        Assert.Equal(2, pages[0]!["n"]!.GetValue<int>());                 // numbering of the search, for open_search_result
    }

    [Fact]
    public async Task A_slow_or_broken_page_does_not_hold_the_answer()
    {
        var old = WebPlugin.ResearchPageTimeout;
        WebPlugin.ResearchPageTimeout = TimeSpan.FromMilliseconds(300);
        try
        {
            var reader = new Pages(new()
            {
                ["slow.example"] = async ct => { await Task.Delay(Timeout.Infinite, ct); return ""; },
                ["fast.example"] = Text("Risposta veloce con il dato richiesto: 42."),
            });
            var host = new TestHost(webSearch: new Search(
                new SearchResult("Lento", "https://slow.example/a", "snippet lento"),
                new SearchResult("Rotto", "https://broken.example/b", "snippet rotto"),
                new SearchResult("Veloce", "https://fast.example/c")), pageReader: reader);

            var sw = System.Diagnostics.Stopwatch.StartNew();
            var res = await host.Run("web.research", J.O(("query", "dato richiesto")));
            Assert.True(sw.Elapsed < TimeSpan.FromSeconds(5), $"took {sw.Elapsed}");
            var pages = res.Data!["pages"]!.AsArray().Select(p => p!.AsObject()).ToList();
            Assert.Equal("snippet lento", pages[0]["snippet"]!.ToString());
            Assert.Equal("too slow, skipped", pages[0]["error"]!.ToString());
            Assert.Equal("snippet rotto", pages[1]["snippet"]!.ToString());
            Assert.Contains("42", pages[2]["excerpt"]!.ToString());
        }
        finally { WebPlugin.ResearchPageTimeout = old; }
    }

    [Fact]
    public void Relevant_keeps_matching_passages_in_page_order_within_the_budget()
    {
        var filler = string.Join("\n", Enumerable.Range(0, 50).Select(i => $"Paragrafo generico numero di riempimento che parla di altro {i}."));
        var text = "Introduzione alla pagina sui microcontrollori.\n" + filler + "\nL'ESP32-S3 ha due core a 240 MHz e Wi-Fi.\n" + filler + "\nIl consumo dell'ESP32-S3 in deep sleep è di circa 7 µA.";
        var excerpt = WebPlugin.Relevant(text, "consumo ESP32-S3", 400);
        Assert.True(excerpt.Length <= 400);
        Assert.Contains("deep sleep", excerpt);
        Assert.Contains("240 MHz", excerpt);
        Assert.True(excerpt.IndexOf("240 MHz", StringComparison.Ordinal) < excerpt.IndexOf("deep sleep", StringComparison.Ordinal));
        Assert.DoesNotContain("riempimento che parla di altro 30", excerpt);
    }
}
