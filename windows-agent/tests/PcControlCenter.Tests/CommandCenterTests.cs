using System.Text.Json.Nodes;
using PcControlCenter.Core.Actions;
using PcControlCenter.Core.Commands;
using PcControlCenter.Core.Jarvis;
using PcControlCenter.Core.Macros;
using PcControlCenter.Plugins.Applications;
using PcControlCenter.Plugins.Commands;
using PcControlCenter.Plugins.WindowsSettings;
using static PcControlCenter.Tests.J;

namespace PcControlCenter.Tests;

/// <summary>Phase 3: universal command center (local plans, AI plans that are only collected, run, history, suggestions).</summary>
public class CommandCenterTests
{
    /// <summary>A model that answers with fixed tool calls and records what it was asked; it never executes anything.</summary>
    private sealed class ScriptedLlm(Func<IReadOnlyList<JsonObject>, JsonArray, LlmReply> answer) : ILlmClient
    {
        public int Calls { get; private set; }
        public JsonArray? LastTools { get; private set; }
        public Task<LlmReply> CompleteAsync(IReadOnlyList<JsonObject> messages, JsonArray tools, CancellationToken ct)
        {
            Calls++;
            LastTools = tools;
            return Task.FromResult(answer(messages, tools));
        }
        public static LlmReply Reply(string? content, params (string Name, string Args)[] calls) =>
            new(content, calls.Select((c, i) => new LlmToolCall("c" + i, c.Name, c.Args)).ToList(), new JsonObject(), "fake", null);
    }

    private sealed class FailingLlm : ILlmClient
    {
        public Task<LlmReply> CompleteAsync(IReadOnlyList<JsonObject> messages, JsonArray tools, CancellationToken ct) =>
            throw new LlmException("quota", userMessage: "quota esaurita");
    }

    private static (TestHost Host, CommandCenter Center) Make(ILlmClient? llm = null, string? historyPath = null)
    {
        var host = new TestHost();
        var center = new CommandCenter(host.Engine, () => llm, new CommandHistory(historyPath));
        CommandSuggestionSources.AddAll(center, host.Apps, () => host.Plugins.GetConfiguration(ApplicationsPlugin.PluginId), host.Macros);
        return (host, center);
    }

    private static string Tool(LocalStep s) => s.Tool;

    // ---- Local router --------------------------------------------------------------------------

    [Fact]
    public void Router_splits_several_apps_and_carries_the_verb()
    {
        var steps = CommandRouter.Route("Apri Discord e Spotify")!;
        Assert.Equal(new[] { "launch_application", "launch_application" }, steps.Select(Tool));
        Assert.Equal(new[] { "discord", "spotify" }, steps.Select(s => s.Args["application"]!.ToString().ToLowerInvariant()));
    }

    [Fact]
    public void Router_understands_the_sample_commands_without_ai()
    {
        Assert.Equal("close_application_group", CommandRouter.Route("Chiudi tutto quello che riguarda il gaming")![0].Tool);
        Assert.Equal("gaming", CommandRouter.Route("Chiudi tutto quello che riguarda il gaming")![0].Args["group"]!.ToString());
        var ram = CommandRouter.Route("Mostrami quali programmi stanno consumando più RAM")!.Single();
        Assert.Equal("get_running_processes", ram.Tool);
        Assert.Equal("memory", ram.Args["sortBy"]!.ToString());
        Assert.Equal("cpu", CommandRouter.Route("quali processi usano più CPU")!.Single().Args["sortBy"]!.ToString());
        var file = CommandRouter.Route("Cercami il file della bolletta della luce")!.Single();
        Assert.Equal("search_files", file.Tool);
        Assert.Equal("della bolletta della luce", file.Args["query"]!.ToString());
        Assert.Equal("pdf", CommandRouter.Route("trova i pdf del contratto")!.Single().Args["kind"]!.ToString());
        var week = CommandRouter.Route("Cosa devo fare questa settimana?")!.Single();
        Assert.Equal(("project_agenda", 7), (week.Tool, (int)week.Args["days"]!));
        Assert.Equal(0, (int)CommandRouter.Route("che devo fare oggi")!.Single().Args["days"]!);
        Assert.Equal("project_agenda", CommandRouter.Route("scadenze dei progetti")!.Single().Tool);
        Assert.Equal("open_windows_settings", CommandRouter.Route("Apri le impostazioni Bluetooth")!.Single().Tool);
        Assert.Equal("run_macro", CommandRouter.Route("esegui la macro Serata film")!.Single().Tool);
        Assert.Equal("Serata film", CommandRouter.Route("esegui la macro Serata film")!.Single().Args["macro"]!.ToString(), ignoreCase: true);
        var path = CommandRouter.Route(@"Apri VS Code in C:\Progetti\Demo")!.Single();
        Assert.Equal("launch_application", path.Tool);
        Assert.Equal(@"C:\Progetti\Demo", path.Args["path"]!.ToString());
    }

