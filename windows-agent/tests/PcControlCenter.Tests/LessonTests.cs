using Microsoft.Extensions.Time.Testing;
using PcControlCenter.Core.Documents;
using PcControlCenter.Core.Jarvis;
using PcControlCenter.Core.Lessons;

namespace PcControlCenter.Tests;

public class LessonTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("lessons").FullName;
    public void Dispose() => Directory.Delete(_dir, true);

    private const string Json = """
        {"title":"Fotosintesi","cards":[
          {"title":"La luce","points":["La pianta cattura la luce"],"formula":"null","flow":["Luce"],"speech":"","mate":"E di notte?","reply":"Di notte respira."},
          {"title":"","points":[],"speech":""},
          {"title":"Gli zuccheri","points":["Si formano zuccheri"],"flow":["Acqua","Zucchero"],"speech":"Ecco gli zuccheri."}],
         "quiz":[{"question":"Cosa cattura?","options":["La luce","Il suono","Il vento","La sabbia"],"answer":0,"why":"La clorofilla."},
                 {"question":"Rotta","options":["a","b"],"answer":7,"why":""},
                 {"question":"Doppia","options":["a","a"],"answer":0,"why":""}]}
        """;

    private sealed class Fake(string answer) : ITextModel
    {
        public string Name => "finto";
        public bool IsLocal => false;
        public Task<string> ChatAsync(string system, string user, bool json, CancellationToken ct) => Task.FromResult(answer);
    }

    private LessonStore Store(TimeProvider? time = null) => new(() => _dir, Path.Combine(_dir, "local", "private.json"), time);

    private LessonService Service(LessonStore store, string answer = Json) => new(store,
        new OllamaTextModel(() => new DocumentSettings()) { Strata = new StrataEngine(() => new DocumentSettings(), new NoStrata()) }, () => new Fake(answer));

    [Fact]
    public void Reads_the_models_json_dropping_what_is_unusable()
    {
        var lesson = new Lesson { Title = "x" };
        LessonService.Fill(lesson, "ecco:\n" + Json + "\nfine", 8, classmate: true, new Random(1));
        Assert.Equal("Fotosintesi", lesson.Title);
        Assert.Equal(2, lesson.Cards.Count);
        Assert.Null(lesson.Cards[0].Formula);
        Assert.Empty(lesson.Cards[0].Flow); // one block is not a drawing
        Assert.Equal("La pianta cattura la luce", lesson.Cards[0].Speech);
        Assert.Equal("E di notte?", lesson.Cards[0].Mate);
        var q = Assert.Single(lesson.Quiz);
        Assert.Equal("La luce", q.Options[q.Answer]); // still the right one after shuffling
        Assert.Throws<InvalidOperationException>(() => LessonService.Fill(new Lesson(), "non so", 8, true));
    }

    [Fact]
    public void A_wrong_answer_comes_back_after_1_3_and_7_days()
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 3, 1, 12, 0, 0, TimeSpan.Zero));
        var store = Store(time);
        var lesson = new Lesson { Id = "a", State = Lesson.Ready, Quiz = { new LessonQuestion { Question = "q", Options = { "si", "no" }, Answer = 0 } } };
        store.Put(lesson);
        Assert.Equal(0, store.Answer("a", [(0, 1)]));
        Assert.Empty(store.Due());
        foreach (var days in new[] { 1, 3, 7 })
        {
            time.Advance(TimeSpan.FromDays(days));
            Assert.Single(store.Due());
            Assert.Equal(1, store.Answer("a", [(0, 0)]));
            Assert.Empty(store.Due());
        }
        Assert.Equal(0, store.Get("a")!.Quiz[0].Stage);
    }

    [Fact]
    public async Task Without_qwen_the_lesson_fails_and_says_why()
    {
        var store = Store();
        var service = Service(store);
        var id = service.Start(new LessonRequest("fotosintesi", 5, true)).Id;
        await service.Work;
        var lesson = store.Get(id)!;
        Assert.Equal(Lesson.Failed, lesson.State);
        Assert.Contains("Strata", lesson.Error);
    }

    [Fact]
    public async Task Online_only_when_asked_and_saved_as_a_note()
    {
        var store = Store();
        var service = Service(store);
        string? note = null;
        service.SaveNote = (title, _) => note = title;
        var id = service.Start(new LessonRequest("fotosintesi", 5, true, Cloud: true)).Id;
        await service.Work;
        Assert.Equal(Lesson.Ready, store.Get(id)!.State);
        Assert.Equal("Lezione: Fotosintesi", note);
    }

    [Fact]
    public async Task A_document_never_goes_online_and_stays_out_of_the_memory_folder()
    {
        var store = Store();
        var service = Service(store);
        var doc = new DocumentText(1, "finto.pdf", "Documenti", "testo finto", 1);
        Assert.Throws<ArgumentException>(() => service.Start(new LessonRequest("x", 5, true, doc, Cloud: true)));
        var id = service.Start(new LessonRequest("x", 5, true, doc)).Id;
        await service.Work;
        Assert.True(store.Get(id)!.Private);
        Assert.False(File.Exists(Path.Combine(_dir, LessonStore.Folder, LessonStore.FileName)));
    }

    [Fact]
    public async Task A_doubt_is_answered_with_a_slide_kept_in_the_lesson()
    {
        var store = Store();
        store.Put(new Lesson { Id = "c", State = Lesson.Ready, Cards = { new LessonCard { Title = "La luce" } } });
        var service = Service(store, """{"title":"Perché verde","points":["La clorofilla riflette il verde"],"speech":"Riflette il verde."}""");
        var slide = await service.AskAsync("c", 0, "perché sono verdi?", online: true, CancellationToken.None);
        Assert.Equal("Perché verde", slide.Title);
        Assert.Equal("perché sono verdi?", Assert.Single(store.Get("c")!.Asked).Question);
    }

    [Fact]
    public void Latex_written_with_one_backslash_is_still_read()
    {
        var lesson = new Lesson();
        LessonService.Fill(lesson, """{"cards":[{"title":"t","points":["$\nu \theta$"],"formula":"$\frac{a}{b}\,\\sqrt{c}$","speech":"riga\nnuova"}]}""", 5, false);
        var card = lesson.Cards[0];
        Assert.Equal(@"\frac{a}{b}\,\sqrt{c}", card.Formula);
        Assert.Equal(@"$\nu \theta$", card.Points[0]);
        Assert.Equal("riga\nnuova", card.Speech);
    }

    [Fact]
    public void Half_written_lessons_are_marked_failed()
    {
        var store = Store();
        store.Put(new Lesson { Id = "b", State = Lesson.Preparing });
        Assert.Equal(Lesson.Failed, Assert.Single(Service(store).All()).State);
    }

    [Theory]
    [InlineData("Aurora, fammi una lezione sulla fotosintesi", "fotosintesi")]
    [InlineData("preparami una lezione sull'alimentatore lineare", "alimentatore lineare")]
    public void The_request_needs_no_online_ai(string said, string topic)
    {
        var plan = IntentRouter.Route(said)!;
        Assert.Equal(IntentKind.Lesson, plan.Kind);
        Assert.Equal(topic, plan.Steps[0].Args["topic"]!.GetValue<string>());
    }

    [Fact]
    public void A_lesson_on_a_document_goes_to_the_ai_that_can_search_it() =>
        Assert.NotEqual(IntentKind.Lesson, IntentRouter.Route("fammi una lezione su questo pdf")?.Kind ?? IntentKind.Presence);
}
