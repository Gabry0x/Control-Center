using PcControlCenter.Core.Lessons;
using PcControlCenter.Plugins.Web;

namespace PcControlCenter.Plugins.Lessons;

/// <summary>The web pages a slide is written from: a free search, the two best readable ones, only the passages that matter.</summary>
public sealed class LessonResearch(IWebSearch search, IPageReader reader)
{
    public const int Pages = 2, CharsPerPage = 2500;
    private static readonly TimeSpan PageTimeout = TimeSpan.FromSeconds(8);

    public async Task<IReadOnlyList<LessonPassage>> FindAsync(string query, CancellationToken ct)
    {
        var found = await search.SearchAsync(query, 8, ct);
        var hosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // Universities and encyclopedias first, in the order the engine gave them.
        var candidates = found.Where(r => !WebPlugin.Unreadable(r.Url) && hosts.Add(new Uri(r.Url).Host))
            .OrderBy(r => Academic(new Uri(r.Url).Host) ? 0 : 1).Take(Pages + 2).ToList();
        var read = await Task.WhenAll(candidates.Select(async r =>
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(PageTimeout);
            try
            {
                var (title, text, final) = await reader.ReadAsync(new Uri(r.Url), 60_000, limit.Token);
                var passages = WebPlugin.Relevant(text, query + " " + r.Title, CharsPerPage);
                return passages.Length < 200 ? null : new LessonPassage(string.IsNullOrWhiteSpace(title) ? r.Title : title, final, passages);
            }
            catch (Exception e) when (e is HttpRequestException or InvalidOperationException or OperationCanceledException or IOException && !ct.IsCancellationRequested)
            {
                return null;
            }
        }));
        return read.OfType<LessonPassage>().Take(Pages).ToList();
    }

    public static bool Academic(string host) =>
        host.EndsWith(".edu", StringComparison.OrdinalIgnoreCase) || host.Contains(".ac.", StringComparison.OrdinalIgnoreCase)
        || host.EndsWith("wikipedia.org", StringComparison.OrdinalIgnoreCase)
        || host.Split('.').Any(part => part.StartsWith("uni", StringComparison.OrdinalIgnoreCase) && part.Length > 3 && part is not "unity")
        || host.Contains("polito.it", StringComparison.OrdinalIgnoreCase) || host.Contains("polimi.it", StringComparison.OrdinalIgnoreCase);
}
