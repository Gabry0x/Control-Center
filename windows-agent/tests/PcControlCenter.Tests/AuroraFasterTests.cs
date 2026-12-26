using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using PcControlCenter.Core.Jarvis;
using PcControlCenter.Plugins.SmartHome;

namespace PcControlCenter.Tests;

/// <summary>
/// 2.10.3: the free backup asked in parallel when Gemini is slow to start, more requests answered on the PC, finer
/// request tiers, the first piece of a long answer spoken sooner.
/// </summary>
public class AuroraFasterTests
{
    private const string Sse = "data: {\"model\":\"MODEL\",\"choices\":[{\"delta\":{\"content\":\"ciao\"}}]}\n\n" +
                               "data: {\"choices\":[{\"delta\":{},\"finish_reason\":\"stop\"}]}\n\ndata: [DONE]\n\n";

    private static HttpResponseMessage Stream(string model) =>
        new(HttpStatusCode.OK) { Content = new StringContent(Sse.Replace("MODEL", model), Encoding.UTF8, "text/event-stream") };

    private static async Task<HttpResponseMessage> Hang(CancellationToken ct)
    {
        await Task.Delay(Timeout.Infinite, ct);
        throw new InvalidOperationException();
    }

    private static JsonObject[] Ask() => new[] { new JsonObject { ["role"] = "user", ["content"] = "ciao" } };

    private static LlmSettings Settings(TimeSpan? hedge) => LlmSettings.Default with
    {
        ApiKey = "AIza-test", FallbackModels = Array.Empty<string>(), Timeout = TimeSpan.FromSeconds(60), FirstTokenTimeout = TimeSpan.FromSeconds(20),
        Backup = LlmSettings.FreeLlmApiBackup("http://free.test/v1", "free-key", null, TimeSpan.FromSeconds(60)),
        HedgeAfter = hedge,
    };

    private static async Task<string> Collect(OpenAiCompatibleClient client)
    {
        var sb = new StringBuilder();
        await foreach (var c in client.CompleteStreamAsync(Ask(), new JsonArray(), default)) sb.Append(c.ContentDelta);
        return sb.ToString();
    }

