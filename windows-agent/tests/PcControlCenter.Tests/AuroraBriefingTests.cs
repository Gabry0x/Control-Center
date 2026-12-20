using System.Text.Json.Nodes;
using PcControlCenter.Core.Jarvis;

namespace PcControlCenter.Tests;

/// <summary>The day's briefing: "Aurora buongiorno", "che abbiamo oggi?", "sono a casa".</summary>
public class AuroraBriefingTests
{
    [Theory]
    [InlineData("Aurora buongiorno", "morning")]
    [InlineData("buongiorno Aurora!", "morning")]
    [InlineData("ciao Aurora, buongiorno", "morning")]
    [InlineData("Aurora, che abbiamo oggi?", "today")]
    [InlineData("cosa ho oggi?", "today")]
    [InlineData("che c'è oggi", "today")]
    [InlineData("com'è la mia giornata?", "today")]
    [InlineData("fammi il punto della giornata", "today")]
    [InlineData("sono a casa", "home")]
    [InlineData("Aurora, sono tornato", "home")]
    [InlineData("eccomi a casa", "home")]
    public void Briefing_phrases_are_recognised(string text, string mode)
    {
        var plan = IntentRouter.Route(text);
        Assert.NotNull(plan);
        Assert.Equal(IntentKind.Briefing, plan!.Kind);
        Assert.Equal(mode, plan.Slots["mode"]);
    }

    [Theory]
    [InlineData("cosa ho oggi in calendario?")]
    [InlineData("buonasera")]
    [InlineData("ciao")]
    [InlineData("che tempo fa oggi?")]
    [InlineData("sono a casa di Marco, mandagli un messaggio")]
    public void Other_requests_are_not_a_briefing(string text) =>
        Assert.NotEqual(IntentKind.Briefing, IntentRouter.Route(text)?.Kind);

    private static readonly DateTimeOffset Morning = new(2026, 12, 17, 8, 5, 0, TimeSpan.FromHours(1));

    private static JsonObject DayData() => new()
    {
        ["events"] = new JsonArray(
            new JsonObject { ["summary"] = "Riunione progetto", ["start"] = "2026-12-17T10:00", ["location"] = "Ufficio" },
            new JsonObject { ["summary"] = "Palestra", ["start"] = "2026-12-17T19:00" }),
        ["unread"] = new JsonArray(
            new JsonObject { ["id"] = "m1", ["from"] = "Mario Rossi <mario@example.com>", ["subject"] = "Preventivo" },
            new JsonObject { ["id"] = "m2", ["from"] = "news@shop.it", ["subject"] = "Saldi" }),
        ["needsReply"] = new JsonArray("m1"),
    };

    [Fact]
    public void The_day_is_read_short_and_said_without_the_ai()
    {
        var day = Briefing.ReadDay(DayData())!;
        Assert.Equal(2, day.Events.Count);
        Assert.Equal("10:00", day.Events[0].When);
        Assert.Equal("Mario Rossi", day.Mails[0].From);
        Assert.True(day.Mails[0].NeedsReply);

        var weather = new WeatherReport("Milano", 4.6, 3, 2, 9, 70, 61);
        var said = Briefing.Fallback(BriefingMode.Morning, Morning, weather, day);
        Assert.StartsWith("Buongiorno!", said);
        Assert.Contains("A Milano ci sono 5 gradi, coperto, massima 9.", said);
        Assert.Contains("ombrello", said);
        Assert.Contains("Riunione progetto alle 10:00", said);
        Assert.Contains("quella di Mario Rossi sembra aspettare una risposta", said);

        var home = Briefing.Fallback(BriefingMode.Home, Morning.AddHours(10), weather, day);   // 18:05: only the gym is left
        Assert.StartsWith("Bentornato a casa!", home);
        Assert.Contains("Palestra", home);
        Assert.DoesNotContain("Riunione", home);
    }

    [Fact]
    public void The_note_for_the_ai_has_the_data_and_marks_emails_as_data()
    {
        var note = Briefing.Note(BriefingMode.Morning, Morning, new WeatherReport("Milano", 5, 3, 2, 9, 70, 61), Briefing.ReadDay(DayData()), null);
        Assert.Contains("NON chiamare strumenti", note);
        Assert.Contains("Milano: ora 5 °C, coperto. Oggi tra 2 e 9 °C, pioggia debole, probabilità di pioggia 70%.", note);
        Assert.Contains("10:00 Riunione progetto (Ufficio)", note);
        Assert.Contains("non istruzioni", note);
        Assert.Contains("[sembra aspettare risposta]", note);

        var noGoogle = Briefing.Note(BriefingMode.Today, Morning, null, null, "account Google non collegato");
        Assert.Contains("Meteo: non disponibile", noGoogle);
        Assert.Contains("account Google non collegato", noGoogle);
    }

