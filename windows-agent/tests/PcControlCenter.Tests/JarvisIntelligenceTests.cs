using System.Diagnostics;
using System.Net;
using System.Text;
using PcControlCenter.Core.Ai;
using PcControlCenter.Core.Jarvis;
using PcControlCenter.Plugins.Applications;
using PcControlCenter.Plugins.Messaging;
using PcControlCenter.Plugins.Web;
using static PcControlCenter.Tests.J;

namespace PcControlCenter.Tests;

/// <summary>Understanding of Italian requests without the AI (IntentRouter).</summary>
public class IntentRouterTests
{
    private static IntentPlan Plan(string text) => IntentRouter.Route(text) ?? throw new Xunit.Sdk.XunitException($"Not understood: {text}");
    private static string Arg(IntentPlan p, int step, string key) => p.Steps[step].Args[key]!.ToString();

    [Theory]
    [InlineData("Aprimi WhatsApp.")]
    [InlineData("Jarvis, apri WhatsApp")]
    [InlineData("mi apri whatsapp per favore?")]
    [InlineData("Puoi aprire WhatsApp?")]
    public void Opening_whatsapp_is_understood_in_many_ways(string text)
    {
        var p = Plan(text);
        Assert.Equal(IntentKind.OpenApp, p.Kind);
        Assert.Equal("whatsapp_open", p.Steps[0].Tool);
    }

    [Theory]
    [InlineData("Apri Chrome", "Chrome")]
    [InlineData("avvia discord", "discord")]
    [InlineData("Lancia Steam per favore", "Steam")]
    [InlineData("apri l'app di Spotify", "Spotify")]
    [InlineData("Jarvis, potresti avviare il blocco note?", "blocco note")]
    [InlineData("apri KiCad", "KiCad")]
    public void Apps_are_opened_by_name(string text, string app)
    {
        var p = Plan(text);
        Assert.Equal(IntentKind.OpenApp, p.Kind);
        Assert.Equal("launch_application", p.Steps[0].Tool);
        Assert.Equal(app, Arg(p, 0, "application"));
    }

    [Fact]
    public void Search_on_google_shows_the_page_and_reads_the_results()
    {
        var p = Plan("Cerca su Google dei tutorial su KiCad.");
        Assert.Equal(IntentKind.BrowserSearch, p.Kind);
        Assert.Equal(new[] { "search_browser", "search_web" }, p.Steps.Select(s => s.Tool));
        Assert.Equal("tutorial su KiCad", Arg(p, 0, "query"));
        Assert.Equal("google", Arg(p, 0, "engine"));
    }

    [Fact]
    public void Open_chrome_and_search_is_one_compound_request()
    {
        var p = Plan("Apri Chrome e cerca informazioni sugli ESP32.");
        Assert.Equal(IntentKind.BrowserSearch, p.Kind);
        Assert.Equal("search_browser", p.Steps[0].Tool);
        Assert.Equal("chrome", Arg(p, 0, "browser"));
        Assert.Equal("ESP32", Arg(p, 0, "query"));
    }

    [Fact]
    public void Official_site_is_searched_then_the_matching_domain_opened()
    {
        var p = Plan("Trova il sito ufficiale di Arduino.");
        Assert.Equal(IntentKind.OfficialSite, p.Kind);
        Assert.Equal(new[] { "search_web", "open_search_result" }, p.Steps.Select(s => s.Tool));
        Assert.Equal("arduino", Arg(p, 1, "prefer"));
    }

    [Fact]
    public void Plain_search_reads_results()
    {
        var p = Plan("Jarvis, cerca i migliori tutorial su KiCad");
        Assert.Equal(IntentKind.WebSearch, p.Kind);
        Assert.Equal("search_web", p.Steps[0].Tool);
        Assert.Equal("migliori tutorial su KiCad", Arg(p, 0, "query"));
    }

    [Fact]
    public void Messages_are_parsed_with_recipient_and_text()
    {
        var p = Plan("Scrivi a Marco che arrivo tra dieci minuti.");
        Assert.Equal(IntentKind.SendMessage, p.Kind);
        Assert.Equal("Marco", Arg(p, 0, "contact"));
        Assert.Equal("Arrivo tra dieci minuti", Arg(p, 0, "message"));
        var q = Plan("manda un messaggio su WhatsApp a Giulia dicendole che stasera non ci sono");
        Assert.Equal("Giulia", Arg(q, 0, "contact"));
        Assert.Equal("Stasera non ci sono", Arg(q, 0, "message"));
    }

    [Fact]
    public void A_message_without_recipient_opens_whatsapp_and_asks()
    {
        var p = Plan("Mandami un messaggio su WhatsApp.");
        Assert.Equal(IntentKind.OpenMessaging, p.Kind);
        Assert.Equal("contact", p.Missing);
    }

    [Fact]
    public void Compound_request_keeps_the_part_for_the_ai()
    {
        var p = Plan("Apri Discord e controlla se ho messaggi");
        Assert.Equal("launch_application", p.Steps[0].Tool);
        Assert.Equal("Discord", Arg(p, 0, "application"));
        Assert.Equal("controlla se ho messaggi", p.Remainder);
    }

    [Theory]
    [InlineData("metti il volume al 30", "set_system_volume", "level", "30")]
    [InlineData("volume a cinquanta per cento", "set_system_volume", "level", "50")]
    [InlineData("alza il volume", "change_system_volume", "delta", "10")]
    [InlineData("abbassa un po' il volume", "change_system_volume", "delta", "-10")]
    [InlineData("metti in pausa la musica", "spotify_pause", null, null)]
    [InlineData("prossima canzone", "spotify_next_track", null, null)]
    [InlineData("riduci a icona Chrome", "manage_window", "command", "minimize")]
    [InlineData("chiudi il blocco note", "close_application", "application", "blocco note")]
    [InlineData("vai su github.com", "open_url", "url", "https://github.com")]
    public void System_controls_are_understood(string text, string tool, string? key, string? value)
    {
        var p = Plan(text);
        Assert.Equal(tool, p.Steps[0].Tool);
        if (key is not null) Assert.Equal(value, Arg(p, 0, key));
    }

