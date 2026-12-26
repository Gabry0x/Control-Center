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

    [Fact]
    public void A_circuit_photo_stays_on_the_pc_and_goes_with_its_lesson()
    {
        var store = new LessonStore(() => _dir, Path.Combine(_dir, "local"));
        var service = new LessonService(store, new OllamaTextModel(() => new DocumentSettings()), () => null);
        var jpeg = new byte[] { 0xFF, 0xD8, 0xFF, 0xD9 };
        Assert.Throws<ArgumentException>(() => service.Start(new LessonRequest("", 5, true) { Picture = new byte[] { 1, 2, 3, 4 } }));
        Assert.Throws<ArgumentException>(() => service.Start(new LessonRequest("", 5, true, Cloud: true) { Picture = jpeg }));
        store.Put(new Lesson { Id = "p", HasPicture = true, State = Lesson.Ready });
        store.SavePicture("p", jpeg);
        Assert.Equal(jpeg, store.Picture("p"));
        Assert.Null(store.Picture("../p"));
        Assert.True(store.Delete("p"));
        Assert.False(File.Exists(Path.Combine(_dir, "local", "pictures", "p.jpg")));
    }

    /// <summary>Strata already running: looks at the picture, then writes outline, slides and quiz.</summary>
    private sealed class Qwen : HttpMessageHandler, IStrataTerminal
    {
        public List<string> Asked { get; } = new();
        /// <summary>How many answers come out cut off before a good one.</summary>
        public int Unreadable { get; set; }
        /// <summary>The reviewer finds one doubt in every slide, and solves the quiz choosing option 0.</summary>
        public bool Doubtful { get; set; }
        public bool Installed => true;
        public Task<(int ExitCode, string Output)> RunAsync(IReadOnlyList<string> args, CancellationToken ct) =>
            Task.FromResult((0, "{\"ok\":true,\"plan\":{\"download\":{\"gb\":0}}}\n"));

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            static HttpResponseMessage Reply(string json) => new(HttpStatusCode.OK) { Content = new StringContent(json) };
            if (request.RequestUri!.AbsolutePath == "/health") return Reply("{\"service\":\"strata\",\"family\":\"qwen4\",\"images\":true}");
            var body = await request.Content!.ReadAsStringAsync(ct);
            Asked.Add(body);
            var system = JsonNode.Parse(body)!["messages"]![0]!["content"]!.ToString();
            const string circuit = """{"parts":[{"id":"V1","type":"vdc","value":"10"},{"id":"R1","type":"resistor","value":"1k"},{"id":"G","type":"ground"}],"wires":[["V1.+","R1.1"],["R1.2","G.G"],["V1.-","G.G"]]}""";
            var content = system.StartsWith("Guarda l'immagine", StringComparison.Ordinal)
                    ? $$"""{"found":true,"kind":"circuit","name":"Carico resistivo","description":"un generatore e una resistenza","uncertain":["il valore di R1"],"circuit":{{circuit}}}"""
                : system.Contains("scaletta di una lezione") ? """{"title":"Carico","cards":[{"title":"Lo schema","goal":"g"}]}"""
                : system.Contains("quiz d'esame") ? """{"quiz":[]}"""
                : """{"title":"Lo schema","points":["p"],"steps":[{"say":"Questa resistenza.","part":"R1"}]}""";
            if (Doubtful)
            {
                if (system.StartsWith("Sei il revisore", StringComparison.Ordinal)) content = """{"doubts":[{"claim":"Il carico è di 2 kΩ","query":"legge di Ohm"}]}""";
                else if (system.Contains("Correggi questa diapositiva")) content = """{"title":"Lo schema","points":["Corretta"],"steps":[{"say":"Ecco."}]}""";
                else if (system.Contains("quiz d'esame")) content = """{"quiz":[{"question":"a","options":["x","y"],"answer":0},{"question":"b","options":["x","y"],"answer":1}]}""";
                else if (system.StartsWith("Risolvi il quiz", StringComparison.Ordinal)) content = """{"answers":[0,0]}""";
            }
            if (system.Contains("scaletta di una lezione") && Unreadable > 0) { Unreadable--; content = "{\"title\":"; }
            return Reply(new JsonObject { ["choices"] = new JsonArray(new JsonObject { ["message"] = new JsonObject { ["content"] = content } }) }.ToJsonString());
        }
    }

    [Theory]
    [InlineData(1, Lesson.Ready)]
    [InlineData(2, Lesson.Failed)]
    public async Task An_answer_cut_off_is_asked_once_more(int cutOff, string state)
    {
        var qwen = new Qwen { Unreadable = cutOff };
        var settings = () => new DocumentSettings { LocalModel = StrataEngine.Model };
        var store = new LessonStore(() => _dir, Path.Combine(_dir, "local"));
        var service = new LessonService(store, new OllamaTextModel(settings) { Strata = new StrataEngine(settings, qwen, qwen) }, () => null);
        var id = service.Start(new LessonRequest("La resistenza", 3, false)).Id;
        await service.Work!;
        Assert.Equal(state, store.Get(id)!.State);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_doubt_is_searched_and_the_slide_corrected(bool web)
    {
        var qwen = new Qwen { Doubtful = true };
        var settings = () => new DocumentSettings { LocalModel = StrataEngine.Model };
        var store = new LessonStore(() => _dir, Path.Combine(_dir, "local"));
        var searched = new List<string>();
        var service = new LessonService(store, new OllamaTextModel(settings) { Strata = new StrataEngine(settings, qwen, qwen) }, () => null)
        {
            Research = (query, _) =>
            {
                searched.Add(query);
                return Task.FromResult<IReadOnlyList<LessonPassage>>(web && query == "legge di Ohm"
                    ? new[] { new LessonPassage("Ohm", "https://example.edu/ohm", "V = R I") } : Array.Empty<LessonPassage>());
            },
        };
        var id = service.Start(new LessonRequest("La resistenza", 3, false)).Id;
        await service.Work;
        var lesson = store.Get(id)!;
        var card = Assert.Single(lesson.Cards);
        Assert.Equal("Corretta", Assert.Single(card.Points));
        Assert.Contains("legge di Ohm", searched);
        // The question the second go answers differently is gone.
        Assert.Equal("a", Assert.Single(lesson.Quiz).Question);
        if (web) { Assert.Equal("https://example.edu/ohm", Assert.Single(card.Sources).Url); Assert.Null(lesson.Warning); }
        else Assert.Contains("diapositive 1", lesson.Warning);
    }

    [Fact]
    public async Task A_photo_of_a_circuit_becomes_a_lesson_that_points_at_its_parts()
    {
        var qwen = new Qwen();
        var settings = () => new DocumentSettings { LocalModel = StrataEngine.Model };
        var store = new LessonStore(() => _dir, Path.Combine(_dir, "local"));
        var service = new LessonService(store, new OllamaTextModel(settings) { Strata = new StrataEngine(settings, qwen, qwen) }, () => null);
        var id = service.Start(new LessonRequest("", 3, false) { Picture = new byte[] { 0xFF, 0xD8, 0xFF, 0xD9 } }).Id;
        await service.Work;
        var lesson = store.Get(id)!;
        Assert.Equal(Lesson.Ready, lesson.State);
        Assert.Equal("R1", Assert.Single(lesson.Cards).Steps[0].Part);
        Assert.Contains("il valore di R1", lesson.Warning);
        Assert.Contains("image_url", qwen.Asked[0]);
        Assert.DoesNotContain("image_url", qwen.Asked[1]);
    }

    [Fact]
    public async Task An_answer_points_at_the_schematic_the_lesson_already_has()
    {
        var store = new LessonStore(() => _dir, Path.Combine(_dir, "local"));
        store.Put(new Lesson { Id = "s", State = Lesson.Ready, Cards = { new LessonCard { Title = "Schema", Schematic = "<svg><g data-part=\"R1\"></g></svg>" } } });
        var service = new LessonService(store, new OllamaTextModel(() => new DocumentSettings()), () => new Answer());
        var slide = await service.AskAsync("s", 0, "a cosa serve?", online: true, CancellationToken.None);
        Assert.Contains("data-part=\"R1\"", slide.Schematic);
        Assert.Equal("R1", Assert.Single(slide.Steps).Part);
        Assert.Single(slide.Chart!.Series);
    }

    [Fact]
    public void Lessons_have_no_limit_and_an_id_cannot_reach_other_files()
    {
        var store = new LessonStore(() => _dir, Path.Combine(_dir, "local"));
        for (var i = 0; i < 130; i++) store.Put(new Lesson { Id = "l" + i });
        Assert.Equal(130, store.All().Count);
        Assert.Null(store.Get("../l1"));
        var moved = store.Get("l1")!;
        moved.Private = true;
        store.Put(moved);
        Assert.Equal(130, store.All().Count);
        Assert.False(File.Exists(Path.Combine(_dir, LessonStore.Folder, "l1.json")));
    }

    [Fact]
    public void An_uploaded_text_file_is_read_and_anything_else_refused()
    {
        var doc = PcControlCenter.Agent.Api.LessonEndpoints.FromUpload("../appunti.txt", System.Text.Encoding.UTF8.GetBytes("La legge di Ohm"));
        Assert.Equal(("appunti.txt", "La legge di Ohm"), (doc.Name, doc.Text.Trim()));
        Assert.Throws<ArgumentException>(() => PcControlCenter.Agent.Api.LessonEndpoints.FromUpload("virus.exe", new byte[] { 1 }));
    }

    private sealed class Answer : ITextModel
    {
        public string Name => "finto";
        public bool IsLocal => false;
        public Task<string> ChatAsync(string system, string user, bool json, CancellationToken ct) => Task.FromResult(
            """{"title":"R1","points":["p"],"circuit":true,"chart":{"from":0,"to":1,"series":[{"name":"a","expr":"x"}]},"steps":[{"say":"Questa.","part":"R1"}]}""");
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
        var store = new LessonStore(() => _dir, Path.Combine(_dir, "local"));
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
