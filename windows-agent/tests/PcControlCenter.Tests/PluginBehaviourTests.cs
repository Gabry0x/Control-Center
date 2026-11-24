using PcControlCenter.Agent.Services;
using PcControlCenter.Core.Ai;
using PcControlCenter.Core.Versioning;
using PcControlCenter.Platform.Windows;
using static PcControlCenter.Tests.J;

namespace PcControlCenter.Tests;

public class BuiltinPluginTests
{
    [Fact]
    public async Task Application_aliases_resolve_from_catalog_custom_and_start_menu()
    {
        var h = new TestHost();
        Assert.True((await h.Run("application.launch", O(("application", "Valorant")))).IsSuccess);
        Assert.True((await h.Run("application.launch", O(("application", "matlab")))).IsSuccess); // start-menu entry via prefix match
        h.Plugins.Configure("com.pcc.applications", O(("customApps", O(("ltspice", @"C:\Tools\LTspice.exe")))));
        Assert.True((await h.Run("application.launch", O(("application", "LTspice")))).IsSuccess);
        Assert.Equal(new[] { "valorant", "matlabr2024a", "ltspice" }, h.Apps.Launched);
        Assert.Equal(ActionStatus.Failed, (await h.Run("application.launch", O(("application", "zzzz")))).Status);
    }

    [Fact]
    public async Task Protected_processes_cannot_be_closed()
    {
        var h = new TestHost();
        Assert.Equal(ActionStatus.Denied, (await h.Run("application.close", O(("application", "lsass")))).Status);
        Assert.Empty(h.Apps.Closed);
    }

    [Fact]
    public async Task Close_launched_closes_only_what_was_opened_from_the_app()
    {
        var h = new TestHost();
        await h.Run("application.launch", O(("application", "discord")));
        await h.Run("application.launch", O(("application", "spotify")));
        Assert.True((await h.Run("application.close_launched")).IsSuccess);
        Assert.Equal(new[] { "Discord", "Spotify" }, h.Apps.Closed);
    }

    [Fact]
    public async Task Processes_are_sorted_by_memory()
    {
        var h = new TestHost();
        var r = await h.Run("process.list", O(("limit", 2)));
        var names = r.Data!.AsArray().Select(n => n!["name"]!.ToString()).ToList();
        Assert.Equal(new[] { "game", "chrome" }, names);
    }

    [Fact]
    public async Task Files_plugin_refuses_executables()
    {
        var h = new TestHost();
        var path = OperatingSystem.IsWindows() ? @"C:\Windows\System32\cmd.exe" : "/usr/bin/evil.exe";
        Assert.Equal(ActionStatus.Invalid, (await h.Run("files.open_file", O(("path", path)))).Status);
        Assert.Equal(ActionStatus.Failed, (await h.Run("files.open_folder", O(("path", Path.Combine(Path.GetTempPath(), "nope-" + Guid.NewGuid()))))).Status);
        Assert.True((await h.Run("files.open_folder", O(("path", Path.GetTempPath())))).IsSuccess);
    }

    [Fact]
    public async Task Audio_profiles_apply_volume_mute_and_device()
    {
        var h = new TestHost();
        var profiles = PcControlCenter.Plugins.Audio.AudioPlugin.DefaultProfiles();
        profiles["gaming"]!["outputDevice"] = "HyperX";
        h.Plugins.Configure("com.pcc.audio", O(("profiles", profiles)));
        var r = await h.Run("audio.set_profile", O(("profile", "Gaming")));
        Assert.True(r.IsSuccess, r.Message);
        Assert.Equal(80, h.Audio.Volume);
        Assert.Equal("hs", h.Audio.DefaultDevice);
        Assert.Equal(ActionStatus.Failed, (await h.Run("audio.set_profile", O(("profile", "unknown")))).Status);
        await h.Run("audio.change_volume", O(("delta", 50)));
        Assert.Equal(100, h.Audio.Volume);
    }