    [Theory]
    [InlineData("raccontami una barzelletta")]
    [InlineData("come funziona un transistor?")]
    [InlineData("spegni il pc")]
    [InlineData("ricorda che uso Chrome")]
    [InlineData("cosa ne pensi dei microcontrollori RISC-V")]
    public void Anything_unclear_goes_to_the_ai(string text) => Assert.Null(IntentRouter.Route(text));
}

/// <summary>Local intents executed end to end on fake platform services (real plugins, engine, audit).</summary>
public class LocalIntentExecutionTests
{
    private static (JarvisAssistant Jarvis, TestHost Host, FakeWindows Windows, AutoConfirm Confirm, ScriptedLlm Llm) Make(bool approve = true)
    {
        var windows = new FakeWindows();
        var host = new TestHost(webSearch: new FakeSearch(), windows: windows, input: new FakeInput(windows));
        host.Apps.OnLaunch = app => windows.Add(app.ProcessName ?? app.Name, app.Name);
        host.Plugins.Configure(WhatsAppPlugin.PluginId, O(("contacts", O(("Marco Rossi", "+39 333 1234567"), ("Giulia", "3471234567"))), ("chatLoadDelayMs", 0)));
        var llm = new ScriptedLlm();
        var confirm = new AutoConfirm(approve);
        return (new JarvisAssistant(host.Engine, llm, new JarvisMemory(), confirm, () => "PC", composer: new ResponseComposer(new Random(1))), host, windows, confirm, llm);
    }

    [Fact]
    public async Task Whatsapp_is_opened_and_verified_without_the_ai()
    {
        var (jarvis, host, windows, _, llm) = Make();
        var answer = await jarvis.AskAsync("Aprimi WhatsApp");
        Assert.Contains("whatsapp", host.Apps.Launched);
        Assert.Empty(llm.Calls);                                    // no AI round trip
        Assert.Contains("WhatsApp", answer);
        Assert.Contains(host.Audit.Recent(10, ActionSource.Ai), a => a.ActionType == "whatsapp.open");
    }

    [Fact]
    public async Task An_open_app_is_brought_to_the_front_not_started_again()
    {
        var (jarvis, host, windows, _, _) = Make();
        windows.Add("Discord", "#general - Discord");
        var answer = await jarvis.AskAsync("apri Discord");
        Assert.Empty(host.Apps.Launched);
        Assert.Contains(windows.Applied, a => a.Command == WindowCommand.Focus);
        Assert.Contains("Discord", answer);
    }

    [Fact]
    public async Task Chrome_search_opens_chrome_and_reports_real_results()
    {
        var (jarvis, host, _, _, _) = Make();
        var answer = await jarvis.AskAsync("Apri Chrome e cerca informazioni sugli ESP32");
        Assert.Contains(host.Apps.LaunchedEntries, e => e.Target == "chrome.exe" && e.Arguments!.Contains("google.com/search?q=ESP32"));
        Assert.Contains("arduino", answer, StringComparison.OrdinalIgnoreCase);   // first result of the fake search
    }

    [Fact]
    public async Task Official_site_opens_the_matching_domain()
    {
        var (jarvis, host, _, _, _) = Make();
        await jarvis.AskAsync("Trova il sito ufficiale di Arduino");
        Assert.Contains("https://www.arduino.cc/en/software", host.Shell.Opened);
    }

    [Fact]
    public async Task A_message_is_sent_only_after_confirmation()
    {
        var (jarvis, host, windows, confirm, _) = Make(approve: false);
        var refused = await jarvis.AskAsync("Scrivi a Marco che arrivo tra dieci minuti");
        Assert.Single(confirm.Asked);
        Assert.DoesNotContain(host.Shell.Opened, o => o.StartsWith("whatsapp://"));   // nothing typed, nothing sent
        Assert.DoesNotContain("inviato", refused, StringComparison.OrdinalIgnoreCase);

        var (jarvis2, host2, windows2, _, _) = Make(approve: true);
        var input = new FakeInput(windows2);
        var sent = await jarvis2.AskAsync("Scrivi a Marco che arrivo tra dieci minuti");
        Assert.Contains(host2.Shell.Opened, o => o.StartsWith("whatsapp://send?phone=393331234567&text=Arrivo%20tra%20dieci%20minuti"));
        Assert.Contains("Marco", sent);
    }

    [Fact]
    public async Task Unknown_contact_is_explained_not_guessed()
    {
        var (jarvis, host, _, _, _) = Make();
        var answer = await jarvis.AskAsync("scrivi a Pippo che arrivo");
        Assert.DoesNotContain(host.Shell.Opened, o => o.StartsWith("whatsapp://"));
        Assert.Contains("Pippo", answer);
    }

    [Fact]
    public async Task Missing_recipient_is_asked_and_the_next_answer_completes_the_message()
    {
        var (jarvis, host, _, confirm, _) = Make();
        var first = await jarvis.AskAsync("Mandami un messaggio su WhatsApp");
        Assert.Contains("?", first);
        var second = await jarvis.AskAsync("a Giulia");
        Assert.Contains("Giulia", second);
        await jarvis.AskAsync("che stasera arrivo tardi");
        Assert.Single(confirm.Asked);
        Assert.Contains(host.Shell.Opened, o => o.Contains("phone=393471234567") && o.Contains("Stasera%20arrivo%20tardi"));
    }

