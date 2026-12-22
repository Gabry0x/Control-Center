using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using PcControlCenter.Core.Jarvis;
using PcControlCenter.Core.Platform;
using PcControlCenter.Plugins.ChatGpt;
using PcControlCenter.Plugins.SmartHome;

namespace PcControlCenter.Tests;

/// <summary>ChatGPT (the user's plan) first, then Gemini, then the FreeLLMAPI backup.</summary>
public class ChatGptTests
{
    private const string Models = """
        {"models":[
          {"slug":"gpt-hidden","visibility":"hide","priority":0,"supported_reasoning_levels":[{"effort":"low"}]},
          {"slug":"gpt-big","display_name":"GPT Big","visibility":"list","priority":1,"supported_reasoning_levels":[{"effort":"low"},{"effort":"medium"},{"effort":"high"}]},
          {"slug":"gpt-small","display_name":"GPT Small","visibility":"list","priority":2,"supported_reasoning_levels":[{"effort":"minimal"},{"effort":"low"},{"effort":"medium"}]}
        ]}
        """;
    private const string GeminiOk = """{"model":"gemini-flash-latest","choices":[{"message":{"role":"assistant","content":"da gemini"}}]}""";

    private static string Sse(params string[] events) => string.Concat(events.Select(e => "data: " + e + "\n\n"));

    private static readonly string TextAnswer = Sse(
        """{"type":"response.created","response":{"id":"r1"}}""",
        """{"type":"response.output_text.delta","delta":"Ciao "}""",
        """{"type":"response.output_text.delta","delta":"Gabry"}""",
        """{"type":"response.completed","response":{"model":"gpt-big"}}""");

    private static readonly string ToolAnswer = Sse(
        """{"type":"response.created","response":{"id":"r2"}}""",
        """{"type":"response.output_item.added","item":{"type":"function_call","name":"open_app"}}""",
        """{"type":"response.output_item.done","item":{"type":"function_call","call_id":"call_9","name":"open_app","arguments":"{\"app\":\"chrome\"}"}}""",
        """{"type":"response.completed","response":{"model":"gpt-big"}}""");

