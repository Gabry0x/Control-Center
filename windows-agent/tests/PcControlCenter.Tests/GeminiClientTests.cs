using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using PcControlCenter.Core.Jarvis;

namespace PcControlCenter.Tests;

/// <summary>Gemini API (OpenAI-compatible endpoint) specifics: request shape, thought signatures, errors.</summary>
public class GeminiClientTests
{
    private static LlmSettings Gemini(params string[] fallbacks) =>
        LlmSettings.Default with { ApiKey = "AIza-test", FallbackModels = fallbacks };

    private static JsonArray Tools() => JsonNode.Parse("""
        [
          { "type": "function", "function": { "name": "open_url", "description": "Open", "parameters": { "type": "object",
            "properties": { "url": { "type": "string", "format": "uri" } }, "required": ["url"], "additionalProperties": false } } },
          { "type": "function", "function": { "name": "spotify_pause", "description": "Pause", "parameters": { "type": "object",
            "properties": {}, "required": [], "additionalProperties": false } } },
          { "type": "function", "function": { "name": "send_module_command", "description": "Raw", "parameters": { "type": "object",
            "properties": { "arguments": { "type": "object" } }, "required": [], "additionalProperties": false } } }
        ]
        """)!.AsArray();

    [Fact]
    public void Defaults_use_the_official_gemini_endpoint()
    {
        var s = LlmSettings.Default;
        Assert.True(s.IsGemini);
        Assert.Equal("https://generativelanguage.googleapis.com/v1beta/openai", s.BaseUrl);
        Assert.Equal("low", s.ReasoningEffort);
    }

    [Fact]
    public void Tool_schemas_are_reduced_to_what_gemini_accepts()
    {
        var tools = GeminiTools.Sanitize(Tools());
        Assert.Equal(new[] { "open_url", "spotify_pause" }, tools.Select(t => t!["function"]!["name"]!.GetValue<string>()));
        var json = tools.ToJsonString();
        Assert.DoesNotContain("additionalProperties", json);
        Assert.DoesNotContain("\"format\"", json);
        Assert.Null(tools[1]!["function"]!["parameters"]);
        Assert.Equal("url", tools[0]!["function"]!["parameters"]!["required"]![0]!.GetValue<string>());
    }

    [Fact]
    public async Task Request_carries_key_reasoning_effort_and_null_content()
    {
        JsonNode? sent = null;
        string? auth = null, path = null;
        var handler = new Handler((req, _) =>
        {
            sent = JsonNode.Parse(req.Content!.ReadAsStringAsync().GetAwaiter().GetResult());
            auth = req.Headers.Authorization?.ToString();
            path = req.RequestUri!.AbsolutePath;
            return Task.FromResult(Json(HttpStatusCode.OK, """{"model":"gemini-flash-latest","choices":[{"message":{"role":"assistant","content":"ok"}}]}"""));
        });
        var client = new OpenAiCompatibleClient(() => Gemini(), handler);
        var history = new List<JsonObject>
        {
            new() { ["role"] = "user", ["content"] = "ciao" },
            new() { ["role"] = "assistant", ["content"] = null, ["tool_calls"] = new JsonArray() },
        };

        var reply = await client.CompleteAsync(history, Tools(), CancellationToken.None);

        Assert.Equal("ok", reply.Content);
        Assert.Equal("Bearer AIza-test", auth);
        Assert.Equal("/v1beta/openai/chat/completions", path);
        Assert.Equal("low", sent!["reasoning_effort"]!.GetValue<string>());
        Assert.Equal(2, sent["tools"]!.AsArray().Count);
        Assert.Null(sent["messages"]![1]!["content"]); // Gemini: null, not "" (empty text part)
    }