    [Fact]
    public async Task Failed_launch_is_reported_as_a_failure()
    {
        var (jarvis, host, _, _, _) = Make();
        var answer = await jarvis.AskAsync("apri Zzyzxqq");
        Assert.Empty(host.Apps.Launched);
        Assert.Contains("Zzyzxqq", answer);
        Assert.DoesNotContain("aperto", answer.Replace("non", ""), StringComparison.OrdinalIgnoreCase);
        Assert.True(host.Apps.Scans >= 2); // the installed list was refreshed before giving up
    }

    [Fact]
    public async Task Compound_request_runs_the_local_part_then_asks_the_ai()
    {
        var (jarvis, host, _, _, llm) = Make();
        llm.Say("Non posso leggere i messaggi di Discord, ma l'ho aperto per te.");
        var answer = await jarvis.AskAsync("Apri Discord e controlla se ho messaggi");
        Assert.Contains("discord", host.Apps.Launched);
        Assert.Single(llm.Calls);
        Assert.Contains("controlla se ho messaggi", llm.Calls[0].Last()["content"]!.ToString());
        Assert.Contains("Discord", answer);
    }
}

/// <summary>The AI path: streaming tool calls, repair, invalid calls, history consistency.</summary>
public class AiToolCallingTests
{
    /// <summary>Streams scripted SSE turns the way OpenAI-compatible servers do (tool call arguments in fragments).</summary>
    private sealed class SseHandler(params string[] turns) : HttpMessageHandler
    {
        public List<JsonObject> Bodies { get; } = new();
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Bodies.Add(JsonNode.Parse(await request.Content!.ReadAsStringAsync(ct))!.AsObject());
            var body = turns[Math.Min(Bodies.Count - 1, turns.Length - 1)];
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "text/event-stream") };
        }
    }

    private static string Sse(params string[] chunks) => string.Concat(chunks.Select(c => "data: " + c + "\n\n")) + "data: [DONE]\n\n";

    private static readonly string FragmentedLaunch = Sse(
        """{"model":"qwen3:4b","choices":[{"delta":{"role":"assistant","content":"<think>l'utente vuole"},"finish_reason":null}]}""",
        """{"model":"qwen3:4b","choices":[{"delta":{"content":" Discord</think>"},"finish_reason":null}]}""",
        """{"model":"qwen3:4b","choices":[{"delta":{"tool_calls":[{"index":0,"id":"call_1","type":"function","function":{"name":"launch_application","arguments":""}}]},"finish_reason":null}]}""",
        """{"model":"qwen3:4b","choices":[{"delta":{"tool_calls":[{"index":0,"function":{"arguments":"{\"applic"}}]},"finish_reason":null}]}""",
        """{"model":"qwen3:4b","choices":[{"delta":{"tool_calls":[{"index":0,"function":{"arguments":"ation\": \"discord\"}"}}]},"finish_reason":null}]}""",
        """{"model":"qwen3:4b","choices":[{"delta":{},"finish_reason":"tool_calls"}]}""");

    private static readonly string FinalAnswer = Sse(
        """{"model":"qwen3:4b","choices":[{"delta":{"content":"Discord è "},"finish_reason":null}]}""",
        """{"model":"qwen3:4b","choices":[{"delta":{"content":"aperto."},"finish_reason":"stop"}]}""");

    [Fact]
    public async Task Fragmented_streamed_tool_calls_are_rebuilt_executed_and_answered()
    {
        var host = new TestHost();
        var handler = new SseHandler(FragmentedLaunch, FinalAnswer);
        var llm = new OpenAiCompatibleClient(() => new LlmSettings("http://localhost/v1", null, "qwen3:4b", Array.Empty<string>(), TimeSpan.FromSeconds(5)), handler);
        var jarvis = new JarvisAssistant(host.Engine, llm, new JarvisMemory(), new AutoConfirm(true)) { UseLocalIntents = false };

        var chunks = new List<string>();
        await foreach (var c in jarvis.AskStreamAsync("fammi partire quel programma per parlare con gli amici, Discord")) chunks.Add(c);

        Assert.Equal(new[] { "discord" }, host.Apps.Launched);                // arguments were complete
        var answer = string.Concat(chunks);
        Assert.Contains("Discord è aperto.", answer);
        Assert.DoesNotContain("think", answer);                              // reasoning never reaches the voice
        Assert.Equal(2, handler.Bodies.Count);                               // tool result was sent back for the final answer
        var second = handler.Bodies[1]["messages"]!.AsArray();
        Assert.Contains(second, m => m!["role"]!.ToString() == "assistant" && m["tool_calls"] is not null);
        Assert.Contains(second, m => m!["role"]!.ToString() == "tool" && m["content"]!.ToString().Contains("succeeded"));
        Assert.EndsWith("/no_think", handler.Bodies[0]["messages"]![0]!["content"]!.ToString());
    }

    [Fact]
    public async Task History_stays_consistent_for_the_next_turn()
    {
        var host = new TestHost();
        var handler = new SseHandler(FragmentedLaunch, FinalAnswer, FinalAnswer);
        var llm = new OpenAiCompatibleClient(() => new LlmSettings("http://localhost/v1", null, "m", Array.Empty<string>(), TimeSpan.FromSeconds(5)), handler);
        var jarvis = new JarvisAssistant(host.Engine, llm, new JarvisMemory(), new AutoConfirm(true)) { UseLocalIntents = false };
        await jarvis.AskAsync("primo");
        await jarvis.AskAsync("secondo");
        var third = handler.Bodies[2]["messages"]!.AsArray().Select(m => m!.AsObject()).ToList();
        // Every tool message follows an assistant message that declares its call.
        for (var i = 0; i < third.Count; i++)
            if (third[i]["role"]!.ToString() == "tool")
                Assert.Contains(third.Take(i), m => m["tool_calls"] is JsonArray a && a.Any(c => c!["id"]!.ToString() == third[i]["tool_call_id"]!.ToString()));
    }

    [Fact]
    public async Task Common_argument_mistakes_are_repaired()
    {
        var host = new TestHost();
        var llm = new ScriptedLlm().Call(("launch_application", """{"name":"discord"}"""), ("set_system_volume", """{"level":"40"}""")).Say("Fatto.");
        var jarvis = new JarvisAssistant(host.Engine, llm, new JarvisMemory(), new AutoConfirm(true)) { UseLocalIntents = false };
        await jarvis.AskAsync("fai quella cosa");
        Assert.Contains("discord", host.Apps.Launched);
        Assert.Equal(40, host.Audio.Volume);
        Assert.Contains(llm.Calls[1], m => m["role"]!.ToString() == "tool" && m["content"]!.ToString().Contains("renamed"));
    }

    [Fact]
    public async Task Unknown_tools_get_suggestions_and_repeated_failures_stop()
    {
        var host = new TestHost();
        var llm = new ScriptedLlm()
            .Call(("open_app", """{"application":"chrome"}"""))
            .Call(("launch_application", """{"application":"zzz"}"""))
            .Call(("launch_application", """{"application":"zzz"}"""))
            .Call(("launch_application", """{"application":"zzz"}"""))
            .Say("Non ci riesco.");
        var jarvis = new JarvisAssistant(host.Engine, llm, new JarvisMemory(), new AutoConfirm(true)) { UseLocalIntents = false };
        await jarvis.AskAsync("fai una cosa");
        var tools = llm.Calls.SelectMany(c => c).Where(m => m["role"]!.ToString() == "tool").Select(m => m["content"]!.ToString()).ToList();
        Assert.Contains(tools, t => t.Contains("Did you mean") && t.Contains("launch_application"));
        Assert.Contains(tools, t => t.Contains("already failed twice"));
    }

    [Fact]
    public void Only_relevant_tools_are_offered_to_the_model()
    {
        var host = new TestHost();
        var all = ToolCatalog.Build(host.Engine.GetDescriptors());
        var chosen = ToolSelector.Select(all, "apri chrome", Array.Empty<string>());
        Assert.True(chosen.Count < all.Count);
        Assert.Contains(chosen, t => t.Name == "launch_application");
        Assert.DoesNotContain(chosen, t => t.Name.StartsWith("git_"));
        Assert.Contains(ToolSelector.Select(all, "fai un commit nel repository", Array.Empty<string>()), t => t.Category == "git");
    }

    private sealed class CountingHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<string> Models { get; } = new();
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            Models.Add(JsonNode.Parse(await r.Content!.ReadAsStringAsync(ct))!["model"]!.ToString());
            return respond(r);
        }
    }

    private const string Exhausted = """{"error":{"message":"All models exhausted: 78 routes checked (31 rate-limited or on cooldown, 47 model lacks tool-calling). Add more API keys or wait for rate limits to reset. Soonest reset ~38s. 367 models skipped: no key configured for their platform"}}""";

    [Fact]
    public async Task Exhausted_free_models_are_not_retried_and_are_explained_in_italian()
    {
        var handler = new CountingHandler(_ => new HttpResponseMessage(HttpStatusCode.TooManyRequests) { Content = new StringContent(Exhausted) });
        var llm = new OpenAiCompatibleClient(() => new LlmSettings("http://localhost/v1", null, "auto", new[] { "auto:fast" }, TimeSpan.FromSeconds(5)), handler);
        var host = new TestHost();
        var jarvis = new JarvisAssistant(host.Engine, llm, new JarvisMemory(), new AutoConfirm(true));

        var sw = Stopwatch.StartNew();
        var answer = await jarvis.AskAsync("raccontami una barzelletta");
        sw.Stop();
        Assert.Equal(new[] { "auto", "auto:fast" }, handler.Models);          // one request per model, no retry
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(2), $"{sw.Elapsed.TotalMilliseconds} ms");
        Assert.Contains("FreeLLMAPI", answer);
        Assert.Contains("38 secondi", answer);
        Assert.DoesNotContain("routes checked", answer);                       // no technical English read aloud

        // During the cooldown the endpoint is not called again; local commands still work.
        var again = await jarvis.AskAsync("raccontami un'altra barzelletta");
        Assert.Equal(2, handler.Models.Count);
        Assert.Contains("secondi", again);
        Assert.Matches(@"\d{1,2}:\d{2}", await jarvis.AskAsync("che ore sono"));
    }

    private const string NoKey = """{"error":{"message":"No candidate model has a configured, usable provider key. Add provider API keys in the dashboard. All models exhausted: 1 route checked (1 no usable key configured). Add more API keys or wait for rate limits to reset. Soonest reset ~31s"}}""";

    [Fact]
    public async Task Missing_provider_key_is_not_retried_and_is_explained_in_italian()
    {
        var handler = new CountingHandler(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) { Content = new StringContent(NoKey) });
        var llm = new OpenAiCompatibleClient(() => new LlmSettings("http://localhost/v1", null, "some-model", Array.Empty<string>(), TimeSpan.FromSeconds(5)), handler);
        var jarvis = new JarvisAssistant(new TestHost().Engine, llm, new JarvisMemory(), new AutoConfirm(true));

        var answer = await jarvis.AskAsync("raccontami una barzelletta");
        Assert.Single(handler.Models);                                          // no retry on the same model
        Assert.Contains("chiave", answer);
        Assert.Contains("some-model", answer);
        Assert.DoesNotContain("route checked", answer);

        var again = await jarvis.AskAsync("raccontami un'altra barzelletta");   // during the cooldown: same advice, no call
        Assert.Single(handler.Models);
        Assert.Contains("chiave", again);
    }

    [Fact]
    public void Assistant_tool_call_turns_never_send_null_content()
    {
        var messages = new List<JsonObject>
        {
            new() { ["role"] = "user", ["content"] = "scrivi a Marco su WhatsApp" },
            new() { ["role"] = "assistant", ["content"] = null, ["tool_calls"] = new JsonArray() },
            new() { ["role"] = "assistant", ["tool_calls"] = new JsonArray() },
        };
        var prepared = OpenAiCompatibleClient.PrepareMessages(LlmSettings.Default, "lfm2:1.2b", messages).ToList();
        Assert.All(prepared, m => Assert.Equal(System.Text.Json.JsonValueKind.String, m["content"]!.GetValueKind()));
        Assert.Equal("", prepared[1]["content"]!.GetValue<string>());
        Assert.Null(messages[1]["content"]);                                       // the history itself is not changed
    }

    [Fact]
    public void Text_tool_calls_from_small_models_are_recognized()
    {
        var reply = OpenAiCompatibleClient.Parse("""{"choices":[{"message":{"role":"assistant","content":"<tool_call>{\"name\":\"launch_application\",\"arguments\":{\"application\":\"chrome\"}}</tool_call>"}}]}""", "m", null);
        Assert.Equal("launch_application", reply.ToolCalls.Single().Name);
        Assert.Contains("chrome", reply.ToolCalls[0].Arguments);
        Assert.Null(reply.Content);
    }

    [Fact]
    public void Think_blocks_split_across_deltas_are_removed()
    {
        var f = new ThinkFilter();
        var output = string.Concat(new[] { "Ciao <thi", "nk>ragiono", " ancora</th", "ink>sono qui", "." }.Select(f.Push)) + f.Flush();
        Assert.Equal("Ciao sono qui.", output);
    }
}

