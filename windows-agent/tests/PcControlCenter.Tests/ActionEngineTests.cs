using static PcControlCenter.Tests.J;

namespace PcControlCenter.Tests;

public class ActionEngineTests
{
    [Fact]
    public async Task Unknown_action_type_is_invalid()
    {
        var h = new TestHost();
        var r = await h.Run("nope.nothing");
        Assert.Equal(ActionStatus.Invalid, r.Status);
    }

    [Theory]
    [InlineData("{}", "Missing required parameter 'level'")]
    [InlineData("{\"level\": 150}", "must be <= 100")]
    [InlineData("{\"level\": \"loud\"}", "must be a number")]
    [InlineData("{\"level\": 10, \"evil\": true}", "Unknown parameter 'evil'")]
    public async Task Parameters_are_validated_against_descriptor(string json, string expected)
    {
        var h = new TestHost();
        var r = await h.Run("audio.set_volume", JsonNode.Parse(json)!.AsObject());
        Assert.Equal(ActionStatus.Invalid, r.Status);
        Assert.Contains(r.Errors, e => e.Contains(expected));
    }

    [Fact]
    public async Task Url_must_be_http_or_https()
    {
        var h = new TestHost();
        var r = await h.Run("web.open", O(("url", "file:///C:/Windows/System32/cmd.exe")));
        Assert.Equal(ActionStatus.Invalid, r.Status);
        Assert.Empty(h.Shell.Opened);
        Assert.True((await h.Run("web.open", O(("url", "https://github.com")))).IsSuccess);
        Assert.Equal("https://github.com/", h.Shell.Opened.Single());
    }

    [Fact]
    public async Task Critical_action_requires_one_time_confirmation_bound_to_parameters()
    {
        var h = new TestHost();
        var first = await h.Run("system.shutdown", O(("delaySeconds", 30)));
        Assert.Equal(ActionStatus.ConfirmationRequired, first.Status);
        Assert.Equal(RiskLevel.Critical, first.Risk);
        Assert.Empty(h.Power.Ops);

        // A token for one set of parameters cannot be reused for another.
        var wrong = await h.Run("system.shutdown", O(("delaySeconds", 0)), token: first.ConfirmationToken);
        Assert.Equal(ActionStatus.ConfirmationRequired, wrong.Status);

        var again = await h.Run("system.shutdown", O(("delaySeconds", 30)));
        var ok = await h.Run("system.shutdown", O(("delaySeconds", 30)), token: again.ConfirmationToken);
        Assert.True(ok.IsSuccess);
        Assert.Equal(PowerOperation.Shutdown, h.Power.Ops.Single());

        var replay = await h.Run("system.shutdown", O(("delaySeconds", 30)), token: again.ConfirmationToken);
        Assert.Equal(ActionStatus.ConfirmationRequired, replay.Status);
    }

    [Fact]
    public async Task Sensitive_actions_need_confirmation_only_when_started_by_ai()
    {
        var h = new TestHost();
        Assert.True((await h.Run("application.close", O(("application", "discord")))).IsSuccess);
        var ai = await h.Run("application.close", O(("application", "discord")), ActionSource.Ai);
        Assert.Equal(ActionStatus.ConfirmationRequired, ai.Status);
    }

    [Fact]
    public async Task Ai_analyze_only_mode_blocks_non_read_only_actions()
    {
        var h = new TestHost();
        h.Security.AiReadOnly = true;
        Assert.Equal(ActionStatus.Denied, (await h.Run("audio.set_volume", O(("level", 30)), ActionSource.Ai)).Status);
        Assert.True((await h.Run("hardware.status", source: ActionSource.Ai)).IsSuccess);
        Assert.True((await h.Run("audio.set_volume", O(("level", 30)))).IsSuccess); // the user is unaffected
    }

    [Fact]
    public async Task Ai_category_allow_list_and_block_list_are_enforced()
    {
        var h = new TestHost();
        h.Security.AiAllowedCategories.Add("audio");
        Assert.Equal(ActionStatus.Denied, (await h.Run("web.open", O(("url", "https://a.b")), ActionSource.Ai)).Status);
        Assert.True((await h.Run("audio.set_volume", O(("level", 30)), ActionSource.Ai)).IsSuccess);
        h.Security.AiBlockedActionTypes.Add("audio.set_volume");
        Assert.Equal(ActionStatus.Denied, (await h.Run("audio.set_volume", O(("level", 30)), ActionSource.Ai)).Status);
    }

