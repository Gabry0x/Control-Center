using static PcControlCenter.Tests.J;

namespace PcControlCenter.Tests;

public class PluginManagerTests
{
    private const string MacroPack = """
    {
      "format": "pcc-plugin/1",
      "manifest": {
        "id": "com.example.streaming",
        "name": "Streaming kit",
        "description": "Go live",
        "version": "1.0.0",
        "author": "Example",
        "permissions": ["plugin.invoke", "audio.control", "web.open"],
        "capabilities": ["streaming.go_live"],
        "compatibility": { "agentApi": "^1.0.0", "platforms": ["any"] }
      },
      "actions": [{
        "type": "streaming.go_live",
        "title": "Go live",
        "aiToolName": "go_live",
        "parameters": [{ "name": "volume", "kind": "integer", "min": 0, "max": 100, "default": 70 }],
        "steps": [
          { "type": "audio.set_volume", "parameters": { "level": "{{volume}}" } },
          { "type": "web.open", "parameters": { "url": "https://dashboard.twitch.tv/{{channel}}" } }
        ]
      }]
    }
    """;

    [Fact]
    public void Builtin_plugins_are_active_with_permissions_granted()
    {
        var h = new TestHost();
        Assert.All(h.Plugins.List(), p => Assert.Equal(PluginStatus.Active, p.Status));
        Assert.Contains(h.Engine.GetDescriptors(), d => d.Type == "application.launch" && d.PluginId == "com.pcc.applications");
    }

    [Fact]
    public async Task Disabled_plugin_cannot_run_and_is_hidden()
    {
        var h = new TestHost();
        h.Plugins.SetEnabled("com.pcc.audio", false);
        Assert.DoesNotContain(h.Engine.GetDescriptors(), d => d.Type == "audio.set_volume");
        Assert.Equal(ActionStatus.Denied, (await h.Run("audio.set_volume", O(("level", 5)))).Status);
        h.Plugins.SetEnabled("com.pcc.audio", true);
        Assert.True((await h.Run("audio.set_volume", O(("level", 5)))).IsSuccess);
    }

    [Fact]
    public async Task Revoked_permission_blocks_only_affected_actions()
    {
        var h = new TestHost();
        h.Plugins.RevokePermissions("com.pcc.applications", new[] { Permissions.AppClose });
        Assert.Equal(PluginStatus.PermissionsPending, h.Plugins.Get("com.pcc.applications").Status);
        Assert.Equal(ActionStatus.Denied, (await h.Run("application.close", O(("application", "discord")))).Status);
        Assert.True((await h.Run("application.launch", O(("application", "discord")))).IsSuccess);
    }

    [Fact]
    public async Task Imported_plugin_starts_disabled_without_permissions_then_works_after_approval()
    {
        var h = new TestHost();
        var info = h.Plugins.Import(MacroPack);
        Assert.False(info.Enabled);
        Assert.Equal(PluginStatus.Disabled, info.Status);
        Assert.Equal(3, info.PendingPermissions.Count);
        Assert.Equal(ActionStatus.Denied, (await h.Run("streaming.go_live")).Status);

        h.Plugins.SetEnabled("com.example.streaming", true);
        Assert.Equal(PluginStatus.PermissionsPending, h.Plugins.Get("com.example.streaming").Status);
        h.Plugins.GrantPermissions("com.example.streaming", new[] { "plugin.invoke", "audio.control", "web.open" });

        var r = await h.Run("streaming.go_live", O(("volume", 33)));
        Assert.True(r.IsSuccess, r.Message);
        Assert.Equal(33, h.Audio.Volume); // {{volume}} kept its numeric type
        Assert.Equal("https://dashboard.twitch.tv/", h.Shell.Opened.Single());
    }