public class AppDiscoveryLogicTests
{
    [Fact]
    public void Store_app_beats_the_builtin_uri_and_italian_names_resolve()
    {
        var apps = new FakeApps();
        apps.Installed.Add(new AppEntry("whatsapp", "WhatsApp", @"shell:AppsFolder\5319275A.WhatsAppDesktop_cv1g1gvanyjgm!App", Source: "store"));
        apps.Installed.Add(new AppEntry("kicad80", "KiCad 8.0", @"C:\menu\KiCad 8.0.lnk", Source: "startmenu"));
        var catalog = new AppCatalog(apps);
        Assert.Equal("store", catalog.Resolve("WhatsApp", new JsonObject())!.Source);
        Assert.Equal("notepad", catalog.Resolve("blocco note", new JsonObject())!.Id);
        Assert.Equal("KiCad 8.0", catalog.Resolve("kicad", new JsonObject())!.Name);
        Assert.Equal("discord", catalog.Resolve("discorde", new JsonObject())!.Id);   // misheard
        Assert.Null(catalog.Resolve("qwertyuiop", new JsonObject()));
    }

    [Fact]
    public void A_browser_tab_is_not_mistaken_for_the_app()
    {
        var windows = new FakeWindows();
        windows.Add("chrome", "WhatsApp Web - Google Chrome");
        var launcher = new AppLauncher(new FakeApps(), windows, new AppCatalog(new FakeApps()), new LaunchTracker());
        Assert.Null(launcher.FindWindow(null, "whatsapp"));
        windows.Add("WhatsApp", "WhatsApp");
        Assert.Equal("WhatsApp", launcher.FindWindow(null, "whatsapp")!.ProcessName);
    }