    private sealed class FakeLogin(bool signedIn = true) : IChatGptCredentials
    {
        public bool SignedIn { get; set; } = signedIn;
        public int Refreshes;
        public Task<ChatGptCredential> GetAsync(bool forceRefresh, CancellationToken ct)
        {
            if (forceRefresh) Refreshes++;
            return Task.FromResult(new ChatGptCredential(forceRefresh || Refreshes > 0 ? "tok-2" : "tok-1", "acct-1"));
        }
    }

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(send(request));
    }

    private static HttpResponseMessage Json(HttpStatusCode code, string body) => new(code) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    private static HttpResponseMessage Stream(string sse) => new(HttpStatusCode.OK) { Content = new StringContent(sse, Encoding.UTF8, "text/event-stream") };

    private static LlmSettings Gemini() => LlmSettings.Default with { ApiKey = "AIza-test", FallbackModels = Array.Empty<string>() };

    private static JsonObject[] Conversation() => new[]
    {
        new JsonObject { ["role"] = "system", ["content"] = "Sei Aurora." },
        new JsonObject { ["role"] = "user", ["content"] = "apri chrome" },
        new JsonObject
        {
            ["role"] = "assistant", ["content"] = null,
            ["tool_calls"] = new JsonArray(new JsonObject { ["id"] = "c1", ["type"] = "function", ["function"] = new JsonObject { ["name"] = "open_app", ["arguments"] = "{\"app\":\"chrome\"}" } }),
        },
        new JsonObject { ["role"] = "tool", ["tool_call_id"] = "c1", ["content"] = "aperto" },
        new JsonObject { ["role"] = "user", ["content"] = "grazie" },
    };

    private static JsonArray Tools() => new(new JsonObject
    {
        ["type"] = "function",
        ["function"] = new JsonObject { ["name"] = "open_app", ["description"] = "Apre un'app", ["parameters"] = new JsonObject { ["type"] = "object" } },
    });

    /// <summary>A world with ChatGPT and Gemini: <paramref name="chatGpt"/> answers the /responses requests.</summary>
    private static (OpenAiCompatibleClient Client, ChatGptClient Gpt, List<HttpRequestMessage> Requests, List<JsonNode> Bodies) World(
        Func<int, HttpResponseMessage> chatGpt, FakeLogin? login = null, string model = "", string? models = null)
    {
        var requests = new List<HttpRequestMessage>();
        var bodies = new List<JsonNode>();
        var calls = 0;
        var handler = new Handler(req =>
        {
            requests.Add(req);
            if (req.RequestUri!.Host == "chatgpt.com")
            {
                if (req.RequestUri.AbsolutePath.EndsWith("/models")) return Json(HttpStatusCode.OK, models ?? Models);
                bodies.Add(JsonNode.Parse(req.Content!.ReadAsStringAsync().GetAwaiter().GetResult())!);
                return chatGpt(calls++);
            }
            var streamed = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult().Contains("\"stream\":true");
            return streamed
                ? Stream(Sse("""{"model":"gemini-flash-latest","choices":[{"index":0,"delta":{"content":"da gemini"},"finish_reason":"stop"}]}""") + "data: [DONE]\n\n")
                : Json(HttpStatusCode.OK, GeminiOk);
        });
        var gpt = new ChatGptClient(login ?? new FakeLogin(), () => new ChatGptOptions(true, model), handler);
        return (new OpenAiCompatibleClient(Gemini, handler) { ChatGpt = gpt }, gpt, requests, bodies);
    }

    private static async Task<(string Text, IReadOnlyList<LlmToolCall> Calls)> Ask(OpenAiCompatibleClient client)
    {
        var text = new StringBuilder();
        IReadOnlyList<LlmToolCall> calls = Array.Empty<LlmToolCall>();
        await foreach (var chunk in client.CompleteStreamAsync(Conversation(), Tools(), default))
        {
            text.Append(chunk.ContentDelta);
            if (chunk.ToolCalls is { Count: > 0 } tc) calls = tc;
        }
        return (text.ToString(), calls);
    }

    [Fact]
    public void Chat_history_becomes_responses_input()
    {
        var (instructions, input) = ChatGptClient.ToInput(Conversation());
        Assert.Equal("Sei Aurora.", instructions);
        Assert.Equal(4, input.Count);
        Assert.Equal("input_text", input[0]!["content"]![0]!["type"]!.GetValue<string>());
        Assert.Equal("function_call", input[1]!["type"]!.GetValue<string>());
        Assert.Equal("c1", input[1]!["call_id"]!.GetValue<string>());
        Assert.Equal("{\"app\":\"chrome\"}", input[1]!["arguments"]!.GetValue<string>());
        Assert.Equal("function_call_output", input[2]!["type"]!.GetValue<string>());
        Assert.Equal("aperto", input[2]!["output"]!.GetValue<string>());
        var tools = ChatGptClient.ToTools(Tools());
        Assert.Equal("open_app", tools[0]!["name"]!.GetValue<string>());
        Assert.Equal("function", tools[0]!["type"]!.GetValue<string>());
    }

    [Fact]
    public async Task ChatGpt_answers_first_with_the_users_login()
    {
        var (client, _, requests, bodies) = World(_ => Stream(TextAnswer));
        var (text, _) = await Ask(client);
        Assert.Equal("Ciao Gabry", text);
        Assert.Equal("chatgpt", client.LastEndpoint);
        Assert.Equal("gpt-big", client.LastModel);
        Assert.DoesNotContain(requests, r => r.RequestUri!.Host.Contains("googleapis"));
        var post = requests.Last(r => r.Method == HttpMethod.Post);
        Assert.Equal("https://chatgpt.com/backend-api/codex/responses", post.RequestUri!.ToString());
        Assert.Equal("Bearer tok-1", post.Headers.Authorization!.ToString());
        Assert.Equal("acct-1", post.Headers.GetValues("ChatGPT-Account-ID").Single());
        var body = bodies.Single();
        Assert.Equal("gpt-big", body["model"]!.GetValue<string>());      // first listed model (the hidden one is skipped)
        Assert.False(body["store"]!.GetValue<bool>());
        Assert.True(body["stream"]!.GetValue<bool>());
        Assert.Equal("low", body["reasoning"]!["effort"]!.GetValue<string>());
        Assert.Equal("Sei Aurora.", body["instructions"]!.GetValue<string>());
        Assert.Null(body["temperature"]);
    }

    [Fact]
    public async Task Tool_calls_from_chatgpt_reach_aurora()
    {
        var (client, _, _, _) = World(_ => Stream(ToolAnswer));
        var (_, calls) = await Ask(client);
        var call = Assert.Single(calls);
        Assert.Equal("open_app", call.Name);
        Assert.Equal("call_9", call.Id);
        Assert.Equal("{\"app\":\"chrome\"}", call.Arguments);
    }

    [Fact]
    public async Task Quick_requests_use_the_lightest_reasoning_of_the_model()
    {
        var (client, _, _, bodies) = World(_ => Stream(TextAnswer), model: "gpt-small");
        using (client.Hurry()) await Ask(client);
        Assert.Equal("gpt-small", bodies.Single()["model"]!.GetValue<string>());
        Assert.Equal("minimal", bodies.Single()["reasoning"]!["effort"]!.GetValue<string>());
    }

    [Fact]
    public async Task Plan_limit_moves_to_gemini_and_pauses_chatgpt_until_the_reset()
    {
        var reset = DateTimeOffset.UtcNow.AddHours(3).ToUnixTimeSeconds();
        var limit = $$$"""{"error":{"type":"usage_limit_reached","message":"The usage limit has been reached","plan_type":"go","resets_at":{{{reset}}}}}""";
        var (client, gpt, requests, bodies) = World(_ => Json(HttpStatusCode.TooManyRequests, limit));

        var (text, _) = await Ask(client);
        Assert.Equal("da gemini", text);
        Assert.Equal("primary", client.LastEndpoint);
        Assert.Contains("ChatGPT", client.LastFallback);
        Assert.True(gpt.Paused);
        Assert.Contains("Go", gpt.PauseReason);
        Assert.InRange(gpt.PausedUntil!.Value, DateTimeOffset.UtcNow.AddHours(2.9), DateTimeOffset.UtcNow.AddHours(3.1));

        // The next request does not wait for ChatGPT at all.
        (text, _) = await Ask(client);
        Assert.Equal("da gemini", text);
        Assert.Single(bodies);
        Assert.Contains("in pausa", client.LastFallback);
    }

    [Fact]
    public async Task Limit_inside_the_stream_also_moves_to_gemini()
    {
        var failed = Sse("""{"type":"response.created","response":{"id":"r1"}}""",
            """{"type":"response.failed","response":{"error":{"code":"usage_limit_reached","message":"limit"}}}""");
        var (client, gpt, _, _) = World(_ => Stream(failed));
        var (text, _) = await Ask(client);
        Assert.Equal("da gemini", text);
        Assert.True(gpt.Paused);
    }

    [Fact]
    public async Task Model_no_longer_in_the_plan_switches_to_one_the_account_has()
    {
        // Go ended: the account is Free again and the chosen model is refused; the list now offers only gpt-small.
        var (client, _, _, bodies) = World(n => n == 0
            ? Json(HttpStatusCode.BadRequest, """{"detail":"The 'gpt-big' model is not supported when using Codex with a ChatGPT account."}""")
            : Stream(TextAnswer), model: "gpt-big");
        var (text, _) = await Ask(client);
        Assert.Equal("Ciao Gabry", text);
        Assert.Equal(2, bodies.Count);
        Assert.Equal("gpt-small", bodies[1]["model"]!.GetValue<string>());
    }

    [Fact]
    public async Task Expired_access_token_is_refreshed_once()
    {
        var login = new FakeLogin();
        var (client, _, requests, _) = World(n => n == 0 ? Json(HttpStatusCode.Unauthorized, """{"detail":"token expired"}""") : Stream(TextAnswer), login);
        var (text, _) = await Ask(client);
        Assert.Equal("Ciao Gabry", text);
        Assert.Equal(1, login.Refreshes);
        Assert.Equal("Bearer tok-2", requests.Last(r => r.Method == HttpMethod.Post).Headers.Authorization!.ToString());
    }

    [Fact]
    public async Task Without_login_gemini_answers_as_before()
    {
        var (client, _, requests, _) = World(_ => Stream(TextAnswer), new FakeLogin(signedIn: false));
        var (text, _) = await Ask(client);
        Assert.Equal("da gemini", text);
        Assert.DoesNotContain(requests, r => r.RequestUri!.Host == "chatgpt.com");
        Assert.Null(client.LastFallback);
    }

    [Fact]
    public async Task Non_streaming_requests_also_go_to_chatgpt_first()
    {
        var (client, _, _, _) = World(_ => Stream(ToolAnswer));
        var reply = await client.CompleteAsync(Conversation(), Tools(), default);
        Assert.Equal("open_app", Assert.Single(reply.ToolCalls).Name);
        Assert.Equal("chatgpt", client.LastEndpoint);
        Assert.NotNull(reply.Message["tool_calls"]);
    }

    // ── Login ─────────────────────────────────────────────────────────────────────────────────────────────────────

    private static string Jwt(string plan) =>
        "x." + Convert.ToBase64String(Encoding.UTF8.GetBytes(
            $$$"""{"email":"me@example.com","https://api.openai.com/auth":{"chatgpt_account_id":"acct-7","chatgpt_plan_type":"{{{plan}}}"}}"""))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_') + ".sig";

    private sealed class NoShell : IShellOpener { public void Open(string target) { } }

    [Fact]
    public async Task Refresh_follows_the_plan_from_go_back_to_free()
    {
        var vault = new InMemorySecretVault();
        vault.Set("chatgpt.refresh_token", "rt-1");
        var plans = new Queue<string>(new[] { "go", "free" });
        var forms = new List<string>();
        var account = new ChatGptAccount(vault, new NoShell(), new Handler(req =>
        {
            forms.Add(req.Content!.ReadAsStringAsync().GetAwaiter().GetResult());
            return Json(HttpStatusCode.OK, $$"""{"access_token":"at","refresh_token":"rt-next","id_token":"{{Jwt(plans.Dequeue())}}","expires_in":3600}""");
        }));

        var cred = await account.GetAsync(forceRefresh: false, default);
        Assert.Equal("at", cred.AccessToken);
        Assert.Equal("acct-7", cred.AccountId);
        Assert.Equal("go", account.Plan);
        Assert.Equal("me@example.com", account.Email);
        Assert.Contains("grant_type=refresh_token", forms[0]);
        Assert.Contains("client_id=" + ChatGptAccount.ClientId, forms[0]);
        Assert.Equal("rt-next", vault.Get("chatgpt.refresh_token"));   // rotated token kept

        await account.GetAsync(forceRefresh: true, default);
        Assert.Equal("free", account.Plan);
        Assert.True(account.SignedIn);
    }

    [Fact]
    public async Task Revoked_login_asks_to_sign_in_again()
    {
        var vault = new InMemorySecretVault();
        vault.Set("chatgpt.refresh_token", "rt-1");
        var account = new ChatGptAccount(vault, new NoShell(), new Handler(_ =>
            Json(HttpStatusCode.BadRequest, """{"error":"invalid_grant","error_description":"refresh token revoked"}""")));
        var e = await Assert.ThrowsAsync<ChatGptSignedOut>(() => account.GetAsync(false, default));
        Assert.Contains("accedi di nuovo", e.UserMessage);
        Assert.False(account.SignedIn);
    }
    // ── Sensitive data ────────────────────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("la password del wifi è Gatto2024!", "password")]
    [InlineData("il mio IBAN è IT60 X054 2811 1010 0000 0123 456", "IBAN")]
    [InlineData("pagami sulla carta 4111 1111 1111 1111", "carta")]
    [InlineData("il mio codice fiscale è RSSMRA85T10A562S", "codice fiscale")]
    [InlineData("mi hanno diagnosticato il diabete", "salute")]
    [InlineData("il numero del passaporto è YA1234567", "documento")]
    [InlineData("il pin è 4821", "password")]
    [InlineData("ecco la chiave sk-abcdefghijklmnopqrstuvwx", "chiave")]
    public void Sensitive_data_is_recognized(string text, string kind) =>
        Assert.Contains(kind, SensitiveData.Find(text) ?? "nessuno");

    [Theory]
    [InlineData("alza il volume")]
    [InlineData("che tempo fa domani a Milano?")]
    [InlineData("metti la playlist del 2024")]
    [InlineData("chiamami alle 18 e 30")]
    [InlineData("IT60 è il nome del modello")]
    [InlineData("la password è sbagliata")]
    [InlineData("cambia la password del wifi")]
    [InlineData("ho l'ansia per l'esame di domani")]
    [InlineData("prendo un farmaco per il mal di testa")]
    [InlineData("Mario Rossi, via Roma 12, Milano")]
    [InlineData("il volo AZ1234 parte alle 18")]
    public void Ordinary_requests_are_not_sensitive(string text) => Assert.Null(SensitiveData.Find(text));

    [Fact]
    public void Broad_level_also_counts_health_words_and_mentions()
    {
        Assert.Null(SensitiveData.Find("prendo un farmaco per il mal di testa"));
        Assert.NotNull(SensitiveData.Find("prendo un farmaco per il mal di testa", SensitiveData.Broad));
        Assert.Null(SensitiveData.Find("il mio IBAN è IT60 X054 2811 1010 0000 0123 456", SensitiveData.Off));
    }

    private static JsonObject[] Sensitive() => new[]
    {
        new JsonObject { ["role"] = "system", ["content"] = "Sei Aurora." },
        new JsonObject { ["role"] = "user", ["content"] = "salva il mio IBAN IT60 X054 2811 1010 0000 0123 456" },
    };

    private static async Task<string> AskSensitive(OpenAiCompatibleClient client)
    {
        var text = new StringBuilder();
        await foreach (var chunk in client.CompleteStreamAsync(Sensitive(), new JsonArray(), default)) text.Append(chunk.ContentDelta);
        return text.ToString();
    }

    [Fact]
    public async Task Sensitive_request_stays_on_chatgpt_without_asking()
    {
        var (client, _, _, _) = World(_ => Stream(TextAnswer));
        var asked = 0;
        client.ApproveSensitiveFallback = (_, _) => { asked++; return Task.FromResult(true); };
        Assert.Equal("Ciao Gabry", await AskSensitive(client));
        Assert.Equal(0, asked);
    }

    [Fact]
    public async Task Sensitive_request_waits_for_the_users_ok_before_gemini()
    {
        var (client, _, requests, _) = World(_ => Json(HttpStatusCode.TooManyRequests, """{"error":{"type":"usage_limit_reached","message":"limit"}}"""));
        string? question = null;
        client.ApproveSensitiveFallback = (q, _) => { question = q; return Task.FromResult(false); };
        var e = await Assert.ThrowsAsync<LlmException>(() => AskSensitive(client));
        Assert.Contains("IBAN", question);
        Assert.Contains("addestrare", question);
        Assert.Contains("mi sono fermata", e.UserMessage);
        Assert.DoesNotContain(requests, r => r.RequestUri!.Host.Contains("googleapis"));

        // With the user's yes it goes on to Gemini, and the same request is not asked again.
        var asked = 0;
        client.ApproveSensitiveFallback = (_, _) => { asked++; return Task.FromResult(true); };
        Assert.Equal("da gemini", await AskSensitive(client));
        Assert.Equal("da gemini", await AskSensitive(client));
        Assert.Equal(1, asked);
    }

    [Fact]
    public async Task Without_chatgpt_the_guard_asks_before_gemini_too()
    {
        var (client, _, _, _) = World(_ => Stream(TextAnswer), new FakeLogin(signedIn: false));
        var asked = 0;
        client.ApproveSensitiveFallback = (q, _) => { asked++; Assert.DoesNotContain("ChatGPT", q); return Task.FromResult(true); };
        Assert.Equal("da gemini", await AskSensitive(client));
        Assert.Equal(1, asked);
    }
}
