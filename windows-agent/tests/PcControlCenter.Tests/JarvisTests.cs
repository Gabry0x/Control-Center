using System.Net;
using PcControlCenter.Core.Jarvis;
using PcControlCenter.Agent.Services;
using PcControlCenter.Plugins.Web;
using PcControlCenter.Plugins.WindowManagement;
using static PcControlCenter.Tests.J;

namespace PcControlCenter.Tests;

/// <summary>Scripted LLM: returns the queued replies in order and records what it was sent.</summary>
internal sealed class ScriptedLlm : ILlmClient
{
    private readonly Queue<Func<IReadOnlyList<JsonObject>, LlmReply>> _replies = new();
    public List<IReadOnlyList<JsonObject>> Calls { get; } = new();
    public JsonArray? LastTools { get; private set; }

    public ScriptedLlm Say(string text) { _replies.Enqueue(_ => Reply(text)); return this; }
    public ScriptedLlm Call(params (string Name, string Args)[] calls) { _replies.Enqueue(_ => Reply(null, calls)); return this; }

    public static LlmReply Reply(string? text, params (string Name, string Args)[] calls)
    {
        var tc = calls.Select((c, i) => new LlmToolCall($"call_{Guid.NewGuid():N}"[..12] + i, c.Name, c.Args)).ToList();
        var msg = new JsonObject { ["role"] = "assistant", ["content"] = text };
        if (tc.Count > 0) msg["tool_calls"] = new JsonArray(tc.Select(c => (JsonNode)new JsonObject { ["id"] = c.Id, ["type"] = "function", ["function"] = new JsonObject { ["name"] = c.Name, ["arguments"] = c.Arguments } }).ToArray());
        return new LlmReply(text, tc, msg, "test-model", null);
    }

    public Task<LlmReply> CompleteAsync(IReadOnlyList<JsonObject> messages, JsonArray tools, CancellationToken ct)
    {
        Calls.Add(messages.Select(m => m.DeepClone().AsObject()).ToList());
        LastTools = tools;
        return Task.FromResult(_replies.Dequeue()(messages));
    }
}

internal sealed class AutoConfirm(bool approve) : IConfirmationBroker
{
    public List<string> Asked { get; } = new();
    public Task<bool> ConfirmAsync(string title, string message, RiskLevel risk, CancellationToken ct) { Asked.Add(title); return Task.FromResult(approve); }
}

internal sealed class FakeSearch : IWebSearch
{
    public Task<IReadOnlyList<SearchResult>> SearchAsync(string query, int max, CancellationToken ct) => Task.FromResult<IReadOnlyList<SearchResult>>(new[]
    {
        new SearchResult("Arduino IDE - Download", "https://www.arduino.cc/en/software"),
        new SearchResult("Arduino IDE 2 docs", "https://docs.arduino.cc/software/ide-v2"),
    });
}

public class JarvisSettingsTests
{
    [Fact]
    public void Defaults_are_safe_and_settings_json_never_contains_keys()
    {
        var dir = Path.Combine(Path.GetTempPath(), "pcc-jarvis-settings-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new JarvisSettingsStore(dir);
            var json = store.ToJson();
            Assert.Equal("gemini", json["provider"]!.GetValue<string>());
            Assert.Equal("gemini-flash-latest", json["model"]!.GetValue<string>());
            Assert.True(json["localIntents"]!.GetValue<bool>());
            Assert.False(json["hasApiKey"]!.GetValue<bool>());
            Assert.DoesNotContain("apiKey\"", json.ToJsonString());
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }
}
public class JarvisAssistantTests
{
    private static (JarvisAssistant Jarvis, ScriptedLlm Llm, TestHost Host, AutoConfirm Confirm, List<JarvisEvent> Events) Make(bool approve = true)
    {
        var host = new TestHost();
        var llm = new ScriptedLlm();
        var confirm = new AutoConfirm(approve);
        // These tests exercise the AI path: local intents off, so every request reaches the scripted model.
        var jarvis = new JarvisAssistant(host.Engine, llm, new JarvisMemory(), confirm, () => "TestPC") { UseLocalIntents = false };
        var events = new List<JarvisEvent>();
        jarvis.Event += events.Add;
        return (jarvis, llm, host, confirm, events);
    }