    [Fact]
    public async Task Launch_waits_for_the_window_before_reporting_success()
    {
        var windows = new FakeWindows();
        var apps = new FakeApps();
        apps.OnLaunch = _ => Task.Delay(400).ContinueWith(_ => windows.Add("Spotify", "Spotify Premium"));
        var launcher = new AppLauncher(apps, windows, new AppCatalog(apps), new LaunchTracker()) { PollInterval = TimeSpan.FromMilliseconds(50) };
        var outcome = await launcher.OpenAsync("spotify", new JsonObject(), default);
        Assert.Equal(LaunchState.Launched, outcome.State);
        Assert.Equal("Spotify Premium", outcome.Window!.Title);

        var silent = new AppLauncher(new FakeApps(), new FakeWindows(), new AppCatalog(new FakeApps()), new LaunchTracker()) { VerifyTimeout = TimeSpan.FromMilliseconds(200), PollInterval = TimeSpan.FromMilliseconds(50) };
        Assert.Equal(LaunchState.Unverified, (await silent.OpenAsync("steam", new JsonObject(), default)).State);
    }
}

public class WebToolTests
{
    private sealed class StaticHandler(HttpStatusCode code, string body) : HttpMessageHandler
    {
        public int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct) { Calls++; return Task.FromResult(new HttpResponseMessage(code) { Content = new StringContent(body) }); }
    }

    [Fact]
    public async Task Duckduckgo_challenge_is_an_error_and_bing_takes_over()
    {
        var ddg = new DuckDuckGoSearch(new StaticHandler(HttpStatusCode.Accepted, "<html><div class=\"anomaly-modal\"></div></html>"));
        await Assert.ThrowsAsync<SearchBlockedException>(() => ddg.SearchAsync("kicad", 5, default));

        var target = Convert.ToBase64String(Encoding.UTF8.GetBytes("https://www.kicad.org/")).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var bingHtml = $"""<ol><li class="b_algo"><h2><a href="https://www.bing.com/ck/a?!&amp;p=x&amp;u=a1{target}&amp;ntb=1">KiCad <strong>EDA</strong></a></h2><p>Schematic capture and PCB design.</p></li></ol>""";
        var search = new FallbackWebSearch(ddg, new BingSearch(new StaticHandler(HttpStatusCode.OK, bingHtml)));
        var results = await search.SearchAsync("kicad", 5, default);
        Assert.Equal("https://www.kicad.org/", results.Single().Url);
        Assert.Equal("KiCad EDA", results[0].Title);
        Assert.Equal("Schematic capture and PCB design.", results[0].Snippet);
        Assert.Equal("Bing", search.LastEngine);
    }

    [Fact]
    public async Task Search_results_can_be_opened_by_number_or_domain()
    {
        var host = new TestHost(webSearch: new FakeSearch());
        var res = await host.Run("web.search", O(("query", "Arduino IDE")));
        Assert.True(res.IsSuccess, res.Message);
        Assert.Empty(host.Shell.Opened);                                         // search_web only reads
        Assert.True((await host.Run("web.open_result", O(("n", 2)))).IsSuccess);
        Assert.Equal("https://docs.arduino.cc/software/ide-v2", host.Shell.Opened.Last());
        Assert.Equal("https://docs.arduino.cc/software/ide-v2", WebPlugin.Best(new[] { new SearchResult("Wiki", "https://it.wikipedia.org/wiki/Arduino"), new SearchResult("Docs", "https://docs.arduino.cc/software/ide-v2") }, "arduino").Url);
    }

    [Fact]
    public async Task Local_network_pages_cannot_be_read()
    {
        var reader = new HttpPageReader(new StaticHandler(HttpStatusCode.OK, "<html></html>")) { Resolve = (_, _) => Task.FromResult(new[] { IPAddress.Parse("192.168.1.1") }) };
        await Assert.ThrowsAsync<InvalidOperationException>(() => reader.ReadAsync(new Uri("http://router.example/"), 1000, default));
        await Assert.ThrowsAsync<InvalidOperationException>(() => reader.ReadAsync(new Uri("http://127.0.0.1:5287/api/v1/info"), 1000, default));
        var (title, text) = HttpPageReader.Extract("<html><head><title>KiCad</title><script>evil()</script></head><body><nav>menu</nav><main><p>KiCad is a free software suite for electronic design automation.</p></main></body></html>");
        Assert.Equal("KiCad", title);
        Assert.Contains("electronic design automation", text);
        Assert.DoesNotContain("evil", text);
    }
}

