using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using PcControlCenter.Core.Jarvis;

namespace PcControlCenter.Tests;

/// <summary>Faster answers: small talk on the PC or on a light model, and the answer spoken sentence by sentence.</summary>
public class AuroraSpeedTests
{
    [Theory]
    [InlineData("ciao Aurora, come stai?")]
    [InlineData("come va?")]
    [InlineData("ehi Aurora")]
    [InlineData("Aurora, ci sei?")]
    [InlineData("Aurora, svegliati")]
    [InlineData("tutto bene?")]
    [InlineData("come va Aurora?")]
    [InlineData("Aurora come va")]
    [InlineData("ciao, come va?")]
    public async Task Greetings_and_small_talk_are_answered_on_the_pc(string text)
    {
        var llm = new ScriptedLlm();
        var jarvis = new JarvisAssistant(new TestHost().Engine, llm, new JarvisMemory(), new AutoConfirm(true), () => "PC");
        var answer = await jarvis.AskAsync(text);
        Assert.NotEmpty(answer);
        Assert.Empty(llm.Calls);
        Assert.True(jarvis.LastTurnLocal);
    }

    [Theory]
    [InlineData("raccontami una barzelletta", true)]
    [InlineData("che ne pensi dei gatti?", true)]
    [InlineData("apri chrome e cerca il meteo", false)]
    [InlineData("spiegami come funziona un transistor", false)]
    [InlineData("metti un po' di musica", false)]
    [InlineData("cosa mi consigli per l'esame?", false)]
    public void Small_talk_is_told_from_requests_that_need_the_main_model(string text, bool small) =>
        Assert.Equal(small, JarvisAssistant.IsSmallTalk(text));

    [Fact]
    public async Task Small_talk_goes_to_the_quick_model_without_reasoning_and_a_refusal_falls_back()
    {
        var bodies = new List<JsonNode>();
        var client = new OpenAiCompatibleClient(() => LlmSettings.Default with { ApiKey = "AIza-test", FallbackModels = Array.Empty<string>() }, new Handler(req =>
        {
            var body = JsonNode.Parse(req.Content!.ReadAsStringAsync().GetAwaiter().GetResult())!;
            bodies.Add(body);
            return body["reasoning_effort"]?.GetValue<string>() == "none"
                ? Json(HttpStatusCode.BadRequest, """{"error":{"code":400,"message":"Thinking budget 0 is not supported for this model.","status":"INVALID_ARGUMENT"}}""")
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(
                    "data: {\"model\":\"m\",\"choices\":[{\"delta\":{\"role\":\"assistant\",\"content\":\"Ahah, ecco una barzelletta.\"}}]}\n\ndata: [DONE]\n\n",
                    Encoding.UTF8, "text/event-stream") };
        }));
        var jarvis = new JarvisAssistant(new TestHost().Engine, client, new JarvisMemory(), new AutoConfirm(true), () => "PC")
            { TierModel = t => t == AiTier.Quick ? ("gemini-flash-lite-latest", "none") : t == AiTier.Deep ? ("gemini-flash-latest", "high") : null };

        Assert.Equal("Ahah, ecco una barzelletta.", await jarvis.AskAsync("raccontami una barzelletta"));
        Assert.Equal("gemini-flash-lite-latest", bodies[0]["model"]!.GetValue<string>());
        Assert.Equal("none", bodies[0]["reasoning_effort"]!.GetValue<string>());
        Assert.Equal("gemini-flash-lite-latest", bodies[1]["model"]!.GetValue<string>());   // same model again…
        Assert.Equal("low", bodies[1]["reasoning_effort"]!.GetValue<string>());           // …with its usual effort

        bodies.Clear();
        await jarvis.AskAsync("che ne pensi dei gatti?");
        Assert.Single(bodies);                                                             // the refusal is remembered

