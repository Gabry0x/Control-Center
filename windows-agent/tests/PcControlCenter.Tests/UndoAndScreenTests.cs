using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using PcControlCenter.Core.Actions;
using PcControlCenter.Core.Documents;
using PcControlCenter.Core.Jarvis;
using static PcControlCenter.Tests.J;

namespace PcControlCenter.Tests;

/// <summary>"annulla" (puts back what Aurora just did) and "cos'è questo errore?" (a look at the screen).</summary>
public class UndoAndScreenTests
{
    private sealed class NoAi : ILlmClient
    {
        public int Calls { get; private set; }
        public Task<LlmReply> CompleteAsync(IReadOnlyList<JsonObject> messages, JsonArray tools, CancellationToken ct) { Calls++; throw new LlmException("no AI"); }
    }

    private static JarvisAssistant Aurora(TestHost host, ILlmClient llm, bool approve = false) =>
        new(host.Engine, llm, new JarvisMemory(), new AutoConfirm(approve), () => "PC");

    [Theory]
    [InlineData("annulla")]
    [InlineData("Aurora, annulla!")]
    [InlineData("annulla l'ultima azione")]
    [InlineData("annulla quello che hai fatto")]
    [InlineData("rimetti com'era")]
    [InlineData("rimettilo come prima")]
    [InlineData("torna indietro, grazie")]
    public void Undo_sentences_are_understood(string text) => Assert.True(JarvisAssistant.IsUndo(text));

    [Theory]
    [InlineData("annulla il promemoria delle 5")]
    [InlineData("annulla l'appuntamento di domani")]
    [InlineData("come si annulla un bonifico?")]
    public void Other_cancellations_are_left_to_Aurora(string text) => Assert.False(JarvisAssistant.IsUndo(text));

    [Fact]
    public async Task Annulla_puts_back_everything_the_last_request_did_and_then_the_one_before()
    {
        var host = new TestHost();
        var ai = new NoAi();
        var aurora = Aurora(host, ai);
        host.Audio.Volume = 40;
        await aurora.ExecuteNamedAsync("set_system_volume", O(("level", 80)), "local", default);
        await aurora.AskAsync("disattiva l'audio"); // a second request
        Assert.True(host.Audio.Muted);

        Assert.Equal("Ho annullato: audio di nuovo attivo.", await aurora.AskAsync("annulla"));
        Assert.False(host.Audio.Muted);
        Assert.Equal(80, host.Audio.Volume);
        Assert.Equal("Ho annullato: volume di nuovo al 40%.", await aurora.AskAsync("Aurora annulla"));
        Assert.Equal(40, host.Audio.Volume);
        Assert.Equal("Non ho niente da annullare.", await aurora.AskAsync("annulla"));
        Assert.Equal(0, ai.Calls);
    }

    [Fact]
    public async Task What_cannot_be_undone_is_said_and_nothing_older_is_touched_by_mistake()
    {
        var host = new TestHost();
        var aurora = Aurora(host, new NoAi());
        await aurora.AskAsync("disattiva l'audio");
        await aurora.AskAsync("prossima canzone");

        Assert.Equal("L'ultima cosa che ho fatto non si può annullare.", await aurora.AskAsync("annulla"));
        Assert.True(host.Audio.Muted); // the mute before it stays until "annulla" is said again
        await aurora.AskAsync("annulla");
        Assert.False(host.Audio.Muted);
    }

    [Fact]
    public void Old_actions_are_forgotten()
    {
        var clock = new ManualClock();
        var journal = new UndoJournal(clock);
        journal.Record(1, "audio.set_volume", null);
        clock.Now += UndoJournal.Lifetime + TimeSpan.FromSeconds(1);
        Assert.Empty(journal.TakeLast());
    }