public class PersonalityTests
{
    [Fact]
    public void Thirty_wake_ups_are_varied_and_never_repeat_back_to_back()
    {
        var composer = new ResponseComposer(new Random(7), () => new DateTimeOffset(2026, 11, 25, 10, 0, 0, TimeSpan.Zero));
        var lines = Enumerable.Range(0, 30).Select(_ => composer.Say(Situation.Wake)).ToList();
        for (var i = 1; i < lines.Count; i++) Assert.NotEqual(lines[i - 1], lines[i]);
        for (var i = 2; i < lines.Count; i++) Assert.NotEqual(lines[i - 2], lines[i]);
        Assert.True(lines.Distinct().Count() >= 18, $"only {lines.Distinct().Count()} distinct lines");
        Assert.DoesNotContain(lines, l => l.StartsWith("Buonasera"));                // 10 a.m.
    }

    [Fact]
    public void Context_decides_what_is_said_randomness_only_how()
    {
        var composer = new ResponseComposer(new Random(3));
        for (var i = 0; i < 40; i++)
        {
            var failure = composer.Say(Situation.AppNotFound, Slots.Of(("app", "KiCad")));
            Assert.Contains("KiCad", failure);
            Assert.DoesNotMatch("(?i)è pronto|ho aperto|avviato correttamente", failure);
            var opened = composer.Say(Situation.AppOpened, Slots.Of(("app", "Chrome")));
            Assert.Contains("Chrome", opened);
            var ask = composer.Say(Situation.AskMessage, Slots.Of(("contact", "Marco")));
            Assert.Contains("Marco", ask);
            Assert.EndsWith("?", ask);
        }
    }

    [Fact]
    public void Mixed_session_of_thirty_interactions_has_no_close_repetitions_and_is_fast()
    {
        var composer = new ResponseComposer(new Random(11)) { Irony = 30 };
        var script = new (Situation S, Slots Slots)[]
        {
            (Situation.Wake, new()), (Situation.AppOpened, Slots.Of(("app", "Chrome"))), (Situation.SearchStarted, Slots.Of(("query", "ESP32"), ("engine", "Google"))),
            (Situation.Thanks, new()), (Situation.VolumeSet, Slots.Of(("level", "30"))), (Situation.Failure, Slots.Of(("reason", "Spotify non è aperto"))),
        };
        var sw = Stopwatch.StartNew();
        var history = new List<string>();
        for (var round = 0; round < 5; round++)
            foreach (var (s, slots) in script) history.Add(composer.Say(s, slots));
        sw.Stop();
        Assert.Equal(30, history.Count);
        foreach (var group in history.Select((l, i) => (l, i)).GroupBy(x => x.l))
        {
            var positions = group.Select(x => x.i).ToList();
            for (var k = 1; k < positions.Count; k++) Assert.True(positions[k] - positions[k - 1] > 6, $"'{group.Key}' repeated too soon");
        }
        Assert.All(history.Where((_, i) => i % 6 == 5), l => Assert.Contains("Spotify non è aperto", l));
        Assert.True(sw.Elapsed.TotalMilliseconds < 200, $"{sw.Elapsed.TotalMilliseconds} ms for 30 lines");
    }