        bodies.Clear();
        await jarvis.AskAsync("dove si trova Parigi rispetto a Londra?");
        Assert.Equal("gemini-flash-latest", bodies[0]["model"]!.GetValue<string>());       // normal questions: the main model…
        Assert.Equal("low", bodies[0]["reasoning_effort"]!.GetValue<string>());

        bodies.Clear();
        await jarvis.AskAsync("pensa bene: conviene un ESP32 o un Raspberry per la stazione meteo?");
        Assert.Equal("high", bodies[0]["reasoning_effort"]!.GetValue<string>());          // …hard ones reason more
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_generic_400_while_reasoning_is_sent_is_retried_without_it(bool stream)
    {
        // Gemini answers "Request contains an invalid argument." (no hint about thinking) when a model
        // does not accept the reasoning_effort it was sent.
        var bodies = new List<JsonNode>();
        var client = new OpenAiCompatibleClient(() => LlmSettings.Default with { ApiKey = "AIza-test", FallbackModels = Array.Empty<string>() }, new Handler(req =>
        {
            var body = JsonNode.Parse(req.Content!.ReadAsStringAsync().GetAwaiter().GetResult())!;
            bodies.Add(body);
            if (body["reasoning_effort"] is not null)
                return Json(HttpStatusCode.BadRequest, """[{"error":{"code":400,"message":"Request contains an invalid argument.","status":"INVALID_ARGUMENT"}}]""");
            return body["stream"]?.GetValue<bool>() == true
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(
                    "data: {\"model\":\"m\",\"choices\":[{\"delta\":{\"role\":\"assistant\",\"content\":\"Tutto bene, grazie!\"}}]}\n\ndata: [DONE]\n\n",
                    Encoding.UTF8, "text/event-stream") }
                : Json(HttpStatusCode.OK, """{"model":"m","choices":[{"message":{"role":"assistant","content":"Tutto bene, grazie!"}}]}""");
        }));
        ILlmClient llm = stream ? client : new NonStreaming(client);
        var jarvis = new JarvisAssistant(new TestHost().Engine, llm, new JarvisMemory(), new AutoConfirm(true), () => "PC")
            { TierModel = t => t == AiTier.Quick ? ("gemini-flash-lite-latest", "none") : t == AiTier.Deep ? ("gemini-flash-latest", "medium") : null };

        Assert.Equal("Tutto bene, grazie!", await jarvis.AskAsync("raccontami una barzelletta"));
        Assert.All(bodies, b => Assert.Equal("gemini-flash-lite-latest", b["model"]!.GetValue<string>()));
        Assert.Null(bodies[^1]["reasoning_effort"]);                                       // last try: no reasoning at all

        bodies.Clear();
        Assert.Equal("Tutto bene, grazie!", await jarvis.AskAsync("pensa bene: conviene un ESP32 o un Raspberry?"));
        Assert.Null(bodies[^1]["reasoning_effort"]);
        Assert.Equal("gemini-flash-latest", bodies[^1]["model"]!.GetValue<string>());