    [Fact]
    public async Task A_slow_gemini_is_raced_by_the_free_backup_long_before_its_timeout()
    {
        var geminiCancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var client = new OpenAiCompatibleClient(() => Settings(TimeSpan.FromMilliseconds(200)), new Handler(async (req, ct) =>
        {
            if (req.RequestUri!.Host.Contains("googleapis"))
            {
                try { return await Hang(ct); }
                catch (OperationCanceledException) { geminiCancelled.TrySetResult(); throw; }
            }
            return Stream("groq/qwen");
        }));

        var sw = Stopwatch.StartNew();
        Assert.Equal("ciao", await Collect(client));
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(5), $"took {sw.Elapsed}");     // not the 20 s first-token timeout
        Assert.Equal("backup", client.LastEndpoint);
        Assert.True(client.LastHedged);
        Assert.Contains("in parallelo", client.LastFallback);
        Assert.Equal("groq/qwen", client.LastModel);
        await geminiCancelled.Task.WaitAsync(TimeSpan.FromSeconds(5));                  // the slow request is dropped
    }

    [Fact]
    public async Task A_fast_gemini_never_reaches_the_backup()
    {
        var backup = 0;
        var client = new OpenAiCompatibleClient(() => Settings(TimeSpan.FromSeconds(2)), new Handler((req, ct) =>
        {
            if (!req.RequestUri!.Host.Contains("googleapis")) Interlocked.Increment(ref backup);
            return Task.FromResult(Stream("gemini-flash-latest"));
        }));
        Assert.Equal("ciao", await Collect(client));
        Assert.Equal("primary", client.LastEndpoint);
        Assert.False(client.LastHedged);
        Assert.Equal(0, backup);
    }

    [Fact]
    public async Task Gemini_answering_first_after_the_backup_was_asked_wins_and_the_backup_is_cancelled()
    {
        var backupCancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var client = new OpenAiCompatibleClient(() => Settings(TimeSpan.FromMilliseconds(100)), new Handler(async (req, ct) =>
        {
            if (req.RequestUri!.Host.Contains("googleapis")) { await Task.Delay(400, ct); return Stream("gemini-flash-latest"); }
            try { return await Hang(ct); }
            catch (OperationCanceledException) { backupCancelled.TrySetResult(); throw; }
        }));
        Assert.Equal("ciao", await Collect(client));
        Assert.Equal("primary", client.LastEndpoint);
        Assert.True(client.LastHedged);
        await backupCancelled.Task.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task A_backup_failure_while_gemini_is_still_working_waits_for_gemini()
    {
        var client = new OpenAiCompatibleClient(() => Settings(TimeSpan.FromMilliseconds(50)) with
        {
            Backup = LlmSettings.FreeLlmApiBackup("http://free.test/v1", "free-key", null, TimeSpan.FromSeconds(60)) with { RouterBudget = TimeSpan.FromMilliseconds(100), RouterQuickBudget = TimeSpan.FromMilliseconds(100) },
        }, new Handler(async (req, ct) =>
        {
            if (req.RequestUri!.Host.Contains("googleapis")) { await Task.Delay(600, ct); return Stream("gemini-flash-latest"); }
            return new HttpResponseMessage(HttpStatusCode.BadGateway) { Content = new StringContent("""{"error":{"message":"All providers failed"}}""") };
        }));
        Assert.Equal("ciao", await Collect(client));
        Assert.Equal("primary", client.LastEndpoint);
    }

    [Fact]
    public async Task When_both_fail_both_real_errors_are_reported()
    {
        var client = new OpenAiCompatibleClient(() => Settings(TimeSpan.FromMilliseconds(50)) with
        {
            Backup = LlmSettings.FreeLlmApiBackup("http://free.test/v1", "free-key", null, TimeSpan.FromSeconds(60)) with { RouterBudget = TimeSpan.FromMilliseconds(100), RouterQuickBudget = TimeSpan.FromMilliseconds(100) },
        }, new Handler(async (req, ct) =>
        {
            if (req.RequestUri!.Host.Contains("googleapis"))
            {
                await Task.Delay(300, ct);
                return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) { Content = new StringContent("""{"error":{"code":503,"message":"high demand","status":"UNAVAILABLE"}}""") };
            }
            return new HttpResponseMessage(HttpStatusCode.BadGateway) { Content = new StringContent("""{"error":{"message":"All providers failed"}}""") };
        }));
        var e = await Assert.ThrowsAsync<BackupFailedException>(() => Collect(client));
        Assert.Equal(503, e.Primary.Status);
        Assert.NotNull(e.Backup);                       // the router's own summary of what it tried
    }

    [Fact]
    public async Task Without_the_option_the_backup_is_only_a_failover()
    {
        var backup = 0;
        var client = new OpenAiCompatibleClient(() => Settings(null), new Handler(async (req, ct) =>
        {
            if (!req.RequestUri!.Host.Contains("googleapis")) { Interlocked.Increment(ref backup); return Stream("x"); }
            await Task.Delay(500, ct);
            return Stream("gemini-flash-latest");
        }));
        Assert.Equal("ciao", await Collect(client));
        Assert.Equal(0, backup);
    }

    // ------------------------------------------------------------------ tiers

    [Theory]
    [InlineData("quanto fa 12 per 7?", AiTier.Quick)]
    [InlineData("come si dice farfalla in inglese", AiTier.Quick)]
    [InlineData("traduci questa email in inglese", AiTier.Normal)]
    [InlineData("riassumimi l'ultima email di Marco", AiTier.Normal)]
    [InlineData("calcola la resistenza per un led a 5 volt", AiTier.Deep)]
    public void Tiers_are_finer(string text, AiTier tier) => Assert.Equal(tier, JarvisAssistant.ChooseTier(text, topicTools: false));

    [Fact]
    public void A_long_dictated_message_is_not_a_hard_request()
    {
        var dictated = "scrivi a Marco che domani non riesco a venire alla riunione perché ho un esame, " + string.Concat(Enumerable.Repeat("e che ci sentiamo in settimana per recuperare tutto quanto, ", 5));
        Assert.True(dictated.Length > 280);
        Assert.Equal(AiTier.Normal, JarvisAssistant.ChooseTier(dictated, topicTools: false));
        Assert.Equal(AiTier.Deep, JarvisAssistant.ChooseTier("ho un problema: " + dictated, topicTools: false));
    }

    // ------------------------------------------------------------------ first piece of speech

    [Fact]
    public void A_long_first_sentence_is_spoken_from_its_last_pause()
    {
        var c = new SpeechChunker();
        Assert.Empty(c.Push("Certo, "));                                                         // too short to cut
        var first = c.Push("ho controllato il calendario di domani e la mattina sei libero, mentre il pomer");
        Assert.Equal(new[] { "Certo, ho controllato il calendario di domani e la mattina sei libero," }, first);
        var rest = c.Push("iggio hai due riunioni. Vuoi che ne sposti una, magari quella delle tre? ").Concat(c.Flush()).ToList();
        Assert.Equal(new[] { "mentre il pomeriggio hai due riunioni.", "Vuoi che ne sposti una, magari quella delle tre?" }, rest); // only the first piece is cut at a pause
    }

    // ------------------------------------------------------------------ more requests on the PC

    private sealed class Driver(string provider) : ISmartDriver
    {
        public readonly Dictionary<string, bool> Power = new();
        public readonly Dictionary<string, int> Level = new();
        public string Provider => provider;
        public Task<DeviceState> GetStateAsync(SmartDevice d, CancellationToken ct) => Task.FromResult(new DeviceState { Online = true, On = Power.GetValueOrDefault(d.Id) });
        public Task SetPowerAsync(SmartDevice d, bool on, CancellationToken ct) { Power[d.Id] = on; return Task.CompletedTask; }
        public Task SetBrightnessAsync(SmartDevice d, int percent, CancellationToken ct) { Level[d.Id] = percent; return Task.CompletedTask; }
        public Task SetColorAsync(SmartDevice d, Rgb color, CancellationToken ct) => Task.CompletedTask;
        public Task SetColorTempAsync(SmartDevice d, int kelvin, CancellationToken ct) => Task.CompletedTask;
        public Task<IReadOnlyList<DiscoveredDevice>> DiscoverAsync(TimeSpan window, CancellationToken ct) => Task.FromResult<IReadOnlyList<DiscoveredDevice>>(Array.Empty<DiscoveredDevice>());
    }

    private static (JarvisAssistant Jarvis, ScriptedLlm Llm, Driver Lights, Driver Plugs) Home()
    {
        var lights = new Driver(Providers.MagicHome);
        var plugs = new Driver(Providers.Tapo);
        var svc = new SmartHomeService(new SmartDeviceStore(null), new InMemorySecretVault(), new ISmartDriver[] { lights, plugs });
        svc.Save(new SmartDeviceInput { Name = "Striscia LED", Provider = "magichome", Host = "192.168.1.20", Room = "Camera" });
        svc.Save(new SmartDeviceInput { Name = "Lampada", Provider = "magichome", Host = "192.168.1.21", Room = "Salotto" });
        svc.Save(new SmartDeviceInput { Name = "Presa PC", Provider = "tapo", Kind = "plug", Host = "192.168.1.22", Room = "Camera" });
        var llm = new ScriptedLlm();
        return (new JarvisAssistant(new TestHost(smartHome: svc).Engine, llm, new JarvisMemory(), new AutoConfirm(true), () => "PC"), llm, lights, plugs);
    }

    [Theory]
    [InlineData("accendi la luce del salotto", "lampada", true)]
    [InlineData("Aurora, spegni la lampada del salotto", "lampada", false)]
    [InlineData("accendi la striscia led", "striscia-led", true)]
    [InlineData("spegni tutte le luci", "lampada", false)]
    [InlineData("accendi le luci", "striscia-led", true)]
    public async Task Lights_are_switched_on_the_pc(string text, string device, bool on)
    {
        var (jarvis, llm, lights, _) = Home();
        var answer = await jarvis.AskAsync(text);
        Assert.Empty(llm.Calls);
        Assert.True(jarvis.LastTurnLocal, answer);
        Assert.Equal(on, lights.Power[device]);
    }

    [Fact]
    public async Task Plugs_and_brightness_too()
    {
        var (jarvis, llm, lights, plugs) = Home();
        await jarvis.AskAsync("spegni la presa del pc");
        Assert.False(plugs.Power["presa-pc"]);
        var answer = await jarvis.AskAsync("metti la luce del salotto al 30%");
        Assert.Equal(30, lights.Level["lampada"]);
        Assert.Contains("30%", answer);
        Assert.Empty(llm.Calls);
    }

    [Fact]
    public async Task An_unknown_device_goes_to_the_ai_without_doing_anything()
    {
        var (jarvis, llm, lights, plugs) = Home();
        llm.Say("Non trovo una luce in garage: ho Striscia LED e Lampada. Quale accendo?");
        var answer = await jarvis.AskAsync("accendi la luce del garage");
        Assert.Single(llm.Calls);
        Assert.False(jarvis.LastTurnLocal);
        Assert.Contains("Quale", answer);
        Assert.Empty(lights.Power);
        Assert.Empty(plugs.Power);
        // The request reached the AI once, as the user said it.
        Assert.Single(llm.Calls[0], m => m["role"]?.ToString() == "user" && m["content"]?.ToString() == "accendi la luce del garage");
    }

    [Theory]
    [InlineData("accendi Spotify")]
    [InlineData("accendi la luce e metti un po' di musica")]
    [InlineData("accendi la luce tra 10 minuti")]
    public void Other_requests_are_not_taken_for_lights(string text) =>
        Assert.NotEqual(IntentKind.SmartPower, IntentRouter.Route(text)?.Kind);

    [Theory]
    [InlineData("che canzone è?")]
    [InlineData("cosa sta suonando")]
    [InlineData("chi canta questa canzone")]
    public void What_is_playing_is_asked_on_the_pc(string text) =>
        Assert.Equal(IntentKind.NowPlaying, IntentRouter.Route(text)?.Kind);

    private sealed class Handler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => send(request, cancellationToken);
    }
}