    [Fact]
    public async Task Thirty_real_turns_through_the_assistant_vary_and_stay_correct()
    {
        var windows = new FakeWindows();
        var host = new TestHost(webSearch: new FakeSearch(), windows: windows, input: new FakeInput(windows));
        host.Apps.OnLaunch = app => windows.Add(app.ProcessName ?? app.Name, app.Name);
        var jarvis = new JarvisAssistant(host.Engine, new ScriptedLlm(), new JarvisMemory(), new AutoConfirm(true), composer: new ResponseComposer(new Random(21)));
        var requests = new[] { "grazie", "apri Chrome", "metti il volume al 40", "grazie", "apri Chrome", "alza il volume" };
        var answers = new List<(string Request, string Answer)>();
        var sw = Stopwatch.StartNew();
        for (var i = 0; i < 30; i++) { var r = requests[i % requests.Length]; answers.Add((r, await jarvis.AskAsync(r))); }
        sw.Stop();
        foreach (var group in answers.GroupBy(a => a.Request))
        {
            var list = group.Select(a => a.Answer).ToList();
            for (var k = 1; k < list.Count; k++) Assert.NotEqual(list[k - 1], list[k]);   // same request, different wording
            Assert.True(list.Distinct().Count() >= Math.Min(4, list.Count), $"{group.Key}: {string.Join(" | ", list.Distinct())}");
        }
        Assert.All(answers.Where(a => a.Request == "apri Chrome"), a => Assert.Contains("Chrome", a.Answer));
        Assert.All(answers.Where(a => a.Request == "metti il volume al 40"), a => Assert.Contains("40", a.Answer));
        Assert.Equal(50, host.Audio.Volume);                                             // each "alza" after "40" → 50
        Assert.All(answers.Where(a => a.Request == "alza il volume"), a => Assert.Contains("50", a.Answer));
        Assert.True(sw.Elapsed.TotalSeconds < 3, $"30 local turns took {sw.Elapsed.TotalMilliseconds} ms");
    }

    [Fact]
    public void Formal_requests_get_no_casual_or_ironic_lines()
    {
        var composer = new ResponseComposer(new Random(5), () => new DateTimeOffset(2026, 11, 25, 2, 0, 0, TimeSpan.Zero)) { Irony = 50 };
        for (var i = 0; i < 30; i++)
        {
            var l = composer.Say(Situation.Wake, tone: Tone.Formal);
            Assert.DoesNotContain("Ancora sveglio", l);
            Assert.DoesNotContain("Lavoro notturno", l);
        }
        Assert.Equal(Tone.Formal, IntentRouter.DetectTone("Potrebbe cortesemente aprire Chrome?"));
    }
}

public class VoiceIntelligenceTests
{
    [Theory]
    [InlineData("Jarvis, wake up.")]
    [InlineData("Jarvis wake up")]
    [InlineData("Jarvis, svegliati.")]
    [InlineData("Jarvis svegliati")]
    [InlineData("Ehi Jarvis.")]
    [InlineData("Hey Jarvis")]
    [InlineData("Giarvis svegliati")]
    [InlineData("Jarvis svegliatti")]
    [InlineData("jarvys, wake up")]
    public void All_wake_variants_are_recognized(string text)
    {
        Assert.True(VoiceCommands.MatchWake(text), text);
        Assert.Equal(VoiceCommand.Wake, VoiceCommands.Classify(text));
    }

    [Theory]
    [InlineData("Jarvis, ho visto un video sullo sveglia")]
    [InlineData("Jarvis")]
    [InlineData("svegliati")]
    [InlineData("apri Jarvis e svegliati presto domani mattina")]
    public void Sentences_that_only_mention_jarvis_do_not_wake_it(string text) => Assert.False(VoiceCommands.MatchWake(text), text);

    [Theory]
    [InlineData("Jarvis, basta.", VoiceCommand.Stop)]
    [InlineData("Jarvis fermati", VoiceCommand.Stop)]
    [InlineData("Jarvis stop", VoiceCommand.Stop)]
    [InlineData("Aspetta.", VoiceCommand.Stop)]
    [InlineData("Interrompi", VoiceCommand.Stop)]
    public void Stop_phrases_interrupt(string text, VoiceCommand expected) => Assert.Equal(expected, VoiceCommands.Classify(text));

    [Fact]
    public void Wake_grammar_contains_every_requested_phrase()
    {
        foreach (var p in new[] { "jarvis wake up", "jarvis svegliati", "ehi jarvis", "hey jarvis", "jarvis basta", "jarvis fermati", "jarvis stop", "jarvis aspetta", "jarvis interrompi" })
            Assert.True(VoiceCommands.Phrases.ContainsKey(p), p);
    }

    [Theory]
    [InlineData("Confermo.", true)]
    [InlineData("Sì, invialo", true)]
    [InlineData("no, annulla", false)]
    [InlineData("aspetta", false)]
    [InlineData("mah forse", null)]
    public void Spoken_confirmations_are_classified(string text, bool? expected) => Assert.Equal(expected, VoiceCommands.ClassifyConfirmation(text));

    [Fact]
    public void Streamed_text_is_cut_into_speakable_sentences()
    {
        var s = new SentenceStream();
        var out1 = new List<string>();
        foreach (var d in new[] { "Ho trovato la versione 3.5 di KiCad su www.kicad", ".org, es. per Windows. Vuoi", " che la apra? Ok" }) out1.AddRange(s.Push(d));
        out1.AddRange(s.Flush());
        Assert.Equal(new[] { "Ho trovato la versione 3.5 di KiCad su www.kicad.org, es. per Windows.", "Vuoi che la apra?", "Ok" }, out1);
    }

