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
    public async Task Without_a_backup_openai_is_never_called()
    {
        var openAi = 0;
        var noBackup = new OpenAiCompatibleClient(() => LlmSettings.Default with { ApiKey = "k", FallbackModels = Array.Empty<string>() },
            new Handler(req =>
            {
                if (!req.RequestUri!.Host.Contains("googleapis")) { openAi++; return Json(HttpStatusCode.OK, Ok); }
                return Json(HttpStatusCode.TooManyRequests, Exhausted);
            }));
        var e = await Assert.ThrowsAnyAsync<LlmException>(() => noBackup.CompleteAsync(History(), new JsonArray(), default));
        Assert.Equal(0, openAi);
        Assert.Equal(429, e.Status);
        Assert.Contains("errore 429: Resource has been exhausted", e.UserMessage);
    }

    [Theory] // not only quota errors: whatever Gemini answers, the backup is asked before giving up
    [InlineData(HttpStatusCode.BadRequest, """{"error":{"code":400,"message":"Request contains an invalid argument.","status":"INVALID_ARGUMENT"}}""", "errore 400: Request contains an invalid argument.")]
    [InlineData(HttpStatusCode.BadRequest, """{"error":{"code":400,"message":"API key not valid. Please pass a valid API key."}}""", "errore 400: API key not valid")]
    [InlineData(HttpStatusCode.NotFound, """{"error":{"code":404,"message":"models/gemini-9 is not found for API version v1beta"}}""", "errore 404: models/gemini-9 is not found")]
    [InlineData(HttpStatusCode.Forbidden, """{"error":{"code":403,"message":"Permission denied"}}""", "errore 403: Permission denied")]
    public async Task Any_gemini_error_continues_on_the_backup_and_says_why(HttpStatusCode code, string error, string expected)
    {
        var client = new OpenAiCompatibleClient(WithBackup, new Handler(req => req.RequestUri!.Host.Contains("googleapis")
            ? Json(code, error)
            : Json(HttpStatusCode.OK, Ok.Replace("MODEL", "gpt-5-mini"))));
        Assert.Equal("ok", (await client.CompleteAsync(History(), new JsonArray(), default)).Content);
        Assert.Equal("backup", client.LastEndpoint);
        Assert.StartsWith("Gemini " + expected, client.LastFallback);
        Assert.EndsWith("risposto da OpenAI", client.LastFallback);
    }

    [Fact]
    public async Task Primary_answering_clears_the_fallback_reason()
    {
        var fail = true;
        var client = new OpenAiCompatibleClient(WithBackup, new Handler(req => req.RequestUri!.Host.Contains("googleapis") && fail
            ? Json(HttpStatusCode.ServiceUnavailable, """{"error":{"code":503,"message":"overloaded"}}""")
            : Json(HttpStatusCode.OK, Ok.Replace("MODEL", "x"))));
        await client.CompleteAsync(History(), new JsonArray(), default);
        Assert.NotNull(client.LastFallback);
        fail = false;
        await client.CompleteAsync(History(), new JsonArray(), default);
        Assert.Equal("primary", client.LastEndpoint);
        Assert.Null(client.LastFallback);
    }

    [Fact]
    public async Task Both_failing_explains_the_backup_in_italian()
    {
        var client = new OpenAiCompatibleClient(WithBackup, new Handler(req => req.RequestUri!.Host.Contains("googleapis")
            ? Json(HttpStatusCode.TooManyRequests, Exhausted)
            : Json(HttpStatusCode.Unauthorized, """{"error":{"message":"Incorrect API key provided"}}""")));
        var e = await Assert.ThrowsAnyAsync<LlmException>(() => client.CompleteAsync(History(), new JsonArray(), default));
        Assert.Contains("riserva OpenAI", e.UserMessage);
        Assert.Contains("errore 429: Resource has been exhausted", e.UserMessage); // Gemini's real answer
        Assert.Contains("errore 401: Incorrect API key provided", e.UserMessage);   // and OpenAI's
        Assert.Contains("chiave di OpenAI", e.UserMessage);
        var both = Assert.IsType<BackupFailedException>(e);
        Assert.Equal("Gemini errore 429: Resource has been exhausted (e.g. check quota). · riserva OpenAI errore 401: Incorrect API key provided",
            JarvisAssistant.DescribeFailure(both));
    }

    private static LlmSettings WithFreeLlmApi() => LlmSettings.Default with
    {
        ApiKey = "AIza-test", FallbackModels = Array.Empty<string>(),
        Backup = LlmSettings.FreeLlmApiBackup(null, "freellmapi-user-test", null, TimeSpan.FromSeconds(30)),
    };

    [Fact]
    public async Task FreeLlmApi_errors_are_reported_as_its_own_not_as_gemini_quota()
    {
        // FreeLLMAPI's real answer when all its provider keys failed (fallback-loop.ts exhaustedRetryError).
        const string authFailed = """{"error":{"message":"All 3 attempted provider key(s) failed authentication. Check the provider keys in the dashboard. Attempt trail: groq/llama (auth), mistral/small (auth), cerebras/qwen (auth). Last error: 401 invalid key","type":"provider_error","code":"provider_authentication_failed"}}""";
        var client = new OpenAiCompatibleClient(WithFreeLlmApi, new Handler(req => req.RequestUri!.Host.Contains("googleapis")
            ? Json(HttpStatusCode.TooManyRequests, """{"error":{"code":429,"message":"You exceeded your current quota. Please retry in 23.4s.","status":"RESOURCE_EXHAUSTED"}}""")
            : Json(HttpStatusCode.BadGateway, authFailed)));
        var e = await Assert.ThrowsAnyAsync<LlmException>(() => client.CompleteAsync(History(), new JsonArray(), default));
        Assert.Contains("Gemini non ha risposto (errore 429: You exceeded your current quota", e.UserMessage);
        Assert.Contains("riserva FreeLLMAPI ha fallito (errore 502: All 3 attempted provider key(s) failed authentication", e.UserMessage);
        Assert.Contains("log di FreeLLMAPI", e.UserMessage);
        Assert.DoesNotContain("piano gratuito", e.UserMessage);
    }

    [Fact]
    public async Task FreeLlmApi_rate_limit_is_not_cooled_locally_and_does_not_blame_gemini()
    {
        var freeCalls = 0;
        const string limited = """{"error":{"message":"All models exhausted: 12 routes checked (12 rate-limited or on cooldown). Soonest reset ~40s","type":"rate_limit_error"}}""";
        var client = new OpenAiCompatibleClient(WithFreeLlmApi, new Handler(req =>
        {
            if (req.RequestUri!.Host.Contains("googleapis")) return Json(HttpStatusCode.TooManyRequests, Exhausted);
            freeCalls++;
            return Json(HttpStatusCode.TooManyRequests, limited);
        }));
        var e = await Assert.ThrowsAnyAsync<LlmException>(() => client.CompleteAsync(History(), new JsonArray(), default));
        Assert.Contains("errore 429: All models exhausted", e.UserMessage);
        await Assert.ThrowsAnyAsync<LlmException>(() => client.CompleteAsync(History(), new JsonArray(), default));
        Assert.Equal(2, freeCalls); // the router keeps its own cooldowns: asked again, not refused locally for 40 s
    }

    [Fact]
    public void FreeLlmApi_waits_briefly_per_model_within_one_budget()
    {
        var s = LlmSettings.FreeLlmApiBackup(null, "k", null, TimeSpan.FromSeconds(30));
        Assert.True(s.RouterAutoWait <= TimeSpan.FromSeconds(20)); // not 50 s on a router stuck on a silent provider
        Assert.True(s.RouterModelWait <= TimeSpan.FromSeconds(15));
        Assert.True(s.RouterQuickBudget < s.RouterBudget);
        Assert.True(s.Timeout >= TimeSpan.FromSeconds(90));
        Assert.True(s.RouterManagesLimits);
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
