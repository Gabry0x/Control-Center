using System.Text.Json.Nodes;
using Microsoft.Extensions.Time.Testing;
using PcControlCenter.Core.Jarvis;

namespace PcControlCenter.Tests;

/// <summary>Fewer tokens per call: a prompt whose start never changes (Gemini caches it) and tools that fit a size budget.</summary>
public class AuroraTokenTests
{
    [Fact]
    public async Task The_prompt_starts_the_same_at_every_request_and_the_time_is_at_the_end()
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 17, 9, 0, 0, TimeSpan.Zero));
        var llm = new ScriptedLlm().Say("Miao.").Say("Bau.");
        var jarvis = new JarvisAssistant(new TestHost().Engine, llm, new JarvisMemory(), new AutoConfirm(true), () => "PC", time) { UseLocalIntents = false };
        await jarvis.AskAsync("che ne pensi dei gatti?");
        time.Advance(TimeSpan.FromMinutes(7));
        await jarvis.AskAsync("e dei cani cosa ne pensi?");

        var first = llm.Calls[0][0]["content"]!.ToString();
        var second = llm.Calls[1][0]["content"]!.ToString();
        var stable = first[..first.IndexOf("Adesso:", StringComparison.Ordinal)];
        Assert.True(stable.Length > 600, "the stable part should be most of the prompt");
        Assert.StartsWith(stable, second);
        Assert.DoesNotContain(":0", stable);   // no time of day before the end
        Assert.Contains("Adesso:", first[^200..]);
    }

    private static JsonObject Fat(string name, int chars) => new()
    {
        ["type"] = "function",
        ["function"] = new JsonObject
        {
            ["name"] = name,
            ["description"] = "Does the thing well. " + string.Join(" ", Enumerable.Repeat("More detail about when and how to use it.", chars / 40)),
            ["parameters"] = new JsonObject
            {
                ["type"] = "object",
                ["properties"] = new JsonObject
                {
                    ["mode"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("a", "b"), ["description"] = "Which mode to use; a is the default one and b is for long jobs that take a while." },
                },
            },
        },
    };

    [Fact]
    public void Big_tool_lists_are_shortened_biggest_first_keeping_names_and_parameters()
    {
        var tools = new JsonArray(Fat("small", 100), Fat("huge", 4000), Fat("big", 2500));
        var before = ToolBudget.Size(tools);
        ToolBudget.Fit(tools, 2500);
        Assert.True(ToolBudget.Size(tools) < before / 2);
        Assert.Equal("Does the thing well.", tools[1]!["function"]!["description"]!.ToString());
        Assert.Equal(2, tools[1]!["function"]!["parameters"]!["properties"]!["mode"]!["enum"]!.AsArray().Count);
        Assert.True(tools[1]!["function"]!["parameters"]!["properties"]!["mode"]!["description"]!.ToString().Length <= ToolBudget.ShortParameter + 1);
        Assert.Contains("More detail", tools[0]!["function"]!["description"]!.ToString());   // the small one did not need it

        var fits = new JsonArray(Fat("a", 100));
        var json = fits.ToJsonString();
        ToolBudget.Fit(fits);
        Assert.Equal(json, fits.ToJsonString());
    }

    [Theory]
    [InlineData("Plays music on Spotify. Use it for songs, artists and moods.", 160, "Plays music on Spotify. Use it for songs, artists and moods.")]
    [InlineData("Plays music on Spotify: use it for songs, artists and moods, also when the user only says a mood like relax.", 40, "Plays music on Spotify.")]
    [InlineData("aaaa bbbb cccc dddd eeee ffff gggg hhhh", 20, "aaaa bbbb cccc dddd…")]
    public void Descriptions_keep_their_first_sentence(string text, int max, string expected) =>
        Assert.Equal(expected, ToolBudget.Shorten(text, max));

    [Fact]
    public async Task A_request_with_many_tools_sends_less()
    {
        var llm = new ScriptedLlm().Say("ok");
        var jarvis = new JarvisAssistant(new TestHost().Engine, llm, new JarvisMemory(), new AutoConfirm(true), () => "PC") { UseLocalIntents = false };
        await jarvis.AskAsync("alza il volume di spotify e metti una playlist rilassante");
        Assert.True(ToolBudget.Size(llm.LastTools!) <= ToolBudget.MaxChars + 2500, $"tools: {ToolBudget.Size(llm.LastTools!)} chars");
    }
}