    [Fact]
    public void Text_is_prepared_for_italian_voices()
    {
        var t = SpeechText.Prepare("**Fatto!** Ho aperto WhatsApp e cercato ESP32 su https://www.google.com/search?q=esp32 al 30% 😀");
        Assert.DoesNotContain("*", t);
        Assert.DoesNotContain("http", t);
        Assert.DoesNotContain("😀", t);
        Assert.Contains("Uotsàp", t);
        Assert.Contains("E S P trentadue", t);
        Assert.Contains("30 per cento", t);
        Assert.Contains("google.com", t);
        Assert.Equal("Ho aperto WhatsApp.", SpeechText.Prepare("Ho aperto WhatsApp.", phonetic: false));
    }

    private static byte[] Tone(int ms, short amplitude)
    {
        var n = 16 * ms;
        var b = new byte[n * 2];
        for (var i = 0; i < n; i++) { var v = (short)(amplitude * Math.Sin(2 * Math.PI * 300 * i / 16000.0)); b[2 * i] = (byte)v; b[2 * i + 1] = (byte)(v >> 8); }
        return b;
    }

    [Fact]
    public void A_request_started_over_jarvis_is_not_cut_short()
    {
        // After a barge-in the recorder starts "in speech": the user's voice must not become the noise floor.
        var vad = new VoiceActivityDetector { SilenceMs = 600 };
        vad.ForceSpeech(noiseFloor: 200);
        var ended = false;
        var speech = Tone(1500, 3000);
        for (var i = 0; i < speech.Length && !ended; i += 640) ended = vad.Feed(speech.AsSpan(i, 640)) == VadEvent.SpeechEnded;
        Assert.False(ended);                                   // 1.5 s of continued speech: still recording
        var quiet = Tone(800, 60);
        for (var i = 0; i < quiet.Length && !ended; i += 640) ended = vad.Feed(quiet.AsSpan(i, 640)) == VadEvent.SpeechEnded;
        Assert.True(ended);                                    // the pause ends it
    }

    private static IEnumerable<(double Mic, double Play)> Frames(int count, double mic, double play) => Enumerable.Repeat((mic, play), count);

    private static bool Run(BargeInDetector d, IEnumerable<(double Mic, double Play)> frames)
    {
        foreach (var (mic, play) in frames)
        {
            d.FeedPlayback(play);
            if (d.FeedMic(mic, 20)) return true;
        }
        return false;
    }

    [Fact]
    public void Own_voice_on_speakers_does_not_interrupt_but_the_user_does()
    {
        var d = new BargeInDetector();
        d.PlaybackStarted();
        // JARVIS at 6000 RMS, echo in the microphone ≈ 40% (speakers), with natural variation.
        var echo = Enumerable.Range(0, 150).Select(i => (Mic: 300 + 2400 * (0.8 + 0.4 * Math.Abs(Math.Sin(i * 0.7))), Play: 6000.0));
        Assert.False(Run(d, echo));
        // The user speaks loudly over it.
        Assert.True(Run(d, Frames(20, 12000, 6000)));
    }

    [Fact]
    public void With_headphones_normal_speech_interrupts_quickly()
    {
        var d = new BargeInDetector();
        d.PlaybackStarted();
        Assert.False(Run(d, Frames(20, 250, 6000)));               // no echo: microphone only hears the room
        var frames = 0;
        foreach (var f in Frames(30, 2500, 6000)) { frames++; d.FeedPlayback(f.Play); if (d.FeedMic(f.Mic, 20)) break; }
        Assert.InRange(frames * 20, 200, 400);                       // ~a quarter of a second
    }
}

public class HardwareHubTests
{
    private sealed class FlakyHardware : IHardwareMonitor
    {
        public int Calls;
        public Task<HardwareSnapshot> GetSnapshotAsync(CancellationToken ct) =>
            ++Calls == 1 ? throw new FormatException("nvidia-smi printed [N/A]") : new FakeHardware().GetSnapshotAsync(ct);
    }

    [Fact]
    public async Task A_failing_sample_does_not_stop_the_dashboard_stream()
    {
        var hardware = new FlakyHardware();
        using var hub = new PcControlCenter.Agent.Services.HardwareHub(hardware, new PcControlCenter.Platform.Windows.Info.SystemInfoProvider(),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<PcControlCenter.Agent.Services.HardwareHub>.Instance);
        var received = new TaskCompletionSource<JsonObject>(TaskCreationOptions.RunContinuationsAsynchronously);
        using (hub.Subscribe(TimeSpan.FromMilliseconds(50), TimeSpan.FromSeconds(5), (type, data) => { if (type == "hardware") received.TrySetResult(data); }))
        {
            var data = await received.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(37, data["cpu"]!["usage"]!["value"]!.GetValue<double>());
        }
        Assert.True(hardware.Calls >= 2);
        Assert.Equal(0, hub.Subscribers);
    }

    [Fact]
    public async Task Several_dashboards_share_one_sampler()
    {
        var hardware = new FlakyHardware { Calls = 1 };
        using var hub = new PcControlCenter.Agent.Services.HardwareHub(hardware, new PcControlCenter.Platform.Windows.Info.SystemInfoProvider(),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<PcControlCenter.Agent.Services.HardwareHub>.Instance);
        var a = 0; var b = 0;
        using (hub.Subscribe(TimeSpan.FromMilliseconds(100), TimeSpan.FromSeconds(5), (t, _) => { if (t == "hardware") Interlocked.Increment(ref a); }))
        using (hub.Subscribe(TimeSpan.FromMilliseconds(100), TimeSpan.FromSeconds(5), (t, _) => { if (t == "hardware") Interlocked.Increment(ref b); }))
            await Task.Delay(450);
        Assert.True(a >= 2 && b >= 2);
        Assert.InRange(hardware.Calls - 1, a - 1, a + 2);   // one sample per tick, not one per client
    }
}
