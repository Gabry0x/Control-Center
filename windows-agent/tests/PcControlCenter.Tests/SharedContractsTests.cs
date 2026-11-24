using System.Text.Json.Nodes;
using static PcControlCenter.Tests.J;

namespace PcControlCenter.Tests;

/// <summary>Cross-checks the contracts in shared/ against the agent implementation.</summary>
public class SharedContractsTests
{
    private static string Shared(string file)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "shared"))) dir = dir.Parent;
        return Path.Combine(dir!.FullName, "shared", file);
    }

    private static IEnumerable<JsonObject> Actions(JsonNode? node)
    {
        if (node is not JsonObject a) yield break;
        yield return a;
        if (a["parameters"]?["steps"] is JsonArray steps) foreach (var s in steps) foreach (var x in Actions(s)) yield return x;
    }

    [Fact]
    public void Every_agent_action_used_by_the_default_workspace_exists_with_valid_parameters()
    {
        var h = new TestHost();
        var ws = JsonNode.Parse(File.ReadAllText(Shared("Models/example-workspace.json")))!;
        var clientTypes = new HashSet<string> { "action.sequence", "action.delay", "macro.run" };
        var buttons = ws["sections"]!.AsArray().SelectMany(s => s!["buttons"]!.AsArray()).Select(b => b!["action"]);
        var macros = ws["macros"]!.AsArray().SelectMany(m => m!["steps"]!.AsArray());
        foreach (var action in buttons.Concat(macros).SelectMany(Actions))
        {
            var type = action["type"]!.ToString();
            if (clientTypes.Contains(type)) continue;
            var d = h.Engine.FindDescriptor(type);
            Assert.True(d is not null, $"Default workspace uses unknown agent action '{type}'");
            var (_, errors) = ParameterValidator.Validate(d!, (JsonObject?)action["parameters"]?.DeepClone() ?? new JsonObject());
            Assert.True(errors.Count == 0, $"{type}: {string.Join("; ", errors)}");
        }
    }

    [Fact]
    public async Task Example_plugin_package_imports_and_runs()
    {
        var h = new TestHost();
        var info = h.Plugins.Import(File.ReadAllText(Shared("Models/example-plugin-streaming.json")));
        h.Plugins.SetEnabled(info.Manifest.Id, true);
        h.Plugins.GrantPermissions(info.Manifest.Id, info.Manifest.Permissions);
        var r = await h.Run("streaming.go_live", O(("channel", "me")));
        Assert.True(r.IsSuccess, r.Message);
        Assert.Equal("https://dashboard.twitch.tv/u/me/home", h.Shell.Opened.Single());
        Assert.Equal("obs", h.Apps.Launched.Single());
    }
}