        bodies.Clear();
        await jarvis.AskAsync("pensa bene: e per una serra?");
        Assert.Single(bodies);                                                             // the refusal is remembered
    }

    private sealed class NonStreaming(OpenAiCompatibleClient inner) : ILlmClient, ILlmModelScope
    {
        public Task<LlmReply> CompleteAsync(IReadOnlyList<JsonObject> messages, JsonArray tools, CancellationToken ct) => inner.CompleteAsync(messages, tools, ct);
        public IDisposable Use(string model) => inner.Use(model);
        public IDisposable Use(string model, string? effort) => inner.Use(model, effort);
    }

    [Theory]
    [InlineData("raccontami una barzelletta", AiTier.Quick)]
    [InlineData("rispondi veloce: capitale della Francia?", AiTier.Quick)]
    [InlineData("chi era Garibaldi?", AiTier.Normal)]
    [InlineData("scrivimi uno script Python che rinomina i file", AiTier.Deep)]
    [InlineData("calcola la resistenza per un led a 5 volt", AiTier.Deep)]
    [InlineData("pensaci bene, cosa mi conviene comprare?", AiTier.Deep)]
    public void The_tier_is_chosen_from_the_request(string text, AiTier tier) => Assert.Equal(tier, JarvisAssistant.ChooseTier(text, topicTools: false));

    [Fact]
    public void The_answer_is_cut_into_sentences_as_it_streams()
    {
        var c = new SpeechChunker();
        var said = new List<string>();
        foreach (var piece in new[] { "Certo! Il transistor ", "è un componente a 3.5 volt. Fun", "ziona come un interruttore.\nPoi c'è", " altro" })
            said.AddRange(c.Push(piece));
        said.AddRange(c.Flush());
        Assert.Equal(new[] { "Certo! Il transistor è un componente a 3.5 volt.", "Funziona come un interruttore.", "Poi c'è altro" }, said);
    }

    [Fact]
    public async Task Each_sentence_is_published_for_the_phone_while_the_answer_is_written()
    {
        var llm = new ScriptedLlm();
        var jarvis = new JarvisAssistant(new TestHost().Engine, llm, new JarvisMemory(), new AutoConfirm(true), () => "PC") { UseLocalIntents = false };
        var speak = new List<JsonObject>();
        jarvis.Event += e => { if (e.Type == "speak") speak.Add(e.Data); };
        jarvis.PublishSpeech("r1", 0, "Prima frase.");
        Assert.Equal("r1", speak.Single()["rid"]!.GetValue<string>());
        Assert.Equal("Prima frase.", speak.Single()["text"]!.GetValue<string>());
    }

    private static HttpResponseMessage Json(HttpStatusCode code, string body) =>
        new(code) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(send(request));
    }
}

/// <summary>The model for each kind of request, on Gemini and on FreeLLMAPI.</summary>
public class AuroraTierModelTests
{
    private static (string Model, string? Effort)? Pick(PcControlCenter.Agent.Services.JarvisOptions o, bool gemini, AiTier t) =>
        PcControlCenter.Agent.Services.JarvisSettingsStore.TierModel(o, gemini, t);

    [Fact]
    public void Gemini_uses_flash_lite_for_small_talk_and_more_reasoning_for_hard_requests()
    {
        var o = new PcControlCenter.Agent.Services.JarvisOptions { Model = "gemini-flash-latest" };
        Assert.Equal(("gemini-flash-lite-latest", "none"), Pick(o, true, AiTier.Quick));
        Assert.Null(Pick(o, true, AiTier.Normal));
        Assert.Equal(("gemini-flash-latest", "medium"), Pick(o, true, AiTier.Deep));
    }

    [Fact]
    public void FreeLlmApi_uses_the_models_the_user_picked_and_never_the_gemini_default()
    {
        var o = new PcControlCenter.Agent.Services.JarvisOptions { Provider = "freellmapi", Model = "auto", QuickModel = "gemini-flash-lite-latest" };
        Assert.Null(Pick(o, false, AiTier.Quick));          // 2.9.2's Gemini default = automatic: FreeLLMAPI keeps "auto"
        Assert.Null(Pick(o, false, AiTier.Deep));

        o = new PcControlCenter.Agent.Services.JarvisOptions { Provider = "freellmapi", Model = "auto", QuickModel = "llama-3.1-8b-instant", DeepModel = "deepseek-r1", DeepEffort = "high" };
        Assert.Equal(("llama-3.1-8b-instant", null), Pick(o, false, AiTier.Quick));
        Assert.Null(Pick(o, false, AiTier.Normal));
        Assert.Equal(("deepseek-r1", "high"), Pick(o, false, AiTier.Deep));

        o.QuickChat = false;
        Assert.Null(Pick(o, false, AiTier.Quick));
    }
}