    [Fact]
    public void Router_returns_null_when_unsure()
    {
        Assert.Null(CommandRouter.Route("prepara tutto per lavorare al progetto di elettronica"));
        Assert.Null(CommandRouter.Route(""));
    }

    // ---- Plans ---------------------------------------------------------------------------------

    [Fact]
    public async Task Local_plan_is_checked_but_nothing_runs()
    {
        var (host, center) = Make();
        var plan = await center.PlanAsync("Apri Discord e Spotify");
        Assert.Equal(PlanOrigin.Local, plan.Origin);
        Assert.Equal(2, plan.Steps.Count);
        Assert.All(plan.Steps, s => Assert.Null(s.Problem));
        Assert.True(plan.CanRun);
        Assert.Empty(host.Apps.Launched);
        Assert.Empty(host.Audit.Recent(1000));
    }

    [Fact]
    public async Task Volume_command_runs_and_is_recorded()
    {
        var (host, center) = Make();
        var plan = await center.PlanAsync("Abbassa il volume al 25%");
        Assert.Equal(PlanOrigin.Local, plan.Origin);
        var run = await center.RunAsync(plan.Id);
        Assert.Equal(CommandRunStatus.Succeeded, run.Status);
        Assert.Equal(25, host.Audio.Volume);
        Assert.Single(center.History.Recent());
        Assert.Contains(host.Audit.Recent(1000), e => e.CorrelationId == plan.Id);
        // A plan runs once: the second time it is gone.
        Assert.Equal(CommandRunStatus.Invalid, (await center.RunAsync(plan.Id)).Status);
    }

    [Fact]
    public async Task Several_steps_run_as_one_sequence_with_real_results()
    {
        var (host, center) = Make();
        var plan = await center.PlanAsync("Apri Discord e Spotify");
        var run = await center.RunAsync(plan.Id);
        Assert.Equal(2, run.Steps.Count);
        Assert.Contains("discord", host.Apps.Launched);
        Assert.Contains("spotify", host.Apps.Launched);
        Assert.Equal(CommandRunStatus.Succeeded, run.Status);
    }

    [Fact]
    public async Task Unknown_app_falls_back_or_reports_a_partial_result()
    {
        var (host, center) = Make();
        var plan = await center.PlanAsync("apri Discord e Zzqxprogramma");
        var run = await center.RunAsync(plan.Id);
        Assert.Contains("discord", host.Apps.Launched);
        Assert.Equal(2, run.Steps.Count);
        Assert.Contains(run.Status, new[] { CommandRunStatus.Partial, CommandRunStatus.Succeeded });
        if (run.Status == CommandRunStatus.Partial) Assert.NotEqual(ActionStatus.Succeeded, run.Steps[1].Status);
        else Assert.True(run.Steps[1].UsedFallback);
    }

    [Fact]
    public async Task Close_group_closes_only_running_members()
    {
        var (host, center) = Make();
        host.Apps.Processes.Add(new PcControlCenter.Core.Platform.ProcessSnapshot(4242, "steam", 100_000_000, 1, null));
        host.Security.ConfirmSensitiveUserActions = true; // the user's setting: confirm sensitive actions too
        var plan = await center.PlanAsync("Chiudi tutto quello che riguarda il gaming");
        Assert.True(plan.NeedsConfirmation); // closing apps can lose unsaved work
        var first = await center.RunAsync(plan.Id);
        Assert.Equal(CommandRunStatus.ConfirmationRequired, first.Status);
        Assert.NotNull(first.ConfirmationToken);
        Assert.Empty(host.Apps.Closed);
        var run = await center.RunAsync(plan.Id, first.ConfirmationToken);
        Assert.Equal(CommandRunStatus.Succeeded, run.Status);
        Assert.Equal(new[] { "steam" }, host.Apps.Closed);
    }

    [Fact]
    public async Task Settings_page_opens_the_real_uri()
    {
        var (host, center) = Make();
        var run = await center.RunAsync((await center.PlanAsync("apri le impostazioni del bluetooth")).Id);
        Assert.Equal(CommandRunStatus.Succeeded, run.Status);
        Assert.Equal(new[] { "ms-settings:bluetooth" }, host.Shell.Opened);
    }

    [Fact]
    public async Task Macro_command_runs_the_pc_copy()
    {
        var (host, center) = Make();
        host.Macros.Replace(new List<PcMacro> { new() { Id = "m1", Name = "Serata film", Steps = new() { new ActionDefinition { Type = "audio.set_volume", Parameters = O(("level", 12)) } } } }, "Telefono");
        var plan = await center.PlanAsync("esegui la macro serata film");
        var run = await center.RunAsync(plan.Id);
        Assert.Equal(CommandRunStatus.Succeeded, run.Status);
        Assert.Equal(12, host.Audio.Volume);
    }

