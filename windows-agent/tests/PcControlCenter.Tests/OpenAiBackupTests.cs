using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using PcControlCenter.Core.Jarvis;

namespace PcControlCenter.Tests;

/// <summary>OpenAI backup: used only when Gemini's quota runs out, with the user's single key.</summary>
public class OpenAiBackupTests
{
    private const string Exhausted = """{"error":{"code":429,"message":"Resource has been exhausted (e.g. check quota).","status":"RESOURCE_EXHAUSTED"}}""";
    private const string Ok = """{"model":"MODEL","choices":[{"message":{"role":"assistant","content":"ok"}}]}""";

    private static LlmSettings WithBackup() => LlmSettings.Default with
    {
        ApiKey = "AIza-test", FallbackModels = Array.Empty<string>(),
        Backup = LlmSettings.OpenAiBackup("sk-user-test", "gpt-5-mini", TimeSpan.FromSeconds(30)),
    };

    private static JsonObject[] History() => new[]
    {
        new JsonObject { ["role"] = "user", ["content"] = "apri chrome" },
        new JsonObject
        {
            ["role"] = "assistant", ["content"] = null,
            ["tool_calls"] = new JsonArray(new JsonObject
            {
                ["id"] = "c1", ["type"] = "function", ["function"] = new JsonObject { ["name"] = "open_app", ["arguments"] = "{}" },
                ["extra_content"] = new JsonObject { ["google"] = new JsonObject { ["thought_signature"] = "sig" } },
            }),
        },
        new JsonObject { ["role"] = "tool", ["tool_call_id"] = "c1", ["content"] = "ok" },
    };