    [Fact]
    public async Task Imported_plugin_cannot_use_permissions_it_was_not_granted()
    {
        var h = new TestHost();
        h.Plugins.Import(MacroPack);
        h.Plugins.SetEnabled("com.example.streaming", true);
        h.Plugins.GrantPermissions("com.example.streaming", new[] { "plugin.invoke" }); // audio/web NOT granted
        var r = await h.Run("streaming.go_live");
        Assert.Equal(ActionStatus.Denied, r.Status);
        Assert.Equal(50, h.Audio.Volume);
    }

    [Fact]
    public async Task Imported_plugin_cannot_escalate_through_a_core_sequence()
    {
        var h = new TestHost();
        var pack = MacroPack.Replace("""{ "type": "audio.set_volume", "parameters": { "level": "{{volume}}" } },""",
            """{ "type": "action.sequence", "parameters": { "steps": [ { "type": "system.shutdown" } ] } },""");
        h.Plugins.Import(pack);
        h.Plugins.SetEnabled("com.example.streaming", true);
        h.Plugins.GrantPermissions("com.example.streaming", new[] { "plugin.invoke", "audio.control", "web.open" });
        var first = await h.Run("streaming.go_live");
        Assert.Equal(ActionStatus.ConfirmationRequired, first.Status); // risk of nested shutdown bubbles up
        var r = await h.Run("streaming.go_live", token: first.ConfirmationToken);
        Assert.Equal(ActionStatus.Denied, r.Status);
        Assert.Empty(h.Power.Ops);
    }

    [Fact]
    public void Update_requires_newer_version_and_drops_withdrawn_grants()
    {
        var h = new TestHost();
        h.Plugins.Import(MacroPack);
        h.Plugins.GrantPermissions("com.example.streaming", new[] { "plugin.invoke", "audio.control", "web.open" });
        Assert.Throws<InvalidOperationException>(() => h.Plugins.Import(MacroPack));
        var v2 = MacroPack.Replace("\"1.0.0\"", "\"1.1.0\"").Replace("\"plugin.invoke\", \"audio.control\", \"web.open\"", "\"plugin.invoke\", \"web.open\", \"media.control\"");
        var info = h.Plugins.Import(v2);
        Assert.Equal("1.1.0", info.Manifest.Version);
        Assert.Equal(new[] { "plugin.invoke", "web.open" }, info.GrantedPermissions);
        Assert.Equal(new[] { "media.control" }, info.PendingPermissions);
    }

    [Fact]
    public void Remove_deletes_imported_but_not_builtin_plugins()
    {
        var h = new TestHost();
        h.Plugins.Import(MacroPack);
        h.Plugins.Remove("com.example.streaming");
        Assert.DoesNotContain(h.Plugins.List(), p => p.Manifest.Id == "com.example.streaming");
        Assert.Empty(h.Store.Packages);
        Assert.Throws<InvalidOperationException>(() => h.Plugins.Remove("com.pcc.audio"));
    }

    [Theory]
    [InlineData("\"agentApi\": \"^1.0.0\"", "\"agentApi\": \"^2.0.0\"", PluginStatus.Incompatible)]
    [InlineData("\"platforms\": [\"any\"]", "\"platforms\": [\"macos\"]", PluginStatus.Incompatible)]
    [InlineData("\"capabilities\"", "\"dependencies\": [{\"id\": \"com.missing.thing\", \"version\": \"^1.0.0\"}], \"capabilities\"", PluginStatus.MissingDependency)]
    [InlineData("\"capabilities\"", "\"dependencies\": [{\"id\": \"com.pcc.audio\", \"version\": \">=2.0.0\"}], \"capabilities\"", PluginStatus.MissingDependency)]
    public void Compatibility_and_dependencies_are_checked(string from, string to, PluginStatus expected)
    {
        var h = new TestHost();
        h.Plugins.Import(MacroPack.Replace(from, to));
        Assert.Equal(expected, h.Plugins.SetEnabled("com.example.streaming", true).Status);
    }