    private sealed class ManualClock : TimeProvider
    {
        public DateTimeOffset Now = new(2026, 12, 22, 10, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    // ---------------------------------------------------------------- screen

    [Theory]
    [InlineData("cos'è questo errore?", false)]
    [InlineData("Aurora, che errore è questo?", false)]
    [InlineData("guarda lo schermo", false)]
    [InlineData("cosa vedi sullo schermo", false)]
    [InlineData("cos'è questo errore? chiedilo a Gemini", true)]
    [InlineData("guarda il mio schermo con gemini", true)]
    public void Screen_questions_are_understood(string text, bool cloud) => Assert.Equal(cloud, JarvisAssistant.ScreenQuestion(text)?.Cloud);

    [Theory]
    [InlineData("spegni lo schermo")]
    [InlineData("metti spotify a schermo intero")]
    [InlineData("cosa significa questo errore di grammatica")]
    public void Other_sentences_with_screen_or_error_are_not_a_look(string text) => Assert.Null(JarvisAssistant.ScreenQuestion(text));

    private sealed class Web(Func<string, string, JsonObject> answer) : HttpMessageHandler
    {
        public List<(string Url, string Body)> Posts { get; } = new();
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
            if (request.Method == HttpMethod.Post) Posts.Add((request.RequestUri!.ToString(), body));
            return new HttpResponseMessage(HttpStatusCode.OK)
            { Content = new StringContent(answer(request.RequestUri!.AbsolutePath, body).ToJsonString(), Encoding.UTF8, "application/json") };
        }
    }

    private static Web Ollama() => new((path, _) => path == "/api/tags"
        ? O(("models", new JsonArray(O(("name", "gemma3:4b")))))
        : O(("message", O(("role", "assistant"), ("content", "È l'errore 0x80070005: accesso negato.")))));

    [Fact]
    public async Task The_screen_is_read_on_the_PC_and_the_answer_is_not_logged()
    {
        var screen = new FakeScreen();
        var ollama = Ollama();
        var host = new TestHost(screen: screen, ollama: ollama);
        var ai = new NoAi();

        var aurora = Aurora(host, ai);
        var said = await aurora.AskAsync("Aurora cos'è questo errore?");
        // Recently spoken lines are part of the online model's prompt: the answer must not be one of them.
        Assert.DoesNotContain(aurora.Composer.RecentLines(), l => l.Contains("0x80070005"));

        Assert.Equal("È l'errore 0x80070005: accesso negato.", said);
        Assert.Equal(1, screen.Taken);
        Assert.Equal(0, ai.Calls);
        var audit = System.Text.Json.JsonSerializer.Serialize(host.Audit.Recent(100));
        Assert.DoesNotContain("0x80070005", audit);
        Assert.DoesNotContain("questo errore", audit);
    }

    [Fact]
    public async Task Gemini_sees_the_screen_only_after_a_yes()
    {
        var screen = new FakeScreen();
        var web = new Web((_, _) => O(("choices", new JsonArray(O(("message", O(("content", "Riavvia il servizio."))))))));
        var gemini = new GeminiVision(() => new LlmSettings("https://generativelanguage.googleapis.com/v1beta/openai", "key", "gemini-x", Array.Empty<string>(), TimeSpan.FromSeconds(5)), web);
        var host = new TestHost(screen: screen, screenCloud: gemini);

        var refused = await Aurora(host, new NoAi(), approve: false).AskAsync("cos'è questo errore? chiedilo a gemini");
        Assert.Equal("Va bene, non mando niente.", refused);
        Assert.Equal(0, screen.Taken);
        Assert.Empty(web.Posts);

        var said = await Aurora(host, new NoAi(), approve: true).AskAsync("cos'è questo errore? chiedilo a gemini");
        Assert.Equal("Riavvia il servizio.", said);
        Assert.Contains("data:image/jpeg;base64,", Assert.Single(web.Posts).Body);
    }

    [Fact]
    public async Task Without_a_model_that_sees_pictures_no_picture_is_taken()
    {
        var screen = new FakeScreen();
        var host = new TestHost(screen: screen); // no Ollama
        var said = await Aurora(host, new NoAi()).AskAsync("guarda lo schermo");
        Assert.Contains("non è pronto", said);
        Assert.Equal(0, screen.Taken);
    }
}