    [Fact]
    public async Task Requests_are_executed_with_real_tools_then_answered()
    {
        var (jarvis, llm, host, _, events) = Make();
        llm.Call(("launch_application", """{"application":"discord"}""")).Say("Ho aperto Discord.");

        var answer = await jarvis.AskAsync("Jarvis, apri Discord");

        Assert.Equal("Ho aperto Discord.", answer);
        Assert.Equal(new[] { "discord" }, host.Apps.Launched);              // the action really ran
        var toolMsg = llm.Calls[1].Last();
        Assert.Equal("tool", toolMsg["role"]!.ToString());
        Assert.Contains("succeeded", toolMsg["content"]!.ToString());
        Assert.Contains(events, e => e.Type == "action" && e.Data["status"]?.ToString() == "succeeded");
        Assert.Equal(JarvisState.Standby, jarvis.State);
        Assert.Contains(host.Audit.Recent(10, ActionSource.Ai), a => a.ActionType == "application.launch");
    }

    [Fact]
    public async Task Several_tools_are_chained_and_the_conversation_context_is_kept()
    {
        var (jarvis, llm, host, _, _) = Make();
        llm.Call(("launch_application", """{"application":"spotify"}"""), ("set_system_volume", """{"level":30}""")).Say("Spotify aperto e volume al 30%.");
        await jarvis.AskAsync("Apri Spotify e metti il volume al 30");
        Assert.Contains("spotify", host.Apps.Launched);
        Assert.Equal(30, host.Audio.Volume);

        llm.Say("Era al 30%.");
        await jarvis.AskAsync("A quanto l'hai messo?");
        var second = llm.Calls.Last();
        Assert.Contains(second, m => m["role"]!.ToString() == "user" && m["content"]!.ToString().Contains("Apri Spotify"));   // previous turn sent again
        Assert.Contains(second, m => m["role"]!.ToString() == "tool");
    }

    [Fact]
    public async Task Risky_actions_wait_for_the_phone_and_respect_a_refusal()
    {
        var (jarvis, llm, host, confirm, _) = Make(approve: false);
        llm.Call(("shutdown_pc", "{}")).Say("Non hai confermato, non spengo.");
        await jarvis.AskAsync("spegni il pc");
        Assert.Single(confirm.Asked);
        Assert.Empty(host.Power.Ops);                                         // refused → never executed
        Assert.Contains("denied", llm.Calls[1].Last()["content"]!.ToString());

        var (jarvis2, llm2, host2, _, _) = Make(approve: true);
        llm2.Call(("shutdown_pc", "{}")).Say("Spengo.");
        await jarvis2.AskAsync("spegni il pc");
        Assert.Single(host2.Power.Ops);
    }

    [Fact]
    public async Task Bad_tool_calls_are_reported_to_the_model_not_executed()
    {
        var (jarvis, llm, host, _, _) = Make();
        llm.Call(("run_shell", """{"cmd":"format c:"}"""), ("launch_application", "not json")).Say("Non posso farlo.");
        await jarvis.AskAsync("formatta il disco");
        var results = llm.Calls[1].Where(m => m["role"]!.ToString() == "tool").Select(m => m["content"]!.ToString()).ToList();
        Assert.Contains(results, r => r.Contains("Unknown tool"));
        Assert.Contains(results, r => r.Contains("not valid JSON"));
        Assert.Empty(host.Apps.Launched);
        Assert.DoesNotContain(llm.LastTools!, t => t!["function"]!["name"]!.ToString() == "run_shell");
    }