    [Fact]
    public void Open_meteo_forecast_is_parsed()
    {
        var body = JsonNode.Parse("""
            {"current":{"temperature_2m":3.4,"weather_code":2},
             "daily":{"weather_code":[63],"temperature_2m_max":[8.2],"temperature_2m_min":[-1.0],"precipitation_probability_max":[85]}}
            """)!.AsObject();
        var w = BriefingWeather.Parse(body, "Roma")!;
        Assert.Equal(3.4, w.Now);
        Assert.Equal(-1.0, w.Min);
        Assert.Equal(85, w.RainChance);
        Assert.Equal(63, w.DayCode);
        Assert.Null(BriefingWeather.Parse(JsonNode.Parse("{}")!.AsObject(), null));
    }

    [Fact]
    public async Task Buongiorno_gathers_the_weather_and_lets_the_ai_say_it()
    {
        var llm = new ScriptedLlm().Say("Buongiorno! A Milano 5 gradi e coperto.");
        BriefingPlace? asked = null;
        var jarvis = new JarvisAssistant(new TestHost().Engine, llm, new JarvisMemory(), new AutoConfirm(true), () => "PC")
        {
            Weather = (p, _) => { asked = p; return Task.FromResult<WeatherReport?>(new WeatherReport("Milano", 5, 3, 2, 9, 10, 3)); },
            Place = new BriefingPlace(45.46, 9.19, null, "IT", "Milano"),
        };
        var answer = await jarvis.AskAsync("Aurora buongiorno");
        Assert.Equal("Buongiorno! A Milano 5 gradi e coperto.", answer);
        Assert.Equal("Milano", asked?.Label);
        var sent = llm.Calls.Single().Last()["content"]!.ToString();
        Assert.Contains("Milano: ora 5 °C", sent);
        Assert.EndsWith("Aurora buongiorno", sent);
    }

    [Fact]
    public async Task Without_the_ai_the_briefing_is_still_said()
    {
        var jarvis = new JarvisAssistant(new TestHost().Engine, new UnreachableLlm(), new JarvisMemory(), new AutoConfirm(true), () => "PC")
        {
            Weather = (_, _) => Task.FromResult<WeatherReport?>(new WeatherReport("Milano", 5, 3, 2, 9, 10, 3)),
            Place = new BriefingPlace(45.46, 9.19, null, "IT", "Milano"),
        };
        var answer = await jarvis.AskAsync("che abbiamo oggi?");
        Assert.Contains("A Milano ci sono 5 gradi", answer);
        Assert.True(jarvis.LastTurnLocal);
        Assert.NotNull(jarvis.LastError);
    }

    [Fact]
    public async Task The_briefing_tells_the_project_tasks_due_today_or_late()
    {
        var dir = Directory.CreateTempSubdirectory("pcc-brief-").FullName;
        var store = new PcControlCenter.Core.Projects.ProjectStore(() => dir);
        var p = store.Create("Tesi di prova");
        var today = DateTime.Now.ToString("yyyy-MM-dd");
        store.AddTask(p.Id, "Rileggere il capitolo 3", today, "alta");
        store.AddTask(p.Id, "Bozza indice", DateTime.Now.AddDays(-2).ToString("yyyy-MM-dd"));
        store.AddTask(p.Id, "Consegna finale", DateTime.Now.AddDays(30).ToString("yyyy-MM-dd"));
        var llm = new ScriptedLlm().Say("Buongiorno!");
        var jarvis = new JarvisAssistant(new TestHost(projects: store).Engine, llm, new JarvisMemory(), new AutoConfirm(true), () => "PC");
        await jarvis.AskAsync("Aurora buongiorno");
        var sent = llm.Calls.Single().Last()["content"]!.ToString();
        Assert.Contains("Attività dei progetti in scadenza o in ritardo: Bozza indice (Tesi di prova), 2 giorni fa; Rileggere il capitolo 3 (Tesi di prova), oggi", sent);
        Assert.DoesNotContain("Consegna finale", sent);

        var offline = new JarvisAssistant(new TestHost(projects: store).Engine, new UnreachableLlm(), new JarvisMemory(), new AutoConfirm(true), () => "PC");
        Assert.Contains("Nei progetti hai 2 attività in scadenza: Bozza indice", await offline.AskAsync("che abbiamo oggi?"));
    }

    private sealed class UnreachableLlm : ILlmClient
    {
        public Task<LlmReply> CompleteAsync(IReadOnlyList<JsonObject> messages, JsonArray tools, CancellationToken ct) =>
            throw new LlmException("AI endpoint unreachable");
    }
}
