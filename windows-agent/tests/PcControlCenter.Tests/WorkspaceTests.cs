using System.Text.Json.Nodes;
using PcControlCenter.Core.Actions;
using PcControlCenter.Core.Commands;
using PcControlCenter.Core.Platform;
using PcControlCenter.Core.Workspaces;
using static PcControlCenter.Tests.J;

namespace PcControlCenter.Tests;

/// <summary>Phase 4: ambienti (workspaces) — layout math, store, activation, capture, single-window placement.</summary>
public class WorkspaceTests
{
    private static readonly FakeDisplays Two = new();
    private static MonitorInfo Primary => Two.List[0];
    private static MonitorInfo Second => Two.List[1];

    private static (TestHost Host, FakeWindows Windows, FakeDisplays Displays) Make()
    {
        var windows = new FakeWindows();
        var displays = new FakeDisplays();
        var host = new TestHost(windows: windows, displays: displays);
        host.Apps.OnLaunch = app => windows.Add(app.ProcessName ?? app.Name, app.Name);
        return (host, windows, displays);
    }

    // ---- Layout --------------------------------------------------------------------------------

    [Fact]
    public void Spots_are_relative_to_the_work_area_and_round_trip()
    {
        var frame = new PixelRect(2560, 0, 960, 1040); // left half of the second monitor
        var spot = WindowLayout.ToSpot(frame, Second, WindowShowState.Normal);
        Assert.Equal(0, spot.X);
        Assert.Equal(0.5, spot.Width);
        Assert.Equal(1, spot.Height);
        Assert.Equal(frame, WindowLayout.ToFrame(spot, Second));
        // Same spot on a bigger monitor scales with it.
        Assert.Equal(new PixelRect(0, 0, 1280, 1392), WindowLayout.ToFrame(spot, Primary));
    }

    [Fact]
    public void Frames_stay_inside_the_monitor()
    {
        var f = WindowLayout.ToFrame(new WindowSpot(MonitorRef.Of(Second), 0.9, 0.9, 0.5, 0.5), Second);
        Assert.True(f.Right <= Second.WorkArea.Right && f.Bottom <= Second.WorkArea.Bottom);
    }

    [Fact]
    public void Saved_monitor_is_found_again_after_changes()
    {
        var saved = MonitorRef.Of(Second);
        Assert.Equal(Second, WindowLayout.Resolve(saved, Two.List));
        var renamed = Two.List.Select(m => m with { DeviceName = m.DeviceName + "X" }).ToList();
        Assert.Equal(renamed[1], WindowLayout.Resolve(saved, renamed)); // same size and position
        var resized = new List<MonitorInfo> { Primary, Second with { Bounds = new PixelRect(2560, 0, 2560, 1440) } };
        Assert.Equal(resized[1], WindowLayout.Resolve(saved, resized)); // same device
        Assert.Equal(Primary, WindowLayout.Resolve(saved, new List<MonitorInfo> { Primary })); // unplugged: primary
        Assert.Null(WindowLayout.Resolve(saved, new List<MonitorInfo>()));
    }

    [Fact]
    public void Named_positions()
    {
        Assert.Equal(new PixelRect(3520, 0, 960, 1040), WindowLayout.ToFrame(WindowLayout.Named("destra", Second)!, Second));
        Assert.Equal(WindowShowState.Maximized, WindowLayout.Named("schermo intero", Second)!.State);
        Assert.Null(WindowLayout.Named("di lato", Second));
    }

    // ---- Store ---------------------------------------------------------------------------------

    [Fact]
    public void Store_validates_saves_finds_and_clears()
    {
        var path = Path.Combine(Directory.CreateTempSubdirectory("pcc-amb-").FullName, "workspaces", "ambienti.json");
        var store = new AmbienteStore(path);
        Assert.Throws<ArgumentException>(() => store.Save(new Ambiente { Name = "Vuoto" }));
        Assert.Throws<ArgumentException>(() => store.Save(new Ambiente { Name = "", Apps = { new AmbienteApp { Application = "x" } } }));
        var saved = store.Save(new Ambiente { Name = "Lavoro elettronica", Apps = { new AmbienteApp { Application = "vscode" } } });
        Assert.Equal("lavoro-elettronica", saved.Id);
        Assert.Throws<ArgumentException>(() => store.Save(new Ambiente { Name = "LAVORO elettronica", Apps = { new AmbienteApp { Application = "x" } } }));
        store.Save(new Ambiente { Name = "Studio", Apps = { new AmbienteApp { Application = "notepad" } } });
        Assert.Equal(saved.Id, store.Find("l'ambiente lavoro")!.Id);
        Assert.Equal("studio", new AmbienteStore(path).Find("Studio")!.Id); // persisted
        Assert.True(store.Delete("studio"));
        Assert.False(store.Delete("studio"));
        store.Clear();
        Assert.Empty(new AmbienteStore(path).All);
    }