/// <summary>The voice engine (Python helper) and the cache of recurring sentences, with a stand-in for the edge-tts library.</summary>
public class EdgeVoiceEngineTests
{
    [Fact]
    public async Task Sentences_are_read_by_the_running_engine_and_short_ones_come_back_from_the_cache()
    {
        var fake = Directory.CreateTempSubdirectory("pcc-fake-edge-").FullName;
        await File.WriteAllTextAsync(Path.Combine(fake, "edge_tts.py"), """
            __version__ = "fake"
            class Communicate:
                def __init__(self, text, voice, rate="+0%", pitch="+0Hz", **kw):
                    self.text = text + "|" + voice + "|" + rate + "|" + pitch
                async def save(self, out):
                    with open(out, "wb") as f:
                        f.write(("MP3:" + self.text).encode("utf-8"))
            """);
        var previous = Environment.GetEnvironmentVariable("PYTHONPATH");
        Environment.SetEnvironmentVariable("PYTHONPATH", fake);
        var cache = Directory.CreateTempSubdirectory("pcc-voice-cache-").FullName;
        using var voice = new PcControlCenter.Agent.Services.EdgeVoiceService(cache);
        try
        {
            var first = await voice.SynthesizeAsync("Fatto, luce accesa.", "it-IT-ElsaNeural", "+8%", "-4Hz", default);
            if (first.Source == "cli") { Console.WriteLine("EDGE-TEST cli: " + voice.WorkerProblem); return; } // no Python on this machine: nothing to check here
            Assert.Equal("worker", first.Source);
            Assert.Equal("MP3:Fatto, luce accesa.|it-IT-ElsaNeural|+8%|-4Hz", Encoding.UTF8.GetString(first.Mp3));
            Assert.True(voice.WorkerRunning);

            var again = await voice.SynthesizeAsync("Fatto, luce accesa.", "it-IT-ElsaNeural", "+8%", "-4Hz", default);
            Assert.Equal("cache", again.Source);
            Assert.Equal(first.Mp3, again.Mp3);
            Assert.Equal("worker", (await voice.SynthesizeAsync("Fatto, luce accesa.", "it-IT-IsabellaNeural", "+8%", "-4Hz", default)).Source); // another voice

            // Several sentences at once (the phone downloads the next ones while one plays), all with accents intact.
            var many = await Task.WhenAll(Enumerable.Range(0, 5).Select(i => voice.SynthesizeAsync($"Frase numero {i}, è già pronta perché il motore è acceso. " + new string('x', 160), "it-IT-ElsaNeural", "+0%", "+0Hz", default)));
            Assert.All(many, c => Assert.Equal("worker", c.Source));                          // long sentences are not cached
            Assert.Contains("è già pronta perché", Encoding.UTF8.GetString(many[3].Mp3));
            Assert.Equal(1, voice.CacheHits);

            // After a restart of the agent the engine starts with the request, because a sentence was read lately.
            using var restarted = new PcControlCenter.Agent.Services.EdgeVoiceService(cache);
            restarted.Warm();
            for (var i = 0; i < 100 && !restarted.WorkerRunning; i++) await Task.Delay(100);
            Assert.True(restarted.WorkerRunning);
            // Not after a week without the neural voice.
            foreach (var f in Directory.GetFiles(cache, "*.mp3")) File.SetLastWriteTimeUtc(f, DateTime.UtcNow.AddDays(-8));
            using var unused = new PcControlCenter.Agent.Services.EdgeVoiceService(cache);
            unused.Warm();
            await Task.Delay(500);
            Assert.False(unused.WorkerRunning);
        }
        finally
        {
            Environment.SetEnvironmentVariable("PYTHONPATH", previous);
        }
    }
}