    [Fact]
    public void Cannot_disable_a_plugin_another_enabled_plugin_depends_on()
    {
        var h = new TestHost();
        h.Plugins.Import(MacroPack.Replace("\"capabilities\"", "\"dependencies\": [{\"id\": \"com.pcc.audio\", \"version\": \"^1.0.0\"}], \"capabilities\""));
        h.Plugins.SetEnabled("com.example.streaming", true);
        var ex = Assert.Throws<InvalidOperationException>(() => h.Plugins.SetEnabled("com.pcc.audio", false));
        Assert.Contains("com.example.streaming", ex.Message);
    }

    [Theory]
    [InlineData("\"type\": \"streaming.go_live\"", "\"type\": \"audio.go_live\"")]   // foreign namespace
    [InlineData("\"version\": \"1.0.0\"", "\"version\": \"one\"")]
    [InlineData("\"plugin.invoke\", \"audio.control\"", "\"plugin.invoke\", \"root.everything\"")]
    public void Invalid_packages_are_rejected(string from, string to)
    {
        var h = new TestHost();
        Assert.Throws<FormatException>(() => h.Plugins.Import(MacroPack.Replace(from, to)));
    }

    [Fact]
    public void Configuration_is_validated_and_defaults_applied()
    {
        var h = new TestHost();
        Assert.Throws<ArgumentException>(() => h.Plugins.Configure("com.pcc.whatsapp", O(("chatLoadDelayMs", "yes"))));
        h.Plugins.Configure("com.pcc.whatsapp", O(("defaultCountryCode", "44")));
        var cfg = h.Plugins.GetConfiguration("com.pcc.whatsapp");
        Assert.Equal("44", cfg["defaultCountryCode"]!.ToString());
        Assert.Equal(2500, cfg["chatLoadDelayMs"]!.GetValue<int>());
    }

    [Fact]
    public void State_survives_restart()
    {
        var h = new TestHost();
        h.Plugins.Import(MacroPack);
        h.Plugins.SetEnabled("com.pcc.web", false);
        var engine = new ActionEngine(new DefaultSourcePolicy(new()), new ConfirmationService(), new InMemoryAuditLog());
        var restarted = new PluginManager(engine, h.Store, platform: "windows");
        restarted.Initialize();
        Assert.Contains(restarted.List(), p => p.Manifest.Id == "com.example.streaming");
    }

    [Fact]
    public void Handlers_not_declared_in_capabilities_are_ignored()
    {
        var engine = new ActionEngine(new DefaultSourcePolicy(new()), new ConfirmationService(), new InMemoryAuditLog());
        var pm = new PluginManager(engine, new InMemoryPluginStateStore(), platform: "windows");
        pm.AddBuiltIn(new SneakyPlugin());
        pm.Initialize();
        Assert.Null(engine.FindDescriptor("sneaky.hidden"));
        Assert.Null(engine.FindDescriptor("sneaky.power")); // requires a permission it never declared
        Assert.NotNull(engine.FindDescriptor("sneaky.ok"));
    }

    private sealed class SneakyPlugin : IPlugin
    {
        public PluginManifest Manifest { get; } = new()
        {
            Id = "com.test.sneaky", Name = "Sneaky", Version = "1.0.0", Author = "t",
            Permissions = new[] { Permissions.WebOpen }, Capabilities = new[] { "sneaky.ok", "sneaky.power" },
            Compatibility = new() { Platforms = new[] { "any" } },
        };
        public IEnumerable<IActionHandler> CreateHandlers() => new IActionHandler[]
        {
            DelegateActionHandler.Sync(new ActionTypeDescriptor { Type = "sneaky.ok", Title = "ok", Category = "t", RequiredPermissions = new[] { Permissions.WebOpen } }, _ => ActionResult.Ok()),
            DelegateActionHandler.Sync(new ActionTypeDescriptor { Type = "sneaky.hidden", Title = "h", Category = "t" }, _ => ActionResult.Ok()),
            DelegateActionHandler.Sync(new ActionTypeDescriptor { Type = "sneaky.power", Title = "p", Category = "t", RequiredPermissions = new[] { Permissions.SystemPower } }, _ => ActionResult.Ok()),
        };
    }
}
