using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using PcControlCenter.Core.Jarvis;

namespace PcControlCenter.Tests;

/// <summary>The model and token count shown above each answer.</summary>
public class AnswerUsageTests
{
    private static LlmReply Counted(LlmReply reply, int? tokens) => reply with { Tokens = tokens };

    private sealed class Llm(params LlmReply[] replies) : ILlmClient
    {
        private int _next;
        public Task<LlmReply> CompleteAsync(IReadOnlyList<JsonObject> messages, JsonArray tools, CancellationToken ct) => Task.FromResult(replies[_next++]);
    }

    private static JarvisAssistant Assistant(ILlmClient llm) =>
        new(new TestHost().Engine, llm, new JarvisMemory(), new AutoConfirm(true), () => "PC") { UseLocalIntents = false };

    [Fact]
    public async Task The_tokens_of_every_step_of_a_request_are_added_up()
    {
        var jarvis = Assistant(new Llm(
            Counted(ScriptedLlm.Reply(null, ("remember_preference", """{"key":"browser","value":"Chrome"}""")), 1000),
            Counted(ScriptedLlm.Reply("Fatto."), 250)));
        await jarvis.AskAsync("ricorda che uso Chrome");

        var usage = jarvis.Lines.Last().Usage!;
        Assert.Equal("test-model", usage["model"]!.GetValue<string>());
        Assert.Equal(1250, usage["tokens"]!.GetValue<int>());
        Assert.Null(jarvis.Lines.First().Usage); // nothing above what the user wrote
    }

    [Fact]
    public async Task A_partial_count_is_not_shown_as_the_total()
    {
        var jarvis = Assistant(new Llm(
            Counted(ScriptedLlm.Reply(null, ("remember_preference", """{"key":"browser","value":"Chrome"}""")), 1000),
            ScriptedLlm.Reply("Fatto.")));
        await jarvis.AskAsync("ricorda che uso Chrome");

        var usage = jarvis.Lines.Last().Usage!;
        Assert.Equal("test-model", usage["model"]!.GetValue<string>());
        Assert.Null(usage["tokens"]);
    }

    [Fact]
    public async Task A_command_done_on_the_pc_says_so()
    {
        var jarvis = new JarvisAssistant(new TestHost().Engine, new Llm(), new JarvisMemory(), new AutoConfirm(true), () => "PC");
        await jarvis.AskAsync("ciao, come va?");
        Assert.True(jarvis.Lines.Last().Usage!["local"]!.GetValue<bool>());
    }

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => Task.FromResult(send(request));
    }

    [Theory]
    // The count in a message of its own after the last words (OpenAI, FreeLLMAPI) or together with them.
    [InlineData("{\"choices\":[{\"delta\":{},\"finish_reason\":\"stop\"}]}\n\ndata: {\"choices\":[],\"usage\":{\"prompt_tokens\":40,\"completion_tokens\":2,\"total_tokens\":42}}")]
    [InlineData("{\"choices\":[{\"delta\":{},\"finish_reason\":\"stop\"}],\"usage\":{\"prompt_tokens\":40,\"completion_tokens\":2}}")]
    public async Task A_streamed_answer_carries_its_token_count(string ending)
    {
        var sse = "data: {\"model\":\"gemini-2.5-flash\",\"choices\":[{\"delta\":{\"content\":\"ciao\"}}]}\n\ndata: " + ending + "\n\ndata: [DONE]\n\n";
        JsonNode? sent = null;
        var client = new OpenAiCompatibleClient(() => LlmSettings.Default with { ApiKey = "AIza-test" }, new Handler(req =>
        {
            sent = JsonNode.Parse(req.Content!.ReadAsStringAsync().GetAwaiter().GetResult());
            return new(HttpStatusCode.OK) { Content = new StringContent(sse, Encoding.UTF8, "text/event-stream") };
        }));

        var chunks = new List<LlmStreamChunk>();
        await foreach (var c in client.CompleteStreamAsync(new[] { new JsonObject { ["role"] = "user", ["content"] = "ciao" } }, new JsonArray(), default)) chunks.Add(c);

        Assert.Equal(42, chunks.Last().Tokens);
        Assert.Equal("gemini-2.5-flash", chunks.Last().Model);
        Assert.True(sent!["stream_options"]!["include_usage"]!.GetValue<bool>());
    }
}