    [Fact]
    public async Task Process_list_is_read_only_and_runs_without_confirmation()
    {
        var (_, center) = Make();
        var plan = await center.PlanAsync("Mostrami quali programmi stanno consumando più RAM");
        Assert.False(plan.NeedsConfirmation);
        Assert.True(plan.Steps.Single().ReadOnly);
        var run = await center.RunAsync(plan.Id);
        Assert.Equal(CommandRunStatus.Succeeded, run.Status);
        Assert.NotNull(run.Steps.Single().Data);
    }

    // ---- AI plans ------------------------------------------------------------------------------

    [Fact]
    public async Task Ai_tool_calls_are_collected_not_executed()
    {
        var llm = new ScriptedLlm((_, _) => ScriptedLlm.Reply(null, ("set_system_volume", "{\"level\":40}"), ("made_up_tool", "{}")));
        var (host, center) = Make(llm);
        var plan = await center.PlanAsync("metti un po' di atmosfera tranquilla");
        Assert.Equal(1, llm.Calls);
        Assert.Equal(PlanOrigin.Ai, plan.Origin);
        Assert.Single(plan.Steps); // the invented tool is dropped
        Assert.Equal(50, host.Audio.Volume);
        Assert.Empty(host.Audit.Recent(1000));
        var run = await center.RunAsync(plan.Id);
        Assert.Equal(CommandRunStatus.Succeeded, run.Status);
        Assert.Equal(40, host.Audio.Volume);
        Assert.Contains(host.Audit.Recent(1000), e => e.Source == ActionSource.Ai);
    }

    [Fact]
    public async Task Ai_is_offered_only_the_actions_it_may_use()
    {
        var llm = new ScriptedLlm((_, _) => ScriptedLlm.Reply(null, ("set_system_volume", "{\"level\":40}")));
        var (host, center) = Make(llm);
        host.Security.AiBlockedActionTypes.Add("audio.set_volume");
        var plan = await center.PlanAsync("metti il volume giusto per un film");
        Assert.DoesNotContain(llm.LastTools!, t => t!["function"]!["name"]!.ToString() == "set_system_volume");
        Assert.Empty(plan.Steps); // the call names a tool that was not offered: ignored
        Assert.Equal(50, host.Audio.Volume);
    }

    [Fact]
    public async Task Ai_invalid_parameters_are_shown_and_block_the_run()
    {
        var llm = new ScriptedLlm((_, _) => ScriptedLlm.Reply(null, ("set_system_volume", "{\"level\":400}")));
        var (host, center) = Make(llm);
        var plan = await center.PlanAsync("alza tantissimo, al massimo massimo");
        Assert.NotNull(plan.Steps.Single().Problem);
        Assert.False(plan.CanRun);
        Assert.Equal(CommandRunStatus.Invalid, (await center.RunAsync(plan.Id)).Status);
        Assert.Equal(50, host.Audio.Volume);
    }

    [Fact]
    public async Task Ai_answer_without_tools_becomes_the_note()
    {
        var (_, center) = Make(new ScriptedLlm((_, _) => ScriptedLlm.Reply("Non so quale progetto intendi.")));
        var plan = await center.PlanAsync("prepara il progetto");
        Assert.Empty(plan.Steps);
        Assert.Equal("Non so quale progetto intendi.", plan.Note);
    }

    [Fact]
    public async Task Without_ai_only_direct_commands_work()
    {
        var (_, none) = Make();
        Assert.Contains("AI non configurata", (await none.PlanAsync("prepara tutto per la serata")).Note);
        var (_, failing) = Make(new FailingLlm());
        var plan = await failing.PlanAsync("prepara tutto per la serata");
        Assert.Contains("quota esaurita", plan.Note);
        Assert.Empty(plan.Steps);
        Assert.Equal(PlanOrigin.Local, (await failing.PlanAsync("volume al 30%")).Origin);
    }

    [Fact]
    public async Task Too_long_or_empty_commands_are_refused()
    {
        var (_, center) = Make();
        Assert.False((await center.PlanAsync("  ")).CanRun);
        Assert.Contains("troppo lungo", (await center.PlanAsync(new string('a', 600))).Note);
    }

    // ---- Check (dry run) -----------------------------------------------------------------------