    // ---- Activate ------------------------------------------------------------------------------

    private static Ambiente Lavoro(string folder) => new()
    {
        Name = "Lavoro",
        CloseGroups = { "gaming" },
        Apps =
        {
            new AmbienteApp { Application = "vscode", Path = folder, Window = new WindowSpot(MonitorRef.Of(Primary), 0, 0, 1, 1, WindowShowState.Maximized) },
            new AmbienteApp { Application = "discord", Window = new WindowSpot(MonitorRef.Of(Second), 0, 0, 0.5, 1) },
        },
        Actions = { new ActionDefinition { Type = "audio.set_volume", Parameters = O(("level", 20)) } },
    };

    [Fact]
    public async Task Activation_closes_opens_places_and_runs_the_actions()
    {
        var (host, windows, displays) = Make();
        host.Apps.Processes.Add(new ProcessSnapshot(4242, "steam", 100_000_000, 1, null));
        var dir = Directory.CreateTempSubdirectory("pcc-proj-").FullName;
        host.Workspaces!.Store.Save(Lavoro(dir));

        var r = await host.Run("workspace.activate", O(("workspace", "lavoro")));
        Assert.True(r.IsSuccess, r.Message);
        Assert.Contains("steam", host.Apps.Closed);
        Assert.Contains(host.Apps.LaunchedEntries, e => e.Id == "vscode" && e.Arguments!.Contains(dir));
        Assert.Contains("discord", host.Apps.Launched);
        var code = windows.List().First(w => w.ProcessName == "Code");
        var discord = windows.List().First(w => w.ProcessName == "Discord");
        Assert.Contains(displays.Placed, p => p.Handle == code.Handle && p.State == WindowShowState.Maximized && p.Frame.X == 0);
        Assert.Contains(displays.Placed, p => p.Handle == discord.Handle && p.Frame == new PixelRect(2560, 0, 960, 1040));
        Assert.Equal(20, host.Audio.Volume);
        Assert.DoesNotContain("of", r.Message); // every step worked
        // Each step was audited under the same correlation id.
        Assert.Contains(host.Audit.Recent(100), e => e.ActionType == "application.launch" && e.Depth > 0);
    }

    [Fact]
    public async Task Ai_activation_asks_first_when_it_closes_apps()
    {
        var (host, _, _) = Make();
        host.Workspaces!.Store.Save(Lavoro(Directory.CreateTempSubdirectory("pcc-proj-").FullName));
        var r = await host.Run("workspace.activate", O(("workspace", "Lavoro")), ActionSource.Ai);
        Assert.Equal(ActionStatus.ConfirmationRequired, r.Status);
        Assert.Contains("chiude le app di gaming", r.Message);
        Assert.Empty(host.Apps.Launched);
    }

    [Fact]
    public async Task A_window_that_cannot_move_is_reported_not_hidden()
    {
        var (host, windows, displays) = Make();
        host.Apps.OnLaunch = app => { windows.Add(app.ProcessName ?? app.Name, app.Name); displays.Elevated.Add(windows.List().Last().Handle); };
        host.Workspaces!.Store.Save(new Ambiente { Name = "Chat", Apps = { new AmbienteApp { Application = "discord", Window = new WindowSpot(MonitorRef.Of(Second), 0, 0, 1, 1) } } });
        var r = await host.Run("workspace.activate", O(("workspace", "chat")));
        Assert.True(r.IsSuccess);
        Assert.Contains("1 of 2", r.Message);
        Assert.Contains("administrator", r.Message);
    }

    [Fact]
    public async Task Unknown_ambiente_lists_the_names()
    {
        var (host, _, _) = Make();
        host.Workspaces!.Store.Save(new Ambiente { Name = "Studio", Apps = { new AmbienteApp { Application = "notepad" } } });
        var r = await host.Run("workspace.activate", O(("workspace", "gaming")));
        Assert.False(r.IsSuccess);
        Assert.Contains("Studio", r.Message);
    }

    // ---- Capture -------------------------------------------------------------------------------