    [Fact]
    public async Task Thought_signatures_are_kept_with_tool_calls_when_streaming()
    {
        var sse = """
            data: {"model":"gemini-flash-latest","choices":[{"index":0,"delta":{"role":"assistant","tool_calls":[{"index":0,"id":"call_1","type":"function","function":{"name":"open_url","arguments":"{\"url\":\"https://example.com\"}"},"extra_content":{"google":{"thought_signature":"SIG=="}}}]},"finish_reason":"tool_calls"}]}

            data: [DONE]

            """;
        var handler = new Handler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(sse, Encoding.UTF8, "text/event-stream") }));
        var client = new OpenAiCompatibleClient(() => Gemini(), handler);

        LlmToolCall? call = null;
        await foreach (var chunk in client.CompleteStreamAsync(new List<JsonObject> { new() { ["role"] = "user", ["content"] = "apri example" } }, Tools(), CancellationToken.None))
            if (chunk.ToolCalls is { Count: > 0 } c) call = c[0];

        Assert.NotNull(call);
        Assert.Equal("SIG==", call!.Extra!["google"]!["thought_signature"]!.GetValue<string>());
        var replayed = OpenAiCompatibleClient.SerializeCalls(new[] { call });
        Assert.Equal("SIG==", replayed[0]!["extra_content"]!["google"]!["thought_signature"]!.GetValue<string>());
    }

    [Fact]
    public void Thought_signatures_are_kept_in_non_streamed_replies()
    {
        var reply = OpenAiCompatibleClient.Parse("""
            {"choices":[{"message":{"role":"assistant","content":null,"tool_calls":[{"id":"c1","type":"function",
              "function":{"name":"spotify_pause","arguments":"{}"},"extra_content":{"google":{"thought_signature":"XYZ"}}}]}}]}
            """, "gemini-flash-latest", null);
        Assert.Equal("XYZ", reply.Message["tool_calls"]![0]!["extra_content"]!["google"]!["thought_signature"]!.GetValue<string>());
    }

    [Fact]
    public void Replayed_gemini_tool_calls_without_signature_get_the_placeholder_and_real_ones_are_kept()
    {
        JsonObject Call(string id, string? sig)
        {
            var c = new JsonObject { ["id"] = id, ["type"] = "function", ["function"] = new JsonObject { ["name"] = "x", ["arguments"] = "{}" } };
            if (sig is not null) c["extra_content"] = new JsonObject { ["google"] = new JsonObject { ["thought_signature"] = sig } };
            return c;
        }
        var history = new List<JsonObject>
        {
            new() { ["role"] = "assistant", ["content"] = null, ["tool_calls"] = new JsonArray(Call("a", "REAL"), Call("b", null), Call("c", "")) },
        };

        var sent = OpenAiCompatibleClient.PrepareMessages(Gemini(), "gemini-flash-latest", history).Single()["tool_calls"]!.AsArray();

        Assert.Equal("REAL", sent[0]!["extra_content"]!["google"]!["thought_signature"]!.GetValue<string>());
        Assert.Equal("skip_thought_signature_validator", sent[1]!["extra_content"]!["google"]!["thought_signature"]!.GetValue<string>());
        Assert.Equal("skip_thought_signature_validator", sent[2]!["extra_content"]!["google"]!["thought_signature"]!.GetValue<string>());
        Assert.Null(history[0]["tool_calls"]![1]!["extra_content"]); // stored history untouched
    }

    [Fact]
    public async Task Invalid_key_gets_an_italian_explanation()
    {
        var handler = new Handler((_, _) => Task.FromResult(Json(HttpStatusCode.BadRequest,
            """[{"error":{"code":400,"message":"API key not valid. Please pass a valid API key.","status":"INVALID_ARGUMENT"}}]""")));
        var client = new OpenAiCompatibleClient(() => Gemini(), handler);
        var e = await Assert.ThrowsAnyAsync<LlmException>(() => client.CompleteAsync(new List<JsonObject>(), new JsonArray(), CancellationToken.None));
        Assert.Contains("aistudio.google.com", e.UserMessage);
    }

    [Fact]
    public async Task Exhausted_free_quota_moves_to_the_fallback_model()
    {
        var models = new List<string>();
        var handler = new Handler((req, _) =>
        {
            var model = JsonNode.Parse(req.Content!.ReadAsStringAsync().GetAwaiter().GetResult())!["model"]!.GetValue<string>();
            models.Add(model);
            return Task.FromResult(models.Count == 1
                ? Json(HttpStatusCode.TooManyRequests, """{"error":{"code":429,"message":"Resource has been exhausted (e.g. check quota). Please retry in 23.5s.","status":"RESOURCE_EXHAUSTED"}}""")
                : Json(HttpStatusCode.OK, """{"choices":[{"message":{"role":"assistant","content":"fatto"}}]}"""));
        });
        var client = new OpenAiCompatibleClient(() => Gemini("gemini-flash-lite-latest"), handler);

        var reply = await client.CompleteAsync(new List<JsonObject>(), new JsonArray(), CancellationToken.None);

        Assert.Equal(new[] { "gemini-flash-latest", "gemini-flash-lite-latest" }, models);
        Assert.Equal("fatto", reply.Content);
    }

    private static HttpResponseMessage Json(HttpStatusCode code, string body) =>
        new(code) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private sealed class Handler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => send(request, cancellationToken);
    }
}