    [Fact]
    public async Task Hardware_status_reports_values_and_unavailable_sensors_explicitly()
    {
        var h = new TestHost();
        var r = await h.Run("pc.get_context");
        Assert.True(r.IsSuccess);
        Assert.Equal(71, r.Data!["hardware"]!["cpu"]!["temperature"]!["value"]!.GetValue<double>());
        var basic = await new BasicHardwareMonitor().GetSnapshotAsync(default);
        var json = PcControlCenter.Plugins.Hardware.HardwarePlugin.ToJson(basic);
        Assert.NotNull(json["cpu"]!["temperature"]!["unavailable"]);
        Assert.Null(json["cpu"]!["temperature"]!["value"]);
    }

    [Fact]
    public async Task Git_push_is_blocked_until_explicitly_allowed_and_always_confirmed()
    {
        var h = new TestHost();
        h.Plugins.Configure("com.pcc.git", O(("repositoryPath", Path.GetTempPath())));
        var c = await h.Run("git.push");
        Assert.Equal(ActionStatus.ConfirmationRequired, c.Status);
        var denied = await h.Run("git.push", token: c.ConfirmationToken);
        Assert.Equal(ActionStatus.Denied, denied.Status);
        Assert.DoesNotContain(h.Git.Calls, x => x.StartsWith("push"));

        h.Plugins.Configure("com.pcc.git", O(("repositoryPath", Path.GetTempPath()), ("allowPush", true)));
        var c2 = await h.Run("git.push");
        Assert.True((await h.Run("git.push", token: c2.ConfirmationToken)).IsSuccess);
        Assert.Contains("push -u origin HEAD", h.Git.Calls);
    }

    [Theory]
    [InlineData("feature/ai-dashboard", true)]
    [InlineData("-rf", false)]
    [InlineData("a..b", false)]
    [InlineData("x.lock", false)]
    [InlineData("with space", false)]
    public void Branch_names_are_validated(string name, bool valid) =>
        Assert.Equal(valid, PcControlCenter.Plugins.Integrations.Git.GitPlugin.IsValidRef(name));

    [Fact]
    public async Task Git_plugin_works_against_a_real_repository()
    {
        var repo = Directory.CreateTempSubdirectory("pcc-git-").FullName;
        var runner = new GitRunner();
        await runner.RunAsync(repo, new[] { "init", "-q", "-b", "main" }, default);
        await runner.RunAsync(repo, new[] { "config", "user.email", "test@example.invalid" }, default);
        await runner.RunAsync(repo, new[] { "config", "user.name", "Test" }, default);
        File.WriteAllText(Path.Combine(repo, "a.txt"), "hello");

        var engine = new ActionEngine(new DefaultSourcePolicy(new()), new ConfirmationService(), new InMemoryAuditLog());
        var pm = new PluginManager(engine, new InMemoryPluginStateStore());
        pm.AddBuiltIn(new PcControlCenter.Plugins.Integrations.Git.GitPlugin(runner));
        pm.Initialize();
        pm.Configure("com.pcc.git", O(("repositoryPath", repo)));

        var commit = await engine.ExecuteAsync(new ActionRequest { Action = new() { Type = "git.commit", Parameters = O(("message", "feat: first")) } });
        Assert.True(commit.IsSuccess, commit.Message);
        var tag = await engine.ExecuteAsync(new ActionRequest { Action = new() { Type = "git.tag_release", Parameters = O(("version", "1.2.3")) } });
        Assert.True(tag.IsSuccess, tag.Message);
        var log = await engine.ExecuteAsync(new ActionRequest { Action = new() { Type = "git.log" } });
        Assert.Contains("feat: first", log.Message);
        var branch = await engine.ExecuteAsync(new ActionRequest { Action = new() { Type = "git.create_branch", Parameters = O(("name", "feature/x")) } });
        Assert.True(branch.IsSuccess, branch.Message);
        var branches = await engine.ExecuteAsync(new ActionRequest { Action = new() { Type = "git.branches" } });
        Assert.Contains("feature/x", branches.Message);
    }
}

