using System.Net;
using System.Text.Json.Nodes;
using PcControlCenter.Core.Documents;
using PcControlCenter.Core.Lessons;
using PcControlCenter.Plugins.Lessons;
using PcControlCenter.Plugins.Web;

namespace PcControlCenter.Tests;

public class LessonVisualTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("lessons").FullName;
    public void Dispose() => Directory.Delete(_dir, true);

    [Theory]
    [InlineData("2+3*x^2", 2, 14)]
    [InlineData("-x^2", 3, -9)]
    [InlineData("15*abs(sin(2*pi*0.05*x))", 5, 15)]
    [InlineData("max(x, 1e1) - mod(x, 4)", 7, 7)]
    public void A_function_of_x_is_computed(string text, double x, double expected) =>
        Assert.Equal(expected, Expression.Compile(text)!(x), 6);

    [Theory]
    [InlineData("System.Exit(0)")]
    [InlineData("x; 1")]
    [InlineData("foo(x)")]
    [InlineData("2+")]
    [InlineData("")]
    public void Anything_else_is_not_a_function(string text) => Assert.Null(Expression.Compile(text));

    [Fact]
    public void A_chart_is_computed_here_and_bad_curves_are_dropped()
    {
        var chart = Visuals.Chart(JsonNode.Parse("""{"title":"V","x":"t","y":"V","from":0,"to":10,"series":[{"name":"a","expr":"ln(x)"},{"name":"b","expr":"rm -rf"}]}"""))!;
        var curve = Assert.Single(chart.Series);
        Assert.Equal(Visuals.Points, curve.Values.Count);
        Assert.Null(curve.Values[0]);
        Assert.Null(Visuals.Chart(JsonNode.Parse("""{"from":5,"to":5,"series":[{"expr":"x"}]}""")));
    }

    [Fact]
    public void A_circuit_is_drawn_only_when_it_holds_together()
    {
        var (svg, problem) = Visuals.Schematic(JsonNode.Parse("""
            {"name":"Partitore","parts":[{"id":"V1","type":"vdc","value":"10"},{"id":"R1","type":"resistor","value":"1k"},{"id":"G","type":"ground"}],
             "wires":[["V1.+","R1.1"],["R1.2","G.G"],["V1.-","G.G"]]}
            """));
        Assert.Null(problem);
        Assert.StartsWith("<svg", svg);
        var bad = Visuals.Schematic(JsonNode.Parse("""{"parts":[{"id":"R1","type":"resistor","value":"1k"}],"wires":[]}"""));
        Assert.Null(bad.Svg);
        Assert.NotEmpty(bad.Problem!);
    }

    [Fact]
    public void Each_sentence_points_only_at_what_the_slide_has()
    {
        var lesson = new Lesson();
        LessonService.Fill(lesson, """
            {"cards":[{"title":"t","points":["p"],
              "circuit":{"parts":[{"id":"V1","type":"vdc","value":"10"},{"id":"R1","type":"resistor","value":"1k"},{"id":"G","type":"ground"}],"wires":[["V1.+","R1.1"],["R1.2","G.G"],["V1.-","G.G"]]},
              "chart":{"from":0,"to":10,"series":[{"name":"a","expr":"x"}]},
              "steps":[{"say":"Questa resistenza.","part":"R1","point":1},{"say":"Qui.","part":"C9","from":2,"to":50,"axis":"y","point":7},{"say":""}]}]}
            """, 5, false);
        var card = Assert.Single(lesson.Cards);
        Assert.Contains("data-part=\"R1\"", card.Schematic);
        Assert.Equal("Questa resistenza. Qui.", card.Speech);
        Assert.Equal(("R1", 1), (card.Steps[0].Part, card.Steps[0].Point));
        Assert.Null(card.Steps[1].Part);
        Assert.Null(card.Steps[1].Point);
        Assert.Equal((2.0, 10.0, "y"), (card.Steps[1].From, card.Steps[1].To, card.Steps[1].Axis));
    }

    private sealed class Model(List<string> asked) : ITextModel
    {
        public string Name => "finto";
        public bool IsLocal => false;
        public Task<string> ChatAsync(string system, string user, bool json, CancellationToken ct)
        {
            asked.Add(user);
            return Task.FromResult("""{"title":"Verde","points":["p"],"speech":"s","sources":[{"Url":"https://inventata.example"}]}""");
        }
    }

    [Fact]
    public async Task Web_pages_reach_the_model_and_are_shown_as_sources_but_never_for_documents()
    {
        var store = new LessonStore(() => _dir, Path.Combine(_dir, "private.json"));
        store.Put(new Lesson { Id = "c", Topic = "Luce", State = Lesson.Ready, Cards = { new LessonCard { Title = "La luce" } } });
        store.Put(new Lesson { Id = "d", Topic = "Luce", Private = true, State = Lesson.Ready, Cards = { new LessonCard { Title = "La luce" } } });
        var asked = new List<string>();
        var searched = new List<string>();
        var service = new LessonService(store, new OllamaTextModel(() => new DocumentSettings()), () => new Model(asked))
        {
            Research = (q, _) =>
            {
                searched.Add(q);
                return Task.FromResult<IReadOnlyList<LessonPassage>>(new[] { new LessonPassage("Ateneo", "https://unifinta.example/luce", "brano finto") });
            },
        };
        var slide = await service.AskAsync("c", 0, "perché?", online: true, CancellationToken.None);
        Assert.Contains("brano finto", asked[0]);
        Assert.Equal("https://unifinta.example/luce", Assert.Single(slide.Sources).Url);
        await Assert.ThrowsAsync<ArgumentException>(() => service.AskAsync("d", 0, "perché?", online: true, CancellationToken.None));
        Assert.Equal("Luce perché?", Assert.Single(searched));
    }

    private sealed class Search : IWebSearch
    {
        public Task<IReadOnlyList<SearchResult>> SearchAsync(string query, int max, CancellationToken ct) => Task.FromResult<IReadOnlyList<SearchResult>>(new[]
        {
            new SearchResult("Video", "https://www.youtube.com/watch?v=finto"),
            new SearchResult("Negozio", "https://negozio.example/a"),
            new SearchResult("Rotta", "https://rotta.example/a"),
            new SearchResult("Dispensa", "https://www.unifinta.example/diodo"),
        });
    }

    private sealed class Reader : IPageReader
    {
        public Task<(string Title, string Text, string Url)> ReadAsync(Uri url, int maxChars, CancellationToken ct) =>
            url.Host.StartsWith("rotta", StringComparison.Ordinal)
                ? throw new HttpRequestException("no", null, HttpStatusCode.NotFound)
                : Task.FromResult(("", string.Join("\n", Enumerable.Repeat("Il diodo conduce in un solo verso: 0,7 V di soglia.", 8)), url.ToString()));
    }

    [Fact]
    public async Task The_search_reads_universities_first_and_skips_videos_and_broken_pages()
    {
        var pages = await new LessonResearch(new Search(), new Reader()).FindAsync("diodo soglia", CancellationToken.None);
        Assert.Equal(new[] { "Dispensa", "Negozio" }, pages.Select(p => p.Title));
    }
}