    [Fact]
    public async Task Capture_saves_apps_and_positions_but_never_titles()
    {
        var (host, windows, displays) = Make();
        windows.Add("Code", "segreto-progetto.kicad - Visual Studio Code");
        windows.Add("Discord", "Discord");
        windows.Add("explorer", "Documenti");
        var list = windows.List();
        displays.Frames[list[0].Handle] = new PixelRect(0, 0, 1280, 1392);
        displays.Frames[list[1].Handle] = new PixelRect(2560, 0, 960, 1040);

        var r = await host.Run("workspace.capture", O(("name", "Elettronica")));
        Assert.True(r.IsSuccess, r.Message);
        var a = host.Workspaces!.Store.Find("Elettronica")!;
        Assert.Equal(new[] { "discord", "vscode" }, a.Apps.Select(x => x.Application).OrderBy(x => x));
        Assert.Equal(Second.DeviceName, a.Apps.Single(x => x.Application == "discord").Window!.Monitor.DeviceName);
        var file = File.ReadAllText(Path.Combine(host.DataDir, "workspaces", "ambienti.json"));
        Assert.DoesNotContain("segreto", file);
        Assert.DoesNotContain("Documenti", file);
    }

    // ---- One window and monitors ---------------------------------------------------------------

    [Fact]
    public async Task Place_window_on_a_monitor_half()
    {
        var (host, windows, displays) = Make();
        windows.Add("Code", "Visual Studio Code");
        var r = await host.Run("window.place", O(("application", "code"), ("position", "destra"), ("monitor", 2)));
        Assert.True(r.IsSuccess, r.Message);
        Assert.Equal(new PixelRect(3520, 0, 960, 1040), displays.Placed.Single().Frame);
        Assert.False((await host.Run("window.place", O(("application", "code"), ("position", "destra"), ("monitor", 3)))).IsSuccess);
        var monitors = await host.Run("display.monitors");
        Assert.Equal(2, monitors.Data!.AsArray().Count);
        Assert.Equal(125, monitors.Data![0]!["scale"]!.GetValue<int>());
    }

    // ---- Command center ------------------------------------------------------------------------

    [Fact]
    public void Router_understands_ambiente_phrases()
    {
        var a = CommandRouter.Route("Attiva l'ambiente Lavoro")!.Single();
        Assert.Equal("activate_workspace", a.Tool);
        Assert.Equal("lavoro", a.Args["workspace"]!.ToString());
        Assert.Equal("save_workspace", CommandRouter.Route("salva le finestre come ambiente Studio")!.Single().Tool);
        var p = CommandRouter.Route("metti VS Code a sinistra sul monitor 2")!.Single();
        Assert.Equal("place_window", p.Tool);
        Assert.Equal("sinistra", p.Args["position"]!.ToString());
        Assert.Equal(2, p.Args["monitor"]!.GetValue<int>());
    }

    [Fact]
    public async Task Command_center_activates_an_ambiente_and_suggests_it()
    {
        var (host, _, _) = Make();
        host.Workspaces!.Store.Save(new Ambiente { Name = "Studio", Apps = { new AmbienteApp { Application = "discord" } } });
        var center = new CommandCenter(host.Engine, () => null, new CommandHistory(null));
        PcControlCenter.Plugins.Commands.CommandSuggestionSources.AddAll(center, host.Apps, () => new JsonObject(), host.Macros, host.Workspaces.Store);
        Assert.Contains(center.Suggest("attiva"), s => s.Category == "ambienti" && s.Title == "Studio");
        var plan = await center.PlanAsync("attiva l'ambiente studio");
        Assert.True(plan.CanRun);
        var run = await center.RunAsync(plan.Id);
        Assert.Equal(CommandRunStatus.Succeeded, run.Status);
        Assert.Contains("discord", host.Apps.Launched);
    }

    [Theory]
    [InlineData("Aurora, attiva l'ambiente lavoro", "activate_workspace")]
    [InlineData("salvami le finestre come ambiente studio", "save_workspace")]
    [InlineData("metti chrome a destra sul secondo monitor", "place_window")]
    [InlineData("apri le impostazioni del bluetooth", "open_windows_settings")]
    [InlineData("chiudimi tutti i giochi", "close_application_group")]
    [InlineData("esegui la macro serata", "run_macro")]
    public void Aurora_is_offered_the_module_tools_from_plain_words(string request, string tool)
    {
        var host = new TestHost();
        var all = PcControlCenter.Core.Ai.ToolCatalog.Build(host.Engine.GetDescriptors());
        Assert.Contains(PcControlCenter.Core.Jarvis.ToolSelector.Select(all, request, Array.Empty<string>()), t => t.Name == tool);
    }
}
