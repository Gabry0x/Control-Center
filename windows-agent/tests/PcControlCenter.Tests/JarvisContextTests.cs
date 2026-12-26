using System.Text.Json.Nodes;
using PcControlCenter.Core.Ai;
using PcControlCenter.Core.Jarvis;

namespace PcControlCenter.Tests;

/// <summary>What Aurora sends to the model: few tools, a compact prompt, old tool results not resent.</summary>
public class JarvisContextTests
{
    private static (JarvisAssistant Jarvis, ScriptedLlm Llm) Make()
    {
        var host = new TestHost(webSearch: new FakeSearch());
        var llm = new ScriptedLlm();
        return (new JarvisAssistant(host.Engine, llm, new JarvisMemory(), new AutoConfirm(true), () => "PC") { UseLocalIntents = false }, llm);
    }

    [Fact]
    public async Task A_plain_question_gets_few_tools_and_a_short_prompt()
    {
        var (jarvis, llm) = Make();
        llm.Say("ok");
        await jarvis.AskAsync("che tempo fa a Firenze domani?");
        Assert.True(llm.LastTools!.Count <= 10, $"{llm.LastTools.Count} tools");
        Assert.True(llm.LastTools.ToJsonString().Length < 6000, $"{llm.LastTools.ToJsonString().Length} chars of tools");
        var system = llm.Calls.Last()[0]["content"]!.ToString();
        Assert.True(system.Length < 2900, $"{system.Length} chars of system prompt"); // includes Aurora's personality (~1300)
        Assert.DoesNotContain("WhatsApp", system);                 // guidance only for the tools offered
        Assert.Contains("research_web", system);
    }

    [Fact]
    public async Task Topic_tools_come_with_the_request()
    {
        var (jarvis, llm) = Make();
        llm.Say("ok");
        await jarvis.AskAsync("scrivi su WhatsApp a Marco che arrivo");
        var names = llm.LastTools!.Select(t => t!["function"]!["name"]!.ToString()).ToList();
        Assert.Contains("whatsapp_send_message", names);
        Assert.Contains("WhatsApp", llm.Calls.Last()[0]["content"]!.ToString());
    }

    [Fact]
    public async Task Old_tool_results_are_not_resent()
    {
        var (jarvis, llm) = Make();
        var big = new string('x', 5000);
        llm.Call(("research_web", """{"query":"rtx 5080 prezzo"}""")).Say("Costa circa 1.199 euro secondo HDblog.");
        await jarvis.AskAsync("quanto costa la rtx 5080?");
        llm.Say("Prego.");
        await jarvis.AskAsync("grazie mille per l'informazione");
        llm.Say("Ok.");
        await jarvis.AskAsync("e adesso alza il volume");

        var third = llm.Calls.Last();
        Assert.DoesNotContain(third, m => m["role"]!.ToString() == "tool");                       // two exchanges ago: answer only
        Assert.Contains(third, m => m["role"]!.ToString() == "assistant" && m["content"]?.ToString() == "Costa circa 1.199 euro secondo HDblog.");
        Assert.Contains(third, m => m["role"]!.ToString() == "user" && m["content"]!.ToString().Contains("rtx 5080"));
        Assert.All(llm.Calls[2].Where(m => m["role"]!.ToString() == "tool"), m => Assert.True(m["content"]!.ToString().Length <= 601)); // previous exchange: short results
        _ = big;
    }

    [Fact]
    public async Task Only_the_last_exchanges_are_kept()
    {
        var (jarvis, llm) = Make();
        for (var i = 0; i < JarvisAssistant.HistoryTurns + 4; i++) { llm.Say($"risposta {i}"); await jarvis.AskAsync($"domanda numero {i}"); }
        var users = llm.Calls.Last().Count(m => m["role"]!.ToString() == "user");
        Assert.Equal(JarvisAssistant.HistoryTurns + 1, users);
    }
}
