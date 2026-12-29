using System.Text.Json.Nodes;
using PcControlCenter.Core.Jarvis;
using PcControlCenter.Plugins.SmartHome;

namespace PcControlCenter.Tests;

/// <summary>"Spegni il led" must cost no tokens; a home command that needs the AI must cost few.</summary>
public class HomeCommandsTests
{
    private sealed class Driver : ISmartDriver
    {
        public readonly Dictionary<string, bool> Power = new();
        public string Provider => Providers.MeRgbw;
        public Task<DeviceState> GetStateAsync(SmartDevice d, CancellationToken ct) => Task.FromResult(new DeviceState { Online = true, On = Power.GetValueOrDefault(d.Id) });
        public Task SetPowerAsync(SmartDevice d, bool on, CancellationToken ct) { Power[d.Id] = on; return Task.CompletedTask; }
        public Task SetBrightnessAsync(SmartDevice d, int percent, CancellationToken ct) => Task.CompletedTask;
        public Task SetColorAsync(SmartDevice d, Rgb color, CancellationToken ct) => Task.CompletedTask;
        public Task SetColorTempAsync(SmartDevice d, int kelvin, CancellationToken ct) => Task.CompletedTask;
        public Task<IReadOnlyList<DiscoveredDevice>> DiscoverAsync(TimeSpan window, CancellationToken ct) => Task.FromResult<IReadOnlyList<DiscoveredDevice>>(Array.Empty<DiscoveredDevice>());
    }

    private static (JarvisAssistant Jarvis, ScriptedLlm Llm, Driver Lights) Home(params (string Name, string? Room)[] lights)
    {
        var driver = new Driver();
        var svc = new SmartHomeService(new SmartDeviceStore(null), new InMemorySecretVault(), new ISmartDriver[] { driver });
        var i = 0;
        foreach (var (name, room) in lights)
            svc.Save(new SmartDeviceInput { Name = name, Provider = "mergbw", Host = "192.168.1.20", Mac = $"AA:BB:CC:DD:00:{++i:00}", Room = room });
        var llm = new ScriptedLlm();
        return (new JarvisAssistant(new TestHost(smartHome: svc).Engine, llm, new JarvisMemory(), new AutoConfirm(true), () => "PC"), llm, driver);
    }

    [Theory]
    [InlineData("spegni LED")]
    [InlineData("spegni il led")]
    [InlineData("spegni i led")]
    [InlineData("puoi spegnere il led")]
    [InlineData("mi spegneresti la luce?")]
    [InlineData("Aurora, spegni anche la striscia")]
    public async Task The_only_light_needs_no_name(string text)
    {
        var (jarvis, llm, lights) = Home(("MeRGBW 1A2B", null));
        await jarvis.AskAsync(text);
        Assert.Empty(llm.Calls);
        Assert.False(Assert.Single(lights.Power).Value);
    }

    [Theory]
    [InlineData("quella della camera", 1)]
    [InlineData("la seconda", 1)]
    [InlineData("tutte", 2)]
    public async Task With_more_lights_she_asks_which_without_the_ai(string answer, int switched)
    {
        var (jarvis, llm, lights) = Home(("MeRGBW 1A2B", "Salotto"), ("MeRGBW 3C4D", "Camera"));
        var question = await jarvis.AskAsync("accendi il led");
        Assert.Equal("Quale: MeRGBW 1A2B (Salotto), MeRGBW 3C4D (Camera) o tutte?", question);
        Assert.Empty(lights.Power);
        await jarvis.AskAsync(answer);
        Assert.Empty(llm.Calls);
        Assert.Equal(switched, lights.Power.Count);
    }

    [Fact]
    public async Task A_new_command_replaces_the_question()
    {
        var (jarvis, llm, lights) = Home(("A", null), ("B", null));
        await jarvis.AskAsync("accendi la luce");
        await jarvis.AskAsync("spegni tutte le luci");
        Assert.Empty(llm.Calls);
        Assert.All(lights.Power.Values, v => Assert.False(v));
    }

    [Fact]
    public async Task A_home_command_for_the_ai_carries_only_the_home_tools_and_the_names()
    {
        var (jarvis, llm, _) = Home(("MeRGBW 1A2B", "Camera"));
        llm.Say("Non la trovo.");
        await jarvis.AskAsync("accendi la luce del garage");
        var tools = llm.LastTools!.Select(t => t!["function"]!["name"]!.ToString()).ToList();
        Assert.Contains("set_smart_device_power", tools);
        Assert.DoesNotContain("spotify_play_music", tools);
        Assert.DoesNotContain("shutdown_pc", tools);
        Assert.Contains("MeRGBW 1A2B (luce, Camera)", llm.Calls[0][0]["content"]!.ToString());
    }

    [Theory]
    [InlineData("accendi la luce tra 10 minuti", false)]
    [InlineData("spegni le luci e apri Spotify", false)]
    [InlineData("spegni il pc", false)]
    [InlineData("colora di rosso il led", true)]
    [InlineData("metti il led rosso", true)]
    public void Only_pure_home_commands_are_narrowed(string text, bool home) => Assert.Equal(home, HomeCommands.IsHomeCommand(text));
}