    [Fact]
    public async Task Preferences_are_remembered_and_put_in_the_prompt()
    {
        var memory = new JarvisMemory();
        var host = new TestHost();
        var llm = new ScriptedLlm();
        var jarvis = new JarvisAssistant(host.Engine, llm, memory, new AutoConfirm(true)) { UseLocalIntents = false };
        llm.Call(("remember_preference", """{"key":"browser","value":"Chrome"}""")).Say("Ok, userò Chrome.");
        await jarvis.AskAsync("ricorda che uso Chrome");
        Assert.Equal("Chrome", memory.All()["browser"]);

        llm.Say("Certo.");
        await jarvis.AskAsync("ciao");
        Assert.Contains("browser: Chrome", llm.Calls.Last()[0]["content"]!.ToString());
    }

    [Fact]
    public async Task A_failing_ai_endpoint_is_explained_and_sets_the_error_state()
    {
        var host = new TestHost();
        var jarvis = new JarvisAssistant(host.Engine, new FailingLlm(), new JarvisMemory(), new AutoConfirm(true)) { UseLocalIntents = false };
        var answer = await jarvis.AskAsync("ciao");
        Assert.Contains("FreeLLMAPI", answer);
        Assert.Equal(JarvisState.Error, jarvis.State);
    }

    [Fact]
    public async Task Streaming_failure_reports_error_and_releases_the_turn()
    {
        var host = new TestHost();
        var jarvis = new JarvisAssistant(host.Engine, new FailingLlm(), new JarvisMemory(), new AutoConfirm(true)) { UseLocalIntents = false };
        var chunks = new List<string>();
        await foreach (var chunk in jarvis.AskStreamAsync("ciao")) chunks.Add(chunk);

        Assert.Contains("FreeLLMAPI", Assert.Single(chunks));
        Assert.Equal(JarvisState.Error, jarvis.State);
        Assert.Equal("assistant", jarvis.Lines.Last().Role);
        Assert.Contains("FreeLLMAPI", await jarvis.AskAsync("riprova").WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task Streaming_fallback_yields_the_non_streaming_answer()
    {
        var (jarvis, llm, _, _, _) = Make();
        llm.Say("Ciao!");
        var chunks = new List<string>();
        await foreach (var chunk in jarvis.AskStreamAsync("ciao")) chunks.Add(chunk);

        Assert.Equal("Ciao!", Assert.Single(chunks));
        Assert.Equal(JarvisState.Standby, jarvis.State);
    }

    [Fact]
    public async Task Words_heard_with_the_microphone_open_and_not_for_Aurora_leave_no_trace()
    {
        var (jarvis, llm, _, _, events) = Make();
        llm.Say(JarvisAssistant.NotForMe);
        var chunks = new List<string>();
        await foreach (var chunk in jarvis.AskStreamAsync("Marco vieni a cena", followUp: true)) chunks.Add(chunk);

        Assert.Empty(chunks);
        Assert.True(jarvis.LastTurnIgnored);
        Assert.Empty(jarvis.Lines);
        Assert.DoesNotContain(events, e => e.Type == "line");

        llm.Say("Ciao!");
        await jarvis.AskAsync("ciao");
        Assert.DoesNotContain("Marco vieni a cena", string.Join(" ", llm.Calls.Last().Select(m => m["content"]?.ToString())));
    }

    [Fact]
    public async Task A_follow_up_for_Aurora_is_answered_as_usual()
    {
        var (jarvis, llm, _, _, _) = Make();
        llm.Say("Nel pomeriggio sei libero.");
        var chunks = new List<string>();
        await foreach (var chunk in jarvis.AskStreamAsync("e nel pomeriggio", followUp: true)) chunks.Add(chunk);

        Assert.Equal("Nel pomeriggio sei libero.", string.Concat(chunks));
        Assert.False(jarvis.LastTurnIgnored);
        Assert.Equal(new[] { "user", "assistant" }, jarvis.Lines.Select(l => l.Role));
        Assert.Equal("e nel pomeriggio", jarvis.Lines[0].Text);
    }

    [Fact]
    public async Task Streaming_failure_after_a_chunk_is_reported_without_losing_the_chunk()
    {
        var host = new TestHost();
        var jarvis = new JarvisAssistant(host.Engine, new FailingStreamLlm(), new JarvisMemory(), new AutoConfirm(true)) { UseLocalIntents = false };
        var chunks = new List<string>();
        await foreach (var chunk in jarvis.AskStreamAsync("ciao")) chunks.Add(chunk);

        Assert.Equal(2, chunks.Count);
        Assert.Equal("Parziale", chunks[0]);
        Assert.Contains("stream interrotto", chunks[1]);
        Assert.Equal(JarvisState.Error, jarvis.State);
    }

    private sealed class FailingStreamLlm : ILlmClient, ILlmStreamingClient
    {
        public Task<LlmReply> CompleteAsync(IReadOnlyList<JsonObject> messages, JsonArray tools, CancellationToken ct) =>
            throw new NotSupportedException();

        public async IAsyncEnumerable<LlmStreamChunk> CompleteStreamAsync(IReadOnlyList<JsonObject> messages, JsonArray tools, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
        {
            yield return new LlmStreamChunk("Parziale", null, null, "test", null);
            await Task.CompletedTask;
            throw new LlmException("stream interrotto", retryable: true);
        }
    }

    private sealed class FailingLlm : ILlmClient
    {
        public Task<LlmReply> CompleteAsync(IReadOnlyList<JsonObject> messages, JsonArray tools, CancellationToken ct) =>
            throw new LlmException("AI endpoint unreachable at http://localhost:3001/v1. Is FreeLLMAPI running?");
    }
}

public class LlmClientTests
{
    private sealed class Handler(params Func<HttpRequestMessage, HttpResponseMessage>[] responses) : HttpMessageHandler
    {
        public List<(string Url, string Body, string? Auth)> Requests { get; } = new();
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            Requests.Add((r.RequestUri!.ToString(), await r.Content!.ReadAsStringAsync(ct), r.Headers.Authorization?.ToString()));
            return responses[Math.Min(Requests.Count - 1, responses.Length - 1)](r);
        }
    }

    private static HttpResponseMessage Json(HttpStatusCode code, string body) => new(code) { Content = new StringContent(body) };

    private static readonly LlmSettings Settings = new("http://localhost:3001/v1", "freellmapi-test", "auto", new[] { "auto:fast" }, TimeSpan.FromSeconds(5));

    [Fact]
    public async Task Tool_calls_are_parsed_and_the_key_is_sent_as_bearer()
    {
        var h = new Handler(_ => Json(HttpStatusCode.OK, """
            {"model":"groq/llama","choices":[{"message":{"role":"assistant","content":null,
             "tool_calls":[{"id":"c1","type":"function","function":{"name":"search_web","arguments":"{\"query\":\"oscilloscopi usb\"}"}}]}}]}
            """));
        var reply = await new OpenAiCompatibleClient(() => Settings, h).CompleteAsync(new[] { new JsonObject { ["role"] = "user", ["content"] = "x" } }, new JsonArray(), default);
        Assert.Equal("search_web", reply.ToolCalls.Single().Name);
        Assert.Contains("oscilloscopi", reply.ToolCalls[0].Arguments);
        Assert.Equal("http://localhost:3001/v1/chat/completions", h.Requests[0].Url);
        Assert.Equal("Bearer freellmapi-test", h.Requests[0].Auth);
        Assert.Contains("\"model\":\"auto\"", h.Requests[0].Body);
    }

    [Fact]
    public async Task Rate_limits_and_unknown_models_fall_back_to_the_next_model()
    {
        var h = new Handler(
            _ => Json(HttpStatusCode.TooManyRequests, """{"error":{"message":"slow down"}}"""),
            _ => Json(HttpStatusCode.TooManyRequests, """{"error":{"message":"slow down"}}"""),
            _ => Json(HttpStatusCode.OK, """{"choices":[{"message":{"role":"assistant","content":"ciao"}}]}"""));
        var reply = await new OpenAiCompatibleClient(() => Settings, h).CompleteAsync(Array.Empty<JsonObject>(), new JsonArray(), default);
        Assert.Equal("ciao", reply.Content);
        Assert.Contains("\"model\":\"auto:fast\"", h.Requests[2].Body);

        var h2 = new Handler(
            _ => Json(HttpStatusCode.NotFound, """{"error":{"message":"model not found"}}"""),
            _ => Json(HttpStatusCode.OK, """{"choices":[{"message":{"role":"assistant","content":"ok"}}]}"""));
        Assert.Equal("ok", (await new OpenAiCompatibleClient(() => Settings, h2).CompleteAsync(Array.Empty<JsonObject>(), new JsonArray(), default)).Content);
    }

    [Fact]
    public async Task A_wrong_key_is_reported_without_retrying()
    {
        var h = new Handler(_ => Json(HttpStatusCode.Unauthorized, """{"error":{"message":"invalid key"}}"""));
        var e = await Assert.ThrowsAsync<LlmException>(() => new OpenAiCompatibleClient(() => Settings, h).CompleteAsync(Array.Empty<JsonObject>(), new JsonArray(), default));
        Assert.Contains("API key", e.Message);
        Assert.Single(h.Requests);
    }
}

public class WebAndWindowToolTests
{
    [Fact]
    public void DuckDuckGo_results_are_unwrapped_and_ads_skipped()
    {
        const string html = """
            <a rel="nofollow" class="result__a" href="https://duckduckgo.com/y.js?ad_domain=x.com&amp;u3=1">Ad</a>
            <a rel="nofollow" class="result__a" href="//duckduckgo.com/l/?uddg=https%3A%2F%2Fwww.kicad.org%2Fhelp%2F&amp;rut=abc">KiCad <b>Docs</b> &amp; guide</a>
            <a rel="nofollow" class="result__a" href="//duckduckgo.com/l/?uddg=https%3A%2F%2Fgithub.com%2FKiCad&amp;rut=def">KiCad on GitHub</a>
            """;
        var r = DuckDuckGoSearch.Parse(html, 5);
        Assert.Equal(2, r.Count);
        Assert.Equal("KiCad Docs & guide", r[0].Title);
        Assert.Equal("https://www.kicad.org/help/", r[0].Url);
    }

    [Fact]
    public async Task Search_opens_the_engine_in_chrome_and_returns_numbered_results()
    {
        var host = new TestHost(webSearch: new FakeSearch());
        var res = await host.Run("web.search", O(("query", "Arduino IDE"), ("browser", "chrome"), ("openInBrowser", true)));
        Assert.True(res.IsSuccess, res.Message);
        Assert.Contains("chrome", host.Apps.Launched);
        var results = res.Data!["results"]!.AsArray();
        Assert.Equal(2, results[1]!["n"]!.GetValue<int>());
        Assert.Equal("https://docs.arduino.cc/software/ide-v2", results[1]!["url"]!.ToString());
        Assert.Equal("https://www.youtube.com/results?search_query=arduino%20esp32", WebPlugin.SearchUrl("youtube", "arduino esp32"));
    }

    [Fact]
    public void The_right_window_is_found_by_process_then_title()
    {
        var list = new[]
        {
            new WindowInfo(1, 10, "chrome", "Arduino IDE - Google Chrome", false, false),
            new WindowInfo(2, 11, "Discord", "#general - Discord", false, false),
            new WindowInfo(3, 12, "Code", "main.c - Visual Studio Code", true, false),
        };
        Assert.Equal(2, WindowsPlugin.Find(list, "discord")!.Handle);
        Assert.Equal(1, WindowsPlugin.Find(list, "chrome.exe")!.Handle);
        Assert.Equal(3, WindowsPlugin.Find(list, "Visual Studio")!.Handle);
        Assert.Null(WindowsPlugin.Find(list, "zz"));
    }
}