    [Fact]
    public async Task Gemini_quota_exhausted_continues_on_openai()
    {
        var hosts = new List<string>();
        JsonNode? openAiBody = null;
        string? openAiAuth = null;
        var client = new OpenAiCompatibleClient(WithBackup, new Handler(req =>
        {
            hosts.Add(req.RequestUri!.Host);
            if (req.RequestUri.Host.Contains("googleapis")) return Json(HttpStatusCode.TooManyRequests, Exhausted);
            openAiBody = JsonNode.Parse(req.Content!.ReadAsStringAsync().GetAwaiter().GetResult());
            openAiAuth = req.Headers.Authorization?.ToString();
            return Json(HttpStatusCode.OK, Ok.Replace("MODEL", "gpt-5-mini"));
        }));
        using (client.Use("gemini-flash-lite-latest"))
        {
            var reply = await client.CompleteAsync(History(), new JsonArray(), default);
            Assert.Equal("ok", reply.Content);
        }
        Assert.Equal("api.openai.com", hosts.Last());
        Assert.Equal("backup", client.LastEndpoint);
        Assert.Equal("Bearer sk-user-test", openAiAuth);
        Assert.Equal("gpt-5-mini", openAiBody!["model"]!.GetValue<string>()); // not the Gemini model chosen for the request
        Assert.Null(openAiBody["temperature"]);                               // GPT-5 accepts only its default
        Assert.Equal("low", openAiBody["reasoning_effort"]!.GetValue<string>());
        Assert.DoesNotContain("extra_content", openAiBody.ToJsonString());     // Gemini thought signatures stay with Gemini
        Assert.Equal("", openAiBody["messages"]![1]!["content"]!.GetValue<string>());
    }

    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable, """{"error":{"code":503,"message":"This model is currently experiencing high demand. Spikes in demand are usually temporary. Please try again later.","status":"UNAVAILABLE"}}""")]
    [InlineData(HttpStatusCode.InternalServerError, """{"error":{"code":500,"message":"Internal error encountered.","status":"INTERNAL"}}""")]
    public async Task Gemini_overloaded_or_down_continues_on_the_backup(HttpStatusCode code, string error)
    {
        var client = new OpenAiCompatibleClient(WithBackup, new Handler(req => req.RequestUri!.Host.Contains("googleapis")
            ? Json(code, error)
            : Json(HttpStatusCode.OK, Ok.Replace("MODEL", "gpt-5-mini"))));
        Assert.Equal("ok", (await client.CompleteAsync(History(), new JsonArray(), default)).Content);
        Assert.Equal("backup", client.LastEndpoint);
    }

    [Fact]
    public async Task Gemini_unreachable_continues_on_the_backup()
    {
        var client = new OpenAiCompatibleClient(WithBackup, new Handler(req => req.RequestUri!.Host.Contains("googleapis")
            ? throw new HttpRequestException("No such host is known")
            : Json(HttpStatusCode.OK, Ok.Replace("MODEL", "gpt-5-mini"))));
        Assert.Equal("ok", (await client.CompleteAsync(History(), new JsonArray(), default)).Content);
        Assert.Equal("backup", client.LastEndpoint);
    }

    [Fact]
    public async Task Next_request_goes_straight_to_openai_while_gemini_is_cooling_down()
    {
        var gemini = 0;
        var client = new OpenAiCompatibleClient(WithBackup, new Handler(req =>
        {
            if (req.RequestUri!.Host.Contains("googleapis")) { gemini++; return Json(HttpStatusCode.TooManyRequests, Exhausted); }
            return Json(HttpStatusCode.OK, Ok.Replace("MODEL", "gpt-5-mini"));
        }));
        await client.CompleteAsync(History(), new JsonArray(), default);
        await client.CompleteAsync(History(), new JsonArray(), default);
        Assert.Equal(1, gemini);
    }

    [Fact]
    public async Task Streaming_switches_to_openai_before_anything_is_said()
    {
        var client = new OpenAiCompatibleClient(WithBackup, new Handler(req =>
        {
            if (req.RequestUri!.Host.Contains("googleapis")) return Json(HttpStatusCode.TooManyRequests, Exhausted);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("data: {\"model\":\"gpt-5-mini\",\"choices\":[{\"delta\":{\"content\":\"ciao\"}}]}\n\ndata: {\"choices\":[{\"delta\":{},\"finish_reason\":\"stop\"}]}\n\ndata: [DONE]\n\n", Encoding.UTF8, "text/event-stream"),
            };
        }));
        var text = new StringBuilder();
        await foreach (var c in client.CompleteStreamAsync(History(), new JsonArray(), default)) text.Append(c.ContentDelta);
        Assert.Equal("ciao", text.ToString());
        Assert.Equal("backup", client.LastEndpoint);
    }

    [Fact]
    public async Task Other_errors_and_no_backup_do_not_touch_openai()
    {
        var openAi = 0;
        var handler = new Handler(req =>
        {
            if (!req.RequestUri!.Host.Contains("googleapis")) { openAi++; return Json(HttpStatusCode.OK, Ok); }
            return Json(HttpStatusCode.BadRequest, """{"error":{"message":"API key not valid. Please pass a valid API key."}}""");
        });
        await Assert.ThrowsAnyAsync<LlmException>(() => new OpenAiCompatibleClient(WithBackup, handler).CompleteAsync(History(), new JsonArray(), default));
        var noBackup = new OpenAiCompatibleClient(() => LlmSettings.Default with { ApiKey = "k", FallbackModels = Array.Empty<string>() },
            new Handler(_ => Json(HttpStatusCode.TooManyRequests, Exhausted)));
        await Assert.ThrowsAnyAsync<LlmException>(() => noBackup.CompleteAsync(History(), new JsonArray(), default));
        Assert.Equal(0, openAi);
    }

    [Fact]
    public async Task Both_failing_explains_the_backup_in_italian()
    {
        var client = new OpenAiCompatibleClient(WithBackup, new Handler(req => req.RequestUri!.Host.Contains("googleapis")
            ? Json(HttpStatusCode.TooManyRequests, Exhausted)
            : Json(HttpStatusCode.Unauthorized, """{"error":{"message":"Incorrect API key provided"}}""")));
        var e = await Assert.ThrowsAnyAsync<LlmException>(() => client.CompleteAsync(History(), new JsonArray(), default));
        Assert.Contains("riserva OpenAI", e.UserMessage);
    }

    [Fact]
    public async Task FreeLlmApi_on_this_pc_can_be_the_backup()
    {
        JsonNode? body = null;
        string? url = null, auth = null;
        var settings = LlmSettings.Default with
        {
            ApiKey = "AIza-test", FallbackModels = Array.Empty<string>(),
            Backup = LlmSettings.FreeLlmApiBackup(null, "freellmapi-user-test", null, TimeSpan.FromSeconds(30)),
        };
        var client = new OpenAiCompatibleClient(() => settings, new Handler(req =>
        {
            if (req.RequestUri!.Host.Contains("googleapis")) return Json(HttpStatusCode.TooManyRequests, Exhausted);
            url = req.RequestUri.ToString();
            auth = req.Headers.Authorization?.ToString();
            body = JsonNode.Parse(req.Content!.ReadAsStringAsync().GetAwaiter().GetResult());
            return Json(HttpStatusCode.OK, Ok.Replace("MODEL", "llama-3.3-70b"));
        }));
        Assert.Equal("ok", (await client.CompleteAsync(History(), new JsonArray(), default)).Content);
        Assert.Equal("http://127.0.0.1:31415/v1/chat/completions", url);
        Assert.Equal("Bearer freellmapi-user-test", auth);
        Assert.Equal("auto", body!["model"]!.GetValue<string>());
        Assert.Null(body["reasoning_effort"]);
    }

    [Fact]
    public async Task FreeLlmApi_not_running_is_explained()
    {
        var settings = LlmSettings.Default with
        {
            ApiKey = "AIza-test", FallbackModels = Array.Empty<string>(),
            Backup = LlmSettings.FreeLlmApiBackup(null, "freellmapi-user-test", null, TimeSpan.FromSeconds(30)),
        };
        var client = new OpenAiCompatibleClient(() => settings, new Handler(req => req.RequestUri!.Host.Contains("googleapis")
            ? Json(HttpStatusCode.TooManyRequests, Exhausted)
            : throw new HttpRequestException("Connection refused")));
        var e = await Assert.ThrowsAnyAsync<LlmException>(() => client.CompleteAsync(History(), new JsonArray(), default));
        Assert.Contains("FreeLLMAPI sia avviato", e.UserMessage);
    }

    [Fact]
    public void Older_openai_models_get_temperature_and_no_reasoning_effort()
    {
        var s = LlmSettings.OpenAiBackup("sk", "gpt-4.1-mini", TimeSpan.FromSeconds(10));
        Assert.Equal(0.4, s.Temperature);
        Assert.Null(s.ReasoningEffort);
        Assert.Equal(LlmSettings.DefaultOpenAiModel, LlmSettings.OpenAiBackup("sk", " ", TimeSpan.FromSeconds(10)).Model);
    }

    private static HttpResponseMessage Json(HttpStatusCode code, string body) =>
        new(code) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(send(request));
    }
}