public class VersioningTests
{
    [Theory]
    [InlineData("1.2.3", "^1.0.0", true)]
    [InlineData("2.0.0", "^1.0.0", false)]
    [InlineData("0.3.1", "^0.3.0", true)]
    [InlineData("0.4.0", "^0.3.0", false)]
    [InlineData("1.2.9", "~1.2.0", true)]
    [InlineData("1.3.0", "~1.2.0", false)]
    [InlineData("1.5.0", ">=1.0.0 <2.0.0", true)]
    [InlineData("1.0.0-beta.1", ">=1.0.0", false)]
    [InlineData("1.0.0", "1.0.0", true)]
    [InlineData("3.1.4", "*", true)]
    public void Ranges(string version, string range, bool expected) =>
        Assert.Equal(expected, VersionRange.Parse(range).IsSatisfiedBy(SemanticVersion.Parse(version)));

    [Fact]
    public void Ordering_follows_semver()
    {
        var sorted = new[] { "1.0.0", "1.0.0-alpha", "1.0.0-alpha.2", "1.0.0-beta", "0.9.9", "1.0.1" }
            .Select(SemanticVersion.Parse).OrderBy(v => v).Select(v => v.ToString());
        Assert.Equal(new[] { "0.9.9", "1.0.0-alpha", "1.0.0-alpha.2", "1.0.0-beta", "1.0.0", "1.0.1" }, sorted);
        Assert.False(SemanticVersion.TryParse("1.0", out _));
    }
}

public class ToolCatalogTests
{
    [Fact]
    public void Tools_are_generated_from_descriptors_with_json_schema()
    {
        var h = new TestHost();
        var tools = ToolCatalog.Build(h.Engine.GetDescriptors());
        var names = tools.Select(t => t.Name).ToHashSet();
        foreach (var expected in new[] { "get_hardware_status", "launch_application", "close_application", "get_running_processes", "set_system_volume",
                     "spotify_play_pause", "spotify_next_track", "set_audio_profile", "execute_macro", "shutdown_pc" })
            Assert.Contains(expected, names);
        var volume = tools.Single(t => t.Name == "set_system_volume");
        Assert.Equal("integer", volume.InputSchema["properties"]!["level"]!["type"]!.ToString());
        Assert.Equal(100, volume.InputSchema["properties"]!["level"]!["maximum"]!.GetValue<double>());
        Assert.Contains("confirmation", tools.Single(t => t.Name == "shutdown_pc").Description);
    }
}

public class DeviceRegistryTests
{
    [Fact]
    public void Pairing_code_is_single_use_and_tokens_authenticate()
    {
        var dir = Directory.CreateTempSubdirectory("pcc-dev-").FullName;
        var reg = new DeviceRegistry(dir);
        var code = reg.CurrentPairingCode();
        var paired = reg.Pair(code, "Pixel");
        Assert.NotNull(paired);
        Assert.Null(reg.Pair(code, "Other"));
        Assert.NotNull(reg.Authenticate(paired!.Value.Token));
        Assert.Null(reg.Authenticate("forged"));
        Assert.DoesNotContain(paired.Value.Token, File.ReadAllText(Path.Combine(dir, "devices.json"))); // only hashes stored
        Assert.True(reg.Revoke(paired.Value.Device.Id));
        Assert.Null(reg.Authenticate(paired.Value.Token));
    }

    [Fact]
    public void Repeated_wrong_codes_lock_pairing_and_rotate_code()
    {
        var reg = new DeviceRegistry(Directory.CreateTempSubdirectory("pcc-dev-").FullName);
        var code = reg.CurrentPairingCode();
        var wrong = code == "000000" ? "111111" : "000000";
        for (var i = 0; i < DeviceRegistry.MaxFailedAttempts; i++) Assert.Null(reg.Pair(wrong, "x"));
        Assert.NotEqual(code, reg.CurrentPairingCode());
        Assert.Null(reg.Pair(reg.CurrentPairingCode(), "x")); // locked for a minute
    }
}