    [Fact]
    public void Check_reports_problems_without_running()
    {
        var host = new TestHost();
        var unknown = host.Engine.Check(new ActionDefinition { Type = "nope.nothing" }, ActionSource.User);
        Assert.False(unknown.CanRun);
        var bad = host.Engine.Check(new ActionDefinition { Type = "audio.set_volume", Parameters = O(("level", 999)) }, ActionSource.User);
        Assert.NotEmpty(bad.Errors);
        host.Plugins.SetEnabled(ApplicationsPlugin.PluginId, false);
        var denied = host.Engine.Check(new ActionDefinition { Type = "application.launch", Parameters = O(("application", "discord")) }, ActionSource.User);
        Assert.NotNull(denied.Denied);
        Assert.Empty(host.Audit.Recent(1000));
        Assert.Empty(host.Apps.Launched);
    }

    // ---- Launch with a path --------------------------------------------------------------------

    [Fact]
    public async Task Launch_with_path_only_for_supported_apps_and_existing_paths()
    {
        var host = new TestHost();
        var dir = Directory.CreateTempSubdirectory("pcc-cmd-").FullName;
        var ok = await host.Run("application.launch", O(("application", "vscode"), ("path", dir)));
        Assert.True(ok.IsSuccess, ok.Message);
        Assert.Contains(host.Apps.LaunchedEntries, e => e.Id == "vscode" && e.Arguments!.Contains(dir));

        Assert.False((await host.Run("application.launch", O(("application", "spotify"), ("path", dir)))).IsSuccess);
        Assert.False((await host.Run("application.launch", O(("application", "vscode"), ("path", Path.Combine(dir, "missing"))))).IsSuccess);
        var exe = Path.Combine(dir, "x.exe");
        File.WriteAllText(exe, "");
        Assert.False((await host.Run("application.launch", O(("application", "notepad"), ("path", exe)))).IsSuccess);
    }

    // ---- History and suggestions ---------------------------------------------------------------

    [Fact]
    public async Task History_survives_restart_without_step_data_and_can_be_cleared()
    {
        var path = Path.Combine(Directory.CreateTempSubdirectory("pcc-hist-").FullName, "commands", "history.jsonl");
        var (_, center) = Make(historyPath: path);
        await center.RunAsync((await center.PlanAsync("Mostrami quali programmi stanno consumando più RAM")).Id);
        var reloaded = new CommandHistory(path);
        var run = reloaded.Recent().Single();
        Assert.Null(run.Steps.Single().Data);
        Assert.True(reloaded.SizeBytes() > 0);
        reloaded.Clear();
        Assert.Empty(reloaded.Recent());
        Assert.Empty(new CommandHistory(path).Recent());
    }

    [Fact]
    public async Task Suggestions_come_from_real_apps_macros_groups_settings_and_history()
    {
        var (host, center) = Make();
        host.Macros.Replace(new List<PcMacro> { new() { Id = "m1", Name = "Serata film", Steps = new() { new ActionDefinition { Type = "audio.set_volume", Parameters = O(("level", 12)) } } } }, "Telefono");
        Assert.Contains(center.Suggest("apri disc"), s => s.Category == "app" && s.Command == "apri Discord");
        Assert.Contains(center.Suggest("macro"), s => s.Category == "macro" && s.Title == "Serata film");
        Assert.Contains(center.Suggest("chiudi tutto il gaming"), s => s.Category == "gruppi");
        Assert.Contains(center.Suggest("bluetooth"), s => s.Category == "impostazioni");
        await center.RunAsync((await center.PlanAsync("volume al 30%")).Id);
        Assert.Contains(center.Suggest("volu"), s => s.Category == "recenti");
        // Every suggestion is a command the router understands.
        foreach (var s in center.Suggest("apri disc").Concat(center.Suggest("bluetooth")).Concat(center.Suggest("macro")).Concat(center.Suggest("chiudi tutto il gaming")))
            Assert.True((await center.PlanAsync(s.Command)).CanRun, s.Command);
    }

    [Fact]
    public async Task Wire_format_is_camel_case_like_the_rest_of_the_api()
    {
        var (_, center) = Make();
        var plan = await center.PlanAsync("volume al 30%");
        var planJson = System.Text.Json.JsonSerializer.Serialize(plan, PcControlCenter.Core.Actions.JsonOptions.Default);
        Assert.Contains("\"origin\":\"local\"", planJson);
        Assert.Contains("\"risk\":\"safe\"", planJson);
        var runJson = System.Text.Json.JsonSerializer.Serialize(await center.RunAsync(plan.Id), PcControlCenter.Core.Actions.JsonOptions.Default);
        Assert.Contains("\"status\":\"succeeded\"", runJson);
    }

    [Fact]
    public void Settings_catalog_finds_pages_by_italian_words()
    {
        Assert.Equal("bluetooth", SettingsPagesPlugin.Find("bluetooth")[0].Id);
        Assert.NotEmpty(SettingsPagesPlugin.Find("schermo"));
        Assert.Empty(SettingsPagesPlugin.Find("x"));
        Assert.All(SettingsPagesPlugin.Pages, p => Assert.StartsWith("ms-settings:", p.Uri));
    }
}