    [Fact]
    public async Task Every_execution_is_audited_with_its_source()
    {
        var h = new TestHost();
        await h.Run("audio.set_volume", O(("level", 30)), ActionSource.Ai);
        var entry = h.Audit.Recent(1, ActionSource.Ai).Single();
        Assert.Equal("audio.set_volume", entry.ActionType);
        Assert.Equal(ActionStatus.Succeeded, entry.Status);
    }

    [Fact]
    public async Task Handler_exceptions_become_failed_results()
    {
        var engine = new ActionEngine(new DefaultSourcePolicy(new()), new ConfirmationService(), new InMemoryAuditLog());
        engine.Register(DelegateActionHandler.Sync(new ActionTypeDescriptor { Type = "x.boom", Title = "Boom", Category = "x" },
            _ => throw new InvalidOperationException("kaboom")));
        var r = await engine.ExecuteAsync(new ActionRequest { Action = new ActionDefinition { Type = "x.boom" } });
        Assert.Equal(ActionStatus.Failed, r.Status);
        Assert.Contains("kaboom", r.Message);
    }
}

public class SequenceTests
{
    [Fact]
    public async Task Gaming_setup_launches_discord_steam_and_spotify_in_order()
    {
        var h = new TestHost();
        var r = await h.Run("action.sequence", O(("steps", Steps(
            Step("application.launch", O(("application", "discord"))),
            Step("application.launch", O(("application", "Steam"))),
            Step("application.launch", O(("application", "spotify")))))));
        Assert.True(r.IsSuccess, r.Message);
        Assert.Equal(new[] { "discord", "steam", "spotify" }, h.Apps.Launched);
        Assert.Equal(3, r.Steps!.Count);
    }

    [Fact]
    public async Task Stop_on_error_halts_the_sequence()
    {
        var h = new TestHost();
        var r = await h.Run("action.sequence", O(("steps", Steps(
            Step("application.launch", O(("application", "doesnotexist12345"))),
            Step("application.launch", O(("application", "discord")))))));
        Assert.Equal(ActionStatus.Failed, r.Status);
        Assert.Empty(h.Apps.Launched);
    }

    [Fact]
    public async Task Sequence_containing_critical_step_requires_confirmation_once()
    {
        var h = new TestHost();
        var p = O(("steps", Steps(Step("audio.set_volume", O(("level", 10))), Step("system.shutdown"))));
        var first = await h.Run("action.sequence", p);
        Assert.Equal(ActionStatus.ConfirmationRequired, first.Status);
        Assert.Equal(50, h.Audio.Volume); // nothing ran
        var ok = await h.Run("action.sequence", p, token: first.ConfirmationToken);
        Assert.True(ok.IsSuccess, ok.Message);
        Assert.Equal(10, h.Audio.Volume);
        Assert.Single(h.Power.Ops);
    }

    [Fact]
    public async Task Nesting_depth_is_limited()
    {
        var h = new TestHost();
        JsonObject action = Step("audio.mute");
        for (var i = 0; i < ActionEngine.MaxDepth + 2; i++) action = Step("action.sequence", O(("steps", Steps(action))));
        var r = await h.Run(action["type"]!.ToString(), action["parameters"]!.AsObject());
        Assert.False(r.IsSuccess);
        Assert.False(h.Audio.Muted);
    }

    [Fact]
    public async Task Parallel_sequence_runs_all_steps()
    {
        var h = new TestHost();
        var r = await h.Run("action.sequence", O(("parallel", true), ("steps", Steps(
            Step("spotify.play_pause"), Step("audio.set_volume", O(("level", 20)))))));
        Assert.True(r.IsSuccess);
        Assert.Single(h.Keys.Sent);
    }

    [Fact]
    public async Task Module_command_routes_to_plugin_action()
    {
        var h = new TestHost();
        var r = await h.Run("module.command", O(("module", "com.pcc.spotify"), ("command", "next")));
        Assert.True(r.IsSuccess, r.Message);
        Assert.Equal(MediaKey.Next, h.Keys.Sent.Single());
        var bad = await h.Run("module.command", O(("module", "com.pcc.spotify"), ("command", "self_destruct")));
        Assert.Equal(ActionStatus.Invalid, bad.Status);
    }
}
